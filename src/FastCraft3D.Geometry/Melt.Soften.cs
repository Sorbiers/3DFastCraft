using System.Numerics;
using g3;
using Vector3 = System.Numerics.Vector3;

namespace FastCraft3D.Geometry;

/// <param name="Mesh">The shape softened, or null when nothing was left of it.</param>
/// <param name="VoxelMm">The grid it was worked out on: detail finer than about this is gone.</param>
/// <param name="Kept">How much of the material is left, 1 being all of it.</param>
/// <param name="Pieces">How many it is in, and how many it was: a thin neck may go altogether.</param>
public readonly record struct Softened(Mesh? Mesh, float VoxelMm, float Kept, int Pieces, int PiecesBefore);

/// <summary>
/// A shape softened all over by so many millimetres: edges and corners round, a rough surface even.
///
/// How far every point near the surface is from it, inside counting below zero, blurred, and the surface taken again
/// where that comes to nothing. Beside a flat face the distance goes up evenly, and a blur leaves an even slope as it
/// is, so flat faces stay where they are and only what bends sharper than the blur gives way.
///
/// Smooth, before it, moved each corner of the mesh toward its neighbours and a little back (Taubin). That goes by the
/// triangles and not by the shape: a cylinder's long slivers came out as a ring of spikes and the part a millimetre
/// taller, and a scan kept its ripples. Here the triangles say where the surface is and nothing more; and as inside
/// and out are told by the winding number, as when rebuilding from scratch, holes are closed on the way.
/// </summary>
public static partial class Melt
{
    /// <summary>Grid steps across the amount, for coarse, ordinary and fine.</summary>
    public static readonly IReadOnlyList<int> SoftSteps = [3, 4, 6];

    /// <summary>The blur is this much of the amount: a square edge then rounds over by about the amount to either side.</summary>
    private const float Spread = 0.5f;

    /// <summary>
    /// The least a shape can be softened by: a blur narrower than the grid does nothing but lose detail, and a large
    /// shape cannot have a grid as fine as a small one.
    /// </summary>
    public static float LeastAmount(Bounds box, long nodes = MostNodes)
    {
        var s = box.Size;
        float voxel = MathF.Cbrt(s.X * s.Y * s.Z / nodes);
        return MathF.Max(0.1f, MathF.Ceiling(voxel * 0.9f / Spread * 20f) / 20f);
    }

    /// <summary>An amount to begin with: a tenth of the slightest side, and little on something as dense as a scan, which is all detail.</summary>
    public static float SuggestedAmount(Bounds box, int triangles)
    {
        var s = box.Size;
        float slight = MathF.Min(s.X, MathF.Min(s.Y, s.Z));
        return MathF.Max(LeastAmount(box), triangles > 50_000 ? 1f : Math.Clamp(MathF.Round(slight * 0.1f * 2f) / 2f, 0.5f, 5f));
    }

    /// <summary>The parts made ready once, to be softened by one amount after another.</summary>
    public sealed class Softener
    {
        private readonly List<Mesh> parts;
        private readonly DMeshAABBTree3 tree;
        private readonly (Vector3 A, Vector3 B, Vector3 C)[] triangles;
        private readonly int before;

        public Bounds Box { get; }

        public Softener(IReadOnlyList<Mesh> given, CancellationToken token = default)
        {
            parts = WindingMerge.Righted(given, token);
            Box = parts.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
            tree = new DMeshAABBTree3(WindingMerge.ToG3(parts), autoBuild: true);
            // The first call builds the sums it works from; after it the tree is only read, and can be shared.
            tree.FastWindingNumber(new Vector3d(Box.Min.X, Box.Min.Y, Box.Min.Z));
            triangles = [.. parts.SelectMany(p => Enumerable.Range(0, p.TriangleCount).Select(t =>
                (p.Positions[p.Indices[3 * t]], p.Positions[p.Indices[3 * t + 1]], p.Positions[p.Indices[3 * t + 2]])))];
            before = parts.Count(p => p.ComputeSignedVolume() > 0);
        }

        /// <summary>The distances round the surface on one grid, before any blur.</summary>
        private sealed record Sampled(float Voxel, Vector3 Origin, int Nx, int Ny, int Nz, int Reach, float[] Field, long Inside);

        private Sampled? looked;

        /// <param name="amount">In millimetres.</param>
        /// <param name="steps">Grid steps across the amount.</param>
        public Softened Make(float amount, int steps, CancellationToken token = default, IProgress<WorkProgress>? progress = null)
        {
            var (voxel, reach) = Grid(amount / steps, v => (int)MathF.Ceiling(3f * amount * Spread / v), MostNodes);
            return Blurred(Sample(voxel, reach, token, progress), amount, token, progress);
        }

