using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Make printable: a model from a text-to-3D service or a scan, made ready for the slicer in one
/// step. Those come at whatever size the service picked (often a metre or a millimetre), with
/// surfaces that pass through each other, loose shells and holes, and a rounded bottom. Repair
/// cannot mend that and Merge tears on it; the winding number does not mind any of it.
/// </summary>
public partial class MainViewModel
{
    private ICommand? printable;

    public ICommand PrintableCommand => printable ??= Track(AsyncRelayCommand.Simple(MakePrintable, () => Scene.Selection.Any(o => !o.IsLocked)));

    private async Task MakePrintable()
    {
        var targets = Scene.Selection.Where(o => !o.IsLocked).ToList();
        if (targets.Count == 0 || IsBusy) return;

        var dialog = new PrintableDialog(targets);
        if (dialog.ShowDialog() != true || dialog.Result is not { } resolution) return;
        float heightMm = dialog.HeightMm, baseMm = dialog.BaseMm;

        var token = StartWork(targets.Count == 1 ? $"Making {targets[0].Name} printable" : $"Making {targets.Count} objects printable");
        try
        {
            var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
            var made = await Task.Run(() =>
            {
                var box = meshes.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
                float scale = heightMm / box.Size.Z;
                var scaled = meshes.Select(m => new Mesh(m.Positions.Select(p => box.Min + (p - box.Min) * scale), m.Indices)).ToList();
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
}
