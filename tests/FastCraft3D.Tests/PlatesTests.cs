using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The window with every plate in it: what it says of each, its pictures, and what a click does.</summary>
[Collection("Tool panels")]
public class PlatesTests
{
    private static readonly Vector3 Printer = new(200, 200, 200);

    private static SceneObject Part(string name, int plate, float x, Vector3 size, Vector3 colour = default) =>
        new(name, Primitives.Box(size.X, size.Y, size.Z)) { Plate = plate, Position = new Vector3(x, 0, size.Z / 2), Colour = colour };

    /// <summary>Two on the first plate, one on the second standing beside it, and one on the fourth too long for any.</summary>
    internal static List<SceneObject> Several() =>
    [
        Part("Base", 1, 0, new(80, 60, 20), new(0.9f, 0.3f, 0.2f)), Part("Lid", 1, 70, new(40, 60, 5), new(0.2f, 0.4f, 0.9f)),
        Part("Post", 2, 260, new(30, 30, 120), new(0.2f, 0.7f, 0.3f)),
        Part("Beam", 4, 600, new(250, 20, 20), new(0.8f, 0.7f, 0.2f)),
    ];

    private static void RunSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    [Fact]
    public void EachPlateInUseIsListedWithItsPartsAndWhetherTheyFit()
    {
        var objects = Several();
        objects[2].IsHidden = true;
        var plates = PlateOverview.Of(objects, Printer);

        Assert.Equal([1, 2, 4], plates.Select(p => p.Number));
        Assert.Equal([2, 1, 1], plates.Select(p => p.Objects.Count));
        Assert.Equal([true, true, false], plates.Select(p => p.Fits));
        Assert.Equal(new Vector3(130, 60, 20), plates[0].Size);

        // The first is left where it is; what stands beside the bed is brought onto it.
        Assert.Equal(Vector3.Zero, plates[0].By);
        Assert.Equal(-260, plates[1].By.X, 2);
    }

    [Fact]
    public void EveryPlateGetsAPictureOfItsOwn() => RunSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var dialog = new PlatesDialog(PlateOverview.Of(Several(), Printer), Printer, null, mm => $"{mm:0.#} mm");
        var frame = new DispatcherFrame();
        dialog.Drawn.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        dialog.Drawn.GetAwaiter().GetResult();

        var tiles = dialog.Tiles.Items.Cast<PlatesDialog.Tile>().ToList();
        Assert.Equal(3, tiles.Count);
        Assert.All(tiles, t => Assert.NotNull(t.Picture));
        Assert.Contains("130 mm x 60 mm x 20 mm", tiles[0].Detail);
        Assert.Contains("2 objects", tiles[0].Detail);
        Assert.Equal("Base\nLid", tiles[0].Names);

        // Red is on the first alone.
        Assert.Equal([true, false, false], tiles.Select(t => Has(t.Picture!, (r, g, b) => r > 120 && g < 90 && b < 90)));
        Assert.Equal([false, true, false], tiles.Select(t => Has(t.Picture!, (r, g, b) => g > 100 && r < 90 && b < 90)));

        // For looking at: FC_RIBBON names a folder to put the window's picture in.
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder)
        {
            (dialog.WindowStartupLocation, dialog.Left, dialog.Top, dialog.ShowActivated) = (System.Windows.WindowStartupLocation.Manual, -6000, -6000, false);
            dialog.Show();
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var content = (System.Windows.FrameworkElement)dialog.Content;
            var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            shot.Render(content);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot));
            using var file = System.IO.File.Create(System.IO.Path.Combine(folder, "plates-drawn.png"));
            encoder.Save(file);
        }
        dialog.Close();
    });

    private static bool Has(System.Windows.Media.Imaging.BitmapSource picture, Func<int, int, int, bool> colour)
    {
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        new System.Windows.Media.Imaging.FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pixels, picture.PixelWidth * 4, 0);
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] == 255 && colour(pixels[i + 2], pixels[i + 1], pixels[i])) return true;
        return false;
    }

    [Fact]
    public void AClickedPlateIsShownByItselfAndAllOfThemComeBack() => RunSta(() =>
    {
        var model = new MainViewModel();
        Assert.False(model.PlatesCommand.CanExecute(null));
        foreach (var o in Several()) model.Scene.Objects.Add(o);
        Assert.True(model.PlatesCommand.CanExecute(null));
        int framed = 0;
        model.ZoomExtentsRequested += () => framed++;

        model.ShowOnlyPlate(2);
        Assert.Equal(["Post"], model.Scene.Shown.Select(o => o.Name));
        Assert.Equal(2, model.ListPlate);

        // From one straight to another, whose parts were hidden until now.
        model.ShowOnlyPlate(1);
        Assert.Equal(["Base", "Lid"], model.Scene.Shown.Select(o => o.Name));

        model.ShowEveryPlate();
        Assert.Equal(4, model.Scene.Shown.Count());
        Assert.Null(model.ListPlate);
        Assert.Equal(3, framed);
    });
}
