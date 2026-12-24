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
/// Profile: Split's plane, to look inside with rather than to cut with. One side is taken away, what
/// the plane goes through is marked in a colour, and it can be saved as a picture.
///
/// It is Split's mode with a flag, as Split with connectors is, for the plane, its handles and its
/// preview are the same ones. Nothing of it may reach ApplySplit: that would cut the model.
/// </summary>
public sealed partial class MainViewModel
{
    private const int ProfilePictureSize = 2400;

    private bool isProfile;
    private SplitKeep profileKeep = SplitKeep.Back;
    private bool hideProfilePlane;
    private bool showProfile = true;
    private bool outlineProfile;
    private Vector3 profileColour = Palette.WarningSwatches[0].Colour;
    private ICommand? beginProfile, closeProfile, saveProfile, setProfileColour, pickProfileColour;

    public bool IsProfileMode => isSplitMode && isProfile;

    /// <summary>Split's own panel, which has the button that cuts.</summary>
    public bool IsSplitPanelOpen => isSplitMode && !isProfile;

    public ICommand BeginProfileCommand => beginProfile ??= Track(RelayCommand.Simple(() =>
    {
        SplitWithConnectors = false;
        profileTookAll = false;
        if (Scene.Selection.Count == 0 && TakeAllForProfile()) RefreshSelection();
        SetProfile(true);
        BeginSplit();
        Status = "Slide or turn the plane to look inside - nothing is cut";
    }, () => Scene.Objects.Any(o => !o.IsHidden)));

    public ICommand CloseProfileCommand => closeProfile ??= RelayCommand.Simple(EndProfile);

    /// <summary>Whether everything is selected only because nothing was: it is let go of again at the end.</summary>
    private bool profileTookAll;

    /// <summary>Nothing selected means everything shown, both as the profile opens and if the selection is lost under it.</summary>
    private bool TakeAllForProfile()
    {
        foreach (var o in Scene.Objects.Where(o => !o.IsHidden)) o.IsSelected = true;
        return profileTookAll = Scene.Selection.Count > 0;
    }

    /// <summary>Not in the setter of IsSplitMode: another tool taking over sets that too, and wants the selection.</summary>
    private void EndProfile()
    {
        IsSplitMode = false;
        if (!profileTookAll) return;

        profileTookAll = false;
        if (Scene.Objects.Any(o => !o.IsHidden && !o.IsSelected)) return; // chosen since
        Scene.ClearSelection();
        RefreshSelection();
    }

    public ICommand SaveProfileCommand => saveProfile ??= AsyncRelayCommand.Simple(SaveProfile, () => IsProfileMode);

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
    public bool ProfileKeepsFront { get => profileKeep == SplitKeep.Front; set { if (value) KeepInProfile(SplitKeep.Front); } }
    public bool ProfileKeepsBack { get => profileKeep == SplitKeep.Back; set { if (value) KeepInProfile(SplitKeep.Back); } }

    private void KeepInProfile(SplitKeep side)
    {
        profileKeep = side;
        Raise(nameof(ProfileKeepsFront));
        Raise(nameof(ProfileKeepsBack));
        Raise(nameof(SplitKeep));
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

    /// <summary>Whether the cut faces are outlined now: Split's never are.</summary>
    public bool CutFacesOutlined => IsProfileMode && outlineProfile;

    public Vector3 ProfileColour { get => profileColour; set => Set(ref profileColour, value); }

    /// <summary>What the cut faces are drawn in; null for each part's own colour.</summary>
    public Vector3? CutFaceColour => IsProfileMode && showProfile ? profileColour : null;

    // The axis, for the buttons of both panels: Split's kept its own, and showed X with the plane across Z.
    public bool SplitAcrossX { get => splitAxis == Axis.X; set { if (value) SplitAxis = Axis.X; } }
    public bool SplitAcrossY { get => splitAxis == Axis.Y; set { if (value) SplitAxis = Axis.Y; } }
    public bool SplitAcrossZ { get => splitAxis == Axis.Z; set { if (value) SplitAxis = Axis.Z; } }

    private void SetProfile(bool on)
    {
        if (isProfile == on) return;
        isProfile = on;
        RaiseProfile();
    }

    private void RaiseProfile()
    {
        Raise(nameof(IsProfileMode));
        Raise(nameof(IsSplitPanelOpen));
        Raise(nameof(SplitKeep));
        Raise(nameof(SplitOffcut));
        Raise(nameof(SplitFillsCut));
        Raise(nameof(SplitOffcutApplies));
        Raise(nameof(SplitCutFaceApplies));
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
        var parts = Scene.Selection.Select(o => (World: o.ToWorldMesh(), Colour: o.ShownColour)).ToList();
        var (stays, offset) = profileKeep == SplitKeep.Front ? (splitNormal, splitOffset) : (-splitNormal, -splitOffset);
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
