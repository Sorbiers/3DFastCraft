using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>
/// The overhangs a slicer leaves without support even with support on, since they print as they are:
/// the underside of raised lettering, a small ledge, a rounded edge, the top of a small hole.
///
/// The rule is OrcaSlicer's and Bambu Studio's "ignore small overhangs", read out of their source: a
/// patch that is next to nothing once a line's width is taken off all round it, unless it reaches
/// too far from what holds it, or hangs from nothing at all - the first layer of either is laid on
/// air. They judge layer by layer and this the whole surface at once, so it is near and not the same.
///
/// An arch is theirs by another road, as a bridge: each layer of it closes a little more of the gap.
/// Here it is a patch held on both sides, no wider than the longest bridge.
/// </summary>
internal static class SmallOverhangs
{
    /// <summary>How far one may reach from what holds it, in millimetres: Orca's own limit.</summary>
    private const float Reach = 3f;

    private const float Same = 1e-3f;

    /// <param name="leans">Which triangles overhang, bridges among them.</param>
    /// <param name="line">How wide a line the printer lays, in millimetres.</param>
    /// <param name="bridge">The longest gap that is crossed without support; nought for none.</param>
    /// <returns>The triangles of each small one.</returns>
    public static List<List<int>> Find(Mesh world, bool[] leans, float line, float bridge, CancellationToken token = default)
    {
        var small = new List<List<int>>();

        // Corners in the same place are one, whether or not the mesh shares them; only those of what leans.
        var at = new Dictionary<Vector3, int>();
        for (int t = 0; t < leans.Length; t++)
            if (leans[t])
                for (int k = 0; k < 3; k++) at.TryAdd(Corner(world, t, k), at.Count);
        if (at.Count == 0) return small;

        // What is on the other side of every edge, and the lowest a corner's neighbours go.
        var beside = new Dictionary<(int, int), (int First, int Second, int Faces)>();
        var lowest = new float[at.Count];
        Array.Fill(lowest, float.MaxValue);
        for (int t = 0; t < leans.Length; t++)
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = Corner(world, t, k), q = Corner(world, t, (k + 1) % 3);
                bool knownP = at.TryGetValue(p, out int a), knownQ = at.TryGetValue(q, out int b);
                if (knownP) lowest[a] = MathF.Min(lowest[a], q.Z);
                if (knownQ) lowest[b] = MathF.Min(lowest[b], p.Z);
                if (!knownP || !knownQ) continue;
                var key = a < b ? (a, b) : (b, a);
                beside[key] = beside.TryGetValue(key, out var known) ? (known.First, t, known.Faces + 1) : (t, -1, 1);
            }

        var seen = new bool[leans.Length];
        for (int start = 0; start < leans.Length; start++)
        {
            if (!leans[start] || seen[start]) continue;
            token.ThrowIfCancellationRequested();

            var patch = new List<int>();
            var edges = new List<(Vector3 A, Vector3 B, bool Held)>();
            var next = new Stack<int>([start]);
            seen[start] = true;
            bool tip = false;
            while (next.Count > 0)
            {
                int t = next.Pop();
                patch.Add(t);
                for (int k = 0; k < 3; k++)
                {
                    Vector3 p = Corner(world, t, k), q = Corner(world, t, (k + 1) % 3);
                    int a = at[p], b = at[q];
                    // A point with nothing beside it lower hangs in the air, whatever holds the rest.
                    tip |= lowest[a] > p.Z + Same;

                    var (first, second, faces) = beside[a < b ? (a, b) : (b, a)];
                    int other = first == t ? second : first;
                    if (faces == 2 && leans[other])
                    {
                        if (!seen[other]) { seen[other] = true; next.Push(other); }
                        continue;
                    }
                    edges.Add((p, q, faces == 2 && Enumerable.Range(0, 3).Min(i => Corner(world, other, i).Z) < MathF.Min(p.Z, q.Z) - Same));
                }
            }

            if (!tip && IsSmall(world, patch, edges, line, bridge)) small.Add(patch);
        }

