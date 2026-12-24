using System.Numerics;
using System.Runtime.CompilerServices;

namespace FastCraft3D.Geometry;

/// <summary>
/// Everything a hole is made of: from a wall of it clicked, every face joined on, as far as the
/// flat faces it opens from. A keyhole's wider slot, a screw head's cone, a counterbore's ledge and
/// a chamfered rim are all simply on the way there, so none of them needs to be known about.
///
/// Where to stop is the whole question. A flat face is one the hole opens from when it is come to
/// round the inside - along an outline cut in it rather than its own edge - and the surface folds
/// down into the hole there. A pin standing on the face meets it along an outline inside it too,
/// but folds up.
/// </summary>
internal sealed class Pocket
{
    /// <summary>
    /// How much bigger a ledge may be than the hole in it and still be part of the same hole. A
    /// counterbore and the room behind a keyhole's lip are within it; a hole in the floor of a tray
    /// is a hole of its own, or clicking it would take the tray.
    /// </summary>
    private const float LedgeRatio = 2.2f;

    private const float Coplanar = 0.9998f;
    private const float OffPlane = 0.02f;

    /// <summary>One flat run of triangles: a wall, a floor, a facet of a cylinder, a face of the part.</summary>
    internal sealed record Patch(List<int> Triangles, Vector3 Normal)
    {
        internal List<Outline>? Outlines;
    }

    /// <summary>One closed edge of a patch. Its own way round, an outline cut in it runs backwards.</summary>
    internal sealed record Outline(HashSet<(int, int)> Edges, bool IsInside, Vector2 Min, Vector2 Max);

    /// <summary>An end the hole opens at: its rim, in the order that faces out of the part, and that way.</summary>
    internal sealed record Opening(List<int> Rim, Vector3 Normal);

    private readonly Mesh mesh;
    private readonly Vector3[] normals;
    private readonly int[] corner;
    private readonly IReadOnlyDictionary<(int, int), List<int>> edges;
    private readonly Dictionary<int, Patch> patchOf;

    /// <summary>The flat faces it was found to open from. By reference: a patch is no two alike, and big to compare.</summary>
    private readonly HashSet<Patch> mouths = new(ReferenceEqualityComparer.Instance);

    private Pocket(Mesh mesh, Dictionary<int, Patch>? known = null)
    {
        this.mesh = mesh;
        patchOf = known ?? [];
        (corner, edges, normals) = RoundSurface.Joined(mesh);
    }

    /// <summary>The triangles taken, as offsets into the mesh's indices.</summary>
    public HashSet<int> Triangles { get; } = [];

    public List<Opening> Openings { get; } = [];

    // What each flat face answered, kept while its mesh is: hovering asks on every move, and a
    // miss costs a walk over the whole part.
    private static readonly ConditionalWeakTable<Mesh, Dictionary<int, (Pocket? Found, string? Refusal)>> Asked = new();

    public static Pocket? Find(Mesh mesh, Vector3 point, Vector3 hintNormal, out string? refusal)
    {
        refusal = "Click the wall inside a hole";
        if (mesh.TriangleCount == 0) return null;

        var (_, _, normals) = RoundSurface.Joined(mesh);
        int seed = FacePatch.FindSeed(mesh, normals, point, hintNormal, FacePatch.DefaultToleranceMm * 10);
        if (seed < 0) return null;

        var asked = Asked.GetValue(mesh, _ => []);
        if (!asked.TryGetValue(seed, out var answer))
        {
            var pocket = new Pocket(mesh);
            string? why = pocket.Grow(seed);
            answer = (why is null ? pocket : null, why);

            // The same for the rest of the face clicked, and for the rest of a hole that was found.
            foreach (int t in pocket.PatchAt(seed).Triangles) asked[t] = answer;
            if (why is null)
                foreach (int t in pocket.Triangles) asked.TryAdd(t, answer);
        }

        refusal = answer.Refusal;
        return answer.Found;
    }

