using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using Microsoft.Win32;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Profile: a plane to look inside with rather than to cut with. One side is taken away, what the
/// plane goes through is marked in a colour, and it can be saved as a picture.
///
/// A way of looking, as Overhangs is, and not a tool: with it open, parts are selected, moved and
/// changed as ever. It was one at first - Split's mode with a flag - and to put right what it showed
/// it had to be closed first. The plane stays where it was put, whatever is moved through it.
///
/// It shares the plane, its angles and its handles with Split, so the two are never open together.
/// </summary>
public sealed partial class MainViewModel
{
    private const int ProfilePictureSize = 2400;

    private bool isProfile;
    private bool profilePicksFace;
    private SplitKeep profileKeep = SplitKeep.Back;
    private bool hideProfilePlane;
    private bool showProfile = true;
    private bool outlineProfile;
    private Vector3 profileColour = Palette.WarningSwatches[0].Colour;
    private ICommand? closeProfile, saveProfile, setProfileColour, pickProfileColour;

    /// <summary>Whether Profile is open: the switch on the View tab.</summary>
    public bool IsProfileOpen
    {
        get => isProfile;
        set
        {
            if (value == isProfile) return;
            if (value) OpenProfile();
            else CloseProfile();
        }
    }

    /// <summary>
    /// Whether the parts are drawn cut just now. A tool is given them whole: most want a face clicked,
    /// and the cut is none of the part's own. The tape is the exception, for a wall's thickness is best
    /// measured where it is cut open.
    /// </summary>
    public bool ProfileCuts => isProfile && (!IsToolInHand || isMeasureMode);

    /// <summary>The plane's own handles are out only while no part has its: they gather on the same spot.</summary>
    public bool ProfileHandles => ProfileCuts && !isMeasureMode && Scene.Selection.Count == 0;

    /// <summary>The bar under the view that slides or turns the plane, Split's or Profile's.</summary>
    public bool ShowPlaneBar => isSplitMode || ProfileHandles;

    /// <summary>Said in the panel, as handles that are gone look like a fault.</summary>
    public bool ProfileHandlesAway => ProfileCuts && !ProfileHandles;

    public bool IsSplitPanelOpen => isSplitMode;

    public ICommand CloseProfileCommand => closeProfile ??= RelayCommand.Simple(CloseProfile);

    private void OpenProfile()
    {
        if (Scene.Shown.Count == 0)
        {
            Status = "There is nothing on the plate to look into";
            Raise(nameof(IsProfileOpen)); // the button had gone down
            return;
        }

        IsSplitMode = false;
        isProfile = true;
        // Let go of, so that the handles that come up are the plane's.
        if (NothingInHand && Scene.Selection.Count > 0)
        {
            Scene.ClearSelection();
            RefreshSelection();
        }
        ResetSplitOffset();
        RaiseProfile();
        Status = "Slide or turn the plane to look inside - nothing is cut, and parts can be moved as usual";
    }

    private void CloseProfile()
    {
        if (!isProfile) return;
        isProfile = false;
        profilePicksFace = false;
        RaiseProfile();
    }

    /// <summary>Whether the next click on a part puts the plane on the face clicked.</summary>
    public bool ProfilePicksFace
    {
        get => profilePicksFace;
        set
        {
            Set(ref profilePicksFace, value && isProfile);
            if (profilePicksFace) Status = "Click a face to put the plane on it";
        }
    }

    public void PutProfileOn(SceneObject target, Vector3 point, Vector3 normal)
    {
        if (PickSplitPlane(target, point, normal)) ProfilePicksFace = false;
        else Status = "That is the cut itself - click a side of the part";
    }

    /// <summary>The side that stays, as a plane facing it: what is in front of it is shown.</summary>
    private (Vector3 Normal, float Offset) ProfileStays =>
        profileKeep == SplitKeep.Front ? (splitNormal, splitOffset) : (-splitNormal, -splitOffset);

    /// <summary>Whether a point is on the side Profile has taken away, where nothing can be pointed at.</summary>
    public bool TakenAwayByProfile(Vector3 point)
    {
        if (!ProfileCuts) return false;
        var (normal, offset) = ProfileStays;
        return Vector3.Dot(point, normal) < offset - 0.01f;
    }

