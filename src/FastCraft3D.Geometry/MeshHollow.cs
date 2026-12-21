using System.Numerics;

namespace FastCraft3D.Geometry;

/// <param name="Mesh">The hollowed mesh: an outer surface and an inner one facing into the cavity.</param>
/// <param name="WallMm">The wall thickness actually achieved, which the grid may round.</param>
/// <param name="VolumeSavedCm3">How much material the cavity removes.</param>
/// <param name="Note">Why the part came back untouched, or which method was used instead; null when all went as asked.</param>
public readonly record struct HollowResult(Mesh Mesh, float WallMm, double VolumeSavedCm3, string? Note = null);

/// <summary>How the shell is made.</summary>
public enum HollowMethod
{
    /// <summary>
    /// The cavity is found on the grid and subtracted from the original, so the outside is the
    /// model as it was - flat faces flat, edges sharp, texture intact - and only the inside,
    /// which nobody sees, is grid-made. What PrusaSlicer, Meshmixer and PreForm do too.
    /// </summary>
    KeepOutside,

    /// <summary>
    /// The model offset inward by a wall - every face moved in along its normal - and subtracted.
    /// Both surfaces exact, but a feature thinner than two walls folds the offset, and is refused.
    /// </summary>
    Shrink,

    /// <summary>Both surfaces rebuilt from the grid: works on anything, but the outside is resampled too.</summary>
    Voxel
}

/// <summary>
/// Turns a solid into a shell of a given wall thickness.
///
/// The obvious approach - offset the surface inward and subtract it - is the one that does not
/// work. Offsetting a mesh means moving every vertex along its normal, which folds itself inside
/// out at any concave corner and leaves a self-intersecting mess at every crease. It is the
/// classic hard problem in mesh processing.
///
/// Sampling sidesteps it entirely. The model is already voxelised for <see cref="VoxelRebuild"/>,
/// so hollowing is: measure how deep inside the material each point sits, and keep only the
/// points within one wall thickness of the surface. What is left is the shell, and the surface
/// around it - outer and inner both - comes out of the same extraction, correctly facing.
///
/// That rebuilt the outside as well, though: a flat face came back faintly wavy, edges rounded and
/// a brick texture blurred, because every surface was resampled at the grid's spacing. So by
/// default only the cavity is taken from the grid and subtracted from the model as it was - the
/// way PrusaSlicer, Meshmixer and PreForm hollow - and the all-grid shell stays as the fallback
/// for when the boolean will not take it. An inward offset subtracted is offered too: exact on both
/// surfaces, where the shape is simple enough for an offset not to fold.
///
/// The cavity is sealed. A resin print needs a drain hole cut in it afterwards, which a cylinder
/// and Subtract will do.
/// </summary>
/// <summary>Which side of the part to leave open, if any.</summary>
public enum OpenSide
{
    None,
    Bottom,
    Top,
    Front,
    Back,
    Left,
    Right
}

public static class MeshHollow
{
    /// <summary>
    /// A wall this thin will not survive slicing, and below about two nozzle widths it is not
    /// worth attempting.
    /// </summary>
    public const float MinimumWallMm = 0.4f;