    /// <summary>
    /// Every hole that opens on a flat face, and the flat runs of triangles the part is made of.
    /// Looked for from the faces rather than the walls: a miss walks over the whole part, and a part
    /// has a great many more walls than it has faces with something cut in them.
    /// </summary>
    /// <param name="most">The most places to look into.</param>
    internal static (List<Patch> Patches, List<Pocket> Holes, bool More) All(Mesh mesh, int most)
    {
        var known = new Dictionary<int, Patch>();
        var look = new Pocket(mesh, known);
        var patches = new List<Patch>();
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            if (look.normals[t / 3] != Vector3.Zero && !known.ContainsKey(t)) patches.Add(look.PatchAt(t));

        var holes = new List<Pocket>();
        var taken = new HashSet<int>();
        int looked = 0;

        // The fewest triangles a face with something cut in it can have is six, a triangle in a triangle.
        foreach (var patch in patches.Where(p => p.Triangles.Count >= 6).OrderByDescending(p => p.Triangles.Count))
            foreach (var outline in look.OutlinesOf(patch).Where(o => o.IsInside))
            {
                var (a, b) = outline.Edges.First();
                int across = look.edges[Key(a, b)].FirstOrDefault(t => !ReferenceEquals(look.PatchAt(t), patch), -1);
                if (across < 0 || taken.Contains(across) || !look.FoldsDownInto(patch, outline) || look.IsLedge(patch, outline)) continue;
                if (looked++ >= most) return (patches, holes, true);

                var pocket = new Pocket(mesh, known);
                if (pocket.Grow(across) is not null) continue;
                holes.Add(pocket);
                taken.UnionWith(pocket.Triangles);
            }
        return (patches, holes, false);
    }

    private int Corner(int index) => corner[mesh.Indices[index]];

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    private Vector3 Place(int c) => mesh.Positions[c];

    /// <summary>Spreads from the wall clicked. Null when it came to a stop at faces it opens from, or why it did not.</summary>
    private string? Grow(int seed)
    {
        const string missed = "Click the wall inside a hole";
        var queue = new Queue<Patch>();
        Take(PatchAt(seed));

        void Take(Patch patch)
        {
            foreach (int t in patch.Triangles) Triangles.Add(t);
            queue.Enqueue(patch);
        }

        bool opens = false;
        while (queue.Count > 0)
        {
            var from = queue.Dequeue();
            foreach (int t in from.Triangles)
                for (int k = 0; k < 3; k++)
                {
                    int a = Corner(t + k), b = Corner(t + (k + 1) % 3);
                    if (a == b) continue;
                    if (!edges.TryGetValue(Key(a, b), out var sharing) || sharing.Count != 2)
                        return "The surface is broken there - Repair the part first";

                    int across = sharing[0] == t ? sharing[1] : sharing[0];
                    if (Triangles.Contains(across)) continue;

                    var patch = PatchAt(across);
                    var outline = OutlinesOf(patch).FirstOrDefault(o => o.Edges.Contains((b, a)));
                    if (outline is null) return missed;

                    if (outline.IsInside && FoldsDownInto(patch, outline) && !IsLedge(patch, outline))
                    {
                        mouths.Add(patch);
                        opens = true;
                        continue;
                    }

                    // Round to a face it opens from by that face's own edge: the walls lead out to
                    // the outside of the part.
                    if (mouths.Contains(patch)) return opens ? NotAlone : missed;
                    Take(patch);
                }
        }

        if (!opens) return missed;

        // The faces were judged one outline at a time; the rims are read off what was taken.
        var next = new Dictionary<int, int>();
        var beyond = new Dictionary<int, Patch>();
        foreach (int t in Triangles)
            for (int k = 0; k < 3; k++)
            {
                int a = Corner(t + k), b = Corner(t + (k + 1) % 3);
                if (a == b) continue;
                var sharing = edges[Key(a, b)];
                int across = sharing[0] == t ? sharing[1] : sharing[0];
                if (Triangles.Contains(across)) continue;
                if (!next.TryAdd(a, b)) return NotAlone;
                beyond[a] = PatchAt(across);
            }

        if (Loops(next) is not { Count: > 0 } loops) return NotAlone;
        foreach (var loop in loops)
        {
            if (loop.Any(c => !ReferenceEquals(beyond[c], beyond[loop[0]]))) return NotAlone;
            Openings.Add(new Opening(loop, beyond[loop[0]].Normal));
        }

        return null;
    }

    private const string NotAlone =
        "That one runs out of the side of the part, or opens on a curved face - Edit hole takes holes that open on flat faces";

    private Patch PatchAt(int seed)
    {
        if (patchOf.TryGetValue(seed, out var known)) return known;

        var normal = normals[seed / 3];
        var at = mesh.Positions[mesh.Indices[seed]];
        var triangles = new List<int> { seed };
        var patch = new Patch(triangles, normal);
        patchOf[seed] = patch;

        for (int i = 0; i < triangles.Count; i++)
            for (int k = 0; k < 3; k++)
            {
                if (!edges.TryGetValue(Key(Corner(triangles[i] + k), Corner(triangles[i] + (k + 1) % 3)), out var sharing)) continue;
                foreach (int u in sharing)
                {
                    // A sliver has no direction of its own and goes with whatever it lies in.
                    if (patchOf.ContainsKey(u)) continue;
                    if (normals[u / 3] != Vector3.Zero && Vector3.Dot(normals[u / 3], normal) < Coplanar) continue;
                    if (normal != Vector3.Zero && Enumerable.Range(0, 3).Any(c =>
                            MathF.Abs(Vector3.Dot(mesh.Positions[mesh.Indices[u + c]] - at, normal)) > OffPlane)) continue;
                    if (normal == Vector3.Zero) continue;

                    patchOf[u] = patch;
                    triangles.Add(u);
                }
            }

        return patch;
    }

