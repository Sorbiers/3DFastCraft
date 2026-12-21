using System.Numerics;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Engraving;

namespace FastCraft3D.Geometry;

/// <summary>The face a hole opens from, measured from where the hole is, for the placement handles.</summary>
public sealed class HoleMouthSurface(HoleEdit hole) : IPlacementSurface
{
    public Vector3 At(Vector2 uv, float height) => hole.At(uv, height);

    public float Sag(Vector2 from, Vector2 to) => 0;

    public float ClearanceMm => 0.02f;
}

/// <param name="Mesh">The part with the hole changed, or null when it was refused.</param>
/// <param name="Said">Why it was refused, or something worth knowing about what was made.</param>
public readonly record struct HoleEditResult(Mesh? Mesh, string? Said = null);

/// <summary>
/// A hole already in a part - round or not, stepped, countersunk, a keyhole, a pocket - taken hold
/// of by its wall: to be moved along the face it opens from, made wider or narrower, or closed up.
///
/// Closing it with a plug and Merge leaves the plug's walls to luck: a plug the size of the hole
/// meets it facet on facet, and one a hair bigger stands proud. So nothing is joined. The hole's
/// own triangles are taken out - see <see cref="Pocket"/> for which those are - and each mouth is
/// capped from the very corners that were left. What was taken out, turned over, is the hole as a
/// solid, and that is what is cut again wherever it goes, so it keeps its shape whatever that is.
/// </summary>
public sealed class HoleEdit
{
    /// <summary>How far the cutter stands out past the faces it opens through.</summary>
    private const float Overshoot = 0.5f;

    public const float LeastDiameter = 0.2f;

    /// <summary>A rim and the triangles closing it, which may use one point more: the middle.</summary>
    private sealed record Lid(List<Vector3> Rim, List<Vector3> Points, List<int> Triangles, float Down);

    private readonly Mesh filled;
    private readonly List<Vector3> walls;
    private readonly List<Lid> mouths, exits;
    private readonly List<(Vector2 A, Vector2 B, Vector2 C)> face;
    private readonly List<Vector2> rim;
    private readonly Vector3 inward;

    private HoleEdit(
        RoundSurface? round, FacePatch region, Mesh filled, List<Vector3> walls, List<Lid> mouths, List<Lid> exits,
        Vector3 centre, Vector3 normal, Vector3 inward)
    {
        Round = round;
        Region = region;
        this.filled = filled;
        this.walls = walls;
        this.mouths = mouths;
        this.exits = exits;
        this.inward = inward;
        Centre = centre;
        Normal = normal;
        Depth = walls.Max(Down);

        // Along the world's own axes the positive way round, so a millimetre in X is one in X
        // whichever side the hole is in.
        var (u, v) = FacePatch.PlaneAxes(normal);
        U = Positive(u);
        V = Positive(v);
        rim = mouths.SelectMany(m => m.Rim).Select(Uv).ToList();
        face = FaceRound();
        Size = new Vector2(rim.Max(p => p.X) - rim.Min(p => p.X), rim.Max(p => p.Y) - rim.Min(p => p.Y));
    }

    /// <summary>The round wall clicked, when the hole is that wall and nothing wider: what has a diameter to change.</summary>
    public RoundSurface? Round { get; }

    /// <summary>All of the hole's surface, to light in the viewport.</summary>
    public FacePatch Region { get; }

    /// <summary>The middle of the hole where it opens, and which way the face it opens from looks.</summary>
    public Vector3 Centre { get; }
    public Vector3 Normal { get; }

    /// <summary>The directions a move is measured in, along the face.</summary>
    public Vector3 U { get; }
    public Vector3 V { get; }

    /// <summary>Whether it comes out the other side.</summary>
    public bool IsThrough => exits.Count > 0;

    public bool IsRound => Round is not null;

    public float Diameter => Round?.Diameter ?? 0f;

    /// <summary>How deep it goes from the face.</summary>
    public float Depth { get; }

    /// <summary>How far it reaches along the face where it opens.</summary>
    public Vector2 Size { get; }

