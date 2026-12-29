using g3;
using Vector3 = System.Numerics.Vector3;

namespace FastCraft3D.Geometry;

/// <param name="Mesh">The merged solid.</param>
/// <param name="VoxelMm">The grid it was sampled on, which is the detail that survives.</param>
/// <param name="FurthestMm">How far the parts' outer surfaces are from it at worst.</param>
/// <param name="TypicalMm">How far they are from it at the 95th percentile.</param>
public sealed record WindingMergeResult(Mesh Mesh, float VoxelMm, float FurthestMm, float TypicalMm);

/// <summary>
/// A merge that cannot tear: the parts' insides found by their generalised winding number
/// (Jacobson and others, 2013) on a grid, and a surface netted round them.
///
/// The boolean cuts triangles against triangles, and fine detail against a curved or faceted
/// surface tears it. This asks the triangles only "how many times do the parts wrap round this
/// point", which a sum over them answers even where they overlap, pass through each other or have
/// holes - the number goes fractional across a hole rather than flipping, so the surface closes
/// over it. Rebuild's own test, a ray counting its crossings, leaks out through a hole along the
/// whole line of the ray.
///
/// The price is the grid: edges round off by about a voxel and detail finer than one is gone.
///
/// geometry3Sharp's own winding-number grid was tried first: the narrow band threw past the end
/// of its array, and the full grid with its marching cubes came out open where the surface met
/// the grid's edge. Its fast winding number is kept, and the grid and the surface are Rebuild's,
/// which are closed by construction.
/// </summary>
public static class WindingMerge
{
    public const int DefaultResolution = 200;
    public const int MinimumResolution = 32;
    public const int MaximumResolution = 320;

    /// <summary>
    /// The parts as one solid, or null when nothing closed came of them. The parts are taken as
    /// one soup: the winding number of several overlapping solids is at least one wherever any
    /// of them is, so its half-way surface is the outside of them all.
    /// <paramref name="floorZ"/>, when given, cuts everything below it away, leaving a flat base to
    /// stand on the plate. Done on the grid rather than by a boolean afterwards: the grid cannot
    /// tear, and the base comes out closed with the rest.
    /// </summary>
    public static WindingMergeResult? Union(IReadOnlyList<Mesh> parts, int resolution = DefaultResolution,
                                            CancellationToken token = default, IProgress<WorkProgress>? progress = null,
                                            float? floorZ = null)
    {
        resolution = Math.Clamp(resolution, MinimumResolution, MaximumResolution);

        var bounds = parts.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
        if (bounds.IsEmpty || parts.Sum(p => p.TriangleCount) == 0) return null;

        float voxel = Math.Max(bounds.Size.X, Math.Max(bounds.Size.Y, bounds.Size.Z)) / resolution;
        if (voxel <= 0) return null;

        // Air all round, and off the round numbers, for the reasons VoxelRebuild gives.
        const float pad = 2.5137f;
        var origin = bounds.Min - new Vector3(voxel * pad);
        var span = bounds.Size + new Vector3(voxel * pad * 2);
        int nx = (int)MathF.Ceiling(span.X / voxel) + 1;
        int ny = (int)MathF.Ceiling(span.Y / voxel) + 1;
        int nz = (int)MathF.Ceiling(span.Z / voxel) + 1;

        progress?.Report(WorkProgress.Doing("Reading the parts"));
        parts = Righted(parts, token);
        var soup = ToG3(parts);
        var tree = new DMeshAABBTree3(soup, autoBuild: true);
        // The first call builds the tree's far-field sums; after that it only reads, so the
        // parallel calls below can share it.
        tree.FastWindingNumber(new Vector3d(origin.X, origin.Y, origin.Z));

        var inside = Filled(parts, tree, origin, voxel, nx, ny, nz, token, progress);

        float? cut = null;
        if (floorZ is { } floor)
        {
            int below = Math.Clamp((int)MathF.Ceiling((floor - origin.Z) / voxel), 0, nz);
            System.Array.Clear(inside, 0, below * nx * ny);
            // Where the base's vertices land: half way between the last cleared level and the first kept.
            cut = origin.Z + (below - 0.5f) * voxel;
        }

        progress?.Report(WorkProgress.Doing("Building the surface"));
        var rough = MeshSmoothing.Smooth(VoxelRebuild.SurfaceNets(inside, origin, voxel, nx, ny, nz), passes: 1);
        token.ThrowIfCancellationRequested();

        progress?.Report(WorkProgress.Doing("Fitting the surface to the parts"));
        var surface = Settle(rough, tree, voxel, cut, token);

        if (surface.TriangleCount == 0 || !surface.CheckHealth().IsWatertight) return null;

        var (furthest, typical) = Stray(soup, tree, surface, token);
        return new WindingMergeResult(surface, voxel, furthest, typical);
    }

