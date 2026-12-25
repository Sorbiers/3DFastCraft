using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Model;

/// <summary>One build plate of a project: what is on it, how much room that takes, and whether the printer has it.</summary>
/// <param name="Size">Of everything on it together.</param>
/// <param name="By">How far its parts are moved to lie on the plate: those after the first stand beside it on the screen.</param>
public sealed record PlateOverview(int Number, IReadOnlyList<SceneObject> Objects, Vector3 Size, Vector3 By, bool Fits)
{
    /// <summary>As Print check allows.</summary>
    private const float Slack = 0.01f;

    /// <summary>
    /// The plates in use, in order. Hidden parts are counted: showing one plate hides the others, and
    /// they would then be empty here.
    /// </summary>
    public static IReadOnlyList<PlateOverview> Of(IEnumerable<SceneObject> objects, Vector3 printer) =>
        objects.GroupBy(o => o.Plate).OrderBy(g => g.Key).Select(g =>
        {
            var on = g.ToList();
            var bounds = on.Select(o => o.WorldBounds).Aggregate(Bounds.Empty, (a, b) => a.Union(b));
            var size = bounds.IsEmpty ? Vector3.Zero : bounds.Size;
            bool fits = size.X <= printer.X + Slack && size.Y <= printer.Y + Slack && (bounds.IsEmpty || bounds.Max.Z <= printer.Z + Slack);
            return new PlateOverview(g.Key, on, size, Io.ExportComposer.OntoPlate(on, printer.X, printer.Y), fits);
        }).ToList();
}