    /// <summary>
    /// The parts to be drawn cut: those with something on the side that is taken away. The rest are
    /// left as they are, whole and with their outline.
    /// </summary>
    /// <param name="whole">Being dragged just now, and shown whole to be seen where they go.</param>
    public IReadOnlyList<SceneObject> ProfileSubjects(IReadOnlyCollection<SceneObject> whole)
    {
        var (normal, offset) = ProfileStays;
        return Scene.Shown.Where(o => !whole.Contains(o) && Reach(o.WorldBounds, -normal) > -offset + 1e-4f).ToList();
    }

    /// <summary>How far a box goes in a direction, from the plate's origin.</summary>
    private static float Reach(Bounds box, Vector3 way) =>
        Vector3.Dot(box.Center, way) + (MathF.Abs(way.X) * box.Size.X + MathF.Abs(way.Y) * box.Size.Y + MathF.Abs(way.Z) * box.Size.Z) / 2f;

    /// <summary>Everything the plane may go through: what is shown for Profile, what is selected for Split.</summary>
    private Bounds PlaneBounds()
    {
        if (!isProfile) return SelectionWorldBounds();
        var bounds = Bounds.Empty;
        foreach (var o in Scene.Shown) bounds = bounds.Union(o.WorldBounds);
        return bounds;
    }

    /// <summary>What the plane is drawn round and its handles stand on. A tool with a plane of its own, as Extrude down has, is about the selection.</summary>
    public IReadOnlyList<SceneObject> PlaneSubjects => ProfileCuts ? Scene.Shown : Scene.Selection;

    /// <summary>After any step, undone or done: what is on the plate has changed under the plane.</summary>
    private void WireProfile()
    {
        Undo.Changed += () =>
        {
            if (!isProfile) return;
            // The history is emptied for another project, whose parts may all be on the wrong side.
            if (!Undo.CanUndo && !Undo.CanRedo) CloseProfile();
            else FollowSceneUnderProfile();
        };
        Scene.Objects.CollectionChanged += (_, _) => { if (isProfile) Raise(nameof(ProfileCuts)); };
        PropertyChanged += (_, e) => { if (isProfile && e.PropertyName is nameof(AnyHidden)) FollowSceneUnderProfile(); };
    }

    private void FollowSceneUnderProfile()
    {
        // The range follows the parts and the plane does not: its place is asked for, not worked out.
        if (PlaneBounds() is { IsEmpty: false } bounds)
        {
            var (min, max) = PlaneSplit.OffsetRange(bounds, splitNormal);
            SplitMinimum = MathF.Min(min, splitOffset);
            SplitMaximum = MathF.Max(max, splitOffset);
            Raise(nameof(SplitMinimum));
            Raise(nameof(SplitMaximum));
        }
        Raise(nameof(ProfileCuts));

        if (!ProfileCuts || Scene.Selection.Count == 0) return;
        var (normal, offset) = ProfileStays;
        if (Scene.Selection.All(o => Reach(o.WorldBounds, normal) <= offset))
            Status = "Now on the side Profile has taken away - its outline shows where, and its handles still move it";
    }

    public ICommand SaveProfileCommand => saveProfile ??= AsyncRelayCommand.Simple(SaveProfile, () => isProfile);

    public ICommand SetProfileColourCommand => setProfileColour ??= new RelayCommand(p =>
    {
        if (TryReadColour(p, out var colour)) ProfileColour = colour;
    });