    /// <summary>
    /// Which points of a grid are inside the parts, where <paramref name="tree"/> is of all of them, its far-field sums built.
    /// The parts are to be <see cref="Righted"/>, and there is to be air all round.
    /// </summary>
    internal static bool[] Filled(IReadOnlyList<Mesh> parts, DMeshAABBTree3 tree, Vector3 origin, float voxel, int nx, int ny, int nz,
                                  CancellationToken token, IProgress<WorkProgress>? progress = null)
    {
        Vector3d At(int index)
        {
            int i = index % nx, j = index / nx % ny, k = index / (nx * ny);
            return new Vector3d(origin.X + i * voxel, origin.Y + j * voxel, origin.Z + k * voxel);
        }

        bool Wrapped(int index) => tree.FastWindingNumber(At(index)) > 0.5;

        // Only the points near a triangle can be told apart from their neighbours; everything
        // else lies in a pocket of space the surface does not cross, decided all at once.
        progress?.Report(WorkProgress.Doing("Finding the surface"));
        const int Band = -1;
        var label = new int[nx * ny * nz];
        MarkBand(parts, label, origin, voxel, nx, ny, nz, Band, token);

        var inside = new bool[label.Length];
        var near = Enumerable.Range(0, label.Length).Where(n => label[n] == Band).ToArray();
        Decide(near, inside, Wrapped, token);

        progress?.Report(WorkProgress.Doing("Filling the inside"));
        var pocket = new List<int>();
        var stack = new Stack<int>();
        int pockets = 0;
        for (int start = 0; start < label.Length; start++)
        {
            if (label[start] != 0) continue;
            token.ThrowIfCancellationRequested();

            pocket.Clear();
            label[start] = ++pockets;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int n = stack.Pop();
                pocket.Add(n);
                int i = n % nx, j = n / nx % ny, k = n / (nx * ny);
                if (i > 0) Visit(n - 1);
                if (i < nx - 1) Visit(n + 1);
                if (j > 0) Visit(n - nx);
                if (j < ny - 1) Visit(n + nx);
                if (k > 0) Visit(n - nx * ny);
                if (k < nz - 1) Visit(n + nx * ny);
            }

            // A pocket is one side or the other, unless a hole joins the two: the surface over a
            // hole has no triangles to put a band round. Sampled thinly, and every point decided
            // on its own only when the samples disagree.
            var samples = pocket.Where((_, s) => s % 61 == 0).ToArray();
            var answers = new bool[samples.Length];
            Parallel.For(0, samples.Length, s => answers[s] = Wrapped(samples[s]));

            if (answers.All(a => a == answers[0]))
            {
                if (answers[0]) foreach (int n in pocket) inside[n] = true;
            }
            else Decide(pocket.ToArray(), inside, Wrapped, token);
        }

        void Visit(int m)
        {
            if (label[m] != 0) return;
            label[m] = pockets;
            stack.Push(m);
        }