    private List<Outline> OutlinesOf(Patch patch)
    {
        if (patch.Outlines is { } known) return known;

        // Nose to tail; where two outlines touch at a corner, either way on does.
        var next = new Dictionary<int, Stack<int>>();
        foreach (int t in patch.Triangles)
            for (int k = 0; k < 3; k++)
            {
                int a = Corner(t + k), b = Corner(t + (k + 1) % 3);
                if (a == b || !edges.TryGetValue(Key(a, b), out var sharing)) continue;
                if (sharing.Any(u => u != t && patchOf.TryGetValue(u, out var p) && ReferenceEquals(p, patch))) continue;
                if (!next.TryGetValue(a, out var ways)) next[a] = ways = [];
                ways.Push(b);
            }

        var (u0, v0) = FacePatch.PlaneAxes(patch.Normal);
        var outlines = new List<Outline>();
        foreach (int start in next.Keys.ToList())
            while (next[start].Count > 0)
            {
                var run = new HashSet<(int, int)>();
                var min = new Vector2(float.MaxValue);
                var max = new Vector2(float.MinValue);
                double area = 0;
                var origin = Place(start);
                int at = start;
                while (next.TryGetValue(at, out var ways) && ways.Count > 0)
                {
                    int to = ways.Pop();
                    run.Add((at, to));
                    Vector3 p = Place(at) - origin, q = Place(to) - origin;
                    var a = new Vector2(Vector3.Dot(p, u0), Vector3.Dot(p, v0));
                    var b = new Vector2(Vector3.Dot(q, u0), Vector3.Dot(q, v0));
                    area += (double)a.X * b.Y - (double)b.X * a.Y;
                    var from = new Vector2(Vector3.Dot(origin, u0), Vector3.Dot(origin, v0));
                    min = Vector2.Min(min, a + from);
                    max = Vector2.Max(max, a + from);
                    at = to;
                    if (at == start) break;
                }

                outlines.Add(new Outline(run, area < 0, min, max));
            }

        return patch.Outlines = outlines;
    }

    /// <summary>How far the triangle past an edge of a patch stands above the patch's plane.</summary>
    private float Rises(Patch patch, (int A, int B) edge)
    {
        var sharing = edges[Key(edge.A, edge.B)];
        float most = 0;
        foreach (int t in sharing)
        {
            if (ReferenceEquals(PatchAt(t), patch)) continue;
            for (int k = 0; k < 3; k++)
            {
                float h = Vector3.Dot(mesh.Positions[mesh.Indices[t + k]] - Place(edge.A), patch.Normal);
                if (MathF.Abs(h) > MathF.Abs(most)) most = h;
            }
        }

        return most;
    }

    private bool FoldsDownInto(Patch patch, Outline outline) => outline.Edges.All(e => Rises(patch, e) < 0);

    /// <summary>A step in the hole rather than a face it opens from: walled in all round, and not much bigger than the hole.</summary>
    private bool IsLedge(Patch patch, Outline hole)
    {
        if (OutlinesOf(patch).FirstOrDefault(o => !o.IsInside) is not { } edge) return false;
        if (!edge.Edges.All(e => Rises(patch, e) > 0)) return false;

        var inner = hole.Max - hole.Min;
        var outer = edge.Max - edge.Min;
        var apart = Vector2.Abs((hole.Max + hole.Min) / 2 - (edge.Max + edge.Min) / 2);
        return outer.X <= inner.X * LedgeRatio && outer.Y <= inner.Y * LedgeRatio
               && apart.X <= outer.X * 0.25f && apart.Y <= outer.Y * 0.25f;
    }

    /// <summary>Edges run nose to tail into closed loops, or null when they do not close.</summary>
    private static List<List<int>>? Loops(Dictionary<int, int> next)
    {
        var loops = new List<List<int>>();
        var left = next.Keys.ToHashSet();
        while (left.Count > 0)
        {
            int start = left.First(), at = start;
            var loop = new List<int>();
            do
            {
                if (!left.Remove(at)) return null;
                loop.Add(at);
                if (!next.TryGetValue(at, out at)) return null;
            }
            while (at != start);

            if (loop.Count < 3) return null;
            loops.Add(loop);
        }

        return loops;
    }
}
