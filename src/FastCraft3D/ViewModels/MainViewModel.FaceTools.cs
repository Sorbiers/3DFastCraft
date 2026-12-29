using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Drawings;
using FastCraft3D.Geometry.Sketches;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;

namespace FastCraft3D.ViewModels;

/// <summary>What the Surface panel can do with the face it has read. Move is both Pull and Push.</summary>
public enum SurfaceJob { Move, Sketch, Clone, Rebuild }

/// <summary>What the Surface panel does with the face it has read besides cloning it: Pull and Push move it, and Sketch draws on it.</summary>
public sealed partial class MainViewModel
{
    // --- What to do with the face ------------------------------------------------------------------

    private SurfaceJob surfaceJob;
    private bool showSurfaceDetails;

    /// <summary>
    /// The one thing the panel shows the settings of. All of them together, each under a heading, was more than
    /// anyone read. Kept for the session.
    /// </summary>
    public SurfaceJob SurfaceJob
    {
        get => surfaceJob;
        set
        {
            if (surfaceJob == value) return;
            surfaceJob = value;
            Raise(nameof(SurfaceJob));
            Raise(nameof(SurfaceMoves));
            Raise(nameof(SurfaceSketches));
            Raise(nameof(SurfaceClones));
            Raise(nameof(SurfaceRebuilds));
        }
    }

    public bool SurfaceMoves { get => surfaceJob == SurfaceJob.Move; set { if (value) SurfaceJob = SurfaceJob.Move; } }
    public bool SurfaceSketches { get => surfaceJob == SurfaceJob.Sketch; set { if (value) SurfaceJob = SurfaceJob.Sketch; } }
    public bool SurfaceClones { get => surfaceJob == SurfaceJob.Clone; set { if (value) SurfaceJob = SurfaceJob.Clone; } }
    public bool SurfaceRebuilds { get => surfaceJob == SurfaceJob.Rebuild; set { if (value) SurfaceJob = SurfaceJob.Rebuild; } }

    /// <summary>Whether the rest of the numbers are open.</summary>
    public bool ShowSurfaceDetails { get => showSurfaceDetails; set => Set(ref showSurfaceDetails, value); }

    /// <summary>Whose face was read.</summary>
    public string SurfaceOf => infoObject ?? "";

    /// <summary>How big it is, in one line.</summary>
    public string SurfaceMeasure => infoFace is not { } face ? ""
        : $"{unit.From(face.Size.X):0.##} × {unit.From(face.Size.Y):0.##} {unit.Label} · {unit.From(unit.From(face.Area)):0.##} {unit.Label}²";

    /// <summary>Which way it faces, in a word or two; to the degree under Details.</summary>
    public string SurfaceFacing => infoFace is not { Normal: var n } ? ""
        : n.Z > 0.99996f ? "Faces up"
        : n.Z < -0.99996f ? "Faces down"
        : MathF.Abs(n.Z) < 0.0087f ? $"Faces {Heading(n)}"
        : n.Z > 0 ? "Tilted, faces up" : "Tilted, faces down";

    /// <summary>What the line on top does not say already.</summary>
    public IReadOnlyList<SurfaceFact> SurfaceDetails => [.. SurfaceFacts.Where(f => f.Label is not ("Object" or "Size" or "Area"))];

    // --- Pull and Push -----------------------------------------------------------------------------

    private ICommand? pullSurface, pushSurface, sketchSurface;
    private float moveSurfaceBy = 5f, moveSurfaceGrow;

    /// <summary>How far Pull and Push move the face, in millimetres. Kept for the session.</summary>
    public float MoveSurfaceBy
    {
        get => moveSurfaceBy;
        set
        {
            if (!float.IsFinite(value) || value < 0.01f || moveSurfaceBy == value) return;
            moveSurfaceBy = MathF.Min(value, 2000f);
            Raise(nameof(MoveSurfaceBy));
        }
    }

    /// <summary>How far Pull and Push move the outline out on the way, in millimetres - in, below zero. Kept for the session, apart from Clone's.</summary>
    public float MoveSurfaceGrow
    {
        get => moveSurfaceGrow;
        set
        {
            if (!float.IsFinite(value) || moveSurfaceGrow == value) return;
            moveSurfaceGrow = Math.Clamp(value, -2000f, 2000f);
            Raise(nameof(MoveSurfaceGrow));
        }
    }

    private bool HasFaceToWork => isSurfaceInfoMode && infoFace is not null && infoTarget is { IsLocked: false } target && Scene.Objects.Contains(target);

    public ICommand PullSurfaceCommand => pullSurface ??= RelayCommand.Simple(() => MoveSurface(moveSurfaceBy), () => HasFaceToWork);
    public ICommand PushSurfaceCommand => pushSurface ??= RelayCommand.Simple(() => MoveSurface(-moveSurfaceBy), () => HasFaceToWork);