        return small;
    }

    private static bool IsSmall(Mesh world, List<int> patch, List<(Vector3 A, Vector3 B, bool Held)> edges, float line, float bridge)
    {
        var held = edges.Where(e => e.Held).ToList();
        if (held.Count == 0) return false;

        // Lower than all that holds it, some of it is begun on nothing.
        float bottom = held.Min(e => MathF.Min(e.A.Z, e.B.Z));
        if (patch.Any(t => Enumerable.Range(0, 3).Any(k => Corner(world, t, k).Z < bottom - Same))) return false;

        if (bridge > 0 && Bridges.Across(edges.Select(e => (Flat(e.A), Flat(e.B), e.Held))) is { } span && span <= bridge + Same) return true;
        return !IsWide(world, patch, edges, line) && !ReachesOut(world, patch, held);
    }

    /// <summary>Whether any of it is further than <see cref="Reach"/> from what holds it, seen from above.</summary>
    private static bool ReachesOut(Mesh world, List<int> patch, List<(Vector3 A, Vector3 B, bool Held)> held)
    {
        var looked = new HashSet<Vector2>();
        foreach (int t in patch)
            for (int k = 0; k < 3; k++)
            {
                var p = Flat(Corner(world, t, k));
                if (looked.Add(p) && held.All(e => Distance(p, Flat(e.A), Flat(e.B)) > Reach)) return true;
            }
        return false;
    }

    /// <summary>
    /// Whether anything to speak of is left with a line's width taken off all round: two lines or more,
    /// both across and back. Looked for at points all over it, the biggest triangles first, so that one
    /// which is wide - most of them - is known for it after a few.
    /// </summary>
    private static bool IsWide(Mesh world, List<int> patch, List<(Vector3 A, Vector3 B, bool Held)> edges, float line)
    {
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (int t in patch)
            for (int k = 0; k < 3; k++)
            {
                var p = Flat(Corner(world, t, k));
                low = Vector2.Min(low, p);
                high = Vector2.Max(high, p);
            }
        if (high.X - low.X < 4 * line || high.Y - low.Y < 4 * line) return false;

        // The edges by the squares they pass through, a line wide, so only those near a point are asked.
        var near = new Dictionary<(int, int), List<(Vector2 A, Vector2 B)>>();
        (int, int) Square(Vector2 p) => ((int)MathF.Floor(p.X / line), (int)MathF.Floor(p.Y / line));
        foreach (var e in edges)
        {
            Vector2 a = Flat(e.A), b = Flat(e.B);
            int steps = (int)MathF.Ceiling(Vector2.Distance(a, b) / (line / 2)) + 1;
            (int, int)? last = null;
            for (int i = 0; i <= steps; i++)
            {
                var square = Square(Vector2.Lerp(a, b, i / (float)steps));
                if (square == last) continue;
                last = square;
                if (!near.TryGetValue(square, out var list)) near[square] = list = [];
                list.Add((a, b));
            }
        }

        bool Deep(Vector2 p)
        {
            var (x, y) = Square(p);
            // Two squares each way: the walk along an edge above may step over the corner of one.
            for (int i = -2; i <= 2; i++)
                for (int j = -2; j <= 2; j++)
                    if (near.TryGetValue((x + i, y + j), out var list))
                        foreach (var (a, b) in list)
                            if (Distance(p, a, b) < line) return false;
            return true;
        }

        Vector2 from = new(float.MaxValue), to = new(float.MinValue);
        foreach (int t in patch.OrderByDescending(t => FlatArea(world, t)))
        {
            Vector2 a = Flat(Corner(world, t, 0)), b = Flat(Corner(world, t, 1)), c = Flat(Corner(world, t, 2));
            float longest = MathF.Max(Vector2.Distance(a, b), MathF.Max(Vector2.Distance(b, c), Vector2.Distance(c, a)));
            int cuts = Math.Max(1, (int)MathF.Ceiling(longest / (line / 2)));
            for (int i = 0; i <= cuts; i++)
                for (int j = 0; j <= cuts - i; j++)
                {
                    var p = a + (b - a) * (i / (float)cuts) + (c - a) * (j / (float)cuts);
                    if (!Deep(p)) continue;
                    from = Vector2.Min(from, p);
                    to = Vector2.Max(to, p);
                    if (to.X - from.X >= 2 * line && to.Y - from.Y >= 2 * line) return true;
                }
        }
        return false;
    }

    private static float FlatArea(Mesh world, int t)
    {
        Vector2 a = Flat(Corner(world, t, 0)), u = Flat(Corner(world, t, 1)) - a, v = Flat(Corner(world, t, 2)) - a;
        return MathF.Abs(u.X * v.Y - u.Y * v.X);
    }

    private static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var along = b - a;
        float length = along.LengthSquared();
        float t = length < 1e-12f ? 0 : Math.Clamp(Vector2.Dot(p - a, along) / length, 0f, 1f);
        return Vector2.Distance(p, a + along * t);
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Y);

    private static Vector3 Corner(Mesh mesh, int triangle, int k) => mesh.Positions[mesh.Indices[3 * triangle + k]];
}