    /// <summary>
    /// Hollows to the given wall thickness. Blocks; a caller on the UI thread should wrap it in
    /// Task.Run.
    /// </summary>
    /// <param name="open">
    /// A side to leave open, so the cavity reaches daylight instead of being sealed in.
    ///
    /// A roof is the case that asked for it: it wants a shell with its underside open, and
    /// without this the only way to get one was to build the shape twice - once full size and
    /// once shrunk - and subtract the second from the first, with the offset worked out by hand
    /// as the skin thickness divided by the cosine of the pitch.
    /// </param>
    public static HollowResult Hollow(
        Mesh mesh, float wallMm, int resolution = VoxelRebuild.DefaultResolution,
        OpenSide open = OpenSide.None, CancellationToken token = default,
        IProgress<WorkProgress>? progress = null, HollowMethod method = HollowMethod.Voxel)
    {
        token.ThrowIfCancellationRequested();

        wallMm = Math.Max(wallMm, MinimumWallMm);

        if (method == HollowMethod.Shrink) return Shrunk(mesh, wallMm, open, token);

        var grid = VoxelRebuild.Sample(mesh, resolution, token, progress);
        if (grid.Inside.Length == 0) return new HollowResult(mesh, wallMm, 0);

        // Where the open side's plane is, and which way is out of it.
        var bounds = mesh.ComputeBounds();
        var outward = Outward(open);
        float openAt = outward == Vector3.Zero ? 0 : Vector3.Dot(outward, Corner(bounds, outward));

        token.ThrowIfCancellationRequested();
        var depth = DepthInside(grid);
        token.ThrowIfCancellationRequested();

        // The shell is what lies within one wall of the surface. Everything deeper becomes the
        // cavity, and the extraction finds both faces of the wall in one pass.
        float wallInVoxels = wallMm / grid.Voxel;

        string? note = null;
        if (method == HollowMethod.KeepOutside)
        {
            if (KeptOutside(mesh, grid, depth, wallInVoxels, wallMm, outward, token) is { } kept) return kept;

            // The boolean would not take it, or gave back something torn. The grid shell is
            // always closed, so the part is still hollowed - only with its outside resampled.
            note = "the outside could not be kept, so the whole surface was rebuilt on the grid";
        }

        var shell = new bool[grid.Inside.Length];
        int hollowed = 0, opened = 0;

        for (int i = 0; i < shell.Length; i++)
        {
            if (!grid.Inside[i]) continue;

            if (depth[i] > wallInVoxels)
            {
                hollowed++;
                continue;
            }

            // The skin over the open side is not part of the shell. Everything within a wall's
            // thickness of that plane comes away with the cavity, which opens it to the outside
            // and leaves the walls round it standing.
            //
            // Counted apart from the cavity, because a part too thin to hollow at all should be
            // handed back untouched whether or not a side was asked for - taking the skin off
            // something that has no inside leaves a sheet with a hole in it.
            if (outward != Vector3.Zero &&
                Vector3.Dot(outward, At(grid, i)) > openAt - wallMm)
            {
                opened++;
                continue;
            }

            shell[i] = true;
        }

        // Nothing deep enough to remove: the part is thinner than the wall it was asked for.
        if (hollowed == 0) return new HollowResult(mesh, wallMm, 0);

        var surface = VoxelRebuild.SurfaceNets(shell, grid.Origin, grid.Voxel, grid.Nx, grid.Ny, grid.Nz);
        double removed = (hollowed + opened) * Math.Pow(grid.Voxel, 3) / 1000.0;

        return new HollowResult(MeshSmoothing.Smooth(surface, passes: 2), wallMm, removed, note);
    }

    /// <summary>
    /// The original with the grid's cavity taken out of it; null when the boolean fails or tears.
    ///
    /// The cavity is everything deeper than a wall, so it never touches the outside and the
    /// subtraction leaves every outer face as it was. With a side open, the skin over the cavity on
    /// that side goes too, so the walls round the opening keep their full height and their exact
    /// outer faces.
    /// </summary>
    private static HollowResult? KeptOutside(
        Mesh mesh, VoxelRebuild.Grid grid, float[] depth, float wallInVoxels, float wallMm,
        Vector3 outward, CancellationToken token)
    {
        var cavity = new bool[grid.Inside.Length];
        int deep = 0;
        for (int i = 0; i < cavity.Length; i++)
        {
            if (!grid.Inside[i] || depth[i] <= wallInVoxels) continue;
            cavity[i] = true;
            deep++;
        }

        // Too thin for the wall: handed back untouched, the same as the grid method does.
        if (deep == 0) return new HollowResult(mesh, wallMm, 0);

        if (outward != Vector3.Zero) Open(cavity, mesh, grid, wallInVoxels, outward);
        token.ThrowIfCancellationRequested();

        var cut = MeshSmoothing.Smooth(
            VoxelRebuild.SurfaceNets(cavity, grid.Origin, grid.Voxel, grid.Nx, grid.Ny, grid.Nz), passes: 2);
        var result = Csg.ManifoldCsg.Subtract(mesh, cut, token);
        if (result is null || result.TriangleCount == 0 || !result.CheckHealth().IsWatertight) return null;

        double removed = (Math.Abs(mesh.ComputeSignedVolume()) - Math.Abs(result.ComputeSignedVolume())) / 1000.0;
        return removed > 0 ? new HollowResult(result, wallMm, removed) : null;
    }