        /// <summary>
        /// A coarse one, to look at while the amount is being set. Nearly all of the time goes to finding the distances, so
        /// the grid is one of a few whatever the amount, and is kept: on a scan of 700,000 triangles the first took over
        /// two seconds and each one after it a tenth of that.
        /// </summary>
        public Softened Look(float amount, long nodes, CancellationToken token = default, IProgress<WorkProgress>? progress = null)
        {
            const int reach = 9;
            float voxel = Grid(0f, _ => reach, nodes).Voxel;
            while (voxel * 2f * SoftSteps[0] <= amount) voxel *= 2f;
            if (looked is not { } ready || ready.Voxel != voxel) looked = ready = Sample(voxel, reach, token, progress);
            return Blurred(ready with { Field = (float[])ready.Field.Clone() }, amount, token, progress);
        }

        /// <summary>The finest grid from <paramref name="voxel"/> up that has no more points than it may.</summary>
        private (float Voxel, int Reach) Grid(float voxel, Func<float, int> reaching, long nodes)
        {
            voxel = MathF.Max(voxel, MathF.Max(Box.Size.X, MathF.Max(Box.Size.Y, Box.Size.Z)) / 4000f);
            while (true)
            {
                int reach = reaching(voxel);
                var (nx, ny, nz) = Points(voxel, reach);
                if ((long)nx * ny * nz <= nodes) return (voxel, reach);
                voxel *= 1.04f;
            }
        }

        private const float Pad = 2.5137f;

        private (int, int, int) Points(float voxel, int reach)
        {
            var span = Box.Size + new Vector3(2f * voxel * (reach + Pad));
            return ((int)MathF.Ceiling(span.X / voxel) + 1, (int)MathF.Ceiling(span.Y / voxel) + 1, (int)MathF.Ceiling(span.Z / voxel) + 1);
        }

        private Sampled Sample(float voxel, int reach, CancellationToken token, IProgress<WorkProgress>? progress)
        {
            var (nx, ny, nz) = Points(voxel, reach);
            var origin = Box.Min - new Vector3(voxel * (reach + Pad));

            progress?.Report(WorkProgress.Doing("Finding the surface"));
            var inside = WindingMerge.Filled(parts, tree, origin, voxel, nx, ny, nz, token);
            var field = Distances(origin, voxel, nx, ny, nz, reach + 1, token);
            Parallel.For(0, nz, k =>
            {
                for (int n = k * nx * ny, end = n + nx * ny; n < end; n++) if (inside[n]) field[n] = -field[n];
            });
            return new(voxel, origin, nx, ny, nz, reach, field, inside.LongCount(x => x));
        }

        private Softened Blurred(Sampled sampled, float amount, CancellationToken token, IProgress<WorkProgress>? progress)
        {
            var (voxel, origin, nx, ny, nz, reach, field, was) = sampled;
            float sigma = amount * Spread;
            var inside = new bool[field.Length];

            progress?.Report(WorkProgress.Doing("Softening"));
            Blur(field, nx, ny, nz, sigma / voxel, reach, token);

            long now = 0;
            Parallel.For(0, nz, () => 0L, (k, _, sum) =>
            {
                for (int n = k * nx * ny, end = n + nx * ny; n < end; n++) if (inside[n] = field[n] < 0f) sum++;
                return sum;
            }, sum => Interlocked.Add(ref now, sum));
            if (now == 0) return new(null, voxel, 0f, 0, before);

            progress?.Report(WorkProgress.Doing("Building the surface"));
            Untwist(inside, nx, ny, nz);
            var mesh = VoxelRebuild.SurfaceNets(inside, origin, voxel, nx, ny, nz);
            token.ThrowIfCancellationRequested();
            Settle(mesh, field, origin, voxel, nx, ny, token);
            return new(mesh, voxel, was == 0 ? 1f : (float)((double)now / was), MeshComponents.Split(mesh).Count(p => p.ComputeSignedVolume() > 0), before);
        }

        /// <summary>
        /// How far each point is from the nearest triangle, up to <paramref name="layers"/> grid steps off; farther than
        /// that it is only that far.
        ///
        /// Measured to every triangle for the points right beside it, and from there outward each point asks only for
        /// the triangles its neighbours were nearest to. Asking the tree for every point took many times as long.
        /// </summary>
        private float[] Distances(Vector3 origin, float voxel, int nx, int ny, int nz, int layers, CancellationToken token)
        {
            var nearest = new int[nx * ny * nz];
            var squared = new float[nearest.Length];
            Array.Fill(nearest, -1);
            Array.Fill(squared, float.MaxValue);

            const int slab = 8;
            var over = new List<int>[(nz + slab - 1) / slab];
            for (int s = 0; s < over.Length; s++) over[s] = [];
            for (int t = 0; t < triangles.Length; t++)
            {
                var (a, b, c) = triangles[t];
                int low = Math.Max(0, (int)((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) - origin.Z) / voxel - 1f) / slab);
                int high = Math.Min(over.Length - 1, (int)((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) - origin.Z) / voxel + 2f) / slab);
                for (int s = low; s <= high; s++) over[s].Add(t);
            }