    public ICommand PickProfileColourCommand => pickProfileColour ??= RelayCommand.Simple(() =>
    {
        var dialog = new ColourDialog(profileColour) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() == true && dialog.Result is { } picked) ProfileColour = picked;
    });

    /// <summary>Which side stays. One does always: with both there would be nothing to see into.</summary>
    public SplitKeep ProfileKeep => profileKeep;
    public bool ProfileKeepsFront { get => profileKeep == SplitKeep.Front; set { if (value) KeepInProfile(SplitKeep.Front); } }
    public bool ProfileKeepsBack { get => profileKeep == SplitKeep.Back; set { if (value) KeepInProfile(SplitKeep.Back); } }

    private void KeepInProfile(SplitKeep side)
    {
        profileKeep = side;
        Raise(nameof(ProfileKeepsFront));
        Raise(nameof(ProfileKeepsBack));
        Raise(nameof(ProfileKeep));
    }

    /// <summary>Takes the sheet of the plane out of the picture. Its handles stay, or it could not be moved.</summary>
    public bool HideProfilePlane
    {
        get => hideProfilePlane;
        set
        {
            Set(ref hideProfilePlane, value);
            Raise(nameof(SplitPlaneVisible));
        }
    }

    /// <summary>Whether what the plane goes through is marked in <see cref="ProfileColour"/>, or in each part's own.</summary>
    public bool ShowProfile { get => showProfile; set => Set(ref showProfile, value); }

    /// <summary>
    /// Whether a line goes round each part's cut face, here and in the picture. All in one colour, a
    /// wall and the floor it stands on are one shape without it.
    /// </summary>
    public bool OutlineProfile { get => outlineProfile; set => Set(ref outlineProfile, value); }

    public Vector3 ProfileColour { get => profileColour; set => Set(ref profileColour, value); }

    /// <summary>What the cut faces are drawn in; null for each part's own colour.</summary>
    public Vector3? CutFaceColour => showProfile ? profileColour : null;

    // The axis, for the buttons of both panels: Split's kept its own, and showed X with the plane across Z.
    public bool SplitAcrossX { get => splitAxis == Axis.X; set { if (value) SplitAxis = Axis.X; } }
    public bool SplitAcrossY { get => splitAxis == Axis.Y; set { if (value) SplitAxis = Axis.Y; } }
    public bool SplitAcrossZ { get => splitAxis == Axis.Z; set { if (value) SplitAxis = Axis.Z; } }

    private void RaiseProfile()
    {
        Raise(nameof(IsProfileOpen));
        Raise(nameof(ProfilePicksFace));
        RaiseProfileCuts();
    }

    /// <summary>With every tool taken up or put down, too.</summary>
    private void RaiseProfileCuts()
    {
        Raise(nameof(ProfileCuts));
        Raise(nameof(SplitPlaneVisible));
        RaiseProfileHandles();
    }

    private void RaiseProfileHandles()
    {
        Raise(nameof(ProfileHandles));
        Raise(nameof(ProfileHandlesAway));
        Raise(nameof(ShowPlaneBar));
    }

    private async Task SaveProfile()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save a picture of the profile",
            Filter = "PNG picture (*.png)|*.png",
            DefaultExt = ".png",
            FileName = SuggestedName() + " - profile.png",
            InitialDirectory = ProjectFolder()
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            Status = "Drawing the profile...";
            if (await ProfilePicture() is not { } png)
            {
                Status = showProfile ? "The plane goes through nothing here - no picture was saved"
                    : "There is nothing on this side of the plane to draw - no picture was saved";
                return;
            }
            await File.WriteAllBytesAsync(dialog.FileName, png);
            Status = $"Saved {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            Status = $"The picture was not saved: {ex.Message}";
        }
    }

    /// <summary>
    /// The profile as a PNG: seen square on to the plane, without perspective, however the view stands.
    /// Drawn rather than photographed, so it is as sharp in a small window and has no handles in it.
    /// With the profile shown it is the profile alone, without what stands behind the plane; without,
    /// all that stays. Null when there is none of it.
    /// </summary>
    internal Task<byte[]?> ProfilePicture(int longest = ProfilePictureSize)
    {
        // The mesh as it stands, and not the one before its transform: that turns a mirrored part the
        // right way out, and the faces of one that is not are taken for its far side and left out.
        var parts = Scene.Shown.Select(o => (World: o.ToWorldMesh(), Colour: o.ShownColour)).ToList();
        var (stays, offset) = ProfileStays;
        var marked = showProfile ? profileColour : (Vector3?)null;
        bool outlined = outlineProfile;

        return Task.Run(() =>
        {
            var pieces = parts.Select(p => (Piece: PlaneClip.KeepApart(p.World, Matrix4x4.Identity, stays, offset), p.Colour)).ToList();
            var layers = PlaneClip.Layers(pieces.Select(p => p.Piece.Face).ToList(), stays);

            var drawn = new List<(Mesh Mesh, Vector3 Colour, bool Lit)>();
            for (int i = 0; i < pieces.Count; i++)
            {
                var ((kept, face), colour) = pieces[i];
                if (marked is null) drawn.Add((kept, colour, true));
                // Where two overlap, the one the view shows on top.
                drawn.Add((MeshTransform.Transformed(face, Matrix4x4.CreateTranslation(-stays * (0.02f * (layers[i] + 1)))), marked ?? colour, false));
            }
            return MeshThumbnail.Flat(drawn, longest, -stays, Vector3.One,
                outlined ? pieces.SelectMany(p => PlaneClip.Outline(p.Piece.Face)).ToList() : null);
        });
    }
}
