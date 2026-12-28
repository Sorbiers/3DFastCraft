using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>
/// Makes a solid longer or shorter at a plane across one of the plate's axes. What is on one side of the
/// plane stays, what is on the other moves as it is, and only what lies between them changes: a case grows
/// through its straight walls and keeps its corners, its holes and their sizes, where a scale would make
/// the holes oval and the walls thicker.
///
/// No boolean, the step that tears. Longer, each edge the plane cuts is drawn out into a strip of wall.
/// Shorter, a slice is taken out and the two sides joined, which is only right where the shape is the same
/// on both sides of the slice and all through it, so it is refused anywhere else.
/// </summary>
public static class MeshStretch
{
    /// <summary>A length of the axis along which nothing changes: walls only, all of them along it.</summary>
    public readonly record struct Span(float From, float To)
    {
        public float Length => To - From;
        public float Middle => (From + To) / 2f;
        public bool Holds(float at) => at >= From - OnIt && at <= To + OnIt;

        /// <summary>How much of it can be taken out. Not all: what stands at its two ends would be pressed face to face.</summary>
        public float Spare => MathF.Max(0f, Length - 2f * Left);
    }

    /// <param name="Mesh">What came of it, or null when it was refused.</param>
    public readonly record struct Result(Mesh? Mesh, string? Refusal);

    /// <summary>How near the plane a corner is on it.</summary>
    private const float OnIt = 1e-3f;

    /// <summary>
    /// How far the two sides of a slice may be out of line and still be one wall. Files round their corners,
    /// and a wall that is along the axis to look at is a few thousandths out by the numbers. Tried in turn,
    /// the finest first: a tile's groove is narrower than the widest of them, and its two sides were made one.
    /// </summary>
    private static readonly float[] Joins = [0.0005f, 0.004f, 0.02f];

    /// <summary>Shorter than this and a straight length is of no use: the flats of a finely cut curve are such.</summary>
    private const float ShortestSpan = 0.3f;

    /// <summary>What is left of a straight length at each end when all that can be is taken out of it.</summary>
    private const float Left = 0.05f;

    /// <summary>
    /// The straight lengths of these solids along an axis, in order. Taken together: a case and its lid are
    /// stretched as one, and only where both are straight.
    /// </summary>
    public static List<Span> Straight(IReadOnlyList<Mesh> solids, Axis axis)
    {
        float least = float.MaxValue, most = float.MinValue;
        var blocks = new List<(float From, float To)>();
        foreach (var mesh in solids)
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                Vector3 a = mesh.Positions[mesh.Indices[t]], b = mesh.Positions[mesh.Indices[t + 1]], c = mesh.Positions[mesh.Indices[t + 2]];
                float x = Along(a, axis), y = Along(b, axis), z = Along(c, axis);
                float low = MathF.Min(x, MathF.Min(y, z)), high = MathF.Max(x, MathF.Max(y, z));
                (least, most) = (MathF.Min(least, low), MathF.Max(most, high));
                if (!IsWall(a, b, c, axis)) blocks.Add((low, high));
            }

