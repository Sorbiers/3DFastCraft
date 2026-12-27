using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>
/// The faces a printer cannot lay plastic on without support: those facing down more steeply than
/// an angle from upright, anywhere but flat on the bed.
///
/// The angle is measured the way slicers measure it. A wall is nought, a ceiling ninety, and a
/// printer bridges or droops somewhere past forty-five; a face tilted by some angle from upright
/// has a normal pointing that far below level, so its Z is minus the sine of the angle. A face
/// flat on the bed faces straight down too, and is the best-supported face there is, so faces
/// touching the bed are left out.
/// </summary>
public static class Overhangs
{
    public const float DefaultAngle = 45f;

    /// <summary>How near the bed a face may be and still count as standing on it.</summary>
    internal const float OnTheBed = 0.05f;

    /// <summary>
    /// The shortest bridge worth telling of: about the width of one printed line. A carved model has slivers
    /// of level faces narrower than that all over, and "54 bridges, the longest 0 mm" was said of one.
    /// </summary>
    public const float LeastBridge = 0.4f;

    /// <summary>Whether a world-space triangle overhangs past the angle.</summary>
    public static bool IsOverhang(Vector3 a, Vector3 b, Vector3 c, float angleDegrees, float bedZ = 0f)
    {
        var normal = Vector3.Cross(b - a, c - a);
        float length = normal.Length();
        if (length < 1e-12f) return false;

        float limit = MathF.Sin(Math.Clamp(angleDegrees, 0f, 89.9f) * MathF.PI / 180f);
        if (normal.Z / length >= -limit) return false;

        return MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) > bedZ + OnTheBed;
    }

    /// <summary>
    /// The overhanging faces of a world-space mesh, lifted a hair off the surface along their own
    /// normals so they can be drawn over it.
    /// </summary>
    public static Mesh Faces(Mesh world, float angleDegrees, float bedZ = 0f, float lift = 0.03f)
    {
        var faces = new Mesh();
        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            var a = world.Positions[world.Indices[t]];
            var b = world.Positions[world.Indices[t + 1]];
            var c = world.Positions[world.Indices[t + 2]];
            if (!IsOverhang(a, b, c, angleDegrees, bedZ)) continue;

            var up = Vector3.Normalize(Vector3.Cross(b - a, c - a)) * lift;
            faces.AddTriangle(a + up, b + up, c + up);
        }

        return faces;
    }

    /// <summary>
    /// The overhanging faces with the bridges among them told apart: those of at most
    /// <paramref name="bridge"/> millimetres print as they are, and are left out of what wants support.
    /// </summary>
    /// <param name="line">
    /// How wide a line the printer lays, to leave out the small overhangs it prints as they are too,
    /// as a slicer does; nought to leave them in.
    /// </param>
    /// <param name="resting">Triangles that lie on another part, which holds them as the bed would: see <see cref="Resting"/>.</param>
    public static Leaning Sorted(Mesh world, float angleDegrees, float bridge, float bedZ = 0f, float lift = 0.03f, CancellationToken token = default, float line = 0f,
        IReadOnlySet<int>? resting = null)
    {
        var found = bridge > 0 ? Bridges.Find(world, bedZ, token) : [];
        if (resting is { Count: > 0 }) found = found.Where(b => !b.Triangles.All(resting.Contains)).ToList();
        var spared = found.Where(b => b.Span <= bridge + 1e-3f).SelectMany(b => b.Triangles).ToHashSet();
        Mesh bridged = new(), faces = new();

        var minor = new HashSet<int>();
        int small = 0;
        if (line > 0)
        {
            var leans = new bool[world.Indices.Count / 3];
            // The bridges too: the level facet at the crown of a round hole is one by itself, and left out
            // it cut the arch in two halves that lean on nothing.
            for (int t = 0; t < leans.Length; t++)
                leans[t] = resting?.Contains(t) != true && IsOverhang(world.Positions[world.Indices[3 * t]], world.Positions[world.Indices[3 * t + 1]], world.Positions[world.Indices[3 * t + 2]], angleDegrees, bedZ);
            foreach (var patch in SmallOverhangs.Find(world, leans, line, bridge, token))
            {
                // Nothing but a bridge, and told of as one.
                if (patch.All(spared.Contains)) continue;
                small++;
                minor.UnionWith(patch);
            }
        }

        double area = 0;
        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            Vector3 a = world.Positions[world.Indices[t]], b = world.Positions[world.Indices[t + 1]], c = world.Positions[world.Indices[t + 2]];
            if (minor.Contains(t / 3) || resting?.Contains(t / 3) == true || !IsOverhang(a, b, c, angleDegrees, bedZ)) continue;

            var normal = Vector3.Cross(b - a, c - a);
            var up = Vector3.Normalize(normal) * lift;
            bool crosses = spared.Contains(t / 3);
            if (!crosses) area += normal.Length() / 2.0;
            (crosses ? bridged : faces).AddTriangle(a + up, b + up, c + up);
        }

        return new(faces, bridged, area,
            found.Where(b => b.Span >= LeastBridge - 1e-3f && b.Span <= bridge + 1e-3f && !b.Triangles.All(minor.Contains)).Select(b => b.Span).ToList(), found.Where(b => b.Span > bridge + 1e-3f && !b.Triangles.All(minor.Contains)).Select(b => b.Span).ToList(), small);
    }

    /// <summary>Each part's overhangs, with the others there: what lies on one of them wants no support.</summary>
    /// <param name="parts">In world space, and whether each is closed, since only a closed one has an inside to lie on.</param>
    public static List<Leaning> Sorted(IReadOnlyList<(Mesh World, bool Closed)> parts, float angleDegrees, float bridge, float line = 0f, CancellationToken token = default)
    {
        var boxes = parts.Select(p => p.World.ComputeBounds()).ToList();
        var solids = parts.Select(p => new Lazy<SolidLookup>(() => new SolidLookup(p.World))).ToList();
        return parts.Select((part, i) =>
        {
            token.ThrowIfCancellationRequested();
            var under = Enumerable.Range(0, parts.Count).Where(j => j != i && parts[j].Closed && MayRest(boxes[i], boxes[j])).Select(j => solids[j].Value).ToList();
            return Sorted(part.World, angleDegrees, bridge, token: token, line: line, resting: Resting(part.World, under, angleDegrees));
        }).ToList();
    }

    /// <summary>How far under a face another part may be and still hold it. Well under a layer.</summary>
    private const float Contact = 0.06f;

    /// <summary>Whether two boxes are near enough for something in the first to lie on the second.</summary>
    public static bool MayRest(Bounds part, Bounds under) =>
        !part.IsEmpty && !under.IsEmpty
        && part.Min.X <= under.Max.X && under.Min.X <= part.Max.X && part.Min.Y <= under.Max.Y && under.Min.Y <= part.Max.Y
        && part.Min.Z <= under.Max.Z + Contact && under.Min.Z <= part.Max.Z;

    /// <summary>
    /// The triangles of a part that lean, and lie on or in another part wherever they are. Letters kept as a
    /// part of their own lie on the plaque they were raised from, and each was said to want support.
    ///
    /// All of a triangle or none of it: a lid lies on the rim of its box and hangs over the rest, and what
    /// hangs is still to be told of.
    /// </summary>
    public static HashSet<int>? Resting(Mesh world, IReadOnlyList<SolidLookup> under, float angleDegrees, float bedZ = 0f)
    {
        if (under.Count == 0) return null;

        var resting = new HashSet<int>();
        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            Vector3 a = world.Positions[world.Indices[t]], b = world.Positions[world.Indices[t + 1]], c = world.Positions[world.Indices[t + 2]];
            if (IsOverhang(a, b, c, angleDegrees, bedZ) && Held(a, b, c, under)) resting.Add(t / 3);
        }
        return resting;
    }

    private static bool Held(Vector3 a, Vector3 b, Vector3 c, IReadOnlyList<SolidLookup> under)
    {
        // Just in from the corners, which lie on the very edge of what holds them as often as not.
        var middle = (a + b + c) / 3f;
        if (!At(middle) || !At(Vector3.Lerp(a, middle, 0.02f)) || !At(Vector3.Lerp(b, middle, 0.02f)) || !At(Vector3.Lerp(c, middle, 0.02f))) return false;

        float longest = MathF.Max((b - a).Length(), MathF.Max((c - b).Length(), (a - c).Length()));
        int n = Math.Clamp((int)MathF.Ceiling(longest), 1, 40);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n - i; j++)
                if (!At(a + (b - a) * ((i + 1 / 3f) / n) + (c - a) * ((j + 1 / 3f) / n))) return false;
        return true;

        bool At(Vector3 p)
        {
            p.Z -= Contact;
            foreach (var solid in under) if (solid.Contains(p)) return true;
            return false;
        }
    }

    /// <summary>
    /// How much would overhang if the part were stood with <paramref name="down"/> against the
    /// bed, in square millimetres, without turning it first.
    ///
    /// Best face down asks this of every face a part can rest on, and turning a fifty-thousand
    /// triangle mesh sixty times over to ask costs far more than the answers are worth. Which way
    /// a triangle faces relative to a direction is the same question whichever way round the part
    /// is held, so the direction moves instead of the model.
    ///
    /// <paramref name="down"/> is the face's own outward normal: stand the part on that face and
    /// it is what points at the bed.
    /// </summary>
    public static double AreaFacing(Mesh world, Vector3 down, float angleDegrees)
    {
        if (down.LengthSquared() < 1e-12f) return 0;

        var floorward = Vector3.Normalize(down);
        var up = -floorward;

        float lowest = float.MaxValue;
        foreach (var corner in world.Positions) lowest = MathF.Min(lowest, Vector3.Dot(corner, up));

        float limit = MathF.Sin(Math.Clamp(angleDegrees, 0f, 89.9f) * MathF.PI / 180f);
        double area = 0;

        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            var a = world.Positions[world.Indices[t]];
            var b = world.Positions[world.Indices[t + 1]];
            var c = world.Positions[world.Indices[t + 2]];

            var normal = Vector3.Cross(b - a, c - a);
            float length = normal.Length();
            if (length < 1e-12f) continue;

            if (Vector3.Dot(normal, floorward) / length <= limit) continue;

            float tallest = MathF.Max(Vector3.Dot(a, up), MathF.Max(Vector3.Dot(b, up), Vector3.Dot(c, up)));
            if (tallest <= lowest + OnTheBed) continue;

            area += length / 2.0;
        }

        return area;
    }

    /// <summary>How tall the part stands when laid with <paramref name="down"/> against the bed.</summary>
    public static float HeightFacing(Mesh world, Vector3 down)
    {
        if (world.Positions.Count == 0 || down.LengthSquared() < 1e-12f) return 0f;

        var up = -Vector3.Normalize(down);
        float lowest = float.MaxValue, highest = float.MinValue;
        foreach (var corner in world.Positions)
        {
            float along = Vector3.Dot(corner, up);
            lowest = MathF.Min(lowest, along);
            highest = MathF.Max(highest, along);
        }

        return highest - lowest;
    }

    /// <summary>How much of a world-space mesh overhangs, in square millimetres.</summary>
    public static double Area(Mesh world, float angleDegrees, float bedZ = 0f)
    {
        double area = 0;
        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            var a = world.Positions[world.Indices[t]];
            var b = world.Positions[world.Indices[t + 1]];
            var c = world.Positions[world.Indices[t + 2]];
            if (IsOverhang(a, b, c, angleDegrees, bedZ)) area += Vector3.Cross(b - a, c - a).Length() / 2.0;
        }

        return area;
    }
}
