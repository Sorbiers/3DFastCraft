using System.Numerics;

namespace FastCraft3D.Geometry;

/// <param name="Triangles">Which of the mesh's triangles it is, by number.</param>
/// <param name="Span">How far it goes through the air, the short way, in millimetres.</param>
/// <param name="Area">In square millimetres.</param>
public sealed record Bridge(IReadOnlyList<int> Triangles, float Span, double Area);

/// <summary>
/// Level undersides that a printer can lay across the air: held up at both ends by what is printed
/// already, as the top of a doorway is.
///
/// How far a face leans says nothing of this. A ceiling is as steep as an underside gets, so every
/// doorway, slot and cable hole was marked as wanting support, along with the shelves that do. What
/// tells them apart is the edges: at one the part goes on downwards, and a strand laid from it is
/// held; at one where it goes up, or ends, the strand is laid on nothing.
///
/// A strand runs in one direction over the whole of a bridge, so a direction is looked for in which
/// every line across the face starts and ends at an edge that is held. A ledge has none, nor has a
/// table top on four legs, nor the roof of a nut's pocket with the bolt's hole in it - and those are
/// supported by a slicer too.
/// </summary>
public static class Bridges
{
    /// <summary>What most printers cross without a sag worth mentioning.</summary>
    public const float DefaultSpan = 10f;

    /// <summary>How far from level an underside may be and still be laid in one layer: two degrees.</summary>
    private static readonly float Level = MathF.Cos(2f * MathF.PI / 180f);

    /// <summary>Lines tried across a face. A free edge narrower than the gap between two is a scratch.</summary>
    private const int Lines = 41;

    /// <summary>A line this short is a corner clipped, and holds without an end to hold it.</summary>
    private const float Trifle = 0.4f;

    private readonly record struct Edge(Vector2 A, Vector2 B, bool Held);