        blocks.Sort();
        var spans = new List<Span>();
        float at = least;
        foreach (var (from, to) in blocks)
        {
            if (from - at >= ShortestSpan) spans.Add(new Span(at, from));
            at = MathF.Max(at, to);
        }
        if (most - at >= ShortestSpan) spans.Add(new Span(at, most));
        return spans;
    }

    /// <summary>
    /// Whether a triangle runs along the axis: seen from the end it is a line. Told by how wide it is seen
    /// so, and not by its normal alone, which on a sliver is anything at all.
    /// </summary>
    private static bool IsWall(Vector3 a, Vector3 b, Vector3 c, Axis axis)
    {
        Vector3 ab = b - a, ac = c - a, bc = c - b;
        var cross = Vector3.Cross(ab, ac);
        float whole = cross.Length();
        if (whole < 1e-9f) return true;

        float seen = MathF.Abs(Along(cross, axis));
        float longest = MathF.Sqrt(MathF.Max(Across(ab, axis).LengthSquared(), MathF.Max(Across(ac, axis).LengthSquared(), Across(bc, axis).LengthSquared())));
        float width = longest < 1e-6f ? 0f : seen / longest;
        return width <= (seen / whole > 0.02f ? 0.002f : 0.01f);
    }

    /// <param name="at">Where the plane stands on the axis, in the solid's own coordinates.</param>
    /// <param name="by">How much longer, or below nought shorter.</param>
    /// <param name="straight">The straight length the plane is in, for making it shorter; see <see cref="Straight"/>.</param>
    public static Result Stretch(Mesh solid, Axis axis, float at, float by, Span? straight = null)
    {
        if (MathF.Abs(by) < 1e-4f) return new(solid, null);
        bool closed = solid.CheckHealth().IsWatertight;

        if (by < 0)
        {
            if (straight is not { } span) return new(null, "it is not straight at the plane, so nothing can be taken out there");
            if (-by > span.Spare + OnIt) return new(null, $"it is straight for {span.Length:0.##} mm there, so no more than {span.Spare:0.##} mm can be taken out");
            if (!closed) return new(null, "it is not closed, and the two sides could not be joined - Repair it first");
        }

        if (by > 0)
        {
            var longer = Longer(solid, axis, at, by);
            // One that was open to begin with may be made longer: it is no more open than it was.
            return !closed || longer.CheckHealth().IsWatertight ? new(longer, null) : new(null, "it did not come out closed");
        }

        // Any slice of a straight length leaves the same behind. Where one cut runs so near a corner that two
        // points of it come out as one, a hair to the side it does not.
        var slice = Slice(at, -by, straight!.Value);
        foreach (float aside in (ReadOnlySpan<float>)[0f, 0.013f, -0.017f, 0.031f, -0.029f])
        {
            Cut near = new(solid, axis, 1f, slice.From + aside), far = new(solid, axis, -1f, slice.To + aside);
            foreach (float joins in Joins)
                if (Shorter(near, far, axis, slice.Length, joins) is var shorter && shorter.CheckHealth().IsWatertight) return new(shorter, null);
        }
        return new(null, "its two sides do not meet there: it is not quite the same all along");
    }

    /// <summary>What is taken out: half on each side of the plane, moved along where the straight length ends.</summary>
    public static Span Slice(float at, float length, Span straight)
    {
        float first = straight.From + Left;
        float from = Math.Clamp(at - length / 2f, first, MathF.Max(first, straight.To - Left - length));
        return new Span(from, from + length);
    }

    private static Mesh Longer(Mesh solid, Axis axis, float at, float by)
    {
        var cut = new Cut(solid, axis, 1f, at);
        var shift = PlaneSplit.NormalFor(axis) * by;

        var positions = cut.Positions;
        var indices = cut.Near;
        var moved = new Dictionary<int, int>();
        int Moved(int v)
        {
            if (moved.TryGetValue(v, out int there)) return there;
            positions.Add(positions[v] + shift);
            return moved[v] = positions.Count - 1;
        }

        foreach (int v in cut.Far) indices.Add(Moved(v));
        // The near side has each of these edges one way round, and the wall takes it the other.
        // A ridge that only touches the plane has both its sides beyond it and is no edge between the two:
        // drawn out, it would be a wall of no thickness.
        var edges = cut.Edges.ToHashSet();
        foreach (var (from, to) in cut.Edges)
        {
            if (edges.Contains((to, from))) continue;
            int farFrom = Moved(from), farTo = Moved(to);
            indices.AddRange([to, from, farFrom, to, farFrom, farTo]);
        }

        return Used(positions, indices);
    }

    /// <param name="near">What is before the slice.</param>
    /// <param name="far">What is after it, cut from the other end, so both have what is kept of them as their near side.</param>
    private static Mesh Shorter(Cut near, Cut far, Axis axis, float length, float joins)
    {
        List<Vector3> positions = [.. near.Positions];
        int first = positions.Count;
        var back = PlaneSplit.NormalFor(axis) * -length;
        positions.AddRange(far.Positions.Select(p => p + back));

        // The corners the two sides share round the cut, made one.
        var ring = near.Edges.SelectMany(e => new[] { e.From, e.To }).Distinct().ToList();
        var other = far.Edges.SelectMany(e => new[] { e.From, e.To }).Distinct().Select(v => v + first).ToList();
        var places = new Places(positions, ring, axis, joins);
        var same = new Dictionary<int, int>();
        foreach (int v in other)
            if (places.Nearest(positions[v]) is >= 0 and var there) same[v] = there;

        var indices = new List<int>(near.Near);
        foreach (int v in far.Near) indices.Add(same.GetValueOrDefault(v + first, v + first));

        // Each side has its own corners along a straight wall, where the edges of its triangles crossed the
        // cut, and the other side knows nothing of them. Each is put in the other's edge.
        var all = new Places(positions, [.. ring, .. other.Where(v => !same.ContainsKey(v))], axis, joins);
        var open = new HashSet<(int, int)>();
        for (int t = 0; t + 2 < indices.Count; t += 3)
            for (int k = 0; k < 3; k++)
                if (all.Has(indices[t + k]) && all.Has(indices[t + (k + 1) % 3])) open.Add((indices[t + k], indices[t + (k + 1) % 3]));

        var made = new List<int>(indices.Count);
        for (int t = 0; t + 2 < indices.Count; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            if (a == b || b == c || c == a) continue;
            IReadOnlyList<int> Between(int u, int v) => all.Has(u) && all.Has(v) && !open.Contains((v, u)) ? all.Between(u, v) : [];
            Fill(made, a, b, c, Between(a, b), Between(b, c), Between(c, a));
        }

        return Used(positions, WithoutFlaps(made));
    }

    /// <summary>
    /// Two triangles on the same three corners, back to back, enclose nothing and join three walls in one
    /// edge. Slivers beside the cut come out so when a corner of the other side is put in their long edge.
    /// </summary>
    private static List<int> WithoutFlaps(List<int> indices)
    {
        // Turned to start with the lowest corner, so one lying the other way has its other two the other way.
        var at = new Dictionary<(int, int, int), int>();
        var gone = new HashSet<int>();
        for (int t = 0; t + 2 < indices.Count; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            while (a > b || a > c) (a, b, c) = (b, c, a);
            if (at.Remove((a, c, b), out int other)) gone.UnionWith([t, other]);
            else at[(a, b, c)] = t;
        }
        if (gone.Count == 0) return indices;

        var kept = new List<int>(indices.Count);
        for (int t = 0; t + 2 < indices.Count; t += 3)
            if (!gone.Contains(t)) kept.AddRange([indices[t], indices[t + 1], indices[t + 2]]);
        return kept;
    }

    /// <summary>A triangle with corners put in along its edges, in order, as triangles that have them all.</summary>
    private static void Fill(List<int> to, int a, int b, int c, IReadOnlyList<int> ab, IReadOnlyList<int> bc, IReadOnlyList<int> ca)
    {
        if (ab.Count == 0 && bc.Count == 0 && ca.Count == 0) { to.AddRange([a, b, c]); return; }
        if (ab.Count == 0) { Fill(to, b, c, a, bc, ca, ab); return; }

        int m = ab[0];
        Fill(to, a, m, c, [], [], ca);
        Fill(to, m, b, c, [.. ab.Skip(1)], bc, []);
    }

    private static Mesh Used(List<Vector3> positions, List<int> indices)
    {
        var place = new Dictionary<int, int>();
        var kept = new List<Vector3>();
        var renamed = new List<int>(indices.Count);
        for (int t = 0; t + 2 < indices.Count; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            if (a == b || b == c || c == a) continue;
            foreach (int v in (ReadOnlySpan<int>)[a, b, c])
            {
                if (!place.TryGetValue(v, out int there))
                {
                    place[v] = there = kept.Count;
                    kept.Add(positions[v]);
                }
                renamed.Add(there);
            }
        }
        return new Mesh(kept, renamed);
    }

    private static float Along(Vector3 p, Axis axis) => axis switch { Axis.X => p.X, Axis.Y => p.Y, _ => p.Z };

    private static Vector2 Across(Vector3 p, Axis axis) => axis switch { Axis.X => new(p.Y, p.Z), Axis.Y => new(p.X, p.Z), _ => new(p.X, p.Y) };

    /// <summary>
    /// A solid's triangles parted at a plane, those across it cut in two. Corners stay shared, by the edge
    /// they are on and not by where they come out, so nothing has to be found again afterwards.
    /// </summary>
    private sealed class Cut
    {
        public List<Vector3> Positions { get; }

        /// <summary>Triangles before the plane, by corners. What lies on it, face and all, is among them.</summary>
        public List<int> Near { get; } = [];

        public List<int> Far { get; } = [];

        /// <summary>The edges where the two sides part, the way round the near side has them.</summary>
        public List<(int From, int To)> Edges { get; } = [];

        private readonly Dictionary<(int, int), int> crossings = [];
        private readonly float[] beyond;

        /// <param name="way">1 to count along the axis, -1 against it, when what is before the plane is above it.</param>
        public Cut(Mesh solid, Axis axis, float way, float at)
        {
            // By place, for a file that gives a corner twice has two sides that know nothing of each other.
            var mesh = solid.Welded();
            Positions = [.. mesh.Positions];
            beyond = [.. Positions.Select(p => (Along(p, axis) - at) * way)];

            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                int a = mesh.Indices[t], b = mesh.Indices[t + 1], c = mesh.Indices[t + 2];
                int count = (IsFar(a) ? 1 : 0) + (IsFar(b) ? 1 : 0) + (IsFar(c) ? 1 : 0);
                if (count == 0) { Near.AddRange([a, b, c]); continue; }
                if (count == 3) { Far.AddRange([a, b, c]); continue; }

                // Turned so that the one by itself comes first.
                bool lone = count == 1;
                while (IsFar(a) != lone) (a, b, c) = (b, c, a);

                int p = Crossing(a, b), q = Crossing(a, c);
                var (alone, pair) = lone ? (Far, Near) : (Near, Far);
                Add(alone, a, p, q);
                Add(pair, p, b, c);
                Add(pair, p, c, q);
                if (p != q) Edges.Add(lone ? (q, p) : (p, q));
            }
        }

        private bool IsFar(int v) => beyond[v] > OnIt;

        private static void Add(List<int> to, int a, int b, int c)
        {
            if (a != b && b != c && c != a) to.AddRange([a, b, c]);
        }

        private int Crossing(int u, int v)
        {
            if (IsFar(u)) (u, v) = (v, u);
            // A corner on the plane is the crossing itself.
            if (beyond[u] >= -OnIt) return u;
            if (crossings.TryGetValue((u, v), out int there)) return there;

            float t = beyond[u] / (beyond[u] - beyond[v]);
            Positions.Add(Vector3.Lerp(Positions[u], Positions[v], t));
            return crossings[(u, v)] = Positions.Count - 1;
        }
    }

    /// <summary>The corners round a cut, found by where they are, looked at along the axis.</summary>
    private sealed class Places
    {
        private readonly List<Vector3> positions;
        private readonly Axis axis;
        private readonly float joins;
        private readonly HashSet<int> has;
        private readonly (float X, int Corner)[] byX;

        public Places(List<Vector3> positions, IReadOnlyList<int> corners, Axis axis, float joins)
        {
            this.positions = positions;
            this.axis = axis;
            this.joins = joins;
            has = [.. corners];
            byX = [.. corners.Select(v => (Across(positions[v], axis).X, v)).Order()];
        }

        public bool Has(int corner) => has.Contains(corner);

        private IEnumerable<int> Within(float from, float to)
        {
            int low = 0, high = byX.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (byX[middle].X < from) low = middle + 1;
                else high = middle;
            }
            for (; low < byX.Length && byX[low].X <= to; low++) yield return byX[low].Corner;
        }

        public int Nearest(Vector3 point)
        {
            var at = Across(point, axis);
            int best = -1;
            float nearest = joins * joins;
            foreach (int v in Within(at.X - joins, at.X + joins))
                if (Vector2.DistanceSquared(Across(positions[v], axis), at) is var far && far <= nearest) (best, nearest) = (v, far);
            return best;
        }

        /// <summary>Those along an edge, in order from its start.</summary>
        public IReadOnlyList<int> Between(int u, int v)
        {
            Vector2 from = Across(positions[u], axis), to = Across(positions[v], axis), line = to - from;
            float length = line.Length();
            if (length < 1e-6f) return [];
            line /= length;

            List<(float, int)>? found = null;
            foreach (int w in Within(MathF.Min(from.X, to.X) - joins, MathF.Max(from.X, to.X) + joins))
            {
                if (w == u || w == v) continue;
                var off = Across(positions[w], axis) - from;
                float along = Vector2.Dot(off, line);
                if (along <= 0f || along >= length || MathF.Abs(line.X * off.Y - line.Y * off.X) > joins) continue;
                (found ??= []).Add((along, w));
            }
            if (found is null) return [];
            found.Sort();
            return [.. found.Select(f => f.Item2)];
        }
    }
}