    private static Vector3 Positive(Vector3 v)
    {
        float biggest = MathF.Abs(v.X) >= MathF.Abs(v.Y) && MathF.Abs(v.X) >= MathF.Abs(v.Z) ? v.X
            : MathF.Abs(v.Y) >= MathF.Abs(v.Z) ? v.Y : v.Z;
        return biggest < 0 ? -v : v;
    }

    private Vector2 Uv(Vector3 p) => new(Vector3.Dot(p - Centre, U), Vector3.Dot(p - Centre, V));

    private float Down(Vector3 p) => Vector3.Dot(p - Centre, inward);

    /// <summary>A place on the face, or above it, given as a move from where the hole is.</summary>
    public Vector3 At(Vector2 by, float height = 0f) => Centre + U * by.X + V * by.Y + Normal * height;

    /// <summary>What a click there would take, to light it first; null when it is not on a hole.</summary>
    public static FacePatch? RegionAt(Mesh mesh, Vector3 point, Vector3 hintNormal) =>
        Pocket.Find(mesh, point, hintNormal, out _) is { } pocket ? RegionOf(mesh, pocket) : null;

    private static FacePatch RegionOf(Mesh mesh, Pocket pocket) => FacePatch.Curved(mesh, pocket.Triangles.Order().ToList(), 0f);

    /// <summary>
    /// The hole whose wall is under a point, or null and why it is not one this can take. Both
    /// arguments are in the mesh's space.
    /// </summary>
    public static HoleEdit? Find(Mesh mesh, Vector3 point, Vector3 hintNormal, out string? refusal)
    {
        if (Pocket.Find(mesh, point, hintNormal, out refusal) is not { } pocket) return null;

        // Worked from the end that looks up more. The rest have to be the same face or look the
        // other way: a hole that also comes out of the side cannot slide along the top.
        var up = pocket.Openings.MaxBy(o => o.Normal.Z)!;
        var normal = up.Normal;
        var level = mesh.Positions[up.Rim[0]];
        var near = new List<Pocket.Opening>();
        var away = new List<Pocket.Opening>();
        foreach (var o in pocket.Openings)
        {
            if (Vector3.Dot(o.Normal, normal) > 0.999f && MathF.Abs(Vector3.Dot(mesh.Positions[o.Rim[0]] - level, normal)) < 0.02f) near.Add(o);
            else if (Vector3.Dot(o.Normal, normal) < -0.5f) away.Add(o);
            else
            {
                refusal = "That hole opens on more than one side - Edit hole takes one that goes straight in";
                return null;
            }
        }

        var corner = RoundSurface.Joined(mesh).Corner;
        var positions = mesh.Positions;
        var kept = new List<Vector3>(mesh.Indices.Count);
        var walls = new List<Vector3>(pocket.Triangles.Count * 3);
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            int i = corner[mesh.Indices[t]], j = corner[mesh.Indices[t + 1]], k = corner[mesh.Indices[t + 2]];
            if (i == j || j == k || k == i) continue;
            if (pocket.Triangles.Contains(t)) walls.AddRange([positions[i], positions[k], positions[j]]);
            else kept.AddRange([positions[i], positions[j], positions[k]]);
        }

        // Which way it goes in: down its axis when it is a round or a straight-sided one, which may
        // be drilled at a slant, and otherwise straight into the face.
        var round = RoundSurface.Find(mesh, point, hintNormal) ?? RoundSurface.FindOpening(mesh, point, hintNormal);
        if (round is not { IsHole: true } || MathF.Abs(Vector3.Dot(round.Axis, normal)) < 0.5f) round = null;
        var inward = round is null ? -normal : Vector3.Dot(round.Axis, normal) > 0 ? -round.Axis : round.Axis;

        // The middle is where the axis comes out of a hole that is that one wall, and otherwise the
        // middle of the mouth.
        var rim = near.SelectMany(o => o.Rim).Select(i => positions[i]).ToList();
        if (round is not null && !CornersOf(round, corner).IsSupersetOf(pocket.Openings.SelectMany(o => o.Rim))) round = null;

