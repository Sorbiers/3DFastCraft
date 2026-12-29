using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Render;
using FastCraft3D.ViewModels;
using HelixToolkit.Wpf.SharpDX;
using Xunit;

namespace FastCraft3D.Tests;

public class SketchPictureTests
{
    [Theory]
    [InlineData("7.2 m", 7200.0)]
    [InlineData("7,2 m", 7200.0)]
    [InlineData("720cm", 7200.0)]
    [InlineData("85", 85.0)]
    [InlineData("7,2 м", 7200.0)]
    [InlineData("7 m 20 cm", 7200.0)]
    [InlineData("23'0\"", 7010.4)]
    [InlineData("15' 4\"", 4673.6)]
    [InlineData("15′4″", 4673.6)]
    [InlineData("15' 4 1/2\"", 4686.3)]
    [InlineData("15 ft 4", 4673.6)]
    [InlineData("3/4 in", 19.05)]
    [InlineData("12 inches", 304.8)]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("tall", null)]
    [InlineData("7 miles", null)]
    [InlineData("7 20", null)]
    [InlineData("-5 m", null)]
    [InlineData("1/0 m", null)]
    public void ALengthIsReadAsItIsWrittenOnADrawing(string text, double? mm)
    {
        var read = RealLength.Read(text);
        if (mm is null) Assert.Null(read);
        else Assert.Equal(mm.Value, read!.Value, 2);
    }

    [Fact]
    public void ANumberAloneIsInTheUnitOfTheApp() => Assert.Equal(2540, RealLength.Read("100", 25.4)!.Value, 3);

    [Fact]
    public void ThePictureComesToSizeByOneLengthAndItsWallsGoWithIt() => Sta(() =>
    {
        var model = Sketching();
        Assert.Null(model.SketchPicture);
        Load(model, WallTraceTests.Plan());

        // 400 x 300 on a plate of 200: nine tenths of it, in the middle.
        Assert.Equal(new Vector2(180, 135), model.SketchPicture!.Size);
        Assert.Equal(Vector2.Zero, model.SketchPicture.At);

        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        Assert.Equal(2, model.CurrentSketch.Loops.Count);
        var outside = model.CurrentSketch.Loops.MaxBy(l => MathF.Abs(Polygon2.SignedArea(l)))!;
        // The walls stand from 40 to 360 across and from 40 to 260 down, half a sample either way.
        Assert.Equal(-72f, outside.Min(p => p.X), 0.3f);
        Assert.Equal(49.5f, outside.Max(p => p.Y), 0.3f);

        // The outside of them, 144 on the plate, is 7.2 m: at 1:100 it is half what it was.
        model.SketchSizing = true;
        model.PlaceSizePoint(new(-72, -60));
        Assert.False(model.HasSizeLine);
        model.MoveSketchCursor(new(10, -60));
        Assert.Equal(5, model.SketchSizeLines!.Count);
        model.PlaceSizePoint(new(72, -60));
        Assert.False(model.SketchApplySizeCommand.CanExecute(null));
        model.SketchRealLength = "7.2 m";
        Assert.Contains("7200 mm on the plate", model.SketchSizeSaid);
        Assert.Contains("at 1:48 it would fit", model.SketchSizeSaid);
        model.ModelScaleText = "100";
        Assert.Contains("72 mm on the plate", model.SketchSizeSaid);
        Assert.DoesNotContain("would fit", model.SketchSizeSaid);
        model.SketchApplySizeCommand.Execute(null);
        Assert.False(model.SketchSizing);
        Assert.Null(model.SketchSizeLines);
        Assert.Equal(90f, model.SketchPicture.Size.X, 2);
        Assert.Equal(-36f, outside.Min(p => p.X), 0.2f);

        // Moved, they go with it too; a drag that puts it down again draws nothing.
        model.SketchMovesPicture = true;
        model.DragSketchPicture(model.SketchPictureAt, new(1, 1), new(11, 6));
        Assert.Equal(new Vector2(10, 5), model.SketchPicture.At);
        Assert.Equal(-26f, outside.Min(p => p.X), 0.2f);
        Assert.True(model.CancelActiveTool());
        Assert.False(model.SketchMovesPicture);
        Assert.True(model.IsSketchMode);

        // Out of the sketch it is out of sight, and there again for the next one.
        model.DoneSketchCommand.Execute(null);
        Assert.Null(model.SketchPicture);
        model.BeginSketchCommand.Execute(null);
        Assert.NotNull(model.SketchPicture);
        model.SketchRemovePictureCommand.Execute(null);
        Assert.Null(model.SketchPicture);
        Assert.Equal(2, model.CurrentSketch.Loops.Count);
    });

    [Fact]
    public void FoundAgainTheWallsTakeThePlaceOfTheLastAndOnesCorrectedAreLeftAlone() => Sta(() =>
    {
        var model = Sketching();
        Load(model, WallTraceTests.Plan());
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        var first = model.CurrentSketch.Loops.ToList();

        // Thicker than the wall inside, which goes.
        model.TraceThinnest = 14f;
        Finish(() => model.Traced);
        Assert.Equal(2, model.CurrentSketch.Loops.Count);
        Assert.Equal(10, model.CurrentSketch.Loops.Sum(l => l.Count));
        Assert.DoesNotContain(model.CurrentSketch.Loops, first.Contains);

        model.CurrentSketch.MoveHandle(0, 0, model.CurrentSketch.Loops[0][0] + new Vector2(-1, 1));
        var corrected = model.CurrentSketch.Loops.ToList();
        model.TraceThinnest = 6f;
        Finish(() => model.Traced);
        Assert.Equal(corrected, model.CurrentSketch.Loops);
        Assert.Contains("changed by hand", model.SketchMessage);

        // Asked for, they are found again; and Undo takes them back in one step.
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        Assert.Equal(18, model.CurrentSketch.Loops.Sum(l => l.Count));
        model.UndoSketch();
        Assert.Empty(model.CurrentSketch.Loops);
        Assert.False(model.HasSketchTrace);
    });

    [Fact]
    public void CurvedItIsTracedAgainAsItIsAndNoiseIsRefusedWithTheSlidersThere() => Sta(() =>
    {
        const int w = 200;
        var disc = new float[w * w];
        for (int y = 0; y < w; y++)
            for (int x = 0; x < w; x++) disc[y * w + x] = Math.Clamp(80.5f - Vector2.Distance(new(x + 0.5f, y + 0.5f), new(100, 100)), 0, 1);
        var model = Sketching();
        Load(model, new Greyscale(w, w, disc));
        Assert.False(model.HasTraceSettings);
        model.TraceCurved = true;
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        Assert.True(model.HasTraceSettings);
        // 160 of 200 samples on 180 mm.
        var round = Assert.Single(model.CurrentSketch.Loops);
        Assert.All(round, p => Assert.Equal(72f, p.Length(), 0.4f));
        model.TraceStraight = true;
        Finish(() => model.Traced);
        Assert.NotSame(round, Assert.Single(model.CurrentSketch.Loops));

        // Grain all over, as in a photo.
        var grain = Enumerable.Range(0, 400 * 400).Select(i => (i % 400 / 5 + i / 400 / 5) % 2 == 0 ? 1f : 0f).ToArray();
        model.CurrentSketch.Clear();
        Load(model, new Greyscale(400, 400, grain));
        model.TraceCurved = true;
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        Assert.Contains("too much detail", model.SketchMessage);
        Assert.True(model.CurrentSketch.IsEmpty);
        Assert.True(model.HasTraceSettings);
    });

    [Fact]
    public void ACutOutIsTracedByItsDarkPartsOrAsOneShape() => Sta(() =>
    {
        var model = Sketching();
        Load(model, WallTraceTests.Plan());
        Assert.False(model.TraceHasShape);

        string file = Path.Combine(Path.GetTempPath(), $"face-{Guid.NewGuid():N}.png");
        try
        {
            PictureTraceTests.SaveCutOut(PictureTraceTests.Disc(20, 230), file);
            model.LoadSketchPicture(file);
            Finish(() => model.PictureRead);
        }
        finally { File.Delete(file); }
        Assert.True(model.TraceHasShape);
        Assert.False(model.TraceShapeOnly);
        model.TraceCurved = true;
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        Assert.Equal(2, model.CurrentSketch.Loops.Count);
        model.TraceShapeOnly = true;
        Finish(() => model.Traced);
        Assert.Single(model.CurrentSketch.Loops);
    });

    [Fact]
    public void TheWallsStandUpClosed() => Sta(() =>
    {
        var model = Sketching();
        Load(model, WallTraceTests.Plan(1.5f));
        model.SketchTraceCommand.Execute(null);
        Finish(() => model.Traced);
        model.SketchHeight = 30f;
        model.SketchExtrudeCommand.Execute(null);
        var walls = Assert.Single(model.Scene.Objects).ToWorldMesh();
        Assert.True(walls.CheckHealth().IsPrintable);
        Assert.Equal(30f, walls.Positions.Max(p => p.Z) - walls.Positions.Min(p => p.Z), 2);
    });

    [Fact]
    public void AFileThatIsNoPictureIsRefusedInWords() => Sta(() =>
    {
        var model = Sketching();
        string file = Path.Combine(Path.GetTempPath(), $"no-{Guid.NewGuid():N}.png");
        File.WriteAllText(file, "not a picture");
        try
        {
            model.LoadSketchPicture(file);
            Finish(() => model.PictureRead);
        }
        finally { File.Delete(file); }
        Assert.False(model.HasSketchPicture);
        Assert.Contains("Could not read", model.SketchMessage);
    });

    [Fact]
    public void OutlinesTakenAwayLeaveTheOthersToBeTakenBackAsTheyCame()
    {
        static List<Vector2> Box(float x) => [new(x, 0), new(x + 5, 0), new(x + 5, 5), new(x, 5)];
        var sketch = new Geometry.Sketches.Sketch();
        sketch.AddOutlines([Box(0), Box(10)], 0.01f);
        sketch.AddOutlines([Box(20), Box(30)], 0.01f);
        var gone = sketch.Loops.GetRange(2, 2);
        sketch.AddOutlines([Box(40), Box(50)], 0.01f);
        sketch.Remove(gone);
        Assert.Equal(4, sketch.Loops.Count);
        sketch.Undo();
        Assert.Equal([0f, 10f], sketch.Loops.Select(l => l[0].X));
        sketch.Undo();
        Assert.True(sketch.IsEmpty);
    }

    /// <summary>Drawn for real, in a window off the screen: its top is away from you, its colors are its own, and it lets the view through.</summary>
    [Fact]
    public void ItLiesOnThePlateTheRightWayUpInItsOwnColors() => ViewportRevivalTests.OnAWindow((window, view, effects) =>
    {
        // Red to the left above and green to the right, blue below.
        var pixels = new byte[4 * 4 * 4];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                pixels[(y * 4 + x) * 4 + (y >= 2 ? 0 : x < 2 ? 2 : 1)] = 255;
                pixels[(y * 4 + x) * 4 + 3] = 255;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 16)));
        using var png = new MemoryStream();
        encoder.Save(png);

        view.BackgroundColor = Colors.White;
        view.Camera = new HelixToolkit.Wpf.SharpDX.OrthographicCamera
        {
            Position = new Point3D(0, 0, 100), LookDirection = new Vector3D(0, 0, -100), UpDirection = new Vector3D(0, 1, 0), Width = 60, NearPlaneDistance = 1, FarPlaneDistance = 500
        };
        var root = new GroupModel3D();
        view.Items.Add(root);
        using var renderer = new SceneRenderer(root, new Scene());
        var bytes = png.ToArray();
        window.Show();
        ViewportRevivalTests.Wait(() => ViewportRevivalTests.Canvas(view)?.Source is System.Windows.Interop.D3DImage { PixelWidth: > 1 });
        if (ViewportRevivalTests.Canvas(view)?.Source is not System.Windows.Interop.D3DImage) return;

        int none = root.Children.Count;
        renderer.ShowSketchPicture(new(bytes, Vector2.Zero, new(40, 40), 1f));
        ViewportRevivalTests.Wait(() => false, 1);
        // 300 across is 60 mm: 5 to a millimetre, the middle at 150, 100.
        Near(Color.FromRgb(255, 0, 0), At(view, -14, 14));
        Near(Color.FromRgb(0, 255, 0), At(view, 14, 14));
        Near(Color.FromRgb(0, 0, 255), At(view, 0, -14));
        Near(Colors.White, At(view, 25, 0));

        // The same one, elsewhere and faint.
        renderer.ShowSketchPicture(new(bytes, new(10, 0), new(20, 20), 0.5f));
        ViewportRevivalTests.Wait(() => false, 0.6);
        Assert.Equal(none + 1, root.Children.Count);
        Near(Color.FromRgb(255, 128, 128), At(view, 3, 7));
        Near(Colors.White, At(view, -14, 14));

        renderer.ShowSketchPicture(null);
        Assert.Equal(none, root.Children.Count);
    });

    private static void Near(Color wanted, Color seen) =>
        Assert.True(Math.Abs(wanted.R - seen.R) < 30 && Math.Abs(wanted.G - seen.G) < 30 && Math.Abs(wanted.B - seen.B) < 30, $"{seen} for {wanted}");

    private static Color At(Viewport3DX view, double x, double y)
    {
        var source = ViewportRevivalTests.Canvas(view)!.Source;
        var drawing = new DrawingVisual();
        using (var into = drawing.RenderOpen()) into.DrawImage(source, new Rect(0, 0, 300, 200));
        var bitmap = new RenderTargetBitmap(300, 200, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)(150 + x * 5), (int)(100 - y * 5), 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static MainViewModel Sketching()
    {
        var model = new MainViewModel { LeavesTheComputerAlone = true, PlateWidth = 200, PlateDepth = 200 };
        model.BeginSketchCommand.Execute(null);
        return model;
    }

    private static void Load(MainViewModel model, Greyscale ink)
    {
        string file = Path.Combine(Path.GetTempPath(), $"plan-{Guid.NewGuid():N}.png");
        try
        {
            Save(ink, file);
            model.LoadSketchPicture(file);
            Finish(() => model.PictureRead);
        }
        finally { File.Delete(file); }
        Assert.True(model.HasSketchPicture, model.SketchMessage);
    }

    internal static void Save(Greyscale ink, string file)
    {
        var pixels = ink.Samples.Select(s => (byte)MathF.Round(255 * (1 - s))).ToArray();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(ink.Width, ink.Height, 96, 96, PixelFormats.Gray8, null, pixels, ink.Width)));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>Waits for work that comes back to this thread to finish, with the thread free to be come back to.</summary>
    internal static void Finish(Func<Task> work)
    {
        var frame = new DispatcherFrame();
        var end = DateTime.UtcNow.AddSeconds(30);
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        clock.Tick += (_, _) => frame.Continue = !work().IsCompleted && DateTime.UtcNow < end;
        clock.Start();
        Dispatcher.PushFrame(frame);
        clock.Stop();
        Assert.True(work().IsCompletedSuccessfully);
    }

    private static void Sta(Action test)
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { test(); }
            catch (Exception ex) { fault = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }
}
