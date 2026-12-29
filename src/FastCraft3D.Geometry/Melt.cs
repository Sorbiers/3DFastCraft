using System.Collections.Concurrent;
using System.Numerics;
using FastCraft3D.Geometry.Csg;
using g3;
using Vector3 = System.Numerics.Vector3;

namespace FastCraft3D.Geometry;

/// <param name="Mesh">The parts as one, or null when it was refused.</param>
/// <param name="Refusal">Why nothing was done.</param>
/// <param name="VoxelMm">How finely the joints were worked out.</param>
/// <param name="Pieces">How many it is still in, being parts too far from the rest to be reached.</param>
/// <param name="ApartMm">How far apart they are, when that is why it was refused: the width has to be more than twice it.</param>
public readonly record struct Melted(Mesh? Mesh, string? Refusal, float VoxelMm = 0f, int Pieces = 1, float ApartMm = 0f);

/// <summary>
/// Melt: a shape softened all over - see Melt.Soften.cs - or, here, parts flowing into each other where they meet, as if
/// clay had been pressed into the corner between them.
///
/// The clay is what a smooth minimum of the parts' distances adds to a sharp one (Quilez): near one part alone the
/// two are the same, and where two are about as near the smooth one reaches out by up to a quarter of the width.
/// Only that is worked out on a grid. The whole of it on a grid was the easy way, and the way Fuse goes, but then
/// every flat face and sharp edge of the parts is the grid's too; here the clay is a solid of its own, reaching a
/// little way into the parts, and a boolean makes them one, so away from the joint not a corner is moved.
///
/// Two things the smooth minimum does that clay does not. Where faces of two parts are level - both stood on the
/// plate, say - it swells out over the seam; the clay is cut to what a skin stretched over the two would hold,
/// which a corner between them never leaves. And it is felt through a wall: the inside of a mug swelled where the
/// handle is on the outside. Clay that does not reach from one part to another is left out.
/// </summary>
public static partial class Melt
{
    public const float SmallestWidth = 0.4f;
    public const float LargestWidth = 100f;

    /// <summary>Grid steps across the width, for coarse, ordinary and fine.</summary>
    public static readonly IReadOnlyList<int> Steps = [10, 16, 26];

    /// <summary>More grid than this is not worth its memory: the steps are made larger instead.</summary>
    private const long MostNodes = 20_000_000;

    /// <summary>A width to begin with: about a third of the thickness of the slightest part.</summary>
    public static float Suggested(IReadOnlyList<Mesh> parts)
    {
        float least = parts.Min(p =>
        {
            var s = p.ComputeBounds().Size;
            return s.X + s.Y + s.Z - MathF.Max(s.X, MathF.Max(s.Y, s.Z)) - MathF.Min(s.X, MathF.Min(s.Y, s.Z));
        });
        return Math.Clamp(MathF.Round(least * 0.35f * 2f) / 2f, 1f, 20f);
    }

