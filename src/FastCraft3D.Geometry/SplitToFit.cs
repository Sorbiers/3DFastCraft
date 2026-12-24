using System.Numerics;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Geometry;

/// <param name="Largest">The most a piece may be each way, as it prints.</param>
/// <param name="Pins">Holes across every seam, and pins to go in them.</param>
/// <param name="Clearance">Round a pin, per side.</param>
public sealed record FitPieces(Vector3 Largest, bool Pins = true, float Diameter = 5f, float Depth = 8f, float Clearance = 0.1f)
{
    public const float Least = 10f;
    public const int MostPieces = 60;
}

/// <summary>Where a part is cut along each axis, its two ends among them.</summary>
/// <param name="Turned">Whether the pieces go on the plate turned a quarter, which made fewer of them.</param>
public sealed record FitPlan(float[] X, float[] Y, float[] Z, bool Turned)
{
    public (int X, int Y, int Z) Count => (X.Length - 1, Y.Length - 1, Z.Length - 1);
    public int Pieces => Count.X * Count.Y * Count.Z;
}

/// <param name="Column">Counted from the left, the front and the bottom.</param>
/// <param name="Mesh">Where it is in the whole.</param>
public sealed record FitPiece(int Column, int Row, int Level, Mesh Mesh);

/// <param name="Pins">How many pins there are to make.</param>
/// <param name="Seams">How many pairs of pieces meet.</param>
/// <param name="Bare">How many of those have no pin, for want of room.</param>
public sealed record FitResult(IReadOnlyList<FitPiece> Pieces, int Pins, int Seams, int Bare);

/// <summary>
/// A part too big for the printer cut into pieces that fit it.
///
/// Along a grid square to the axes, for then every piece lies flat on a cut or on the part's own bottom,
/// and what is left between two seams is known beforehand. All the cuts are made before any pin is
/// placed: a pin put in at the first cut, when there was one long seam, was sawn in two by the next.
/// </summary>
public static class SplitToFit
{
    /// <summary>How near a corner of the part a cut may pass. In one of its faces, it would leave a skin.</summary>
    private const float Clear = 0.15f;

    /// <summary>The least left between a hole and the outside, or another hole.</summary>
    private const float Wall = 1.2f;

    /// <summary>And in a thin wall, sooner than have no pin in it: two lines of a common nozzle.</summary>
    private const float LeastWall = 0.8f;

    /// <summary>One pin more for every so many millimetres of seam, after the first two.</summary>
    private const float Spacing = 70f;

    /// <summary>Whether a part of this size is more than one piece, however it is turned on the plate.</summary>
    public static bool Many(Vector3 size, Vector3 largest) => size.Z > largest.Z + 0.05f
        || MathF.Max(size.X, size.Y) > MathF.Max(largest.X, largest.Y) + 0.05f || MathF.Min(size.X, size.Y) > MathF.Min(largest.X, largest.Y) + 0.05f;

    /// <summary>The cuts, or null when it fits as it is.</summary>
    public static FitPlan? Plan(Mesh world, FitPieces options)
    {
        var bounds = world.ComputeBounds();
        var largest = Vector3.Max(options.Largest, new Vector3(FitPieces.Least));

        static int Many(float size, float most) => Math.Max(1, (int)MathF.Ceiling((size - 1e-3f) / most));
        int levels = Many(bounds.Size.Z, largest.Z);
        var straight = (X: Many(bounds.Size.X, largest.X), Y: Many(bounds.Size.Y, largest.Y));
        var turned = (X: Many(bounds.Size.X, largest.Y), Y: Many(bounds.Size.Y, largest.X));
        bool turn = turned.X * turned.Y < straight.X * straight.Y;
        var (columns, rows) = turn ? turned : straight;
        if (columns * rows * levels == 1) return null;

        float acrossX = turn ? largest.Y : largest.X, acrossY = turn ? largest.X : largest.Y;
        return new(Cuts(world, 0, bounds.Min.X, bounds.Max.X, columns, acrossX), Cuts(world, 1, bounds.Min.Y, bounds.Max.Y, rows, acrossY),
            Cuts(world, 2, bounds.Min.Z, bounds.Max.Z, levels, largest.Z), turn);
    }

