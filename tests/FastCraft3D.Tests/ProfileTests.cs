using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.Render;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>A plane to look inside with: it never cuts, it is in nobody's way, and its picture is of what is there.</summary>
public class ProfileTests
{
    private static void WithModel(Action<MainViewModel> body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(new MainViewModel { LeavesTheComputerAlone = true }); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static SceneObject Add(MainViewModel model, Mesh mesh, Vector3 at, Vector3 colour)
    {
        var o = new SceneObject("Part", mesh) { Position = at, Colour = colour };
        model.Scene.Objects.Add(o);
        o.IsSelected = true;
        return o;
    }

    [Fact]
    public void ItNeverCutsNotByEnterNorByTheSplitButton() => WithModel(model =>
    {
        // Nothing to look into, and the button comes up again.
        int told = 0;
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.IsProfileOpen)) told++; };
        model.IsProfileOpen = true;
        Assert.Equal((false, 1), (model.IsProfileOpen, told));

        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.IsProfileOpen = true;
        Assert.True(model.IsProfileOpen && model.ProfileCuts && !model.IsSplitPanelOpen);

        Assert.False(model.ApplyActiveTool());
        Assert.False(model.ApplySplitCommand.CanExecute(null));
        model.ApplySplitCommand.Execute(null);
        Assert.Same(part, Assert.Single(model.Scene.Objects));
        Assert.False(model.Undo.CanUndo);