        Vector3 centre;
        if (round is not null)
        {
            centre = round.Centre + inward * (Vector3.Dot(rim[0] - round.Centre, normal) / Vector3.Dot(inward, normal));
        }
        else
        {
            var (u, v) = FacePatch.PlaneAxes(normal);
            float Middle(Vector3 way) => (rim.Min(p => Vector3.Dot(p, way)) + rim.Max(p => Vector3.Dot(p, way))) / 2f;
            centre = u * Middle(u) + v * Middle(v) + normal * Vector3.Dot(rim[0], normal);
        }

        var mouths = new List<Lid>();
        var exits = new List<Lid>();
        foreach (var (openings, lids) in new[] { (near, mouths), (away, exits) })
            foreach (var o in openings)
            {
                var edge = o.Rim.Select(i => positions[i]).ToList();
                if (Close(edge, o.Normal) is not var (points, triangles))
                {
                    refusal = "That opening is too odd a shape to close";
                    return null;
                }

                lids.Add(new Lid(edge, points, triangles, edge.Average(p => Vector3.Dot(p - centre, inward))));
                foreach (int i in triangles) kept.Add(points[i]);
            }

        var filled = Joined(kept);
        if (!filled.CheckHealth().IsWatertight)
        {
            refusal = "That hole would not close cleanly - Repair the part first";
            return null;
        }