            var options = new ParallelOptions { CancellationToken = token };
            Parallel.For(0, over.Length, options, s =>
            {
                foreach (int t in over[s])
                {
                    var (a, b, c) = triangles[t];
                    var normal = Vector3.Cross(b - a, c - a);
                    float length = normal.Length();
                    bool flat = length > 1e-12f;
                    if (flat) normal /= length;
                    var lo = (Vector3.Min(a, Vector3.Min(b, c)) - origin) / voxel - Vector3.One;
                    var hi = (Vector3.Max(a, Vector3.Max(b, c)) - origin) / voxel + Vector3.One;
                    int i0 = Math.Max(0, (int)MathF.Floor(lo.X)), i1 = Math.Min(nx - 1, (int)MathF.Ceiling(hi.X));
                    int j0 = Math.Max(0, (int)MathF.Floor(lo.Y)), j1 = Math.Min(ny - 1, (int)MathF.Ceiling(hi.Y));
                    int k0 = Math.Max(s * slab, (int)MathF.Floor(lo.Z)), k1 = Math.Min(Math.Min(nz, (s + 1) * slab) - 1, (int)MathF.Ceiling(hi.Z));
                    for (int k = k0; k <= k1; k++)
                        for (int j = j0; j <= j1; j++)
                            for (int i = i0; i <= i1; i++)
                            {
                                var p = origin + new Vector3(i, j, k) * voxel;
                                if (flat && MathF.Abs(Vector3.Dot(p - a, normal)) > 1.5f * voxel) continue;
                                int n = (k * ny + j) * nx + i;
                                float d = Squared(p, a, b, c);
                                if (d < squared[n] || d == squared[n] && t < nearest[n]) (squared[n], nearest[n]) = (d, t);
                            }
                }
            });

            var edge = new List<int>();
            for (int n = 0; n < nearest.Length; n++) if (nearest[n] >= 0) edge.Add(n);
            int[] around = [1, -1, nx, -nx, nx * ny, -nx * ny];
            for (int layer = 1; layer < layers && edge.Count > 0; layer++)
            {
                token.ThrowIfCancellationRequested();
                var next = new List<int>();
                foreach (int n in edge)
                    foreach (int step in around)
                    {
                        int m = n + step;
                        if (m < 0 || m >= nearest.Length || nearest[m] != -1) continue;
                        nearest[m] = -2;
                        next.Add(m);
                    }

                // Found first and written after, so that it does not depend on which thread was where.
                var found = new (float Squared, int Triangle)[next.Count];
                Parallel.For(0, next.Count, options, f =>
                {
                    int n = next[f], i = n % nx, j = n / nx % ny, k = n / (nx * ny);
                    var p = origin + new Vector3(i, j, k) * voxel;
                    Span<int> asked = stackalloc int[26];
                    int count = 0;
                    var best = (Squared: float.MaxValue, Triangle: int.MaxValue);
                    for (int c = Math.Max(0, k - 1); c <= Math.Min(nz - 1, k + 1); c++)
                        for (int b = Math.Max(0, j - 1); b <= Math.Min(ny - 1, j + 1); b++)
                            for (int a = Math.Max(0, i - 1); a <= Math.Min(nx - 1, i + 1); a++)
                            {
                                int t = nearest[(c * ny + b) * nx + a];
                                if (t < 0 || asked[..count].Contains(t)) continue;
                                asked[count++] = t;
                                float d = Squared(p, triangles[t].A, triangles[t].B, triangles[t].C);
                                if (d < best.Squared || d == best.Squared && t < best.Triangle) best = (d, t);
                            }
                    found[f] = best;
                });
                for (int f = 0; f < next.Count; f++) (squared[next[f]], nearest[next[f]]) = found[f];
                edge = next;
            }

