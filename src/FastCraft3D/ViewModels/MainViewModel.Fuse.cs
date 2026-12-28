using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Fuse: the selection made one closed solid by its winding number. See <see cref="WindingMerge"/>.
/// A tool of its own beside Merge rather than what Merge does when it fails: it always costs
/// detail, so it should never happen without someone choosing it. Repair offers it, for the same
/// reason, rather than falling back on it.
/// </summary>
public partial class MainViewModel
{
    private ICommand? fuse;

    public ICommand FuseCommand => fuse ??= Track(AsyncRelayCommand.Simple(
        () => Fuse(Scene.Selection.Where(o => !o.IsLocked).ToList(), separately: false),
        () => Scene.Selection.Any(o => !o.IsLocked)));

    /// <summary>
    /// Fuses <paramref name="targets"/>: into one solid, or each on its own when
    /// <paramref name="separately"/> - as Repair asks, for objects that are separate things and
    /// only happen to be broken at the same time.
    /// </summary>
    private async Task Fuse(List<SceneObject> targets, bool separately)
    {
        if (targets.Count == 0 || IsBusy) return;

        var dialog = new FuseDialog(targets);
        if (dialog.ShowDialog() != true || dialog.Result is not { } resolution) return;

        var token = StartWork(targets.Count == 1 ? $"Fusing {targets[0].Name}" : $"Fusing {targets.Count} objects");
        try
        {
            var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
            var groups = separately ? meshes.Select(m => (IReadOnlyList<Mesh>)new List<Mesh> { m }).ToList() : new List<IReadOnlyList<Mesh>> { meshes };
            var made = await Task.Run(() => groups.Select(g => WindingMerge.Union(g, resolution, token, Progress)).ToList());

            var replaced = new List<SceneObject>();
            var produced = new List<SceneObject>();
            for (int i = 0; i < made.Count; i++)
            {
                if (made[i] is not { } result) continue;
                var from = separately ? new List<SceneObject> { targets[i] } : targets;
                replaced.AddRange(from);
                produced.Add(new SceneObject(from.Count == 1 ? from[0].Name : Scene.UniqueName("Fuse"), result.Mesh)
                {
                    Colour = from[0].Colour
                }.Centred());
            }

            if (produced.Count == 0)
            {
                Status = "Fuse could not close the result - nothing was changed. Try more detail.";
                return;
            }

            Undo.Execute(new ReplaceObjectsCommand("Fuse", replaced, produced));
            RefreshSelection();

            if (produced.Count == 1 && made.Count == 1)
            {
                var one = made[0]!;
                Status = $"Fused at {one.VoxelMm:0.###} mm: closed, {one.Mesh.TriangleCount:N0} triangles. "
                         + $"The outside is within {one.TypicalMm:0.##} mm of the parts, {one.FurthestMm:0.##} mm at worst.";
            }
            else
            {
                int failed = made.Count(m => m is null);
                Status = $"Fused {produced.Count} object(s), each closed"
                         + (failed > 0 ? $"; {failed} could not be closed and were left as they were - try more detail." : ".");
            }
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"Fuse failed: {ex.Message}";
            Prompt.Show(ex.Message, "3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>
    /// Asked when a merge cannot come out closed. Asked and not done, for the same reason as Repair's: Fuse loses
    /// detail finer than its setting. A no goes on to merge them as well as can be.
    /// </summary>
    private static bool WantsFuse(string why) => Prompt.Show(
        why + " Fuse can still make them one: it works out what is inside and builds a fresh surface round it. "
        + "Detail finer than the setting it asks for is lost." + Environment.NewLine + Environment.NewLine + "Open Fuse for them?",
        "Merge", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;

    /// <summary>
    /// After Repair has done what it can: the objects still open, offered to Fuse one by one. Asked,
    /// because Fuse rebuilds the surface and loses detail finer than its setting, which a repair
    /// must never do unasked.
    /// </summary>
    private async Task OfferFuse(List<SceneObject> open, string said)
    {
        if (open.Count == 0) return;

        string which = open.Count == 1 ? $"{open[0].Name} is" : $"{open.Count} objects are";
        var answer = Prompt.Show(
            said + $"{which} still not closed. Fuse can close any model: it works out what is inside "
            + "and builds a fresh surface round it, each object on its own. Detail finer than the "
            + "setting it asks for is lost." + Environment.NewLine + Environment.NewLine
            + "Open Fuse for " + (open.Count == 1 ? "it" : "them") + "?",
            "Repair", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        foreach (var o in Scene.Objects) o.IsSelected = open.Contains(o);
        RefreshSelection();
        await Fuse(open, separately: true);
    }
}
