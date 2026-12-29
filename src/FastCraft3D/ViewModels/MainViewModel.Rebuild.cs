using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Rebuild, in its three ways: the triangles of the same shape laid again, a new surface from scratch, and a model
/// from an AI or a scan made ready to print.
///
/// The last two were tools of their own, Fuse and Make printable. Fuse did what Rebuild's own From scratch did and
/// did it on models that one gave up on, so it took its place; people looking at both could not say which was for
/// what. The two old commands are kept for a model over MCP, and open Rebuild at their place in it.
/// </summary>
public partial class MainViewModel
{
    private ICommand? fuse, printable;

    private List<SceneObject> Changeable => Scene.Selection.Where(o => !o.IsLocked).ToList();

    public ICommand FuseCommand => fuse ??= Track(AsyncRelayCommand.Simple(
        () => RebuildObjects(Changeable, RebuildMode.Scratch, asOne: true), () => Scene.Selection.Any(o => !o.IsLocked)));

    public ICommand PrintableCommand => printable ??= Track(AsyncRelayCommand.Simple(
        () => RebuildObjects(Changeable, RebuildMode.Printable), () => Scene.Selection.Any(o => !o.IsLocked)));

    /// <summary>
    /// Rebuilds the surface of the selection - or of everything, if nothing is selected.
    ///
    /// Behind a panel, whichever way it is come to: two of the three always cost detail, so they should never happen
    /// without someone choosing how much.
    /// </summary>
    private async Task RebuildObjects(List<SceneObject>? wanted = null, RebuildMode? open = null, bool? asOne = null)
    {
        var targets = wanted ?? (Scene.Selection.Count > 0 ? Scene.Selection.ToList() : Scene.Workable.ToList());
        if (targets.Count == 0 || IsBusy) return;

        var dialog = new RebuildDialog(targets, open, asOne);
        if (dialog.ShowDialog() != true || dialog.Result is not { } resolution) return;

        switch (dialog.Mode)
        {
            case RebuildMode.KeepShape: RebuildKeepingShape(targets, dialog.Tolerance, dialog.EvenEdgeMm); break;
            case RebuildMode.Scratch: await FromScratch(targets, resolution, dialog.AsOne); break;
            case RebuildMode.Printable: await MakePrintable(targets, resolution, dialog.HeightMm, dialog.BaseMm); break;
        }
    }