    /// <param name="width">How near two surfaces are to each other, in millimetres, for the one to flow into the other.</param>
    /// <param name="steps">Grid steps across that width.</param>
    public static Melted Join(IReadOnlyList<Mesh> given, float width, int steps, CancellationToken token = default,
                               IProgress<WorkProgress>? progress = null)
    {
        if (given.Count < 2) return new(null, "it takes two parts or more");
        if (!float.IsFinite(width) || width < SmallestWidth) return new(null, "the width is too small");

        progress?.Report(WorkProgress.Doing("Reading the parts"));
        var parts = new List<Mesh>();
        foreach (var mesh in given)
        {
            var part = Joining.Mended(mesh, token);
            if (!part.CheckHealth().IsWatertight) return new(null, $"part {parts.Count + 1} is not a closed solid");
            if (part.ComputeSignedVolume() < 0) { part = part.Clone(); part.FlipWinding(); }
            parts.Add(part);
        }

        var boxes = parts.Select(p => p.ComputeBounds()).ToList();
        var pairs = new List<(int A, int B)>();
        var region = Bounds.Empty;
        float reach = 1.25f * width;
        for (int a = 0; a < parts.Count; a++)
            for (int b = a + 1; b < parts.Count; b++)
            {
                var low = Vector3.Max(boxes[a].Min, boxes[b].Min) - new Vector3(reach);
                var high = Vector3.Min(boxes[a].Max, boxes[b].Max) + new Vector3(reach);
                if (low.X >= high.X || low.Y >= high.Y || low.Z >= high.Z) continue;
                pairs.Add((a, b));
                region = region.Union(new Bounds(low, high));
            }
        if (pairs.Count == 0) return TooFar(parts, token);

        // A skin that would not close holds nothing in, and the filling of that joint is left as it comes.
        var skins = pairs.Select(p => (Pair: p, Skin: Skin(parts[p.A], parts[p.B]))).Where(s => s.Skin is not null).ToDictionary(s => s.Pair, s => s.Skin!);
        bool all = skins.Count == pairs.Count;
        // Where the clay happens to run within a hair of a corner of a part there may be no telling the two apart. Off a
        // grid that lies a little differently it runs elsewhere; and coarser is better than not at all, which is what
        // the preview was. The old engine, which other tools fall back on, was minutes at a seam of ten thousand triangles.
        Mesh? made = null;
        float voxel = 0f;
        foreach (var (fine, aside) in new[] { (steps, 0f), (steps, 0.31f), (Math.Min(steps, Steps[0]), 0.17f), (Steps[0] / 2 + 1, 0.43f) })
        {
            var clay = Clay(parts, boxes, region, skins, width, fine, aside, token, progress, out voxel);
            if (clay is null) return Nothing(parts, token);

            progress?.Report(WorkProgress.Doing("Joining the parts"));
            var whole = ManifoldCsg.Fill(parts, clay, all ? [.. skins.Values] : [], token);
            if (whole is null) continue;

            progress?.Report(WorkProgress.Doing("Tidying the seam"));
            made = Seamed(Closed(whole), parts, [.. skins.Values.SelectMany(s => Sides(s, voxel * voxel))], Math.Clamp(0.12f * voxel, 0.008f, 0.03f), voxel, token);
            if (made is not null) break;
        }
        if (made is null) return new(null, "it did not come out closed");

        // What it would have been without the clay says whether the clay did anything.
        var plain = ManifoldCsg.UnionAll(parts, token);
        int pieces = Pieces(made), before = plain is null ? pieces + 1 : Pieces(plain);
        if (pieces > 1 && pieces >= before) return TooFar(parts, token);
        if (pieces == before && plain is not null && made.ComputeSignedVolume() - plain.ComputeSignedVolume() < 1e-3 * width * width * width) return Nothing(parts, token);
        return new(made, null, voxel, pieces);
    }

    /// <summary>
    /// The whole without the slits shut up in it. A post stood on a plate is a rounding error off it or in it, and once
    /// clay goes all the way round there is a hollow between them as wide as the post and as high as nothing.
    /// </summary>
    private static Mesh Closed(Mesh mesh)
    {
        var pieces = MeshComponents.Split(mesh);
        var solid = pieces.Where(p => p.ComputeSignedVolume() > 0 || -p.ComputeSignedVolume() > 0.025 * p.ComputeSurfaceArea()).ToList();
        return solid.Count == pieces.Count ? mesh : Mesh.Combine(solid);
    }

    private static int Pieces(Mesh mesh) => MeshComponents.Split(mesh).Count(p => p.ComputeSignedVolume() > 0);

    /// <summary>No clay came of it: they do not reach each other, or they do and there is no corner where they meet.</summary>
    private static Melted Nothing(List<Mesh> parts, CancellationToken token) =>
        ManifoldCsg.UnionAll(parts, token) is { } plain && Pieces(plain) == 1 ? new(null, "there is no corner between them to fill - Merge joins them") : TooFar(parts, token);

    private static Melted TooFar(List<Mesh> parts, CancellationToken token)
    {
        float apart = float.PositiveInfinity;
        for (int a = 0; a < parts.Count; a++)
            for (int b = a + 1; b < parts.Count; b++)
            {
                token.ThrowIfCancellationRequested();
                // Touching is no gap to speak of.
                if (MeshDistance.Between(parts[a], parts[b]) is { Distance: > Joining.Unprintable } gap) apart = MathF.Min(apart, gap.Distance);
            }
        return new(null, "the parts are too far apart for this width", ApartMm: float.IsFinite(apart) ? apart : 0f);
    }

    /// <summary>
    /// Two parts wrapped in one tight skin, or null when there is none to be had.
    ///
    /// Round a ball of tens of thousands of triangles all but flat to each other it does not always close. With some of
    /// the points left out it does, and is within that of the same skin.
    /// </summary>
    private static Mesh? Skin(Mesh a, Mesh b)
    {
        var points = a.Positions.Concat(b.Positions).Distinct().ToList();
        foreach (float apart in new[] { 0f, 0.005f, 0.05f })
        {
            var some = apart == 0f ? points : new Mesh(points, [.. Enumerable.Range(0, points.Count / 3 * 3)]).Welded(apart).Positions;
            var skin = new Mesh(some, ConvexHull.Build(some).SelectMany(t => new[] { t.A, t.B, t.C })).Welded();
            if (Sealed(skin) && skin.CheckHealth().IsPrintable) return skin;
        }
        return null;
    }

