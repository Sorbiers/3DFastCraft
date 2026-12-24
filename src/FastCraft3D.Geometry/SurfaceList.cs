using System.Numerics;

namespace FastCraft3D.Geometry;

/// <param name="Middle">The middle of the box round it, which for a face with a hole in it may be in the hole.</param>
/// <param name="On">A point that is on it: the middle where it can be.</param>
/// <param name="Size">How far it reaches along the face, level first.</param>
public sealed record FlatFace(Vector3 Middle, Vector3 On, Vector3 Normal, Vector2 Size, float Area);

/// <param name="IsHole">Whether it faces its axis: a hole through something round, which opens on no flat face.</param>
/// <param name="On">A point on it, and <paramref name="Normal"/> the way it looks there.</param>
public sealed record RoundFace(Vector3 Middle, Vector3 Axis, float Diameter, float Length, bool IsHole, Vector3 On, Vector3 Normal);

/// <param name="Centre">The middle of it where it opens, on the face.</param>
/// <param name="Normal">The way the face it opens from looks: out of the hole.</param>
/// <param name="Diameter">Across it where it opens; nought when that is not round.</param>
/// <param name="Bore">The narrowest straight part of a round one that is wider at the face - countersunk, counterbored; nought when it is as wide all the way.</param>
/// <param name="On">A point on its wall, and <paramref name="OnNormal"/> the way the wall looks there.</param>
public sealed record FoundHole(Vector3 Centre, Vector3 Normal, float Diameter, float Bore, Vector2 Size, float Depth, bool IsThrough, Vector3 On, Vector3 OnNormal);

/// <summary>
/// What a part has on it - its flat faces, its round ones and its holes, with where each is - for
/// somebody who cannot see it and has to say which they mean by its coordinates.
/// </summary>
public sealed class SurfaceList
{
    /// <summary>How little two facets may turn from each other and still be thought of as one curve.</summary>
    private const float GentleDegrees = 31f;

    /// <summary>Biggest first.</summary>
    public required IReadOnlyList<FlatFace> Faces { get; init; }
    public required IReadOnlyList<RoundFace> Rounds { get; init; }

    /// <summary>Those that open on a flat face, pockets and trays among them, the biggest first.</summary>
    public required IReadOnlyList<FoundHole> Holes { get; init; }

    /// <summary>Whether there was more cut into it than was looked at: engraving, a texture.</summary>
    public required bool More { get; init; }

    public static SurfaceList Of(Mesh mesh)
    {
        if (mesh.TriangleCount == 0) return new SurfaceList { Faces = [], Rounds = [], Holes = [], More = false };

        // Each place looked into may cost a walk over the whole part, so a dense one gets fewer.
        var (patches, pockets, more) = Pocket.All(mesh, Math.Clamp(20_000_000 / mesh.TriangleCount, 10, 200));

        var area = patches.ToDictionary(p => p, p => p.Triangles.Sum(t => AreaOf(mesh, t)), (IEqualityComparer<Pocket.Patch>)ReferenceEqualityComparer.Instance);
        var curved = Curved(mesh, patches, area);

        var inHole = pockets.SelectMany(p => p.Triangles).ToHashSet();
        return new SurfaceList
        {
            Faces = patches.Where(p => !curved.Contains(p)).OrderByDescending(p => area[p]).Select(p => Flat(mesh, p, area[p])).ToList(),
            Rounds = Round(mesh, curved.Where(p => !inHole.Contains(p.Triangles[0])).OrderByDescending(p => area[p])),
            Holes = pockets.Select(p => Hole(mesh, p)).OrderByDescending(h => h.Size.X * h.Size.Y).ToList(),
            More = more,
        };
    }

    private static Vector3 At(Mesh mesh, int index) => mesh.Positions[mesh.Indices[index]];

    private static float AreaOf(Mesh mesh, int t) => Vector3.Cross(At(mesh, t + 1) - At(mesh, t), At(mesh, t + 2) - At(mesh, t)).Length() / 2f;

    private static Vector3 MiddleOf(Mesh mesh, int t) => (At(mesh, t) + At(mesh, t + 1) + At(mesh, t + 2)) / 3f;

    /// <summary>
    /// The facets of something round, which nobody would call faces. A facet goes gently on into
    /// another about its own size or bigger on two sides; the flat side of a box with rounded edges
    /// goes gently on too, but only into strips, and a shallow roof's slope on one side only.
    /// </summary>
    private static HashSet<Pocket.Patch> Curved(Mesh mesh, List<Pocket.Patch> patches, Dictionary<Pocket.Patch, float> area)
    {
        var (corner, edges, _) = RoundSurface.Joined(mesh);
        var owner = new Dictionary<int, Pocket.Patch>();
        foreach (var p in patches)
            foreach (int t in p.Triangles) owner[t] = p;

        float gentle = MathF.Cos(GentleDegrees * MathF.PI / 180f);
        var curved = new HashSet<Pocket.Patch>(ReferenceEqualityComparer.Instance);
        var beside = new HashSet<Pocket.Patch>(ReferenceEqualityComparer.Instance);
        foreach (var p in patches)
        {
            beside.Clear();
            foreach (int t in p.Triangles)
                for (int k = 0; k < 3; k++)
                {
                    int a = corner[mesh.Indices[t + k]], b = corner[mesh.Indices[t + (k + 1) % 3]];
                    if (!edges.TryGetValue(a < b ? (a, b) : (b, a), out var sharing)) continue;
                    foreach (int u in sharing)
                        if (owner.TryGetValue(u, out var q) && !ReferenceEquals(p, q) && Vector3.Dot(p.Normal, q.Normal) > gentle && area[q] >= area[p] / 3f)
                            beside.Add(q);
                }
            if (beside.Count >= 2) curved.Add(p);
        }
        return curved;
    }