    private void MoveSurface(float by)
    {
        if (infoTarget is not { } target || infoFace is null) return;

        // On the part as it is now: an undo since the face was read may have put another mesh in.
        infoMeshes.Remove(target);
        if (SurfaceAt(target, infoPoint, infoNormal) is not { } face)
        {
            Status = "That face is not there any more - read it again";
            return;
        }

        string way = by > 0 ? "Pull" : "Push";
        long bytes = (long)target.Mesh.Positions.Count * 12 + (long)target.Mesh.Indices.Count * 4;
        Run(bytes >= SlowFromBytes, by > 0 ? "Pulling the face..." : "Pushing the face...", () =>
        {
            var (mesh, refusal, on) = FaceMove.Move(face.Mesh, face, by, moveSurfaceGrow);
            if (mesh is null)
            {
                Status = $"Left the face where it was - {refusal}";
                return;
            }

            var made = new SceneObject(target.Name, mesh) { Colour = target.Colour }.Centred();
            Undo.Execute(new ReplaceObjectsCommand($"{way} face", [target], [made], [(target, made)]));
            RefreshSelection();

            // Read again where it went, to go on from there. Pushed right through, it is not anywhere.
            infoMeshes.Remove(target);
            infoTarget = made;
            infoPoint = on;
            infoFace = infoHover = SurfaceAt(made, infoPoint, infoNormal);
            RaiseSurfaceInfo();
            Status = $"{(by > 0 ? "Pulled" : "Pushed")} the face {unit.From(MathF.Abs(by)):0.##} {unit.Label}";
        });
    }

    // --- Sketch on a face --------------------------------------------------------------------------

    private SketchFace? sketchFace;
    private SceneObject? sketchFaceOf;
    private bool sketchMovesFace;
    private ICommand? centreSketchFace, turnSketchFace;

    public ICommand SketchSurfaceCommand => sketchSurface ??= RelayCommand.Simple(SketchOnSurface,
        () => isSurfaceInfoMode && infoFace is not null && infoTarget is { } target && Scene.Objects.Contains(target));

    private void SketchOnSurface()
    {
        if (infoTarget is not { } target || infoFace is null) return;

        infoMeshes.Remove(target);
        if (SurfaceAt(target, infoPoint, infoNormal) is not { } face)
        {
            Status = "That face is not there any more - read it again";
            return;
        }

        IsSurfaceInfoMode = false;
        sketchFace = new SketchFace(face);
        sketchFaceOf = target;
        BeginSketch(sketchTool);
        RaiseSketchFace();
        Status = $"Sketching on a face of {target.Name}, laid flat on the plate - Escape or Done when finished";
    }

    /// <summary>The sketch being left lets go of its face; the outlines drawn are kept, as they always are.</summary>
    private void LeaveSketchFace()
    {
        if (sketchFace is null) return;
        SketchMovesFace = false;
        sketchFace = null;
        sketchFaceOf = null;
        SketchHeight = MathF.Abs(sketchHeight);
        RaiseSketchFace();
    }

    private void RaiseSketchFace()
    {
        Raise(nameof(HasSketchFace));
        Raise(nameof(SketchFaceName));
        Raise(nameof(SketchFaceX));
        Raise(nameof(SketchFaceY));
        Raise(nameof(SketchFaceTurn));
        Raise(nameof(SketchFaceLines));
        Raise(nameof(SketchFaceSurface));
    }

    public bool HasSketchFace => sketchFace is not null;

    /// <summary>What the sketch is on: the object's name.</summary>
    public string SketchFaceName => sketchFaceOf?.Name ?? "";

    /// <summary>The face's outline as it lies under the sketch; null when the sketch is on the plate.</summary>
    public IReadOnlyList<Line2>? SketchFaceLines => sketchFace?.Lines();

    /// <summary>
    /// The face filled in, in its part's color, three corners to a triangle; null while the parts from above are
    /// shown, which it would cover, and then its outline is all there is of it.
    /// </summary>
    public IReadOnlyList<Vector2>? SketchFaceSurface => sketchOverParts ? null : sketchFace?.Surface();

    public Vector3 SketchFaceColour => sketchFaceOf?.Colour ?? Vector3.One;

    /// <summary>Where the middle of the face is on the sketch.</summary>
    public float SketchFaceX { get => sketchFace?.At.X ?? 0f; set => PlaceSketchFace(new Vector2(value, SketchFaceY), SketchFaceTurn); }
    public float SketchFaceY { get => sketchFace?.At.Y ?? 0f; set => PlaceSketchFace(new Vector2(SketchFaceX, value), SketchFaceTurn); }

