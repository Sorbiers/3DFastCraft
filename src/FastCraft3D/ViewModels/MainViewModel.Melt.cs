using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Melt: one shape softened all over, or several made one and flowing into each other where they meet. See
/// <see cref="Melt"/>. It took the place of Smooth, whose button Classic still has, for those who look for it there.
/// </summary>
public partial class MainViewModel
{
    private ICommand? melt;

    public ICommand MeltCommand => melt ??= Track(AsyncRelayCommand.Simple(MeltSelection, () => Scene.Selection.Any(o => !o.IsLocked)));

    private async Task MeltSelection()
    {
        var targets = Changeable;
        if (targets.Count == 0 || IsBusy) return;

        // The result is shown in the first one's place, with the others out of sight. As it is in the world, and the first
        // one neither turned nor stretched for as long: put into the measure of a cube made flat, it was lit wrongly and
        // had lines drawn on it where it has no edges.
        var first = targets[0];
        var original = first.Mesh;
        var stood = TransformState.Capture(first);
        var only = PreviewOnly;
        void Show(Mesh? world)
        {
            if (world is null)
            {
                if (ReferenceEquals(first.Mesh, original)) return;
                first.Mesh = original;
                stood.ApplyTo(first);
                PreviewOnly = only;
                return;
            }
            new TransformState(Vector3.Zero, Vector3.Zero, Vector3.One).ApplyTo(first);
            first.Mesh = world;
            if (targets.Count > 1) PreviewOnly = [.. Scene.Shown.Except(targets.Skip(1))];
        }

        var meshes = targets.Select(o => o.ToWorldMesh()).ToList();
        var dialog = new MeltDialog(targets, unit, Show);
        if (dialog.ShowDialog() != true || dialog.Result is not { } asked)
        {
            Show(null);
            return;
        }

        var token = StartWork(targets.Count == 1 ? $"Melting {first.Name}" : $"Melting {targets.Count} objects");
        try
        {
            var made = await Task.Run(() => MeltDialog.Work(meshes, asked, null, null, token, Progress));
            Show(null);

            if (made.Mesh is not { } mesh)
            {
                Status = MeltDialog.Refused(made, unit) + " Nothing was changed";
                return;
            }

            var result = new SceneObject(targets.Count == 1 ? first.Name : Scene.UniqueName("Melt"), mesh) { Colour = first.Colour }.Centred();
            if (targets.Count == 1) StandAsBefore(targets, [result]);
            Undo.Execute(new ReplaceObjectsCommand("Melt", targets, [result]));
            RefreshSelection();

            string how = $"over {unit.From(asked.AmountMm):0.##} {unit.Label}: {mesh.TriangleCount:N0} triangles, closed";
            Status = made.CameApart ? $"Melted, but it came apart into {made.Pieces} pieces - undo and try less"
                : asked.Joins && made.Pieces > 1 ? $"Melted, but still in {made.Pieces} pieces - some are too far from the others. Melting over more reaches further"
                : targets.Count == 1 ? $"Melted {result.Name} {how}"
                : $"Melted {targets.Count} objects into one {how}";
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"Melt failed: {ex.Message}";
            Prompt.Show(ex.Message, "3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            // Aborted or failed, the look at it is still up; done, the parts are gone and this changes nothing.
            Show(null);
            EndWork();
        }
    }
}
