using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Render;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Split's plane to look inside with: it never cuts, and its picture is of what is there.</summary>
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
        Assert.False(model.BeginProfileCommand.CanExecute(null));
        var part = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);

        model.BeginProfileCommand.Execute(null);
        Assert.True(model.IsProfileMode && model.IsSplitMode && !model.IsSplitPanelOpen);

        Assert.False(model.ApplyActiveTool());
        Assert.False(model.ApplySplitCommand.CanExecute(null));
        model.ApplySplitCommand.Execute(null);
        Assert.Same(part, Assert.Single(model.Scene.Objects));
        Assert.False(model.Undo.CanUndo);

        Assert.True(model.CancelActiveTool());
        Assert.False(model.IsProfileMode);
    });

    /// <summary>Nothing selected is everything shown, and nothing is selected again afterwards.</summary>
    [Fact]
    public void WithNothingSelectedItLooksIntoEverythingShown() => WithModel(model =>
    {
        var one = Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        var two = Add(model, Primitives.Box(20, 20, 20), new Vector3(40, 0, 0), Vector3.One);
        var hidden = Add(model, Primitives.Box(20, 20, 20), new Vector3(90, 0, 0), Vector3.One);
        hidden.IsHidden = true;
        model.Scene.ClearSelection();
        model.RefreshSelection();

        Assert.True(model.BeginProfileCommand.CanExecute(null));
        model.BeginProfileCommand.Execute(null);
        Assert.True(model.IsProfileMode);
        Assert.Equal([one, two], model.Scene.Selection);

        // A click beside the parts lets go of them, but not of the profile.
        model.Scene.ClearSelection();
        model.RefreshSelection();
        Assert.Equal([one, two], model.Scene.Selection);

        model.CloseProfileCommand.Execute(null);
        Assert.False(model.IsProfileMode);
        Assert.Empty(model.Scene.Selection);

        // What was selected before stays so, by the button and by Escape.
        two.IsSelected = true;
        model.RefreshSelection();
        model.BeginProfileCommand.Execute(null);
        Assert.Equal([two], model.Scene.Selection);
        Assert.True(model.CancelActiveTool());
        Assert.Equal([two], model.Scene.Selection);
    });

    [Fact]
    public void OneSideIsAlwaysHiddenAndTheCutFilledAndSplitKeepsItsOwnChoices() => WithModel(model =>
    {
        Add(model, Primitives.Box(20, 20, 20), default, Vector3.One);
        model.SplitFillsCut = false;

        model.BeginProfileCommand.Execute(null);
        Assert.Equal((SplitKeep.Back, SplitOffcut.Hidden, true), (model.SplitKeep, model.SplitOffcut, model.SplitFillsCut));
        model.ProfileKeepsFront = true;
        Assert.Equal(SplitKeep.Front, model.SplitKeep);

        Assert.NotNull(model.CutFaceColour);
        model.ShowProfile = false;
        Assert.Null(model.CutFaceColour);

        Assert.True(model.SplitPlaneVisible);
        model.HideProfilePlane = true;
        Assert.False(model.SplitPlaneVisible);
        model.CloseProfileCommand.Execute(null);

        model.BeginSplitCommand.Execute(null);
        Assert.True(model.IsSplitPanelOpen && model.SplitPlaneVisible);
        Assert.Equal((SplitKeep.Both, SplitOffcut.Faded, false), (model.SplitKeep, model.SplitOffcut, model.SplitFillsCut));
        Assert.True(model.ApplySplitCommand.CanExecute(null));
    });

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

        model.BeginProfileCommand.Execute(null);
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
        model.BeginProfileCommand.Execute(null);
        model.SplitAxis = Axis.X;

        (byte R, byte G, byte B) Joint()
        {
            var (pixels, width, height) = Decode(model.ProfilePicture(800).Result!);
            int i = (height / 2 * width + width / 2) * 4;
            return (pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        Assert.False(model.CutFacesOutlined);
        Assert.Equal(((byte)255, (byte)20, (byte)13), Joint());
        model.OutlineProfile = true;
        Assert.True(model.CutFacesOutlined);
        Assert.True(Joint().R < 160, $"{Joint()}");

        model.CloseProfileCommand.Execute(null);
        model.BeginSplitCommand.Execute(null);
        Assert.False(model.CutFacesOutlined);
    });

    /// <summary>A mirrored part is wound the other way before it is placed, and must not be drawn inside out.</summary>
    [Fact]
    public void AMirroredPartIsDrawnAsAnyOther() => WithModel(model =>
    {
        var part = Add(model, Primitives.Box(20, 20, 20), default, new Vector3(0.1f, 0.2f, 0.9f));
        model.BeginProfileCommand.Execute(null);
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