    /// <summary>
    /// Evenly spaced, each moved to the nearest place where the part has no corner, as far as the pieces
    /// on both sides still fit.
    /// </summary>
    private static float[] Cuts(Mesh world, int axis, float from, float to, int pieces, float most)
    {
        var cuts = new float[pieces + 1];
        (cuts[0], cuts[^1]) = (from, to);
        if (pieces == 1) return cuts;

        var corners = world.Positions.Select(p => p[axis]).Order().ToArray();
        bool Taken(float at)
        {
            int k = Array.BinarySearch(corners, at - Clear);
            if (k < 0) k = ~k;
            return k < corners.Length && corners[k] < at + Clear;
        }

        for (int k = 1; k < pieces; k++)
        {
            float even = from + (to - from) * k / pieces;
            // No piece larger than it may be, and what is left still enough for the pieces to come.
            float low = MathF.Max(cuts[k - 1] + 1f, to - (pieces - k) * most), high = MathF.Min(cuts[k - 1] + most, to - 1f);
            cuts[k] = Math.Clamp(even, low, high);
            for (float step = 0; step <= MathF.Max(high - low, 0); step += 0.1f)
            {
                if (even + step <= high && even + step >= low && !Taken(even + step)) { cuts[k] = even + step; break; }
                if (even - step >= low && even - step <= high && !Taken(even - step)) { cuts[k] = even - step; break; }
            }
        }

        return cuts;
    }

    public static FitResult Cut(Mesh world, FitPlan plan, FitPieces options, CancellationToken token = default)
    {
        var cells = new Dictionary<(int, int, int), Mesh> { [(0, 0, 0)] = world };
        for (int axis = 0; axis < 3; axis++)
        {
            var cuts = axis switch { 0 => plan.X, 1 => plan.Y, _ => plan.Z };
            var next = new Dictionary<(int, int, int), Mesh>();
            foreach (var (at, whole) in cells)
            {
                Mesh? left = whole;
                for (int k = 1; k < cuts.Length; k++)
                {
                    (int, int, int) At(int n) => axis switch { 0 => (n, at.Item2, at.Item3), 1 => (at.Item1, n, at.Item3), _ => (at.Item1, at.Item2, n) };
                    if (left is null) break;
                    if (k == cuts.Length - 1) { next[At(k - 1)] = left; break; }

                    var (front, back) = PlaneSplit.Split(left, (Axis)axis, cuts[k], SplitKeep.Both, token);
                    if (back is { TriangleCount: > 0 }) next[At(k - 1)] = back;
                    left = front is { TriangleCount: > 0 } ? front : null;
                }
            }

            cells = next;
        }

        if (cells.Values.Any(m => !m.CheckHealth().IsWatertight))
            throw new InvalidOperationException("a cut did not close. Repair the part first, or try another size of piece");

        int pins = 0, seams = 0, bare = 0;
        var placed = new List<((int, int, int) Piece, Vector3 At, Vector3 Along)>();
        foreach (var at in cells.Keys.Order().ToList())
            for (int axis = 0; axis < 3; axis++)
            {
                var beside = axis switch { 0 => (at.Item1 + 1, at.Item2, at.Item3), 1 => (at.Item1, at.Item2 + 1, at.Item3), _ => (at.Item1, at.Item2, at.Item3 + 1) };
                if (!cells.TryGetValue(beside, out var front)) continue;
                token.ThrowIfCancellationRequested();

                var back = cells[at];
                float cut = axis switch { 0 => plan.X[at.Item1 + 1], 1 => plan.Y[at.Item2 + 1], _ => plan.Z[at.Item3 + 1] };
                if (Seam(front, back, axis, cut) is not { } length) continue;
                seams++;
                if (!options.Pins) continue;

                var normal = PlaneSplit.NormalFor((Axis)axis);
                var asked = ConnectorOptions.Default with
                {
                    Style = ConnectorStyle.Pins, Diameter = options.Diameter, Depth = options.Depth, Clearance = options.Clearance,
                    Count = Math.Clamp(1 + (int)MathF.Round(length / Spacing), 2, 8)
                };
                // Two seams that meet at a corner of a piece have pins going in from both, and the survey sees
                // only the face and the depth of its own: near the corner they ran into each other inside.
                // So first as far from the edges as a pin goes in, where they cannot; then nearer, in a wall
                // too thin for that, leaving out any that would.
                List<Vector3> points = [];
                // Three over are asked for there, as the ones at the ends of a wall are the ones that go.
                foreach (var (edge, over) in new[] { (options.Depth + options.Clearance + Wall, 0), (asked.EdgeDistance, 3), (LeastWall, 3) })
                {
                    var found = Connectors.Survey(front, back, new Connectors.Contact(normal, cut, 0, true, 0), asked with { EdgeDistance = edge, Count = asked.Count + over })
                        .Points.Where(p => !placed.Any(q => q.Piece == at || q.Piece == beside ? Meet(p, normal, q.At, q.Along, options) : false)).ToList();
                    if (found.Count > points.Count) points = Spread(found, asked.Count);
                    if (points.Count >= 2) break;
                }

                if (points.Count > 0 && Drilled(front, back, points, normal, asked, token) is { } drilled)
                {
                    (cells[beside], cells[at]) = drilled;
                    pins += points.Count;
                    foreach (var p in points) placed.AddRange([(at, p, normal), (beside, p, normal)]);
                }
                else bare++;
            }

        return new(cells.OrderBy(c => c.Key).Select(c => new FitPiece(c.Key.Item1, c.Key.Item2, c.Key.Item3, c.Value)).ToList(), pins, seams, bare);
    }

