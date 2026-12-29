using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Scenery;

public enum FootKind
{
    [ShownAs("Round foot")] Round,
    [ShownAs("Spike")] Spike,
    [ShownAs("None")] None
}

/// <summary>
/// What a pole and a sign have in common: they are drawn lying on their backs, along Y with the ground at nought,
/// since a rod two millimetres thick printed standing up snaps between its layers; and they are stood up again in a
/// foot of their own, or on a spike for foam.
/// </summary>
internal static class Standing
{
    /// <summary>The least left round the hole in a foot.</summary>
    private const float Round = 1.2f;

    /// <summary>From lying to upright: along Y becomes up, and what lay uppermost looks to the front.</summary>
    private static readonly Matrix4x4 Up = Matrix4x4.CreateRotationX(MathF.PI / 2f);

    /// <summary>A loft made standing on Z laid down along Y, what was to the front of it now underneath.</summary>
    public static Mesh Laid(Mesh upright) =>
        MeshTransform.Transformed(upright, new Matrix4x4(-1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1));

    public static string? Problem(FootKind foot, float size, float wide, float thick, float fit)
    {
        float least = 2f * (MathF.Sqrt(wide * wide + thick * thick) / 2f + fit + Round);
        return foot == FootKind.Round && size < least ? $"The foot is too small for what stands in it: at least {least:0.#} mm." : null;
    }

    /// <summary>A spike below the ground, for scenery made of foam.</summary>
    public static Mesh Spike(float wide, float thick, float length) =>
        Shapes.Prism([new(-wide * 0.3f, -length), new(wide * 0.3f, -length), new(wide / 2f, 0), new(wide / 2f, 0.4f), new(-wide / 2f, 0.4f), new(-wide / 2f, 0)], 0, thick);

    /// <param name="parts">Lying, all in the one place: a sign and what is raised on it.</param>
    /// <param name="hole">The end that goes in the foot, about its own middle.</param>
    /// <param name="thick">How thick that end is as it lies.</param>
    public static List<GeneratedPart> Set(IReadOnlyList<GeneratedPart> parts, FootKind foot, float size, float footThick, IReadOnlyList<Vector2> hole, float thick, float spike)
    {
        var upright = Up * Matrix4x4.CreateTranslation(0, thick / 2f, foot == FootKind.Spike ? spike : 0f);
        var reach = parts.Select(p => p.Mesh.ComputeBounds()).Aggregate((a, b) => a.Union(b));
        float across = foot == FootKind.Round ? size + 5f : 0f;

        // In a row, the foot to the right of what stands in it, the lot about the middle of the plate.
        var shift = new Vector3(-(reach.Min.X + reach.Max.X + across) / 2f, -reach.Center.Y, 0);
        var back = Matrix4x4.CreateTranslation(-shift);
        var laid = parts.Select(p => p with
        {
            Mesh = Shapes.Moved(p.Mesh, shift.X, shift.Y, 0),
            Assembled = back * upright,
            Pivot = new Vector3(shift.X, shift.Y, 0)
        }).ToList();

        if (foot != FootKind.Round) return laid;

        var disc = Shapes.Loft([(0f, Shapes.Circle(size / 2f)), (footThick * 0.6f, Shapes.Circle(size / 2f)), (footThick, Shapes.Circle(size / 2f - MathF.Min(0.4f * footThick, 0.1f * size), sides: Shapes.Sides(size / 2f)))]);
        var place = new Vector3(reach.Max.X + 5f + size / 2f + shift.X, 0, 0);
        laid.Add(new GeneratedPart("Foot", Shapes.Moved(Shapes.Subtract(disc, Shapes.Prism(hole, -1f, footThick + 1f)), place.X, 0, 0),
            Matrix4x4.CreateTranslation(-place), Role: "foot", Pivot: place));
        return laid;
    }

    /// <summary>What it stands for at the scale the model is drawn to.</summary>
    public static IEnumerable<string> Real(float height, float modelScale)
    {
        if (modelScale > 1f) yield return $"{height * modelScale / 1000f:0.##} m high in reality, at 1:{modelScale:0.##}";
    }
}
