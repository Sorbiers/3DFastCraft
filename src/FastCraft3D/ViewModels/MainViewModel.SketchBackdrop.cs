using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Drawings;

namespace FastCraft3D.ViewModels;

/// <summary>
/// The parts on the plate seen from above, as lines under a sketch: something to draw by when what is
/// drawn has to fit what is there. Blueprint's own top view, so it is to scale and sharp at any zoom.
///
/// With Profile open they are the parts as it has cut them. From above that is how to get at a section
/// inside: the walls of a box at half its height, and not its lid.
/// </summary>
public sealed partial class MainViewModel
{
    private bool sketchOverParts;
    private IReadOnlyList<Line2>? sketchBackdrop;
    private CancellationTokenSource? sketchBackdropWork;

    /// <summary>Whether they are to show while sketching. Kept from one sketch to the next.</summary>
    public bool SketchOverParts
    {
        get => sketchOverParts;
        set
        {
            if (sketchOverParts == value) return;
            Set(ref sketchOverParts, value);
            Raise(nameof(SketchFaceSurface));
            DrawnFromAbove = DrawFromAbove();
        }
    }

    public bool HasPartsToSketchOver => Scene.Shown.Count > 0;

    /// <summary>The lines, in millimetres on the plate; null while there are none to show.</summary>
    public IReadOnlyList<Line2>? SketchBackdrop { get => sketchBackdrop; private set => Set(ref sketchBackdrop, value); }

    /// <summary>The last of them asked for, to be waited on.</summary>
    internal Task DrawnFromAbove { get; private set; } = Task.CompletedTask;

    /// <summary>With Profile's plane, which may be slid while sketching: its panel stays open beside the sketch's.</summary>
    private void WireSketchBackdrop() => PropertyChanged += (_, e) =>
    {
        if (!isSketchMode || !sketchOverParts) return;
        if (e.PropertyName is nameof(IsProfileOpen)
            || isProfile && e.PropertyName is nameof(SplitNormal) or nameof(SplitOffset) or nameof(ProfileKeep))
            DrawnFromAbove = DrawFromAbove(TimeSpan.FromMilliseconds(150));
    };

    /// <summary>Works the lines out away from the window - a second or more for a scan - or takes them away.</summary>
    /// <param name="after">How long to wait first: a plane being dragged asks many times a second, and only the last is worth drawing.</param>
    private async Task DrawFromAbove(TimeSpan after = default)
    {
        sketchBackdropWork?.Cancel();
        sketchBackdropWork = null;
        Raise(nameof(HasPartsToSketchOver));
        if (!isSketchMode || !sketchOverParts || Scene.Shown.Count == 0)
        {
            SketchBackdrop = null;
            return;
        }

        var work = sketchBackdropWork = new CancellationTokenSource();
        var parts = Scene.Shown.Select(o => o.ToWorldMesh()).ToList();
        // Open is enough: the view itself is drawn whole for a tool, a sketch among them.
        (Vector3 Normal, float Offset)? stays = isProfile ? ProfileStays : null;
        try
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, work.Token);
            var seen = await Task.Run(() =>
            {
                if (stays is var (normal, offset)) parts = parts.ConvertAll(p => PlaneClip.Keep(p, Matrix4x4.Identity, normal, offset));
                return ViewDrawing.Build(parts, DrawingView.Top, token: work.Token);
            }, work.Token);
            if (!work.IsCancellationRequested) SketchBackdrop = seen.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Something to draw by, not the drawing: the sketch goes on without it.
            Status = $"The parts could not be drawn from above: {ex.Message}";
        }
    }
}