    /// <summary>In degrees, anticlockwise.</summary>
    public float SketchFaceTurn { get => sketchFace?.Turn ?? 0f; set => PlaceSketchFace(new Vector2(SketchFaceX, SketchFaceY), value); }

    private SceneObject? sketchSheet;
    private List<SceneObject> pickedBeforeSheet = [];
    private bool settlingSheet;

    /// <summary>
    /// While on, the face under the sketch has the handles and the bar under the view, as any object has them, and a
    /// drag on the plate carries it along instead of drawing.
    ///
    /// What has them is a sheet cut to the face, put on the plate for as long as this is on, as a tool's preview is.
    /// It is never seen: nothing on the plate is while sketching, and the face is drawn from where the sheet lies.
    /// </summary>
    public bool SketchMovesFace
    {
        get => sketchMovesFace;
        set
        {
            if (sketchMovesFace == value || value && sketchFace is null) return;
            if (value) PutPictureDown();
            Set(ref sketchMovesFace, value);

            if (value)
            {
                pickedBeforeSheet = Scene.Selection.ToList();
                sketchSheet = new SceneObject(SketchFaceName, sketchFace!.Sheet());
                LaySheet();
                sketchSheet.PropertyChanged += OnSheetMoved;
                Scene.Objects.Add(sketchSheet);
                HoldPreview(sketchSheet);
            }
            else if (sketchSheet is { } sheet)
            {
                sheet.PropertyChanged -= OnSheetMoved;
                sketchSheet = null;
                ReleasePreview();
                Scene.Objects.Remove(sheet);
                foreach (var o in Scene.Objects) o.IsSelected = pickedBeforeSheet.Contains(o);
                pickedBeforeSheet = [];
                RefreshSelection();
                Status = "Draw on the face";
            }
        }
    }

    private void LaySheet()
    {
        if (sketchSheet is null || sketchFace is null) return;
        settlingSheet = true;
        sketchSheet.Position = new Vector3(sketchFace.At, 0f);
        sketchSheet.Rotation = new Vector3(0f, 0f, sketchFace.Turn);
        settlingSheet = false;
    }

    /// <summary>The face goes where the sheet went - about the plate and round, but not up off it or over.</summary>
    private void OnSheetMoved(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (settlingSheet || sketchSheet is not { } sheet || e.PropertyName != nameof(SceneObject.Transform)) return;

        settlingSheet = true;
        if (sheet.Position.Z != 0f) sheet.Position = sheet.Position with { Z = 0f };
        if (sheet.Rotation.X != 0f || sheet.Rotation.Y != 0f) sheet.Rotation = new Vector3(0f, 0f, sheet.Rotation.Z);
        if (sheet.Scale != Vector3.One) sheet.Scale = Vector3.One;
        settlingSheet = false;
        PlaceSketchFace(new Vector2(sheet.Position.X, sheet.Position.Y), sheet.Rotation.Z, bySheet: true);
    }

    public ICommand CentreSketchFaceCommand => centreSketchFace ??= RelayCommand.Simple(() => PlaceSketchFace(Vector2.Zero, 0f), () => sketchFace is not null);

    public ICommand TurnSketchFaceCommand => turnSketchFace ??= RelayCommand.Simple(
        () => PlaceSketchFace(sketchFace!.At, sketchFace.Turn + 90f), () => sketchFace is not null);

    private void PlaceSketchFace(Vector2 at, float turn, bool bySheet = false)
    {
        if (sketchFace is null || !float.IsFinite(at.X + at.Y + turn)) return;
        sketchFace.At = Vector2.Clamp(at, new Vector2(-5000f), new Vector2(5000f));
        sketchFace.Turn = MathF.IEEERemainder(turn, 360f);
        if (!bySheet) LaySheet();
        RaiseSketchFace();
    }

    /// <summary>The face carried along by a drag anywhere on the plate, in the steps the bar under the view is set to.</summary>
    /// <param name="start">Where its middle was when the drag began.</param>
    public void DragSketchFace(Vector2 start, Vector2 from, Vector2 to)
    {
        var at = start + to - from;
        if (SnapStep is > 0 and var step) at = new Vector2((float)(Math.Round(at.X / step) * step), (float)(Math.Round(at.Y / step) * step));
        PlaceSketchFace(at, SketchFaceTurn);
        LiveStatus = $"Moved {at.X:0.#}, {at.Y:0.#} mm";
        RaiseTransformFields();
    }

    /// <summary>What was made on the plate, put on the face as it stood there: its bottom on the face, its up out of the part.</summary>
    private static void PutOnFace(SceneObject o, SketchFace face)
    {
        var to = face.ToWorld();
        o.Position = Vector3.Transform(o.Position, to);
        o.Rotation = MeshTransform.EulerFrom(to with { Translation = Vector3.Zero });
    }
}