    /// <summary>
    /// Carries the cavity out through the skin on the open side.
    ///
    /// It used to be drilled straight out from every point of the cavity, which is right only while
    /// the walls stand square to the opening. In a twisted cup, a cone or a ball the wall leans in
    /// over the cavity, and the drill took the wall: what was left was claws, and still watertight,
    /// so nothing noticed. So a line of the grid is opened only where what lies past the cavity is
    /// skin, about a wall thick; a leaning wall is far thicker than that measured along the line.
    ///
    /// Stops short of the grid's edge, because a surface is only found between two points of the grid
    /// and the cavity has to end in one: one point short at the far end, two at the near one, whose
    /// first step the extraction does not look at. Stopping one short there left the cutter open, so
    /// Bottom, Front and Left never kept the outside. The grid's margin still takes it past the model.
    /// </summary>
    private static void Open(bool[] cavity, Mesh mesh, VoxelRebuild.Grid grid, float wallInVoxels, Vector3 outward)
    {
        int axis = outward.X != 0 ? 0 : outward.Y != 0 ? 1 : 2;
        bool up = outward.X + outward.Y + outward.Z > 0;
        int[] n = [grid.Nx, grid.Ny, grid.Nz];
        int[] stride = [1, grid.Nx, grid.Nx * grid.Ny];
        int u = (axis + 1) % 3, v = (axis + 2) % 3, length = n[axis];

        // Level 0 is the side opposite the opening, whichever way the opening faces.
        int Index(int a, int b, int level) =>
            a * stride[u] + b * stride[v] + (up ? level : length - 1 - level) * stride[axis];

        int end = up ? length - 1 : length - 2;
        var flat = FlatLevels(mesh, grid, outward, axis, length, up);
        var toSide = new float[]?[length];

        // Past this a line is running along a wall rather than through the skin: it lets a side
        // tilted by some forty degrees open, plus the grid's own rounding.
        float skin = wallInVoxels * 1.3f + 1.5f;

        var lines = new List<(int A, int B, int Last, int Top)>();
        int reach = 0;
        for (int b = 0; b < n[v]; b++)
        for (int a = 0; a < n[u]; a++)
        {
            int last = -1, top = -1;
            for (int level = 0; level < length; level++)
            {
                int i = Index(a, b, level);
                if (cavity[i]) last = level;
                if (grid.Inside[i]) top = level;
            }

            if (last < 0) continue;
            lines.Add((a, b, last, top));
            reach = Math.Max(reach, last);
        }

        var open = lines.Where(l => l.Top - l.Last <= skin).ToList();

        // A point has no skin to speak of, only walls meeting. The very end of the cavity is
        // opened, which cuts the tip off and leaves the walls below it.
        if (open.Count == 0) open = lines.Where(l => l.Last >= reach - wallInVoxels).ToList();

        foreach (var (a, b, last, top) in open)
        {
            // Under a flat side the wall is measured level by level, so one that leans keeps its
            // thickness right up to the rim instead of being shaved by a straight cut.
            bool level = flat[top];
            bool through = true;
            for (int l = last + 1; l <= top; l++)
            {
                through = !level || (toSide[l] ??= DistanceToSide(l))[b * n[u] + a] > wallInVoxels;
                if (through) cavity[Index(a, b, l)] = true;
            }

            if (!through) continue;
            for (int l = top + 1; l < end; l++) cavity[Index(a, b, l)] = true;
        }

        // How far each point of one level is from the outside, within that level: the same chamfer
        // as DepthInside, in the plane.
        float[] DistanceToSide(int level)
        {
            int w = n[u], h = n[v];
            var d = new float[w * h];
            for (int b = 0; b < h; b++)
            for (int a = 0; a < w; a++)
                d[b * w + a] = grid.Inside[Index(a, b, level)] ? float.MaxValue / 4 : 0;

            void Take(int a, int b, int da, int db, float cost)
            {
                int x = a + da, y = b + db;
                if (x >= 0 && y >= 0 && x < w && y < h) d[b * w + a] = Math.Min(d[b * w + a], d[y * w + x] + cost);
            }

            for (int b = 0; b < h; b++)
            for (int a = 0; a < w; a++)
            {
                Take(a, b, -1, 0, 3); Take(a, b, 0, -1, 3); Take(a, b, -1, -1, 4); Take(a, b, 1, -1, 4);
            }

            for (int b = h - 1; b >= 0; b--)
            for (int a = w - 1; a >= 0; a--)
            {
                Take(a, b, 1, 0, 3); Take(a, b, 0, 1, 3); Take(a, b, 1, 1, 4); Take(a, b, -1, 1, 4);
            }

            for (int i = 0; i < d.Length; i++) d[i] /= 3f;
            return d;
        }
    }