    /// <summary>
    /// The flat sides of a skin, the largest first. A face of a part that lies in one looks out at nothing, and there is
    /// no clay to put on it; what is above it would be cut off level with it, and leave its hundreds of triangles there.
    /// </summary>
    private static List<Plane> Sides(Mesh skin, float least)
    {
        var sides = new Dictionary<(int, int, int, int), (Plane Side, float Area)>();
        for (int t = 0; t + 2 < skin.Indices.Count; t += 3)
        {
            Vector3 a = skin.Positions[skin.Indices[t]], b = skin.Positions[skin.Indices[t + 1]], c = skin.Positions[skin.Indices[t + 2]];
            var n = Vector3.Cross(b - a, c - a);
            float twice = n.Length();
            if (twice < 1e-8f) continue;
            n /= twice;
            float at = Vector3.Dot(a, n);
            var key = ((int)MathF.Round(n.X * 1000f), (int)MathF.Round(n.Y * 1000f), (int)MathF.Round(n.Z * 1000f), (int)MathF.Round(at * 200f));
            sides[key] = sides.TryGetValue(key, out var s) ? (s.Side, s.Area + twice / 2f) : (new Plane(n, -at), twice / 2f);
        }
        return [.. sides.Values.Where(s => s.Area >= least).OrderByDescending(s => s.Area).Take(24).Select(s => s.Side)];
    }

    /// <summary>How far a point is from a part's surface, below zero inside it.</summary>
    private sealed class Distance
    {
        private readonly DMesh3 mesh;
        private readonly DMeshAABBTree3 tree;
        private readonly Bounds box;
        private readonly float most;

        public Distance(Mesh part, Bounds box, float most)
        {
            mesh = WindingMerge.ToG3([part]);
            tree = new DMeshAABBTree3(mesh, autoBuild: true);
            // The first call builds the sums it works from; after it the tree is only read, and can be shared.
            tree.FastWindingNumber(new Vector3d(box.Min.X, box.Min.Y, box.Min.Z));
            this.box = box;
            this.most = most;
        }

        /// <summary>Farther than there is any use for, it is only told that it is far, and on which side.</summary>
        public float To(Vector3 p)
        {
            float outside = Vector3.Max(Vector3.Zero, Vector3.Max(box.Min - p, p - box.Max)).Length();
            if (outside > most) return most;

            var at = new Vector3d(p.X, p.Y, p.Z);
            int t = tree.FindNearestTriangle(at, most);
            float distance = t == DMesh3.InvalidID ? most : (float)Math.Sqrt(MeshQueries.TriangleDistance(mesh, t, at).DistanceSquared);
            return outside == 0f && tree.FastWindingNumber(at) > 0.5 ? -distance : distance;
        }
    }

    /// <summary>What the point is in: the nearest part's distance, and the smooth one.</summary>
    private readonly record struct Near(float Sharp, float Smooth, int First, int Second, float SecondBest)
    {
        public float Swell => Sharp - Smooth;
    }

    private static Near At(Distance[] parts, Vector3 p, float width)
    {
        Span<float> d = stackalloc float[parts.Length];
        Span<int> which = stackalloc int[parts.Length];
        for (int i = 0; i < parts.Length; i++) { d[i] = parts[i].To(p); which[i] = i; }

        // The nearest first, so that three parts come to the same whatever order they were picked in.
        d.Sort(which);
        float smooth = d[0];
        for (int i = 1; i < d.Length; i++)
        {
            float h = MathF.Max(width - MathF.Abs(smooth - d[i]), 0f);
            smooth = MathF.Min(smooth, d[i]) - h * h / (4f * width);
        }
        return new(d[0], smooth, which[0], which[1], d[1]);
    }