    /// <summary>Every bridge in a world-space mesh, however long. Nothing touching the bed is one.</summary>
    public static List<Bridge> Find(Mesh world, float bedZ = 0f, CancellationToken token = default)
    {
        var bridges = new List<Bridge>();
        if (!AnyLevel(world, bedZ)) return bridges;

        // Corners in the same place are one, whether or not the mesh shares them. Not welded: that may
        // drop a triangle, and those found are told by their numbers.
        var mesh = world;
        int count = mesh.Indices.Count / 3;
        var at = new Dictionary<Vector3, int>();
        var corner = mesh.Indices.Select(i => at.TryGetValue(mesh.Positions[i], out int known) ? known : at[mesh.Positions[i]] = at.Count).ToArray();
        var level = new bool[count];
        for (int t = 0; t < count; t++) level[t] = IsLevel(Corner(mesh, t, 0), Corner(mesh, t, 1), Corner(mesh, t, 2), bedZ);

        var beside = new Dictionary<(int, int), (int First, int Second, int Faces)>();
        for (int t = 0; t < count; t++)
            for (int k = 0; k < 3; k++)
            {
                int a = corner[3 * t + k], b = corner[3 * t + (k + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                beside[key] = beside.TryGetValue(key, out var known) ? (known.First, t, known.Faces + 1) : (t, -1, 1);
            }

        var seen = new bool[count];
        for (int start = 0; start < count; start++)
        {
            if (!level[start] || seen[start]) continue;
            token.ThrowIfCancellationRequested();

            // One level face, however many triangles it was cut into, and the edges round it.
            var face = new List<int>();
            var edges = new List<Edge>();
            var next = new Stack<int>([start]);
            seen[start] = true;
            while (next.Count > 0)
            {
                int t = next.Pop();
                face.Add(t);
                for (int k = 0; k < 3; k++)
                {
                    int a = corner[3 * t + k], b = corner[3 * t + (k + 1) % 3];
                    var (first, second, faces) = beside[a < b ? (a, b) : (b, a)];
                    int other = first == t ? second : first;
                    if (faces == 2 && level[other])
                    {
                        if (!seen[other]) { seen[other] = true; next.Push(other); }
                        continue;
                    }

                    Vector3 p = Corner(mesh, t, k), q = Corner(mesh, t, (k + 1) % 3);
                    bool held = faces == 2 && Enumerable.Range(0, 3).Min(i => Corner(mesh, other, i).Z) < MathF.Min(p.Z, q.Z) - 1e-3f;
                    edges.Add(new(new(p.X, p.Y), new(q.X, q.Y), held));
                }
            }

            if (Span(edges) is not { } span) continue;
            bridges.Add(new(face, span, face.Sum(t => Vector3.Cross(Corner(mesh, t, 1) - Corner(mesh, t, 0), Corner(mesh, t, 2) - Corner(mesh, t, 0)).Length() / 2.0)));
        }

        return bridges;
    }

    /// <summary>The same question of edges found elsewhere, seen from above: how far across, or null when it is not held both sides.</summary>
    internal static float? Across(IEnumerable<(Vector2 A, Vector2 B, bool Held)> edges) => Span(edges.Select(e => new Edge(e.A, e.B, e.Held)).ToList());

    /// <summary>
    /// The longest a strand is, laid the way that keeps it shortest; null where there is no way in
    /// which all of them are held at both ends.
    /// </summary>
    private static float? Span(List<Edge> edges)
    {
        if (!edges.Any(e => e.Held)) return null;

        // Square to each edge that holds, the longest first, as that is how a slicer lays them; and a
        // few turns between for a face whose walls are at odd angles.
        var ways = edges.Where(e => e.Held).OrderByDescending(e => Vector2.DistanceSquared(e.A, e.B)).Take(12)
            .Select(e => MathF.Atan2(e.B.Y - e.A.Y, e.B.X - e.A.X) + MathF.PI / 2f)
            .Concat(Enumerable.Range(0, 8).Select(i => i * MathF.PI / 8f));

        float? best = null;
        foreach (float way in ways)
            if (Longest(edges, way) is { } longest && (best is null || longest < best))
                best = longest;
        return best;
    }

    /// <summary>The longest strand laid at an angle, or null if one of them has an end on nothing.</summary>
    private static float? Longest(List<Edge> edges, float way)
    {
        var along = new Vector2(MathF.Cos(way), MathF.Sin(way));
        var across = new Vector2(-along.Y, along.X);
        float low = edges.Min(e => MathF.Min(Vector2.Dot(e.A, across), Vector2.Dot(e.B, across)));
        float high = edges.Max(e => MathF.Max(Vector2.Dot(e.A, across), Vector2.Dot(e.B, across)));

        float longest = 0;
        var met = new List<(float At, bool Held)>();
        for (int i = 0; i < Lines; i++)
        {
            // Not evenly from the very edge, where a line would run along one.
            float y = low + (high - low) * (i + 0.4871f) / Lines;
            met.Clear();
            foreach (var e in edges)
            {
                float a = Vector2.Dot(e.A, across), b = Vector2.Dot(e.B, across);
                if (a > y == b > y) continue;
                float t = (y - a) / (b - a);
                met.Add((Vector2.Dot(e.A + (e.B - e.A) * t, along), e.Held));
            }

            met.Sort((p, q) => p.At.CompareTo(q.At));
            for (int k = 0; k + 1 < met.Count; k += 2)
            {
                float length = met[k + 1].At - met[k].At;
                if (length > Trifle && !(met[k].Held && met[k + 1].Held)) return null;
                longest = MathF.Max(longest, length);
            }
        }

        return longest;
    }

    private static bool AnyLevel(Mesh mesh, float bedZ)
    {
        for (int t = 0; t < mesh.Indices.Count / 3; t++)
            if (IsLevel(Corner(mesh, t, 0), Corner(mesh, t, 1), Corner(mesh, t, 2), bedZ)) return true;
        return false;
    }

    private static Vector3 Corner(Mesh mesh, int triangle, int k) => mesh.Positions[mesh.Indices[3 * triangle + k]];

    internal static bool IsLevel(Vector3 a, Vector3 b, Vector3 c, float bedZ)
    {
        var normal = Vector3.Cross(b - a, c - a);
        float length = normal.Length();
        return length > 1e-12f && normal.Z / length <= -Level && MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) > bedZ + Overhangs.OnTheBed;
    }
}

/// <summary>What leans out of a part, with the bridges short enough to print told apart from the rest.</summary>
/// <param name="Faces">What wants support.</param>
/// <param name="Bridged">The bridges no longer than was allowed.</param>
/// <param name="Area">Of what wants support, in square millimetres.</param>
/// <param name="Short">How far each bridge that was allowed goes.</param>
/// <param name="Long">And each that is too long, which is among the faces that want support.</param>
/// <param name="Small">How many overhangs too small to want support were left out, when they were asked to be.</param>
public sealed record Leaning(Mesh Faces, Mesh Bridged, double Area, IReadOnlyList<float> Short, IReadOnlyList<float> Long, int Small = 0);