    /// <summary>So many of the points, as far from each other as they are to be had: the two furthest apart, then whichever is furthest from those.</summary>
    private static List<Vector3> Spread(List<Vector3> points, int count)
    {
        if (points.Count <= count) return points;
        var left = points.ToList();
        var kept = new List<Vector3> { points.MaxBy(p => points.Max(q => Vector3.DistanceSquared(p, q))) };
        left.Remove(kept[0]);
        while (kept.Count < count)
        {
            var next = left.MaxBy(p => kept.Min(q => Vector3.DistanceSquared(p, q)));
            kept.Add(next);
            left.Remove(next);
        }

        return kept;
    }

    /// <summary>Whether the holes of two pins come nearer than a wall between them.</summary>
    private static bool Meet(Vector3 a, Vector3 alongA, Vector3 b, Vector3 alongB, FitPieces options)
    {
        float reach = options.Depth + options.Clearance, apart = options.Diameter + 2 * options.Clearance + Wall;
        // Each a box round its hole, square to the axes as every seam is.
        Vector3 Half(Vector3 along) => Vector3.Abs(along) * reach + (Vector3.One - Vector3.Abs(along)) * (apart / 2);
        var gap = Vector3.Abs(a - b) - Half(alongA) - Half(alongB);
        return gap.X < 0 && gap.Y < 0 && gap.Z < 0;
    }

    /// <summary>
    /// Both pieces with the holes in them, all at once. One at a time and near the last ones, as
    /// <see cref="Connectors.Join"/> cuts them where there are two or three in a part, a corner piece with
    /// ten came back torn, and each took longer than the one before.
    /// </summary>
    private static (Mesh Front, Mesh Back)? Drilled(Mesh front, Mesh back, List<Vector3> points, Vector3 normal, ConnectorOptions options, CancellationToken token)
    {
        float reach = options.Depth + options.Clearance;
        var turn = MeshTransform.TurnFromTo(Vector3.UnitZ, normal);
        var holes = points.Select(p => MeshTransform.Transformed(Primitives.Prism(options.Radius + options.Clearance, 2 * reach, 32), turn * Matrix4x4.CreateTranslation(p))).ToList();

        if (ManifoldCsg.SubtractAll(front, holes, token) is { } a && ManifoldCsg.SubtractAll(back, holes, token) is { } b
            && a.CheckHealth().IsWatertight && b.CheckHealth().IsWatertight) return (a, b);
        return Connectors.Join(front, back, points, normal, options, token) is { } joined ? (joined.Front, joined.Back) : null;
    }

    /// <summary>How long the face is that two pieces share at a cut, or null when they only pass each other there.</summary>
    private static float? Seam(Mesh front, Mesh back, int axis, float cut)
    {
        (Vector2 Low, Vector2 High)? Face(Mesh mesh)
        {
            Vector2 low = new(float.MaxValue), high = new(float.MinValue);
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                bool on = true;
                for (int k = 0; k < 3; k++) on &= MathF.Abs(mesh.Positions[mesh.Indices[t + k]][axis] - cut) < 1e-3f;
                if (!on) continue;
                for (int k = 0; k < 3; k++)
                {
                    var p = mesh.Positions[mesh.Indices[t + k]];
                    var q = new Vector2(p[(axis + 1) % 3], p[(axis + 2) % 3]);
                    (low, high) = (Vector2.Min(low, q), Vector2.Max(high, q));
                }
            }
            return high.X > low.X ? (low, high) : null;
        }