        return inside;
    }

    /// <summary>
    /// The parts with every surface facing out. A solid that is inside out winds the other way and counts for nothing,
    /// or takes away from another it overlaps; one with a face turned here and there comes to a half and is lost.
    /// Rebuild's ray counts crossings and never minded, so without this Fuse closed what Rebuild could not and lost
    /// what Rebuild could.
    ///
    /// A surface facing in that lies inside another is the wall of a hollow, and is meant.
    /// </summary>
    internal static List<Mesh> Righted(IReadOnlyList<Mesh> parts, CancellationToken token)
    {
        var right = new List<Mesh>();
        var inward = new List<Mesh>();
        foreach (var piece in parts.SelectMany(p => MeshComponents.Split(p.Welded())))
        {
            token.ThrowIfCancellationRequested();
            var one = piece.CheckHealth().InconsistentEdges > 0 ? MeshHealer.UnifyWinding(piece).Mesh : piece;
            (one.ComputeSignedVolume() < 0 ? inward : right).Add(one);
        }
        if (inward.Count == 0) return right;

        DMeshAABBTree3? solid = right.Count > 0 ? new DMeshAABBTree3(ToG3(right), autoBuild: true) : null;
        foreach (var one in inward)
        {
            int step = Math.Max(1, one.Positions.Count / 200), looked = 0, within = 0;
            for (int v = 0; solid is not null && v < one.Positions.Count; v += step, looked++)
                if (solid.FastWindingNumber(new Vector3d(one.Positions[v].X, one.Positions[v].Y, one.Positions[v].Z)) > 0.9) within++;
            if (looked > 0 && within * 2 > looked) { right.Add(one); continue; }

            var turned = one.Clone();
            turned.FlipWinding();
            right.Add(turned);
        }
        return right;
    }

    /// <summary>
    /// Each vertex moved along its normal onto the parts' own surface: where the winding number
    /// crosses one half, found by halving the step, no further than a voxel either way.
    ///
    /// The grid only says inside or outside, so surface nets puts every vertex half way along a
    /// grid edge and a curved surface comes out in terraces. Two passes of smoothing were all that
    /// stood against it, and on a sphere or a torus the terraces still showed as rings a voxel
    /// apart. Smoothing harder rounds everything else away with them. Fitted here, the vertices
    /// sit on the surface the parts actually have; only their connections come from the grid, so
    /// the result is as closed as it was.
    ///
    /// A vertex with no crossing within reach - in a gap thinner than the grid - stays where it
    /// was. The flat base cut from below is not the parts' surface, so its vertices are not fitted
    /// but put back on its plane, rim and all: the smoothing pass had rounded its edge over.
    /// </summary>
    private static Mesh Settle(Mesh mesh, DMeshAABBTree3 tree, float voxel, float? cut, CancellationToken token)
    {
        var normals = new Vector3[mesh.Positions.Count];
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            int a = mesh.Indices[t], b = mesh.Indices[t + 1], c = mesh.Indices[t + 2];
            var n = Vector3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]);
            normals[a] += n; normals[b] += n; normals[c] += n;
        }

        var moved = mesh.Positions.ToArray();
        Parallel.For(0, moved.Length, new ParallelOptions { CancellationToken = token }, v =>
        {
            var p = moved[v];
            var n = normals[v];
            if (n.LengthSquared() < 1e-20f) return;
            n = Vector3.Normalize(n);
            // The base, and its rim, which the smoothing pass lifted a little: back on the plane.
            if (cut is { } z && p.Z < z + voxel * 0.5f)
            {
                moved[v] = p with { Z = z };
                return;
            }

            double Off(float s)
            {
                var q = p + n * s;
                return tree.FastWindingNumber(new Vector3d(q.X, q.Y, q.Z)) - 0.5;
            }

            // Inside lies behind the normal: wound behind, unwound in front.
            float behind = -voxel, ahead = voxel;
            if (Off(behind) <= 0 || Off(ahead) >= 0) return;
            for (int step = 0; step < 10; step++)
            {
                float middle = (behind + ahead) / 2;
                if (Off(middle) > 0) behind = middle; else ahead = middle;
            }

            var settled = p + n * ((behind + ahead) / 2);
            if (cut is { } floor && settled.Z < floor + voxel * 0.5f) settled.Z = floor;
            moved[v] = settled;
        });

        return new Mesh(moved, mesh.Indices);
    }

    private static void Decide(int[] points, bool[] inside, Func<int, bool> wrapped, CancellationToken token) =>
        Parallel.For(0, points.Length, new ParallelOptions { CancellationToken = token },
            p => inside[points[p]] = wrapped(points[p]));

    /// <summary>
    /// Marks the grid points within a voxel of a triangle's plane, inside its box grown by a
    /// voxel. Any grid edge the surface crosses then has both its ends marked, so the unmarked
    /// points fall into pockets that are wholly one side or the other.
    /// </summary>
    private static void MarkBand(IReadOnlyList<Mesh> parts, int[] label, Vector3 origin, float voxel,
                                 int nx, int ny, int nz, int band, CancellationToken token)
    {
        foreach (var part in parts)
            for (int t = 0; t + 2 < part.Indices.Count; t += 3)
            {
                if ((t & 0xFFFF) == 0) token.ThrowIfCancellationRequested();

                var a = part.Positions[part.Indices[t]];
                var b = part.Positions[part.Indices[t + 1]];
                var c = part.Positions[part.Indices[t + 2]];
                var normal = Vector3.Cross(b - a, c - a);
                float length = normal.Length();
                bool flat = length > 1e-12f;
                if (flat) normal /= length;

                var lo = (Vector3.Min(a, Vector3.Min(b, c)) - origin) / voxel - Vector3.One;
                var hi = (Vector3.Max(a, Vector3.Max(b, c)) - origin) / voxel + Vector3.One;
                int i0 = Math.Max(0, (int)MathF.Floor(lo.X)), i1 = Math.Min(nx - 1, (int)MathF.Ceiling(hi.X));
                int j0 = Math.Max(0, (int)MathF.Floor(lo.Y)), j1 = Math.Min(ny - 1, (int)MathF.Ceiling(hi.Y));
                int k0 = Math.Max(0, (int)MathF.Floor(lo.Z)), k1 = Math.Min(nz - 1, (int)MathF.Ceiling(hi.Z));

                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            var p = origin + new Vector3(i, j, k) * voxel;
                            if (!flat || MathF.Abs(Vector3.Dot(p - a, normal)) <= voxel)
                                label[(k * ny + j) * nx + i] = band;
                        }
            }
    }

    /// <summary>
    /// How far the parts' outer surfaces are from the result: measured at the parts' vertices
    /// that are outside every other part, since one buried inside another is meant to go.
    /// </summary>
    private static (float Furthest, float Typical) Stray(DMesh3 soup, DMeshAABBTree3 soupTree, Mesh result, CancellationToken token)
    {
        var surface = ToG3([result]);
        var surfaceTree = new DMeshAABBTree3(surface, autoBuild: true);
        int step = Math.Max(1, soup.VertexCount / 20_000);
        var distances = new List<double>();

        for (int v = 0; v < soup.MaxVertexID; v += step)
        {
            if (!soup.IsVertex(v)) continue;
            if ((distances.Count & 1023) == 0) token.ThrowIfCancellationRequested();

            var p = soup.GetVertex(v);
            // On its own part's surface the number is a half; a whole one more means inside another.
            if (soupTree.FastWindingNumber(p) > 0.9) continue;

            int t = surfaceTree.FindNearestTriangle(p);
            if (t == DMesh3.InvalidID) continue;
            distances.Add(Math.Sqrt(MeshQueries.TriangleDistance(surface, t, p).DistanceSquared));
        }

        if (distances.Count == 0) return (0f, 0f);
        distances.Sort();
        return ((float)distances[^1], (float)distances[(int)(0.95 * (distances.Count - 1))]);
    }

    internal static DMesh3 ToG3(IReadOnlyList<Mesh> parts)
    {
        var g = new DMesh3();
        foreach (var part in parts)
        {
            int start = g.MaxVertexID;
            foreach (var p in part.Positions) g.AppendVertex(new Vector3d(p.X, p.Y, p.Z));
            for (int i = 0; i + 2 < part.Indices.Count; i += 3)
            {
                int a = part.Indices[i], b = part.Indices[i + 1], c = part.Indices[i + 2];
                if (a == b || b == c || a == c) continue;
                // A triangle the structure cannot hold - a third on one edge - still counts
                // towards the winding number, on corners of its own.
                if (g.AppendTriangle(start + a, start + b, start + c) < 0)
                    g.AppendTriangle(g.AppendVertex(g.GetVertex(start + a)), g.AppendVertex(g.GetVertex(start + b)), g.AppendVertex(g.GetVertex(start + c)));
            }
        }
        return g;
    }
}
