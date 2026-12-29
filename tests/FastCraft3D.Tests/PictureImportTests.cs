using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

public class PictureImportTests
{
    internal static PictureImportDialog Open(byte[] bgra) => WithFile(bgra, file => new PictureImportDialog(PictureReader.Show(file), PictureImportOptions.Default));

    private static T WithFile<T>(byte[] bgra, Func<string, T> use)
    {
        string file = Path.Combine(Path.GetTempPath(), $"logo-{Guid.NewGuid():N}.png");
        try
        {
            PictureTraceTests.SaveCutOut(bgra, file);
            return use(file);
        }
        finally { File.Delete(file); }
    }

    /// <summary>A dark ring, 80 of 100 across with a hole of 30: made 40 wide it is a ring of 20 and 7.5 about its middle.</summary>
    [Fact]
    public void WhatIsDarkIsMadeSolidAtTheWidthAsked() => Sta(() =>
    {
        var dialog = Open(PictureTraceTests.Disc(20, 230));
        SketchPictureTests.Finish(() => dialog.Work);
        Assert.Single(dialog.Shapes);
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        var ring = Assert.Single(model.SolidsOf(@"C:\a\ring.png", dialog.Shapes, new(40f, 3f, false), n => n)!);
        Assert.Equal("ring", ring.Name);
        var mesh = ring.ToWorldMesh();
        Assert.True(mesh.CheckHealth().IsPrintable);
        Assert.Equal(40f, mesh.ComputeBounds().Size.X, 2);
        Assert.Equal(40f, mesh.ComputeBounds().Size.Y, 0.2f);
        Assert.Equal(3f, mesh.ComputeBounds().Size.Z, 3);
        Assert.InRange(mesh.ComputeSignedVolume() / (Math.PI * (20 * 20 - 7.5 * 7.5) * 3), 0.98, 1.02);

        // All of it as one shape: no hole. And its light part: the middle alone.
        ((CheckBox)dialog.FindName("ShapeCheck")).IsChecked = true;
        SketchPictureTests.Finish(() => dialog.Work);
        Assert.Empty(Assert.Single(dialog.Shapes).Holes);
        ((CheckBox)dialog.FindName("ShapeCheck")).IsChecked = false;
        ((CheckBox)dialog.FindName("InvertCheck")).IsChecked = true;
        SketchPictureTests.Finish(() => dialog.Work);
        Assert.Equal(30f, PictureImport.Size(dialog.Shapes).X, 1f);
    });

    /// <summary>Three bars, the way up they are in the picture: as one object, or one each.</summary>
    [Fact]
    public void ShapesApartAreOneObjectOrOneEach()
    {
        var ink = new float[100 * 100];
        foreach (var (at, tall) in new[] { (10, 80), (40, 50), (70, 20) })
            for (int y = 90 - tall; y < 90; y++) for (int x = at; x < at + 20; x++) ink[y * 100 + x] = 1f;
        var shapes = PictureImport.Shapes(new Greyscale(100, 100, ink), 0.5f, 1f, out bool much, out _);
        Assert.False(much);
        var one = Assert.Single(PictureImport.Build(shapes, new(80f, 2f, false))!).Mesh;
        Assert.True(one.CheckHealth().IsPrintable);
        // The tall one is on the left and they stand on one line below, as drawn.
        Assert.Equal((80f, 80f), (MathF.Round(one.ComputeBounds().Size.X), MathF.Round(one.ComputeBounds().Size.Y)));
        Assert.All(one.Positions.Where(p => p.Y > 20), p => Assert.True(p.X < -18));
        Assert.Equal(3, PictureImport.Build(shapes, new(80f, 2f, true))!.Count);
    }

    /// <summary>Two squares of 20 with 40 between them: on a base they are one piece, whatever the base, and stand on top of it.</summary>
    [Theory]
    [InlineData(PictureBase.Rectangle, 3f)]
    [InlineData(PictureBase.Rectangle, 0f)]
    [InlineData(PictureBase.Round, 3f)]
    [InlineData(PictureBase.Outline, 3f)]
    [InlineData(PictureBase.Outline, 0f)]
    [InlineData(PictureBase.Outline, 25f)]
    public void OnABaseAllOfItIsOnePiece(PictureBase kind, float margin)
    {
        var ink = new float[100 * 100];
        foreach (int at in new[] { 10, 70 })
            for (int y = 40; y < 60; y++) for (int x = at; x < at + 20; x++) ink[y * 100 + x] = 1f;
        var shapes = PictureImport.Shapes(new Greyscale(100, 100, ink), 0.5f, 1f, out _, out _);
        var options = new PictureImportOptions(80f, 1.5f, false, kind, 2f, margin);
        var whole = Assert.Single(PictureImport.Build(shapes, options)!).Mesh;
        Assert.True(whole.CheckHealth().IsPrintable);
        Assert.Single(MeshComponents.Split(whole));
        var size = whole.ComputeBounds().Size;
        Assert.Equal(3.5f, size.Z, 3);
        Assert.Equal(kind == PictureBase.Round ? 2 * (MathF.Sqrt(40 * 40 + 10 * 10) + margin) : 80 + 2 * margin, size.X, 0.7f);
        if (kind != PictureBase.Round) Assert.Equal(20 + 2 * margin, size.Y, 0.7f);
        // The squares and no more are above the base.
        // SignedArea is twice the area, which is the volume of a base 2 mm thick.
        double under = MathF.Abs(Polygon2.SignedArea(PictureImport.BaseOutline(shapes, options)!));
        Assert.Equal(under + 2 * 20 * 20 * 1.5, whole.ComputeSignedVolume(), under * 0.01 + 15);

        // Apart, the base is one of its own and they stand on it.
        var apart = PictureImport.Build(shapes, options with { Separate = true })!;
        Assert.Equal([true, false, false], apart.Select(a => a.IsBase));
        Assert.All(apart, a => Assert.True(a.Mesh.CheckHealth().IsPrintable));
        Assert.Equal((0f, 2f), (apart[0].Mesh.ComputeBounds().Min.Z, apart[0].Mesh.ComputeBounds().Max.Z));
        Assert.Equal((2f, 3.5f), (apart[1].Mesh.ComputeBounds().Min.Z, apart[1].Mesh.ComputeBounds().Max.Z));
    }