    private static Mesh? Clay(List<Mesh> parts, List<Bounds> boxes, Bounds region, Dictionary<(int A, int B), Mesh> skins, float width, int steps, float aside,
                              CancellationToken token, IProgress<WorkProgress>? progress, out float voxel)
    {
        progress?.Report(WorkProgress.Doing("Finding the joints"));
        voxel = MathF.Max(width / steps, FinestStep);
        // As far as it is asked from the middle of the largest block.
        float farthest = 1.3f * width + 120f * voxel;
        var distance = parts.Select((p, i) => new Distance(p, boxes[i], farthest)).ToArray();

        List<(int I, int J, int K)> blocks;
        Vector3 origin;
        while (true)
        {
            // Air all round, and off the round numbers, for the reasons VoxelRebuild gives.
            origin = region.Min - new Vector3(2.5137f * voxel) + new Vector3(0.7f, 0.9f, 0.5f) * (aside * voxel);
            blocks = Blocks(distance, region, origin, voxel, width, token);
            if (blocks.Count <= MostBlocks) break;
            voxel *= 1.15f;
        }

        float step = voxel, deep = 3f * voxel;
        // Under the parts' own surface by this where the clay thins out to nothing, so that it ends inside them and not
        // in a film along the face, which a boolean would cut to shreds.
        float sunk = MathF.Min(MathF.Max(0.05f * voxel, 0.004f), 0.01f * width);

        // Not a side both have a face in, the level tops of two blocks: there the clay between them comes up to it too, and
        // without some of it over their edges it came out notched along the seam.
        bool In(Mesh part, Plane side) => part.Positions.Exists(p => Plane.DotCoordinate(side, p) > -0.01f);
        var sides = skins.ToDictionary(s => s.Key, s => Sides(s.Value, 4f * step * step).Where(side => !In(parts[s.Key.A], side) || !In(parts[s.Key.B], side)).ToList());

        // Right over or under a face that is level with the skin: as far from that side as from the part itself.
        bool Outermost(in Near n, Vector3 p)
        {
            if (n.Sharp < -1.9f * step || !sides.TryGetValue(n.First < n.Second ? (n.First, n.Second) : (n.Second, n.First), out var flat)) return false;
            foreach (var side in flat)
                if (MathF.Abs(Plane.DotCoordinate(side, p) - n.Sharp) < 0.02f * step) return true;
            return false;
        }

        float Field(in Near n) => MathF.Max(n.Smooth + sunk, MathF.Max(-n.Sharp - deep, sunk / 2f - n.Swell));

        var grid = new Patches(step, origin);
        var touched = new ConcurrentDictionary<(int, int, int), (int A, int B)>();
        var made = new byte[blocks.Count][];
        Parallel.For(0, blocks.Count, new ParallelOptions { CancellationToken = token }, b =>
        {
            var (i0, j0, k0) = blocks[b];
            var block = made[b] = new byte[Patches.Side * Patches.Side * Patches.Side];
            for (int k = k0; k < k0 + Patches.Side; k++)
                for (int j = j0; j < j0 + Patches.Side; j++)
                    for (int i = i0; i < i0 + Patches.Side; i++)
                    {
                        var p = grid.Point(i, j, k);
                        var n = At(distance, p, width);
                        ref byte what = ref block[Patches.At(i, j, k)];
                        if (n.Smooth + sunk >= 0f && n.Sharp > 0f) what = Patches.Air;
                        if (Field(n) >= 0f || Outermost(n, p)) continue;

                        what = n.Sharp < 0.01f ? (byte)(Patches.Inside | Patches.Solid) : Patches.Inside;
                        if (n.Smooth + sunk >= 0f || n.Swell <= sunk || n.Sharp < -1.8f * step) continue;
                        // The layer under it goes with it, but nothing is passed on by it: through a thin wall it was the
                        // same as the layer of the other side.
                        what |= n.Sharp < -step ? Patches.Under : Patches.Skin;
                        int first = MathF.Abs(n.Sharp) < 2f * step ? n.First : -1, second = MathF.Abs(n.SecondBest) < 2f * step ? n.Second : -1;
                        if (first >= 0 || second >= 0) touched[(i, j, k)] = (first, second);
                    }
        });
        for (int b = 0; b < made.Length; b++) grid.Add(blocks[b], made[b]);

        grid.KeepWhatJoins(touched);
        grid.KeepNearTheOpen(10);
        grid.Untwist();
        token.ThrowIfCancellationRequested();

        progress?.Report(WorkProgress.Doing("Shaping the joints"));
        var net = grid.Surface();
        if (net.TriangleCount == 0) return null;
        return Fitted(MeshSmoothing.Smooth(net, passes: 1), p => Field(At(distance, p, width)), step, token);
    }

    /// <summary>Finer than this no printer shows, and a boolean begins to take one point for another.</summary>
    private const float FinestStep = 0.05f;