        Assert.True(model.CancelActiveTool());
        Assert.False(model.IsProfileOpen);
        Assert.False(model.CancelActiveTool());
    });

    /// <summary>It is a way of looking and not a tool: nothing stands down for it.</summary>
    [Fact]
    public void WithItOpenPartsAreSelectedMovedAndChangedAndThePlaneStaysPut() => WithModel(model =>
    {
        var one = Add(model, Primitives.Box(20, 20, 20), new Vector3(0, 0, 10), Vector3.One);
        var two = Add(model, Primitives.Box(20, 20, 20), new Vector3(60, 0, 10), Vector3.One);
        model.RefreshSelection();
        model.IsProfileOpen = true;
        model.SplitAxis = Axis.X;
        model.SplitOffset = 5;

        Assert.True(model.NothingInHand && !model.IsToolRunning);
        // The plane's handles are out while no part has its own.
        Assert.Empty(model.Scene.Selection);
        Assert.True(model.ProfileHandles && model.ShowPlaneBar && !model.ShowManipulatorBar);
        one.IsSelected = true;
        model.RefreshSelection();
        Assert.True(!model.ProfileHandles && !model.ShowPlaneBar && model.ShowManipulatorBar && model.ProfileHandlesAway);

        // Moved far along the plane's own way, which stays: neither back to the middle nor held in by the parts.
        Move(model, one, new Vector3(-100, 0, 10));
        Assert.Equal(5f, model.SplitOffset);
        Move(model, two, new Vector3(-60, 0, 10));
        Assert.Equal(5f, model.SplitOffset);
        Assert.True(model.SplitMinimum <= -110 && model.SplitMaximum >= 5);

        Assert.True(model.DeleteCommand.CanExecute(null));
        model.DeleteCommand.Execute(null);
        Assert.Same(two, Assert.Single(model.Scene.Objects));
        Assert.True(model.IsProfileOpen);
        model.UndoCommand.Execute(null);
        Assert.Equal(2, model.Scene.Objects.Count);
        Assert.Equal(5f, model.SplitOffset);
    });

    [Fact]
    public void OnlyWhatReachesTheSideTakenAwayIsCutAndWhatIsDraggedIsWhole() => WithModel(model =>
    {
        var left = Add(model, Primitives.Box(20, 20, 20), new Vector3(-40, 0, 10), Vector3.One);
        var across = Add(model, Primitives.Box(20, 20, 20), new Vector3(0, 0, 10), Vector3.One);
        var right = Add(model, Primitives.Box(20, 20, 20), new Vector3(40, 0, 10), Vector3.One);
        var hidden = Add(model, Primitives.Box(20, 20, 20), new Vector3(0, 40, 10), Vector3.One);
        hidden.IsHidden = true;
        model.IsProfileOpen = true;
        model.SplitAxis = Axis.X;
        model.SplitOffset = 0;

        // The far half stays: right of the plane is taken away.
        Assert.Equal(SplitKeep.Back, model.ProfileKeep);
        Assert.Equal([across, right], model.ProfileSubjects([]));
        Assert.Equal([right], model.ProfileSubjects([across]));
        Assert.True(model.TakenAwayByProfile(new Vector3(5, 0, 0)));
        Assert.False(model.TakenAwayByProfile(new Vector3(-5, 0, 0)));

        model.ProfileKeepsFront = true;
        Assert.Equal([left, across], model.ProfileSubjects([]));
        Assert.True(model.TakenAwayByProfile(new Vector3(-5, 0, 0)));

        // Turned, it goes by the box as the plane sees it.
        model.SplitYaw = 45;
        Assert.Contains(across, model.ProfileSubjects([]));

        // Dropped where it cannot be seen, that is said.
        model.SplitYaw = 0;
        model.SplitOffset = 0;
        right.IsSelected = true;
        model.RefreshSelection();
        Move(model, right, new Vector3(-80, 0, 10));
        Assert.Contains("taken away", model.Status);
    });

    /// <summary>A tool wants the part whole, and the tape wants it open.</summary>
    [Fact]
    public void AToolIsGivenPartsWholeAndTheTapeTheCut() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.IsProfileOpen = true;
        part.IsSelected = true;
        model.RefreshSelection();

        model.BeginMeasureCommand.Execute(null);
        Assert.True(model.IsMeasureMode && model.ProfileCuts && model.SplitPlaneVisible && !model.ProfileHandles);
        Assert.True(model.CancelActiveTool()); // the tape first
        Assert.True(!model.IsMeasureMode && model.IsProfileOpen);

        // A tool with a plane of its own has it round what is selected, not round all the plate.
        Assert.Single(model.PlaneSubjects);
        Add(model, Primitives.Box(20, 20, 20), new Vector3(80, 0, 0), Vector3.One).IsSelected = false;
        Assert.Equal(2, model.PlaneSubjects.Count);
        model.IsLayMode = true;
        Assert.Same(part, Assert.Single(model.PlaneSubjects));
        Assert.True(model.IsProfileOpen && !model.ProfileCuts && !model.SplitPlaneVisible);
        Assert.False(model.TakenAwayByProfile(new Vector3(0, 0, 50)));
        model.IsLayMode = false;
        Assert.True(model.ProfileCuts);
    });

    [Fact]
    public void SplitTakesThePlaneOverAndKeepsItsOwnChoices() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.SplitFillsCut = false;
        model.IsProfileOpen = true;
        model.ProfileKeepsFront = true;
        Assert.Equal(SplitKeep.Front, model.ProfileKeep);

        Assert.NotNull(model.CutFaceColour);
        model.ShowProfile = false;
        Assert.Null(model.CutFaceColour);
        Assert.True(model.SplitPlaneVisible);
        model.HideProfilePlane = true;
        Assert.False(model.SplitPlaneVisible);

        part.IsSelected = true;
        model.RefreshSelection();
        model.BeginSplitCommand.Execute(null);
        Assert.True(model.IsSplitPanelOpen && model.SplitPlaneVisible && !model.IsProfileOpen);
        Assert.Equal((SplitKeep.Both, SplitOffcut.Faded, false), (model.SplitKeep, model.SplitOffcut, model.SplitFillsCut));
        Assert.True(model.ApplySplitCommand.CanExecute(null));

        // And the other way round.
        model.IsProfileOpen = true;
        Assert.True(model.IsProfileOpen && !model.IsSplitMode);
    });

    [Fact]
    public void ThePlaneGoesOnAFaceClickedOnlyWhenAsked() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.ProfilePicksFace = true;
        Assert.False(model.ProfilePicksFace); // not open
        model.IsProfileOpen = true;
        model.ProfilePicksFace = true;

        // The cut itself is no face of the part's.
        model.PutProfileOn(part, new Vector3(1, 1, 0), Vector3.UnitZ);
        Assert.True(model.ProfilePicksFace);
        Assert.Contains("the cut itself", model.Status);

        model.PutProfileOn(part, new Vector3(10, 1, 1), Vector3.UnitX);
        Assert.False(model.ProfilePicksFace);
        Assert.Equal((Vector3.UnitX, 10f), (model.SplitNormal, model.SplitOffset));

        model.ProfilePicksFace = true;
        Assert.True(model.CancelActiveTool());
        Assert.True(model.IsProfileOpen && !model.ProfilePicksFace);
    });

    /// <summary>Another project's parts may all be on the side that is taken away: an empty plate, for all anybody can see.</summary>
    [Fact]
    public void AnotherProjectClosesIt() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.IsProfileOpen = true;
        Move(model, part, new Vector3(5, 0, 0));
        model.UndoCommand.Execute(null);
        Assert.True(model.IsProfileOpen);
        model.Undo.Clear();
        Assert.False(model.IsProfileOpen);
    });

    private static void Move(MainViewModel model, SceneObject o, Vector3 to)
    {
        var before = TransformState.Capture(o);
        o.Position = to;
        model.Undo.Execute(TransformCommand.CreateIfChanged("Move", [o], [before])!);
    }

    /// <summary>
    /// A square pipe lying along X and a taller post beside it, to the back, cut across X and seen from
    /// the right: the back is on the right of the sheet, the bore is not marked, and all is to scale.
    /// With the profile shown the post, which is not cut, is not in it.
    /// </summary>
    [Fact]
    public void ThePictureIsTheSectionSquareOnAndToScale() => WithModel(model =>
    {
        var blue = new Vector3(0.1f, 0.2f, 0.9f);
        var pipe = LocalPipe();
        Add(model, pipe, new Vector3(0, -10, 10), blue);
        // Behind the plane, and so not cut: in its own colour.
        Add(model, Primitives.Box(10, 10, 40), new Vector3(-30, 15, 20), new Vector3(0.1f, 0.9f, 0.1f));

        model.IsProfileOpen = true;
        model.SplitAxis = Axis.X;
        model.SplitOffset = 0;

        // The profile alone: 20 mm both ways, at 86% of the sheet, and nothing on it but red and paper.
        var (pixels, width, height) = Decode(model.ProfilePicture(600).Result!);
        Assert.Equal(width, height);
        float perMm = 600 * 0.86f / 20f;
        int red = 0, paper = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 2] == 255 && pixels[i + 1] == 20 && pixels[i] == 13) red++;
            if (pixels[i + 2] == 255 && pixels[i + 1] == 255 && pixels[i] == 255) paper++;
        }
        Assert.InRange(red / (perMm * perMm), 300 * 0.98, 300 * 1.02);
        Assert.InRange(red + paper, width * height * 0.98, width * height);
        int middle = (height / 2 * width + width / 2) * 4;
        Assert.Equal(255, pixels[middle + 1]); // through the bore

        // With it off, all that stays: 40 mm both ways, from y -20 to 20 and z 0 to 40.
        model.ShowProfile = false;
        (pixels, width, height) = Decode(model.ProfilePicture(600).Result!);
        Assert.Equal(width, height);
        perMm = 600 * 0.86f / 40f;
        (byte R, byte G, byte B) At(float y, float z)
        {
            int px = (int)((width - 40 * perMm) / 2 + (y + 20) * perMm), py = (int)((height - 40 * perMm) / 2 + (40 - z) * perMm), i = (py * width + px) * 4;
            return (pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        Assert.Equal(((byte)26, (byte)51, (byte)230), At(-18, 10));     // the wall of the pipe, cut
        Assert.Equal(((byte)255, (byte)255, (byte)255), At(-10, 10));   // through the bore, paper
        Assert.Equal(((byte)255, (byte)255, (byte)255), At(-10, 30));   // over the pipe
        var post = At(15, 30);
        Assert.True(post.G > 60 && post.R < post.G / 4, $"the post is {post}");

        Assert.Null(FastCraft3D.Io.MeshThumbnail.Flat([], 600, Vector3.UnitX, Vector3.One));

        static Mesh LocalPipe() => FastCraft3D.Geometry.Csg.LocalCsg.Apply(
            Primitives.Box(60, 20, 20), Primitives.Box(80, 10, 10), FastCraft3D.Geometry.Csg.BooleanOp.Subtract);
    });

    [Fact]
    public void OutlinesPartTwoThatTouchAndAreOnlyThereWhenAskedFor() => WithModel(model =>
    {
        Add(model, Primitives.Box(20, 20, 10), new Vector3(0, 0, 5), Vector3.One);
        Add(model, Primitives.Box(20, 20, 10), new Vector3(0, 0, 15), Vector3.One);
        model.IsProfileOpen = true;
        model.SplitAxis = Axis.X;

        (byte R, byte G, byte B) Joint()
        {
            var (pixels, width, height) = Decode(model.ProfilePicture(800).Result!);
            int i = (height / 2 * width + width / 2) * 4;
            return (pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        Assert.Equal(((byte)255, (byte)20, (byte)13), Joint());
        model.OutlineProfile = true;
        Assert.True(Joint().R < 160, $"{Joint()}");
    });

    /// <summary>A mirrored part is wound the other way before it is placed, and must not be drawn inside out.</summary>
    [Fact]
    public void AMirroredPartIsDrawnAsAnyOther() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, new Vector3(0.1f, 0.2f, 0.9f));
        model.IsProfileOpen = true;
        model.SplitAxis = Axis.Z;
        model.SplitOffset = 2;
        model.ShowProfile = false;
        var plain = model.ProfilePicture(200).Result!;

        part.Scale = new Vector3(-1, 1, 1);
        Assert.Equal(plain, model.ProfilePicture(200).Result!);
    });

    private static (byte[] Pixels, int Width, int Height) Decode(byte[] png)
    {
        var frame = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        return (pixels, frame.PixelWidth, frame.PixelHeight);
    }
}