            float most = layers * voxel;
            Parallel.For(0, nz, k =>
            {
                for (int n = k * nx * ny, end = n + nx * ny; n < end; n++) squared[n] = MathF.Min(most, MathF.Sqrt(squared[n]));
            });
            return squared;
        }
    }

    /// <summary>The square of the distance from a point to a triangle (Ericson).</summary>
    private static float Squared(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return ap.LengthSquared();

        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return bp.LengthSquared();

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f && d1 - d3 > 0f) return (ap - ab * (d1 / (d1 - d3))).LengthSquared();

        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return cp.LengthSquared();

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f && d2 - d6 > 0f) return (ap - ac * (d2 / (d2 - d6))).LengthSquared();

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f && d4 - d3 + d5 - d6 > 0f)
            return (bp - (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6))).LengthSquared();

        float all = va + vb + vc;
        return MathF.Abs(all) < 1e-30f ? ap.LengthSquared() : (ap - ab * (vb / all) - ac * (vc / all)).LengthSquared();
    }

    /// <summary>A Gaussian blur, along one axis after another. The grid has a border as wide as the blur, so its edge is never asked for.</summary>
    private static void Blur(float[] field, int nx, int ny, int nz, float sigma, int reach, CancellationToken token)
    {
        var weights = new float[reach + 1];
        for (int i = 0; i <= reach; i++) weights[i] = MathF.Exp(-i * i / (2f * sigma * sigma));
        float sum = weights[0] + 2f * weights.Skip(1).Sum();
        for (int i = 0; i <= reach; i++) weights[i] /= sum;

        var options = new ParallelOptions { CancellationToken = token };

        // One line at a time along X, and a sheet at a time along the other two, where the numbers lie side by side.
        Parallel.For(0, nz, options, () => new float[nx], (k, _, line) =>
        {
            for (int j = 0; j < ny; j++)
            {
                int row = (k * ny + j) * nx;
                for (int i = 0; i < nx; i++)
                {
                    float v = field[row + i] * weights[0];
                    for (int w = 1; w <= reach; w++) v += weights[w] * (field[row + Math.Max(0, i - w)] + field[row + Math.Min(nx - 1, i + w)]);
                    line[i] = v;
                }
                Array.Copy(line, 0, field, row, nx);
            }
            return line;
        }, _ => { });
        Parallel.For(0, nz, options, () => new float[nx * ny], (k, _, sheet) =>
        {
            Sheet(k * nx * ny, nx, ny, sheet);
            return sheet;
        }, _ => { });
        Parallel.For(0, ny, options, () => new float[nx * nz], (j, _, sheet) =>
        {
            Sheet(j * nx, nx * ny, nz, sheet);
            return sheet;
        }, _ => { });

        void Sheet(int start, int stride, int rows, float[] sheet)
        {
            for (int r = 0; r < rows; r++)
            {
                var into = sheet.AsSpan(r * nx, nx);
                Add(into, field.AsSpan(start + r * stride, nx), weights[0], true);
                for (int w = 1; w <= reach; w++)
                {
                    Add(into, field.AsSpan(start + Math.Max(0, r - w) * stride, nx), weights[w], false);
                    Add(into, field.AsSpan(start + Math.Min(rows - 1, r + w) * stride, nx), weights[w], false);
                }
            }
            for (int r = 0; r < rows; r++) sheet.AsSpan(r * nx, nx).CopyTo(field.AsSpan(start + r * stride, nx));
        }

        static void Add(Span<float> into, ReadOnlySpan<float> from, float weight, bool first)
        {
            int i = 0;
            var by = new Vector<float>(weight);
            for (; i + Vector<float>.Count <= into.Length; i += Vector<float>.Count)
            {
                var v = new Vector<float>(from[i..]) * by;
                (first ? v : v + new Vector<float>(into[i..])).CopyTo(into[i..]);
            }
            for (; i < into.Length; i++) into[i] = (first ? 0f : into[i]) + from[i] * weight;
        }
    }

    /// <summary>Each corner of the grid's surface put where the field is nought, down its slope and no further than a step.</summary>
    private static void Settle(Mesh mesh, float[] field, Vector3 origin, float voxel, int nx, int ny, CancellationToken token)
    {
        float At(Vector3 g)
        {
            int i = (int)g.X, j = (int)g.Y, k = (int)g.Z;
            float u = g.X - i, v = g.Y - j, w = g.Z - k;
            int n = (k * ny + j) * nx + i, up = nx * ny;
            float Row(int m) => field[m] + (field[m + 1] - field[m]) * u;
            float low = Row(n) + (Row(n + nx) - Row(n)) * v, high = Row(n + up) + (Row(n + up + nx) - Row(n + up)) * v;
            return low + (high - low) * w;
        }

        Parallel.For(0, mesh.Positions.Count, new ParallelOptions { CancellationToken = token }, p =>
        {
            var from = (mesh.Positions[p] - origin) / voxel;
            var g = from;
            for (int turn = 0; turn < 4; turn++)
            {
                float f = At(g);
                var slope = new Vector3(At(g + Vector3.UnitX * 0.5f) - At(g - Vector3.UnitX * 0.5f), At(g + Vector3.UnitY * 0.5f) - At(g - Vector3.UnitY * 0.5f),
                    At(g + Vector3.UnitZ * 0.5f) - At(g - Vector3.UnitZ * 0.5f));
                float steep = slope.LengthSquared();
                if (steep < 1e-12f) break;
                g -= slope * (f / steep);
                var off = g - from;
                if (off.LengthSquared() > 1f) g = from + Vector3.Normalize(off);
            }
            mesh.Positions[p] = origin + g * voxel;
        });
    }
}