    /// <summary>
    /// A new surface round what is inside, by its winding number. See <see cref="WindingMerge"/>.
    /// </summary>
    /// <param name="asOne">Into one solid, or each on its own: objects that are separate things and only happen to be broken at the same time.</param>
    private async Task FromScratch(List<SceneObject> targets, int resolution, bool asOne)
    {
        var token = StartWork(targets.Count == 1 ? $"Rebuilding {targets[0].Name}" : $"Rebuilding {targets.Count} object(s)");
        try
        {
            // Baked to world space first, as booleans are: the grid is in world millimetres, so
            // a stretched object would otherwise be sampled at the wrong scale.
            var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
            var groups = asOne ? [meshes] : meshes.Select(m => (IReadOnlyList<Mesh>)new List<Mesh> { m }).ToList();
            var made = await Task.Run(() => groups.Select(g => WindingMerge.Union(g, resolution, token, Progress)).ToList());

            var replaced = new List<SceneObject>();
            var produced = new List<SceneObject>();
            for (int i = 0; i < made.Count; i++)
            {
                if (made[i] is not { } result) continue;
                var from = asOne ? targets : [targets[i]];
                replaced.AddRange(from);
                produced.Add(new SceneObject(from.Count == 1 ? from[0].Name : Scene.UniqueName("Rebuilt"), result.Mesh)
                {
                    Colour = from[0].Colour
                }.Centred());
            }

            if (produced.Count == 0)
            {
                Status = "Rebuild could not close the result - nothing was changed. Try more detail.";
                return;
            }

            Undo.Execute(new ReplaceObjectsCommand("Rebuild", replaced, produced));
            RefreshSelection();

            if (produced.Count == 1 && made.Count == 1)
            {
                var one = made[0]!;
                Status = $"Rebuilt at {one.VoxelMm:0.###} mm: closed, {one.Mesh.TriangleCount:N0} triangles. "
                         + $"The outside is within {one.TypicalMm:0.##} mm of what it was, {one.FurthestMm:0.##} mm at worst.";
            }
            else
            {
                int failed = made.Count(m => m is null);
                Status = $"Rebuilt {produced.Count} object(s), each closed"
                         + (failed > 0 ? $"; {failed} could not be closed and were left as they were - try more detail." : ".");
            }
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"Rebuild failed: {ex.Message}";
            Prompt.Show(ex.Message, "3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>
    /// Make printable: a model from a text-to-3D service or a scan, made ready for the slicer in one
    /// step. Those come with surfaces that pass through each other, loose shells and holes, a rounded
    /// bottom, and often at a size nobody chose. Repair cannot mend that and Merge tears on it; the
    /// winding number does not mind any of it.
    /// </summary>
    private async Task MakePrintable(List<SceneObject> targets, int resolution, float heightMm, float baseMm)
    {
        var token = StartWork(targets.Count == 1 ? $"Making {targets[0].Name} printable" : $"Making {targets.Count} objects printable");
        try
        {
            var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
            var made = await Task.Run(() =>
            {
                var box = meshes.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
                float scale = heightMm / box.Size.Z;
                var scaled = scale == 1f ? meshes : meshes.Select(m => new Mesh(m.Positions.Select(p => box.Min + (p - box.Min) * scale), m.Indices)).ToList();
                // Cut from the bottom the asked amount; the floor lands between grid levels, so
                // what is left stands on one flat face.
                float? floor = baseMm > 0 ? box.Min.Z + baseMm : null;
                return WindingMerge.Union(scaled, resolution, token, Progress, floor);
            });

            if (made is null)
            {
                Status = "Make printable could not close the result - nothing was changed. Try more detail.";
                return;
            }

            var result = new SceneObject(targets.Count == 1 ? targets[0].Name : Scene.UniqueName("Printable"), made.Mesh)
            {
                Colour = targets[0].Colour
            }.Centred();
            result.Position = result.Position with { Z = result.Position.Z - result.WorldBounds.Min.Z };

            Undo.Execute(new ReplaceObjectsCommand("Make printable", targets, [result]));
            RefreshSelection();

            var size = result.WorldBounds.Size;
            Status = $"Printable: {size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} mm, closed, {made.Mesh.TriangleCount:N0} triangles, on the plate. "
                     + $"Detail {made.VoxelMm:0.###} mm.";
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"Make printable failed: {ex.Message}";
            Prompt.Show(ex.Message, "3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>
    /// Asked when a merge cannot come out closed. Asked and not done, for the same reason as Repair's: a rebuild loses
    /// detail finer than its setting. A no goes on to merge them as well as can be.
    /// </summary>
    private static bool WantsRebuild(string why) => Prompt.Show(
        why + " Rebuild can still make them one: it works out what is inside and builds a fresh surface round it. "
        + "Detail finer than the setting it asks for is lost." + Environment.NewLine + Environment.NewLine + "Open Rebuild for them?",
        "Merge", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;

    /// <summary>
    /// After Repair has done what it can: the objects still open, offered to Rebuild. Asked, because
    /// it lays the surface again and loses detail finer than its setting, which a repair must never do
    /// unasked.
    /// </summary>
    private async Task OfferRebuild(List<SceneObject> open, string said)
    {
        if (open.Count == 0) return;

        string which = open.Count == 1 ? $"{open[0].Name} is" : $"{open.Count} objects are";
        var answer = Prompt.Show(
            said + $"{which} still not closed. Rebuild can close any model: it works out what is inside "
            + "and builds a fresh surface round it, each object on its own. Detail finer than the "
            + "setting it asks for is lost." + Environment.NewLine + Environment.NewLine
            + "Open Rebuild for " + (open.Count == 1 ? "it" : "them") + "?",
            "Repair", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        foreach (var o in Scene.Objects) o.IsSelected = open.Contains(o);
        RefreshSelection();
        await RebuildObjects(open, RebuildMode.Scratch, asOne: false);
    }
}