    /// <summary>
    /// The grid levels at which the model has a flat face looking out of the open side. Read from
    /// the mesh, because on the grid a gentle slope is a staircase of flats and looks the same.
    /// </summary>
    private static bool[] FlatLevels(Mesh mesh, VoxelRebuild.Grid grid, Vector3 outward, int axis, int length, bool up)
    {
        var flat = new bool[length];
        for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Positions[mesh.Indices[i]];
            var cross = Vector3.Cross(mesh.Positions[mesh.Indices[i + 1]] - a, mesh.Positions[mesh.Indices[i + 2]] - a);
            float size = cross.Length();
            if (size < 1e-6f || Vector3.Dot(cross, outward) < size * 0.9999f) continue;

            float along = (axis == 0 ? a.X - grid.Origin.X : axis == 1 ? a.Y - grid.Origin.Y : a.Z - grid.Origin.Z) / grid.Voxel;
            if (!up) along = length - 1 - along;
            for (int level = (int)MathF.Floor(along) - 1; level <= (int)MathF.Ceiling(along); level++)
                if (level >= 0 && level < length) flat[level] = true;
        }

        return flat;
    }

    /// <summary>
    /// The model shrunk by a wall - every face moved in along its normal by the same distance, by
    /// <see cref="MeshOffset"/>, not scaled - and taken from the original. Both surfaces are exact:
    /// the outside is the model, the inside its offset, corners kept sharp.
    ///
    /// An offset folds through itself wherever a feature is thinner than two walls, so each step
    /// is checked and the part is handed back untouched, with the reason, rather than broken:
    /// the offset refuses a result with triangles turned over; the shrunk copy has to be closed;
    /// the subtraction has to come back watertight; and it has to remove exactly what the copy
    /// holds. If it removes less, part of the copy lay outside the model and has cut a hole in
    /// the wall - an offset that crossed itself without turning anything over.
    /// </summary>
    private static HollowResult Shrunk(Mesh mesh, float wallMm, OpenSide open, CancellationToken token)
    {
        var bounds = mesh.ComputeBounds();
        var size = bounds.Size;
        if (size.X <= wallMm * 2 || size.Y <= wallMm * 2 || size.Z <= wallMm * 2)
            return new HollowResult(mesh, wallMm, 0);

        var offset = MeshOffset.Offset(mesh, -wallMm);
        if (!offset.Changed) return Refused(mesh, wallMm, $"shrinking failed - {offset.Refusal}");
        var shrunk = offset.Mesh;
        if (shrunk.TriangleCount == 0 || !shrunk.CheckHealth().IsWatertight)
            return Refused(mesh, wallMm, "the shrunk copy is not a closed solid");
        token.ThrowIfCancellationRequested();

        // With a side open, the end of the copy nearest that side is pushed out through it to a
        // wall past the model, so no skin is left over the opening; what the copy should then
        // remove is only the part of it inside the model's bounds.
        var cutter = shrunk;
        double expected = Math.Abs(shrunk.ComputeSignedVolume());
        var outward = Outward(open);
        if (outward != Vector3.Zero)
        {
            cutter = PushedOut(shrunk, outward, Vector3.Dot(outward, Corner(bounds, outward)), wallMm);
            var within = Primitives.Box(size.X, size.Y, size.Z);
            within = new Mesh(within.Positions.Select(p => p + (bounds.Min + bounds.Max) / 2), within.Indices);
            if (Csg.ManifoldCsg.Intersect(cutter, within, token) is not { } inside)
                return Refused(mesh, wallMm, "the opening could not be measured");
            expected = Math.Abs(inside.ComputeSignedVolume());
        }

        var result = Csg.ManifoldCsg.Subtract(mesh, cutter, token);
        if (result is null || result.TriangleCount == 0 || !result.CheckHealth().IsWatertight)
            return Refused(mesh, wallMm, "the subtraction failed");

        double removed = Math.Abs(mesh.ComputeSignedVolume()) - Math.Abs(result.ComputeSignedVolume());
        if (removed < expected * 0.99)
            return Refused(mesh, wallMm, "the shrunk copy breaks through the wall");

        return new HollowResult(result, wallMm, removed / 1000.0);
    }

    private static HollowResult Refused(Mesh mesh, float wallMm, string why) =>
        new(mesh, wallMm, 0, why + " - a part this shape needs Keep outside or Grid");

    /// <summary>
    /// The copy with every point within a wall of its end nearest the open side moved out to a
    /// wall past the model's face there. A straight push, so a box's walls stay square to it; a
    /// face sloping into the opening is bent only in that last band.
    /// </summary>
    private static Mesh PushedOut(Mesh shrunk, Vector3 outward, float face, float wallMm)
    {
        float near = shrunk.Positions.Max(p => Vector3.Dot(outward, p));
        float to = face + wallMm;
        return new Mesh(shrunk.Positions.Select(p =>
        {
            float along = Vector3.Dot(outward, p);
            return along > near - wallMm ? p + outward * (to - near) : p;
        }), shrunk.Indices);
    }

    /// <summary>The world position of one voxel. The grid runs x fastest, then y, then z.</summary>
    private static Vector3 At(VoxelRebuild.Grid grid, int index)
    {
        int i = index % grid.Nx;
        int j = index / grid.Nx % grid.Ny;
        int k = index / (grid.Nx * grid.Ny);

        return grid.Origin + new Vector3(i, j, k) * grid.Voxel;
    }

    private static Vector3 Outward(OpenSide side) => side switch
    {
        OpenSide.Bottom => -Vector3.UnitZ,
        OpenSide.Top => Vector3.UnitZ,
        OpenSide.Front => -Vector3.UnitY,
        OpenSide.Back => Vector3.UnitY,
        OpenSide.Left => -Vector3.UnitX,
        OpenSide.Right => Vector3.UnitX,
        _ => Vector3.Zero
    };

    /// <summary>How far the part reaches in that direction.</summary>
    private static Vector3 Corner(Bounds bounds, Vector3 outward) => new(
        outward.X >= 0 ? bounds.Max.X : bounds.Min.X,
        outward.Y >= 0 ? bounds.Max.Y : bounds.Min.Y,
        outward.Z >= 0 ? bounds.Max.Z : bounds.Min.Z);

    /// <summary>
    /// How far inside the material each point sits, in voxels.
    ///
    /// A chamfer transform: two sweeps over the grid, one forward and one back, each taking the
    /// best distance any already-visited neighbour can offer plus the step to it. Weights of
    /// 3, 4 and 5 for face, edge and corner neighbours approximate true distance to within a few
    /// per cent, which is far closer than counting steps along the axes - that would leave the
    /// wall half again as thick across a diagonal as along one.
    /// </summary>
    private static float[] DepthInside(VoxelRebuild.Grid grid)
    {
        int nx = grid.Nx, ny = grid.Ny, nz = grid.Nz;
        var distance = new float[grid.Inside.Length];

        const float far = float.MaxValue / 4;
        for (int i = 0; i < distance.Length; i++) distance[i] = grid.Inside[i] ? far : 0;

        int At(int x, int y, int z) => (z * ny + y) * nx + x;

        // Forward: every neighbour already passed over.
        for (int z = 0; z < nz; z++)
        for (int y = 0; y < ny; y++)
        for (int x = 0; x < nx; x++)
        {
            int here = At(x, y, z);
            if (distance[here] == 0) continue;

            float best = distance[here];
            for (int dz = -1; dz <= 0; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dz == 0 && (dy > 0 || (dy == 0 && dx >= 0))) continue;
                best = Better(best, distance, At, nx, ny, nz, x + dx, y + dy, z + dz, dx, dy, dz);
            }

            distance[here] = best;
        }

        // Backward: the neighbours the forward sweep had not reached yet.
        for (int z = nz - 1; z >= 0; z--)
        for (int y = ny - 1; y >= 0; y--)
        for (int x = nx - 1; x >= 0; x--)
        {
            int here = At(x, y, z);
            if (distance[here] == 0) continue;

            float best = distance[here];
            for (int dz = 0; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dz == 0 && (dy < 0 || (dy == 0 && dx <= 0))) continue;
                best = Better(best, distance, At, nx, ny, nz, x + dx, y + dy, z + dz, dx, dy, dz);
            }

            distance[here] = best;
        }

        // The sweeps work in thirds of a voxel, so that a diagonal step can cost four and a
        // corner five without any of them being fractions.
        for (int i = 0; i < distance.Length; i++) distance[i] /= 3f;

        return distance;
    }

    private static float Better(
        float best, float[] distance, Func<int, int, int, int> at, int nx, int ny, int nz,
        int x, int y, int z, int dx, int dy, int dz)
    {
        if (x < 0 || y < 0 || z < 0 || x >= nx || y >= ny || z >= nz) return best;

        int steps = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
        float cost = steps switch { 1 => 3f, 2 => 4f, _ => 5f };

        return Math.Min(best, distance[at(x, y, z)] + cost);
    }
}
