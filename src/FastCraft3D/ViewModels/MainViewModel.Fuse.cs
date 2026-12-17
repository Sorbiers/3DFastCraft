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
/// detail, so it should never happen without someone choosing it.
/// </summary>
public partial class MainViewModel
{
    private ICommand? fuse;

    public ICommand FuseCommand => fuse ??= Track(AsyncRelayCommand.Simple(FuseSelection, () => Scene.Selection.Any(o => !o.IsLocked)));

    private async Task FuseSelection()
    {
        var targets = Scene.Selection.Where(o => !o.IsLocked).ToList();
        if (targets.Count == 0 || IsBusy) return;

        var dialog = new FuseDialog(targets) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true || dialog.Result is not { } resolution) return;

        var token = StartWork(targets.Count == 1 ? $"Fusing {targets[0].Name}" : $"Fusing {targets.Count} objects");
        try
        {
            var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
            var made = await Task.Run(() => WindingMerge.Union(meshes, resolution, token, Progress));

            if (made is null)
            {
                Status = "Fuse could not close the result - nothing was changed. Try more detail.";
                return;
            }

            var fused = new SceneObject(targets.Count == 1 ? targets[0].Name : Scene.UniqueName("Fuse"), made.Mesh)
            {
                Colour = targets[0].Colour
            }.Centred();

            Undo.Execute(new ReplaceObjectsCommand("Fuse", targets, [fused]));
            RefreshSelection();

            Status = $"Fused at {made.VoxelMm:0.###} mm: closed, {made.Mesh.TriangleCount:N0} triangles. "
                     + $"The outside is within {made.TypicalMm:0.##} mm of the parts, {made.FurthestMm:0.##} mm at worst.";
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
}