    private static FlatFace Flat(Mesh mesh, Pocket.Patch patch, float area)
    {
        var (u, v) = FacePatch.PlaneAxes(patch.Normal);
        var origin = At(mesh, patch.Triangles[0]);
        var (low, high) = Reach(patch.Triangles.SelectMany(t => new[] { At(mesh, t), At(mesh, t + 1), At(mesh, t + 2) }), origin, u, v);
        var middle = origin + u * (low.X + high.X) / 2f + v * (low.Y + high.Y) / 2f;

        var on = patch.Triangles.Any(t => Inside(mesh, t, middle, patch.Normal)) ? middle
            : MiddleOf(mesh, patch.Triangles.MaxBy(t => AreaOf(mesh, t)));
        return new FlatFace(middle, on, patch.Normal, high - low, area);
    }

    private static (Vector2 Low, Vector2 High) Reach(IEnumerable<Vector3> points, Vector3 origin, Vector3 u, Vector3 v)
    {
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var p in points)
        {
            var at = new Vector2(Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
            low = Vector2.Min(low, at);
            high = Vector2.Max(high, at);
        }
        return (low, high);
    }

    private static bool Inside(Mesh mesh, int t, Vector3 p, Vector3 normal)
    {
        for (int k = 0; k < 3; k++)
        {
            Vector3 a = At(mesh, t + k), b = At(mesh, t + (k + 1) % 3);
            if (Vector3.Dot(Vector3.Cross(b - a, p - a), normal) < -1e-4f) return false;
        }
        return true;
    }

    /// <summary>The round ones that go most of the way round: a pin, a barrel, a hole across a rod. Not a rounded edge.</summary>
    private static List<RoundFace> Round(Mesh mesh, IEnumerable<Pocket.Patch> facets)
    {
        const int mostTries = 40;
        var normals = RoundSurface.Joined(mesh).Normals;
        var found = new List<RoundFace>();
        var taken = new HashSet<int>();
        int tries = 0;

        foreach (var facet in facets)
        {
            int seed = facet.Triangles.MaxBy(t => AreaOf(mesh, t));
            if (taken.Contains(seed)) continue;
            // A ball is all facets and never comes to anything.
            if (tries++ >= mostTries) break;

            Vector3 on = MiddleOf(mesh, seed), normal = normals[seed / 3];
            if (RoundSurface.Find(mesh, on, normal) is not { } round) continue;
            taken.UnionWith(round.Patch.Triangles);

            var (u, v) = FacePatch.PlaneAxes(round.Axis);
            int ways = round.Patch.Triangles
                .Select(t => (int)MathF.Floor((MathF.Atan2(Vector3.Dot(normals[t / 3], v), Vector3.Dot(normals[t / 3], u)) + MathF.PI) / MathF.Tau * 12f))
                .Distinct().Count();
            // Nearer to round than a click has to be: the whole way about a box with rounded corners is
            // within a tenth of a circle, and was listed as a barrel.
            bool isTrue = round.Patch.Triangles.All(t => Enumerable.Range(0, 3).All(k =>
            {
                var off = At(mesh, t + k) - round.Centre;
                return MathF.Abs((off - round.Axis * Vector3.Dot(off, round.Axis)).Length() - round.Radius) <= round.Radius * 0.03f + 0.02f;
            }));
            if (isTrue && ways >= 8) found.Add(new RoundFace(round.Centre, round.Axis, round.Diameter, round.Length, round.IsHole, on, normal));
        }
        return found;
    }

    private static FoundHole Hole(Mesh mesh, Pocket pocket)
    {
        // Seen from the end that looks up more, as Edit hole takes it.
        var mouth = pocket.Openings.MaxBy(o => o.Normal.Z)!;
        var normal = mouth.Normal;
        var rim = mouth.Rim.Select(c => mesh.Positions[c]).ToList();
        var (u, v) = FacePatch.PlaneAxes(normal);
        var (low, high) = Reach(rim, rim[0], u, v);
        var centre = rim[0] + u * (low.X + high.X) / 2f + v * (low.Y + high.Y) / 2f;

        float depth = pocket.Triangles.Max(t => Enumerable.Range(0, 3).Max(k => Vector3.Dot(centre - At(mesh, t + k), normal)));

        float nearest = rim.Min(p => Vector3.Distance(p, centre)), furthest = rim.Max(p => Vector3.Distance(p, centre));
        bool round = rim.Count > 8 && furthest - nearest <= 0.02f * furthest + 0.01f;

        var normals = RoundSurface.Joined(mesh).Normals;
        var walls = pocket.Triangles.Where(t => normals[t / 3] != Vector3.Zero && MathF.Abs(Vector3.Dot(normals[t / 3], normal)) < 0.2f).ToList();
        float bore = 0;
        if (round && walls.Count > 0)
        {
            float least = walls.Min(t => Enumerable.Range(0, 3).Min(k =>
            {
                var off = At(mesh, t + k) - centre;
                return (off - normal * Vector3.Dot(off, normal)).Length();
            }));
            if (least < furthest * 0.97f) bore = 2f * least;
        }

        int wall = (walls.Count > 0 ? walls : [.. pocket.Triangles]).MaxBy(t => AreaOf(mesh, t));
        return new FoundHole(centre, normal, round ? 2f * furthest : 0f, bore, high - low, depth,
            pocket.Openings.Any(o => Vector3.Dot(o.Normal, normal) < -0.5f), MiddleOf(mesh, wall), normals[wall / 3]);
    }
}