    [Fact]
    public void APhotoIsRefusedAndTheSizesStayInStep() => Sta(() =>
    {
        var grain = Enumerable.Range(0, 400 * 400).Select(i => (i % 400 / 5 + i / 400 / 5) % 2 == 0 ? 1f : 0f).ToArray();
        PictureImport.Shapes(new Greyscale(400, 400, grain), 0.5f, 1f, out bool much, out _);
        Assert.True(much);

        var dialog = Open(PictureTraceTests.Disc(0, 0));
        SketchPictureTests.Finish(() => dialog.Work);
        var (wide, deep, import) = ((TextBox)dialog.FindName("WidthBox"), (TextBox)dialog.FindName("DepthBox"), (Button)dialog.FindName("ImportButton"));
        Assert.True(import.IsEnabled);
        deep.Text = "30";
        Assert.Equal("30", wide.Text);
        wide.Text = "none";
        Assert.False(import.IsEnabled);
    });

    /// <summary>In all three languages everything in it is on it. FC_RIBBON names a folder for pictures, and FC_FACE a picture to take them of.</summary>
    [Fact]
    public void EverythingInItFits() => Sta(() =>
    {
        var dialog = Environment.GetEnvironmentVariable("FC_FACE") is { Length: > 0 } own
            ? new PictureImportDialog(PictureReader.Show(own), PictureImportOptions.Default) : Open(PictureTraceTests.Disc(20, 230));
        (dialog.WindowStartupLocation, dialog.Left, dialog.Top, dialog.ShowActivated) = (WindowStartupLocation.Manual, -6000, -6000, false);
        dialog.Show();
        try
        {
            SketchPictureTests.Finish(() => dialog.Work);
            foreach (var kind in Enum.GetValues<PictureBase>())
                Assert.True(PictureImport.Build(dialog.Shapes, new(50f, 2f, false, kind)) is [var made] && made.Mesh.CheckHealth().IsPrintable, $"{kind}");
            ((ComboBox)dialog.FindName("BaseBox")).SelectedIndex = 3;
            foreach (string? language in new[] { null, "ru", "fr", "de", "es" })
            {
                Lang.SetCurrent(dialog, language is null ? null : Phrases.Load(language));
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                var content = (FrameworkElement)dialog.Content;
                if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder)
                {
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)content.ActualWidth + 36, (int)content.ActualHeight + 28, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(dialog);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(folder, $"picture-{language ?? "en"}.png"));
                    encoder.Save(file);
                }
                // The three other uses stop short of Import.
                var import = (Button)dialog.FindName("ImportButton");
                var house = Under(content).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "PictureToHouse");
                Assert.True(house.TranslatePoint(new Point(house.ActualWidth, 0), content).X < import.TranslatePoint(new Point(), content).X, language);
            }
        }
        finally { dialog.Close(); }
    });

    private static IEnumerable<DependencyObject> Under(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Under(child)) yield return deeper;
        }
    }

    /// <summary>Dropped on the window while Sketch or Emboss is open, it goes to the tool.</summary>
    [Fact]
    public void AnOpenToolTakesWhatIsDropped() => Sta(() => WithFile(PictureTraceTests.Disc(20, 230), file =>
    {
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        Assert.False(model.TakeInOpenTool([file]));
        model.BeginSketchCommand.Execute(null);
        Assert.False(model.TakeInOpenTool([@"C:\a\part.stl"]));
        Assert.True(model.TakeInOpenTool([file]));
        SketchPictureTests.Finish(() => model.PictureRead);
        Assert.True(model.HasSketchPicture);
        model.DoneSketchCommand.Execute(null);

        model.IsEmbossMode = true;
        Assert.True(model.TakeInOpenTool([file]));
        Assert.True(model.IsPictureDrawing);
        return true;
    }));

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