        if (Face(front) is not { } a || Face(back) is not { } b) return null;
        var shared = Vector2.Min(a.High, b.High) - Vector2.Max(a.Low, b.Low);
        return shared is { X: > 0.5f, Y: > 0.5f } ? MathF.Max(shared.X, shared.Y) : null;
    }
}

/// <param name="Plate">Counted from nought.</param>
/// <param name="Middle">Of the footprint, from the middle of its plate.</param>
/// <param name="Turned">Whether it is turned a quarter there.</param>
public readonly record struct Packed(int Plate, Vector2 Middle, bool Turned);

/// <summary>
/// Footprints laid out on as few plates as a simple rule finds: the largest first, each into the corner
/// of the free place it fills best, a new plate begun when it fits nowhere.
/// </summary>
public static class PlatePacking
{
    private readonly record struct Free(int Plate, Vector2 Low, Vector2 High);

    /// <returns>Where each goes, in the order they were given. One larger than the plate has a plate to itself.</returns>
    public static Packed[] Lay(IReadOnlyList<Vector2> sizes, Vector2 plate, float gap = 5f)
    {
        var places = new Packed[sizes.Count];
        var free = new List<Free>();
        int plates = 0;

        foreach (int i in Enumerable.Range(0, sizes.Count).OrderByDescending(i => MathF.Round(sizes[i].X * sizes[i].Y)))
        {
            (int At, bool Turned, float Waste)? Best()
            {
                (int, bool, float)? best = null;
                for (int f = 0; f < free.Count; f++)
                    foreach (bool turned in new[] { false, true })
                    {
                        var size = turned ? new Vector2(sizes[i].Y, sizes[i].X) : sizes[i];
                        var left = free[f].High - free[f].Low - size;
                        if (left.X < -1e-3f || left.Y < -1e-3f) continue;
                        float waste = MathF.Min(left.X, left.Y) + free[f].Plate * 1e4f;
                        if (best is null || waste < best.Value.Item3 - 1e-3f) best = (f, turned, waste);
                    }
                return best;
            }

            var found = Best();
            if (found is null)
            {
                free.Add(new(plates++, -plate / 2, plate / 2));
                found = Best();
            }

            if (found is not { } to)
            {
                places[i] = new(plates - 1, Vector2.Zero, false);
                free.RemoveAt(free.Count - 1);
                continue;
            }

            var into = free[to.At];
            free.RemoveAt(to.At);
            var took = to.Turned ? new Vector2(sizes[i].Y, sizes[i].X) : sizes[i];
            places[i] = new(into.Plate, into.Low + took / 2, to.Turned);

            // What is left is two places, cut so that the larger of them is as large as it can be.
            var used = into.Low + took + new Vector2(gap);
            bool upright = into.High.X - used.X > into.High.Y - used.Y;
            Free right = new(into.Plate, new(used.X, into.Low.Y), new(into.High.X, upright ? into.High.Y : into.Low.Y + took.Y));
            Free above = new(into.Plate, new(into.Low.X, used.Y), new(upright ? into.Low.X + took.X : into.High.X, into.High.Y));
            foreach (var place in new[] { right, above })
                if (place.High.X - place.Low.X > 1 && place.High.Y - place.Low.Y > 1) free.Add(place);
        }

        // The plates in the order of what is on them, so that the first piece is on the first.
        var order = places.Select(p => p.Plate).Distinct().ToList();
        for (int i = 0; i < places.Length; i++) places[i] = places[i] with { Plate = order.IndexOf(places[i].Plate) };

        // In the middle of the plate, all of it, and not in a corner.
        foreach (var on in Enumerable.Range(0, sizes.Count).GroupBy(i => places[i].Plate))
        {
            Vector2 Half(int i) => (places[i].Turned ? new Vector2(sizes[i].Y, sizes[i].X) : sizes[i]) / 2;
            var low = on.Select(i => places[i].Middle - Half(i)).Aggregate(Vector2.Min);
            var high = on.Select(i => places[i].Middle + Half(i)).Aggregate(Vector2.Max);
            foreach (int i in on.ToList()) places[i] = places[i] with { Middle = places[i].Middle - (low + high) / 2 };
        }

        return places;
    }
}
