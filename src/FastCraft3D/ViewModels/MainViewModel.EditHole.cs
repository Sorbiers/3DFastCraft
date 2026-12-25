using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Edit hole: a hole already in the part, clicked by its wall, then dragged along its face, given
/// another diameter, or taken out. Apart from Hole on purpose - that panel is about which hole to
/// make and has all it can hold; this one is about a hole that is there. See <see cref="HoleEdit"/>.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Typed diameters are shown to two places, so a box left without a change is that near.</summary>
    private const float SameDiameter = 0.006f;

    /// <summary>
    /// Pointing at the outside of a part walks all of it to find that it is no hole: a quarter of a
    /// second on 350,000 triangles, at every facet. Past this many a hole is only lit once clicked.
    /// </summary>
    private const int MostToHover = 60_000;

    private bool isEditHoleMode;
    private HoleEdit? editHole;
    private SceneObject? editHoleTarget;
    private Mesh? editHoleWorld;
    private FacePatch? editHoleHover;
    private Vector2 editHoleBy;
    private float? editHoleDiameter;
    private string? editHoleRefusal;
    private ICommand? beginEditHole, applyEditHole, removeEditHole, cancelEditHole;

    public ICommand BeginEditHoleCommand => beginEditHole ??= Track(RelayCommand.Simple(BeginEditHole,
        () => CanPickAPart && Scene.Selection.All(o => !o.IsLocked)));

    public ICommand ApplyEditHoleCommand => applyEditHole ??= AsyncRelayCommand.Simple(
        () => FinishEditHole(remove: false), () => editHole is not null && (editHoleBy != Vector2.Zero || editHoleDiameter is not null));

    public ICommand RemoveEditHoleCommand => removeEditHole ??= AsyncRelayCommand.Simple(
        () => FinishEditHole(remove: true), () => editHole is not null);

    public ICommand CancelEditHoleCommand => cancelEditHole ??= RelayCommand.Simple(() => IsEditHoleMode = false);

    /// <summary>Raised when the hole pointed at or picked, or where it is going, changes, for the preview to follow.</summary>
    public event Action? EditHoleChanged;

    public bool IsEditHoleMode
    {
        get => isEditHoleMode;
        set
        {
            if (isEditHoleMode == value) return;
            Set(ref isEditHoleMode, value);
            LetGoOfHole();

            Raise(nameof(IsToolRunning));
            RaiseToolInHand();
            Raise(nameof(ShowManipulatorBar));
            RaiseEditHole();
        }
    }

    public bool HasEditHole => editHole is not null;

    /// <summary>Only a plain round one has a diameter to type.</summary>
    public bool EditHoleIsRound => editHole is { IsRound: true };

    /// <summary>The wall picked, or the one under the pointer until one is.</summary>
    public FacePatch? EditHoleFace => editHole?.Region ?? editHoleHover;

    /// <summary>The world's axes the hole slides along where the face is square to them, or plain words.</summary>
    public string EditHoleAcrossLabel => AxisLabel(editHole?.U, "Move across");
    public string EditHoleUpLabel => AxisLabel(editHole?.V, "Move up");

    private static string AxisLabel(Vector3? way, string otherwise) => way switch
    {
        { X: > 0.9999f } => "Move X",
        { Y: > 0.9999f } => "Move Y",
        { Z: > 0.9999f } => "Move Z",
        _ => otherwise
    };

    public float EditHoleAcross
    {
        get => editHoleBy.X;
        set => MoveEditHole(editHoleBy with { X = Rounded(value) });
    }

    public float EditHoleUp
    {
        get => editHoleBy.Y;
        set => MoveEditHole(editHoleBy with { Y = Rounded(value) });
    }

    public float EditHoleDiameter
    {
        get => editHoleDiameter ?? editHole?.Diameter ?? 0f;
        set
        {
            if (editHole is not { IsRound: true } hole || !float.IsFinite(value)) return;
            editHoleDiameter = MathF.Abs(value - hole.Diameter) < SameDiameter ? null : MathF.Max(value, HoleEdit.LeastDiameter);
            RaiseEditHole();
        }
    }

    public string EditHoleSummary
    {
        get
        {
            if (editHole is not { } hole) return editHoleRefusal ?? "Click the wall inside a hole.";

            string size = hole.IsRound
                ? $"{unit.From(hole.Diameter):0.##} {unit.Label} hole"
                : $"{unit.From(hole.Size.X):0.##} × {unit.From(hole.Size.Y):0.##} {unit.Label} {(hole.IsThrough ? "opening" : "pocket")}";
            return $"{size}, {(hole.IsThrough ? "all the way through" : $"{unit.From(hole.Depth):0.##} {unit.Label} deep")}. "
                   + "Drag the handles, or type how far to move it.";
        }
    }

    public SurfacePlacement EditHolePlacement
    {
        get => new(editHoleBy, 0);
        set => MoveEditHole(value.OffsetMm);
    }

    public IPlacementSurface? EditHoleSurface() => editHole is null ? null : new HoleMouthSurface(editHole);

    /// <summary>From its middle, as the handles take it.</summary>
    public Vector2 EditHoleExtent => (editHole?.Size ?? Vector2.Zero) / 2f * EditHoleScale;

    private float EditHoleScale => editHole is { } hole && editHoleDiameter is { } wanted ? wanted / hole.Diameter : 1f;

    public Mesh? EditHolePreview() => editHole?.Marker(editHoleBy, EditHoleScale);

    private void MoveEditHole(Vector2 by)
    {
        if (editHole is null || editHoleBy == by) return;
        editHoleBy = by;
        RaiseEditHole();
    }

    private void LetGoOfHole()
    {
        editHole = null;
        editHoleTarget = null;
        editHoleWorld = null;
        editHoleHover = null;
        editHoleBy = Vector2.Zero;
        editHoleDiameter = null;
        editHoleRefusal = null;
    }

    private void RaiseEditHole()
    {
        Raise(nameof(HasEditHole));
        Raise(nameof(EditHoleIsRound));
        Raise(nameof(EditHoleAcrossLabel));
        Raise(nameof(EditHoleUpLabel));
        Raise(nameof(EditHoleAcross));
        Raise(nameof(EditHoleUp));
        Raise(nameof(EditHoleDiameter));
        Raise(nameof(EditHoleSummary));
        EditHoleChanged?.Invoke();
        PlacementChanged?.Invoke();
        CommandManager.InvalidateRequerySuggested();
    }

    private void BeginEditHole()
    {
        if (!StartOnAPart()) return;

        IsEmbossMode = false;
        IsEngraveMode = false;
        IsSplitMode = false;
        IsMeasureMode = false;
        IsLayMode = false;
        IsPivotMode = false;
        IsAlignFaceMode = false;
        IsCentreFaceMode = false;
        IsSurfaceInfoMode = false;
        IsWallMountMode = false;
        IsEditHoleMode = true;
        Status = "Click the wall inside the hole to change";
    }

    /// <summary>The part as it stands on the plate, kept while the tool is out: hovering asks on every move.</summary>
    private Mesh HoleWorldOf(SceneObject target)
    {
        if (!ReferenceEquals(target, editHoleTarget) || editHoleWorld is null)
        {
            editHoleTarget = target;
            editHoleWorld = target.ToWorldMesh();
        }

        return editHoleWorld;
    }

    /// <summary>Lights the hole under the pointer, until one is picked: what a click would take.</summary>
    public void HoverEditHole(SceneObject? target, Vector3 worldPoint, Vector3 worldNormal)
    {
        if (!isEditHoleMode || editHole is not null) return;

        FacePatch? found = null;
        if (target is not null && (target.IsSelected || (Scene.Selection.Count == 0 && !target.IsLocked)) && target.Mesh.TriangleCount <= MostToHover)
            found = HoleEdit.RegionAt(HoleWorldOf(target), worldPoint, worldNormal);

        if (found is null && editHoleHover is null) return;
        if (found is not null && editHoleHover is not null && SameSurface(found, editHoleHover)) return;
        editHoleHover = found;
        EditHoleChanged?.Invoke();
    }

    /// <summary>
    /// A click on the part while the tool is out: the hole to change. Of several parts with none
    /// selected, the one whose hole is clicked is taken - only then, as a click that misses the hole
    /// should not go and pick something else up.
    /// </summary>
    public bool PickEditHole(SceneObject target, Vector3 worldPoint, Vector3 worldNormal)
    {
        if (!isEditHoleMode || target.IsLocked || (!target.IsSelected && Scene.Selection.Count > 0)) return false;

        if (HoleEdit.Find(HoleWorldOf(target), worldPoint, worldNormal, out string? refusal) is not { } found)
        {
            // A hole already in hand stays there: a click that missed is no reason to lose it.
            Status = refusal ?? "";
            if (editHole is null) editHoleRefusal = refusal;
            Raise(nameof(EditHoleSummary));
            return false;
        }

        TakeForTool(target);
        editHole = found;
        editHoleHover = null;
        editHoleRefusal = null;
        editHoleBy = Vector2.Zero;
        editHoleDiameter = null;
        RaiseEditHole();
        Status = EditHoleSummary;
        return true;
    }

    private async Task FinishEditHole(bool remove)
    {
        if (IsBusy || editHole is not { } hole || editHoleTarget is not { } target || !Scene.Objects.Contains(target)) return;

        var by = editHoleBy;
        var diameter = editHoleDiameter;
        var token = StartWork(remove ? "Removing the hole" : "Changing the hole");
        try
        {
            var result = remove
                ? new HoleEditResult(await Task.Run(hole.Removed))
                : await Task.Run(() => hole.Changed(by, diameter, token));

            // The panel stays open on a refusal, with the hole where it was put, to be put elsewhere.
            if (result.Mesh is not { } mesh)
            {
                Status = $"{result.Said} - nothing was changed";
                return;
            }

            var changed = new SceneObject(target.Name, mesh) { Colour = target.Colour, Filament = target.Filament, Plate = target.Plate }.Centred();
            string what = remove ? "Remove hole" : by == Vector2.Zero ? "Resize hole" : "Move hole";
            Undo.Execute(new ReplaceObjectsCommand(what, [target], [changed]));
            IsEditHoleMode = false;
            RefreshSelection();

            Status = (remove ? $"Removed the hole from {changed.Name}"
                      : by == Vector2.Zero ? $"The hole is now {unit.From(diameter ?? hole.Diameter):0.##} {unit.Label} across"
                      : $"Moved the hole in {changed.Name}")
                     + (result.Said is { } note ? $" - {note}" : "");
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"The hole could not be changed: {ex.Message}";
        }
        finally
        {
            EndWork();
        }
    }
}