    /// <summary>Blocks of 512 points; the steps are made larger rather than have more of them.</summary>
    private const int MostBlocks = 24_000;

    /// <summary>
    /// Where the clay can be, in blocks of the grid. A distance changes no faster than one goes, so what is found in the
    /// middle of a large block rules most of them out, and the rest are cut in eight and asked again.
    /// </summary>
    private static List<(int I, int J, int K)> Blocks(Distance[] distance, Bounds region, Vector3 origin, float step, float width, CancellationToken token)
    {
        const int largest = 64;
        var span = (region.Max - origin) / step + new Vector3(2.5137f);
        var asked = new List<(int I, int J, int K)>();
        for (int k = 0; k <= span.Z; k += largest)
            for (int j = 0; j <= span.Y; j += largest)
                for (int i = 0; i <= span.X; i += largest) asked.Add((i, j, k));

        for (int size = largest; ; size /= 2)
        {
            float half = (size - 1) * step / 2f, around = MathF.Sqrt(3f) * half;
            var may = new bool[asked.Count];
            Parallel.For(0, asked.Count, new ParallelOptions { CancellationToken = token }, b =>
            {
                var (i, j, k) = asked[b];
                var n = At(distance, origin + new Vector3(i, j, k) * step + new Vector3(half), width);
                may[b] = n.Sharp - around <= width / 4f && n.Sharp + around >= -4f * step && n.SecondBest - n.Sharp - 2f * around <= width;
            });
            var left = asked.Where((_, b) => may[b]).ToList();
            if (size == Patches.Side) return left;

            int part = size / 2;
            asked = [.. left.SelectMany(b => Enumerable.Range(0, 8).Select(c => (b.I + (c & 1) * part, b.J + (c >> 1 & 1) * part, b.K + (c >> 2) * part)))];
            // Far too many already: no need to know how many exactly.
            if (asked.Count > MostBlocks * 64) return asked;
        }
    }

    /// <summary>
    /// Two points of a grid square inside and the other two out, across from each other: the surface round them meets
    /// itself along an edge, and four triangles on an edge are not a solid. One of the two is taken out, and what that
    /// makes round it is looked at again.
    /// </summary>
    internal static void Untwist(bool[] inside, int nx, int ny, int nz)
    {
        int[] along = [1, nx, nx * ny];
        int[] size = [nx, ny, nz];
        int Place(int n, int axis) => axis == 0 ? n % nx : axis == 1 ? n / nx % ny : n / (nx * ny);

        var look = new Stack<int>();
        for (int n = 0; n < inside.Length; n++)
            if (inside[n] && Array.Exists(along, a => n >= a && !inside[n - a] || n + a < inside.Length && !inside[n + a])) look.Push(n);
        while (look.Count > 0)
        {
            int n = look.Pop();
            for (int a = 0; a < 3 && inside[n]; a++)
                for (int b = a + 1; b < 3 && inside[n]; b++)
                    for (int way = 0; way < 4 && inside[n]; way++)
                    {
                        int da = (way & 1) == 0 ? 1 : -1, db = (way & 2) == 0 ? 1 : -1;
                        int ia = Place(n, a) + da, ib = Place(n, b) + db;
                        if (ia < 0 || ia >= size[a] || ib < 0 || ib >= size[b]) continue;
                        if (!inside[n + da * along[a] + db * along[b]] || inside[n + da * along[a]] || inside[n + db * along[b]]) continue;

                        inside[n] = false;
                        foreach (int one in along)
                            foreach (int other in along)
                                foreach (int m in new[] { n + one, n - one, n + one + other, n + one - other, n - one + other, n - one - other })
                                    if (m >= 0 && m < inside.Length && inside[m]) look.Push(m);
                    }
        }
    }

    /// <summary>Each corner of the grid's surface put on the clay's own, along its normal and no further than a step.</summary>
    private static Mesh Fitted(Mesh mesh, Func<Vector3, float> field, float step, CancellationToken token)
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
            if (normals[v].LengthSquared() < 1e-20f) return;
            var n = Vector3.Normalize(normals[v]);
            float behind = -step, ahead = step;
            if (field(moved[v] + n * behind) >= 0f || field(moved[v] + n * ahead) <= 0f) return;
            for (int i = 0; i < 12; i++)
            {
                float middle = (behind + ahead) / 2f;
                if (field(moved[v] + n * middle) < 0f) behind = middle; else ahead = middle;
            }
            moved[v] += n * ((behind + ahead) / 2f);
        });
        return new Mesh(moved, mesh.Indices);
    }
}