        return new HoleEdit(
            round is { IsRound: true } ? round : null, RegionOf(mesh, pocket), filled, walls, mouths, exits, centre, normal, inward);
    }

    private static HashSet<int> CornersOf(RoundSurface round, int[] corner)
    {
        var mesh = round.Patch.Mesh;
        return round.Patch.Triangles.SelectMany(t => new[] { t, t + 1, t + 2 }).Select(i => corner[mesh.Indices[i]]).ToHashSet();
    }

    /// <summary>
    /// A rim closed over. As a fan from the middle where that sees every side, and by clipping ears
    /// where it does not - a keyhole, an L: both use every corner of the rim, those along a straight
    /// side too, so what it is joined to has nothing left over.
    /// </summary>
    private static (List<Vector3> Points, List<int> Triangles)? Close(List<Vector3> rim, Vector3 normal)
    {
        int n = rim.Count;
        var middle = rim.Aggregate(Vector3.Zero, (s, p) => s + p) / n;
        if (Enumerable.Range(0, n).All(i => Vector3.Dot(Vector3.Cross(rim[i] - middle, rim[(i + 1) % n] - middle), normal) > 1e-7f))
            return ([.. rim, middle], Enumerable.Range(0, n).SelectMany(i => new[] { i, (i + 1) % n, n }).ToList());

        var u = Vector3.Normalize(MathF.Abs(normal.X) < 0.9f ? Vector3.Cross(Vector3.UnitX, normal) : Vector3.Cross(Vector3.UnitY, normal));
        var v = Vector3.Cross(normal, u);
        var flat = rim.Select(p => new Vector2(Vector3.Dot(p - middle, u), Vector3.Dot(p - middle, v))).ToList();
        var (points, triangles) = Polygon2.Triangulate(flat, []);

        // Handed back in the order given, unless it was turned round - which a rim read right never is.
        return triangles.Count == (n - 2) * 3 && points.SequenceEqual(flat) ? (rim, triangles) : null;
    }

    /// <summary>
    /// The part with the hole gone, and the faces it opened from laid again: closed only, each kept a
    /// web of slivers round where the rim had been, some eight hundred triangles for a plain box.
    /// </summary>
    public Mesh Removed()
    {
        var mesh = filled;
        foreach (var lid in mouths.Concat(exits))
        {
            Vector3 a = lid.Points[lid.Triangles[0]], b = lid.Points[lid.Triangles[1]], c = lid.Points[lid.Triangles[2]];
            if (FacePatch.Find(mesh, (a + b + c) / 3f, Vector3.Normalize(Vector3.Cross(b - a, c - a))) is not { } patch) continue;

            var laid = FaceRebuild.Rebuild(mesh, patch.Triangles);
            if (laid.Refusal is null && laid.Changed && laid.Mesh.CheckHealth().IsWatertight) mesh = laid.Mesh;
        }

        return mesh;
    }

    /// <summary>
    /// The part with the hole moved along its face, and its diameter changed where it has one.
    /// Blocks for as long as one Subtract.
    /// </summary>
    public HoleEditResult Changed(Vector2 by, float? diameter = null, CancellationToken token = default)
    {
        float scale = 1f;
        if (diameter is { } wanted && IsRound)
        {
            if (!(wanted >= LeastDiameter)) return new HoleEditResult(null, $"A hole has to be at least {LeastDiameter} mm across");
            scale = wanted / Diameter;
        }

        var points = rim.Select(p => p * scale + by).ToList();
        var on = points.Select(OnFace).ToList();
        if (on.All(x => !x) && !OnFace(by)) return new HoleEditResult(null, "The hole is off the face there");

        // Past the edge of the face is a notch in the side, which is fair enough; into something
        // standing on the face is a cut under it, which nobody means.
        for (int i = 0; i < points.Count; i++)
            if (!on[i] && Crossings(filled, At(points[i], 0.05f), Normal).Count % 2 == 1)
                return new HoleEditResult(null, "The hole runs into a raised part of the model there");

        // How far down it is out of the material: the part may be thicker or thinner there, and a
        // hole that went through has to go on going through, without reaching for whatever stands
        // past the far side.
        float reach = 0;
        foreach (var p in points.Where((_, i) => on[i]).Append(by))
        {
            var hits = Crossings(filled, At(p) + inward * 0.01f, inward);
            if (hits.Count > 0) reach = MathF.Max(reach, hits.Min() + 0.01f);
        }

        var shift = U * by.X + V * by.Y;
        Vector3 Put(Vector3 p)
        {
            var off = p - Centre;
            var along = inward * Vector3.Dot(off, inward);
            return Centre + along + (off - along) * scale + shift;
        }

        // The rims are carried on out as they are, by a wall of their own. Moving their corners out
        // instead stretched the cone of a countersink, which then came out narrow at the face.
        void CarryOut(List<Vector3> soup, Lid lid, Vector3 way)
        {
            for (int i = 0; i < lid.Rim.Count; i++)
            {
                Vector3 a = Put(lid.Rim[i]), b = Put(lid.Rim[(i + 1) % lid.Rim.Count]);
                soup.AddRange([a, b, b + way, a, b + way, a + way]);
            }

            foreach (int i in lid.Triangles) soup.Add(Put(lid.Points[i]) + way);
        }

        var cutter = walls.Select(Put).ToList();
        foreach (var lid in mouths) CarryOut(cutter, lid, -inward * Overshoot);
        foreach (var lid in exits) CarryOut(cutter, lid, inward * (MathF.Max(0f, reach - lid.Down) + Overshoot));

        var tool = Joined(cutter);
        if (IsThrough && reach > 0 && reach < Depth - 0.01f)
        {
            // Thinner there than the hole is deep: cut off just past the far side.
            if (ManifoldCsg.Subtract(tool, Beyond(tool, reach + Overshoot), token) is not { TriangleCount: > 0 } shorter)
                return new HoleEditResult(null, "The hole would not cut cleanly there");
            tool = shorter;
        }

        var cut = ManifoldCsg.Subtract(filled, tool, token);
        if (cut is null || cut.TriangleCount == 0 || !cut.CheckHealth().IsWatertight)
            return new HoleEditResult(null, "The hole would not cut cleanly there");

        return new HoleEditResult(cut,
            on.Any(x => !x) ? "it runs over the edge of the face"
            : !IsThrough && reach > 0 && reach < Depth - 0.01f ? "the part is thinner there, so it now comes out the other side"
            : null);
    }

    /// <summary>A block holding everything of a mesh that is further in than a depth.</summary>
    private Mesh Beyond(Mesh tool, float depth)
    {
        var (u, v) = FacePatch.PlaneAxes(inward);
        float across = tool.Positions.Max(p => Vector3.Distance(p, Centre)) + 1f;
        var box = Primitives.Box(across * 2, across * 2, across * 2);
        return new Mesh(box.Positions.Select(p => Centre + u * p.X + v * p.Y + inward * (p.Z + depth + across)), box.Indices);
    }

    /// <summary>A thin slab over where the mouth would be, so it can be seen before it is cut.</summary>
    public Mesh Marker(Vector2 by, float scale)
    {
        var positions = new List<Vector3>();
        var indices = new List<int>();
        foreach (var lid in mouths)
        {
            int first = positions.Count, n = lid.Points.Count, around = lid.Rim.Count;
            var flat = lid.Points.Select(p => Uv(p) * scale + by).ToList();
            positions.AddRange(flat.Select(p => At(p, 0.05f)));
            positions.AddRange(flat.Select(p => At(p, 0.09f)));

            for (int i = 0; i < around; i++)
            {
                int j = (i + 1) % around;
                indices.AddRange([first + i, first + j, first + j + n, first + i, first + j + n, first + i + n]);
            }

            for (int i = 0; i < lid.Triangles.Count; i += 3)
            {
                int a = first + lid.Triangles[i], b = first + lid.Triangles[i + 1], c = first + lid.Triangles[i + 2];
                indices.AddRange([a + n, b + n, c + n, a, c, b]);
            }
        }

        return new Mesh(positions, indices);
    }

    private bool OnFace(Vector2 p)
    {
        static float Side(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

        const float slack = 1e-4f;
        foreach (var (a, b, c) in face)
        {
            float x = Side(a, b, p), y = Side(b, c, p), z = Side(c, a, p);
            if ((x >= -slack && y >= -slack && z >= -slack) || (x <= slack && y <= slack && z <= slack)) return true;
        }

        return false;
    }

    /// <summary>The face the hole opens from, with the hole closed up: where the mouth may go.</summary>
    private List<(Vector2, Vector2, Vector2)> FaceRound()
    {
        var normals = FacePatch.TriangleNormals(filled);
        var found = new List<(Vector2, Vector2, Vector2)>();
        for (int t = 0; t < filled.Indices.Count; t += 3)
        {
            if (Vector3.Dot(normals[t / 3], Normal) < 0.9995f) continue;

            var a = filled.Positions[filled.Indices[t]];
            var b = filled.Positions[filled.Indices[t + 1]];
            var c = filled.Positions[filled.Indices[t + 2]];
            if (MathF.Abs(Vector3.Dot((a + b + c) / 3f - Centre, Normal)) < 0.02f) found.Add((Uv(a), Uv(b), Uv(c)));
        }

        return found;
    }

    /// <summary>Where a line from a point crosses the surface, as distances along it.</summary>
    private static List<float> Crossings(Mesh mesh, Vector3 from, Vector3 direction)
    {
        var hits = new List<float>();
        for (int t = 0; t < mesh.Indices.Count; t += 3)
        {
            var a = mesh.Positions[mesh.Indices[t]];
            var ab = mesh.Positions[mesh.Indices[t + 1]] - a;
            var ac = mesh.Positions[mesh.Indices[t + 2]] - a;
            var p = Vector3.Cross(direction, ac);
            float det = Vector3.Dot(ab, p);
            if (MathF.Abs(det) < 1e-9f) continue;

            var s = from - a;
            float u = Vector3.Dot(s, p) / det;
            if (u < 0 || u > 1) continue;
            var q = Vector3.Cross(s, ab);
            float v = Vector3.Dot(direction, q) / det;
            if (v < 0 || u + v > 1) continue;

            // Two triangles sharing the edge it went through are one crossing, not two.
            float at = Vector3.Dot(ac, q) / det;
            if (at > 0 && !hits.Any(h => MathF.Abs(h - at) < 1e-3f)) hits.Add(at);
        }

        return hits;
    }

    /// <summary>Loose triangles as a mesh, their corners joined where they are the same point.</summary>
    private static Mesh Joined(List<Vector3> soup)
    {
        var index = new Dictionary<Vector3, int>();
        var positions = new List<Vector3>();
        var indices = new List<int>(soup.Count);
        foreach (var p in soup)
        {
            if (!index.TryGetValue(p, out int at))
            {
                index[p] = at = positions.Count;
                positions.Add(p);
            }

            indices.Add(at);
        }

        return new Mesh(positions, indices);
    }
}
