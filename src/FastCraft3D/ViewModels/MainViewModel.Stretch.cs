using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Stretch: the selection made longer or shorter at a plane, its corners and holes kept as they are. Several
/// parts go together, so a case and its lid still fit. See <see cref="MeshStretch"/>.
/// </summary>
public partial class MainViewModel
{
    private ICommand? stretch;
    private StretchDialog? stretching;

    public ICommand StretchCommand => stretch ??= Track(RelayCommand.Simple(StretchSelection, () => Scene.Selection.Any(o => !o.IsLocked)));

    /// <summary>Where Stretch has its plane while its panel is open, drawn and slid as Split's is.</summary>
    public (Vector3 Normal, float Offset)? StretchPlane { get; private set; }

    /// <summary>The plane slid in the view: the panel follows, and tells back where it may stand.</summary>
    public void SlideStretchPlane(float offset) => stretching?.MovePlane(offset);

    private void ShowStretchPlane((Vector3, float)? plane)
    {
        StretchPlane = plane;
        Raise(nameof(StretchPlane));
    }

    private void StretchSelection()
    {
        var targets = Scene.Selection.Where(o => !o.IsLocked).ToList();
        if (targets.Count == 0) return;

        var before = targets.Select(o => o.Mesh).ToList();
        var worlds = targets.Select(o => o.ToWorldMesh()).ToList();
        if (worlds.Any(w => w.TriangleCount == 0)) return;

        // Shown through the part's own transform, and kept so too: it keeps its turn and its scale.
        Mesh Own(int i, Mesh world) => Matrix4x4.Invert(targets[i].Transform, out var toLocal) ? MeshTransform.Transformed(world, toLocal) : before[i];

        string subject = targets.Count == 1 ? targets[0].Name : $"{targets.Count} parts";
        var dialog = new StretchDialog(subject, worlds,
            changed =>
            {
                for (int i = 0; i < targets.Count; i++) targets[i].Mesh = changed is null ? before[i] : Own(i, changed[i]);
            },
            (axis, at) => ShowStretchPlane((PlaneSplit.NormalFor(axis), at)));

        stretching = dialog;
        bool accepted;
        try { accepted = dialog.ShowDialog() == true; }
        finally
        {
            stretching = null;
            ShowStretchPlane(null);
        }
        if (!accepted || dialog.Result is not { } made) return;

        var produced = targets.Select((o, i) => new SceneObject(o.Name, Own(i, made[i]))
        {
            Position = o.Position,
            Rotation = o.Rotation,
            Scale = o.Scale,
            Colour = o.Colour,
            Filament = o.Filament,
            Plate = o.Plate
        }.Centred()).ToList();

        string amount = $"{unit.From(MathF.Abs(dialog.By)):0.###} {unit.Label}";
        Undo.Execute(new ReplaceObjectsCommand("Stretch", targets, produced, [.. targets.Zip(produced)]));
        RefreshSelection();
        Status = dialog.By > 0
            ? $"Stretched {produced.Count} part(s) by {amount} along {dialog.Along}"
            : $"Shortened {produced.Count} part(s) by {amount} along {dialog.Along}";
    }
}
