using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

public class HousePlanDialogTests
{
    internal static HousePlanDialog Open(Greyscale ink, float scale = 1f)
    {
        string file = Path.Combine(Path.GetTempPath(), $"my flat {Guid.NewGuid():N}.png");
        try
        {
            SketchPictureTests.Save(ink, file);
            return Of(file, scale);
        }
        finally { File.Delete(file); }
    }

    private static HousePlanDialog Of(string file, float scale = 1f) =>
        new(PictureReader.Show(file), HouseOptions.Default, scale, new MainViewModel { LeavesTheComputerAlone = true }.ModelScales, (200, 200), FastCraft3D.Generators.Printer.Default);

    [Fact]
    public void APlanIsClickedMeasuredAndPutOnThePlate() => Shown(() => Open(HousePlanTests.House()), dialog =>
    {
        SketchPictureTests.Finish(() => dialog.Work);
        string Text(string name) => ((TextBlock)dialog.FindName(name)).Text;
        TextBox Box(string name) => (TextBox)dialog.FindName(name);
        var plan = (PlanView)dialog.FindName("Plan");
        var add = (Button)dialog.FindName("AddButton");
        Assert.Equal("Doors: 2. Windows: 2.", Text("FoundText"));
        // A picture 480 across: what would do better is said.
        Assert.True(((FrameworkElement)dialog.FindName("TipsPart")).IsVisible);
        // 7.6 m by the guess, in a project at 1:1: the first scale at which it goes on a plate of 200.
        Assert.StartsWith("43", ((ComboBox)dialog.FindName("ScaleBox")).Text);
        Assert.Contains("guessed", Text("NoteText"));

        // The front door made a window, by a click on it.
        plan.Press(plan.PlaceOf(new(102.5f, 282.5f)));
        Assert.Equal("Doors: 1. Windows: 3.", Text("FoundText"));
        plan.Press(plan.PlaceOf(new(350, 100)));
        Assert.Equal("Doors: 1. Windows: 3.", Text("FoundText"));

        // The outside of it measured: 8 m.
        ((CheckBox)dialog.FindName("MeasureCheck")).IsChecked = true;
        plan.Press(plan.PlaceOf(new(40, 282.5f)));
        plan.Press(plan.PlaceOf(new(440, 282.5f)));
        Assert.Contains("7.5", Box("LengthBox").Text);
        Box("LengthBox").Text = "8 m";
        Assert.DoesNotContain("guessed", Text("NoteText"));
        Assert.StartsWith("43", ((ComboBox)dialog.FindName("ScaleBox")).Text);
        ((ComboBox)dialog.FindName("ScaleBox")).Text = "50";
        Assert.StartsWith("160 x 100 x 52 mm", Text("SizeText"));
        ((ComboBox)dialog.FindName("ScaleBox")).Text = "20";
        Assert.Contains("at 1:43 it would fit", Text("NoteText"));

        Box("WallBox").Text = "tall";
        Assert.False(add.IsEnabled);
        Box("WallBox").Text = "2.6 m";
        ((ComboBox)dialog.FindName("ScaleBox")).Text = "100";
        Assert.True(add.IsEnabled);

        add.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SketchPictureTests.Finish(() => dialog.Work);
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        model.AddHouse(dialog.Made!);
        var house = model.Scene.Objects[0];
        Assert.StartsWith("my flat", house.Name);
        // With it a door and three windows, each of those with its glass, all in the one assembly.
        Assert.Equal(1 + 1 + 3 * 2, model.Scene.Objects.Count);
        Assert.All(model.Scene.Objects, o => Assert.Same(house.Assembly, o.Assembly!.Top));
        var inHouse = house.WorldBounds;
        foreach (var o in model.Scene.Objects)
        {
            Assert.InRange(o.WorldBounds.Min.X, inHouse.Min.X - 0.01f, inHouse.Max.X);
            Assert.InRange(o.WorldBounds.Max.Y, inHouse.Min.Y, inHouse.Max.Y + 0.01f);
            Assert.InRange(o.WorldBounds.Max.Z, 0, inHouse.Max.Z);
        }

        // One of them is a window as any from the Library: it can be made again with other settings.
        var window = model.Scene.Objects.First(o => o.Name.StartsWith("Window 1"));
        Assert.Equal("building.window", window.Recipe!.Generator);
        // Picked whole, the house has no settings: they were those of whichever door came first.
        model.Scene.SelectAssembly(house.Assembly!);
        model.RefreshSelection();
        Assert.Null(model.AssemblyRecipe);
        Assert.False(model.EditGeneratedCommand.CanExecute(null));
        model.Scene.SelectOnly(window);
        model.RefreshSelection();
        Assert.True(model.EditGeneratedCommand.CanExecute(null));

        // Made again with other settings it stays where it is, turned as it was, and in the house.
        var frameAndGlass = model.Scene.Objects.Where(o => o.Recipe?.Set == window.Recipe.Set).ToList();
        var maker = new FastCraft3D.Generators.Buildings.Window();
        var other = (FastCraft3D.Generators.Buildings.Window.Settings)FastCraft3D.Generators.Recipes.Read(maker, window.Recipe.Settings) with { Columns = 1, Rows = 1 };
        var again = MainViewModel.Remade(frameAndGlass, maker, other, maker.Make(other, FastCraft3D.Generators.Printer.Default), () => default);
        var (was, assembled) = (window.WorldBounds, window.Assembly);
        model.Undo.Execute(new FastCraft3D.Model.Commands.ReplaceObjectsCommand("Edit window", frameAndGlass, again, carryFilament: false));
        Assert.Equal(was.Center.X, again[0].WorldBounds.Center.X, 0.02f);
        Assert.Equal(was.Center.Y, again[0].WorldBounds.Center.Y, 0.02f);
        Assert.Equal(was.Size.X, again[0].WorldBounds.Size.X, 0.02f);
        Assert.All(again, o => Assert.Same(assembled, o.Assembly));
        model.UndoCommand.Execute(null);
        Assert.Equal(100f, model.ModelScale);
        Assert.Equal(28f, house.WorldBounds.Size.Z, 2);
        Assert.Equal(0f, house.WorldBounds.Min.Z, 3);
        Assert.True(house.ToWorldMesh().CheckHealth().IsPrintable);
        model.UndoCommand.Execute(null);
        Assert.Empty(model.Scene.Objects);
    });

    /// <summary>The type of the windows chosen in the Library's own settings, on a window of the size most of them are, and kept for the next house.</summary>
    [Fact]
    public void ATypeChosenIsTheTypeOfAllOfThem() => Shown(() => Open(HousePlanTests.House(), 50f), dialog =>
    {
        SketchPictureTests.Finish(() => dialog.Work);
        SketchPictureTests.Finish(() => dialog.Styles);
        foreach (string name in new[] { "WindowFront", "OutsideFront", "InsideFront" }) Assert.False(((FastCraft3D.Generators.FrontView)dialog.FindName(name)).IsEmpty, name);

        var settings = dialog.StyleDialog(HousePart.Window)!;
        var start = (FastCraft3D.Generators.Buildings.Window.Settings)settings.Settings.Current;
        // A sixth less than the 48 mm between the walls of the wider, by the doors' guess, and the gap.
        Assert.InRange(start.Width, 25f, 48f);
        dialog.Take(HousePart.Window, start with { Type = WindowType.Sliding, LightsAcross = 1, LightsUp = 1, Glass = false });
        Assert.False(((CheckBox)dialog.FindName("GlassCheck")).IsChecked);
        dialog.Take(HousePart.OutsideDoor, ((Door.Settings)dialog.StyleDialog(HousePart.OutsideDoor)!.Settings.Current) with { Leaf = DoorLeaf.Glazed, Panels = 2 });
        dialog.Take(HousePart.InsideDoor, ((Door.Settings)dialog.StyleDialog(HousePart.InsideDoor)!.Settings.Current) with { Leaf = DoorLeaf.Plain });
        ((Button)dialog.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SketchPictureTests.Finish(() => dialog.Work);
        Assert.All(dialog.Made!.Fittings, f => Assert.True(f.Settings is FastCraft3D.Generators.Buildings.Window.Settings { Type: WindowType.Sliding, Glass: false }
            || f.Settings is Door.Settings door && door.Leaf == (f.Outside ? DoorLeaf.Glazed : DoorLeaf.Plain)));
        Assert.Equal(4, dialog.Made!.Fittings.Count);
        Assert.NotNull(dialog.Made!.Options.Styles?.InsideDoors);
        Assert.Equal([false, true], dialog.Made!.Fittings.Where(f => f.Kind == OpeningKind.Door).Select(f => f.Outside).Order());
    });

    /// <summary>The front of it is drawn as its settings change, standing up however it is to be printed. FC_RIBBON names a folder for pictures.</summary>
    [Fact]
    public void ItsSettingsDrawItFromTheFront() => Sta(() =>
    {
        FastCraft3D.Generators.Generator[] both = [new FastCraft3D.Generators.Buildings.Window(), new Door()];
        foreach (var generator in both)
        {
            var dialog = new PartStyleDialog(generator, generator.SettingsOf(generator.Presets[^1], FastCraft3D.Generators.Printer.Default),
                FastCraft3D.Generators.GeneratorContext.Default with { ModelScale = 43f }, "For all of them.");
            (dialog.WindowStartupLocation, dialog.Left, dialog.Top, dialog.ShowActivated) = (WindowStartupLocation.Manual, -6000, -6000, false);
            dialog.Show();
            try
            {
                var end = DateTime.UtcNow.AddSeconds(10);
                while (!dialog.Settings.FrontShown && DateTime.UtcNow < end) ViewportRevivalTests.Wait(() => dialog.Settings.FrontShown, 0.2);
                Assert.True(dialog.Settings.FrontShown);
                Settle();
                if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder)
                    Save(dialog, (FrameworkElement)dialog.Content, Path.Combine(folder, $"front-{generator.Title.ToLowerInvariant()}.png"));
            }
            finally { dialog.Close(); }
            // Nothing that has no face has one drawn.
            Assert.Null(FastCraft3D.Generators.Front.Of(new FastCraft3D.Generators.Buildings.Stair(), new FastCraft3D.Generators.Buildings.Stair().Defaults(), FastCraft3D.Generators.Printer.Default));
        }
    });

    private static void Save(Visual what, FrameworkElement size, string file)
    {
        var bitmap = new RenderTargetBitmap((int)size.ActualWidth + 28, (int)size.ActualHeight + 28, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>Laid flat they lie on the plate in front, on the next build plate, none on another.</summary>
    [Fact]
    public void LaidFlatTheyAreOnAPlateOfTheirOwn() => Shown(() => Open(HousePlanTests.House(), 50f), dialog =>
    {
        SketchPictureTests.Finish(() => dialog.Work);
        ((ComboBox)dialog.FindName("FillBox")).SelectedIndex = 2;
        ((CheckBox)dialog.FindName("GlassCheck")).IsChecked = false;
        ((Button)dialog.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SketchPictureTests.Finish(() => dialog.Work);
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        model.AddHouse(dialog.Made!);
        Assert.Equal(5, model.Scene.Objects.Count);
        var house = model.Scene.Objects[0];
        var lying = model.Scene.Objects.Skip(1).ToList();
        Assert.All(lying, o =>
        {
            Assert.Equal(house.Plate + 1, o.Plate);
            Assert.Equal(0f, o.WorldBounds.Min.Z, 3);
            Assert.InRange(o.WorldBounds.Size.Z, 0.8f, 5f);
            Assert.True(o.WorldBounds.Max.Y < house.WorldBounds.Min.Y);
        });
        for (int i = 0; i < lying.Count; i++)
            for (int j = i + 1; j < lying.Count; j++)
            {
                var (a, b) = (lying[i].WorldBounds, lying[j].WorldBounds);
                Assert.True(a.Max.X < b.Min.X || b.Max.X < a.Min.X || a.Max.Y < b.Min.Y || b.Max.Y < a.Min.Y, $"{i} on {j}");
            }
        model.UndoCommand.Execute(null);
        Assert.Empty(model.Scene.Objects);
    });

    /// <summary>In all three languages everything in it is on it. FC_RIBBON names a folder for pictures, and FC_PLAN a plan to take them of.</summary>
    [Fact]
    public void EverythingInItFits()
    {
        string? own = Environment.GetEnvironmentVariable("FC_PLAN")?.Split(';')[0];
        Shown(() => own is { Length: > 0 } ? Of(own) : Open(HousePlanTests.House()), dialog =>
        {
            SketchPictureTests.Finish(() => dialog.Work);
            SketchPictureTests.Finish(() => dialog.Styles);
            // For a picture of a plan of one's own, as it opens; otherwise with all there can be in it.
            if (own is null) ((FrameworkElement)dialog.FindName("LengthRow")).Visibility = Visibility.Visible;
            ((FrameworkElement)dialog.FindName("TipsPart")).Visibility = Environment.GetEnvironmentVariable("FC_PLAN") is null ? Visibility.Visible : Visibility.Collapsed;
            foreach (string? language in new[] { null, "ru", "fr", "de", "es" })
            {
                Lang.SetCurrent(dialog, language is null ? null : Phrases.Load(language));
                Settle();
                var content = (FrameworkElement)dialog.Content;
                if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder)
                {
                    var bitmap = new RenderTargetBitmap((int)content.ActualWidth + 28, (int)content.ActualHeight + 28, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(dialog);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(folder, $"plan-{language ?? "en"}.png"));
                    encoder.Save(file);
                }
                foreach (var control in Under(content).OfType<FrameworkElement>().Where(c => c.IsVisible && c is Control or TextBlock && c.ActualWidth > 0))
                    Assert.True(control.TranslatePoint(new Point(control.ActualWidth, 0), content).X <= content.ActualWidth + 1, $"{language}: {control}");
            }
        });
    }

    private static IEnumerable<DependencyObject> Under(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Under(child)) yield return deeper;
        }
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private static void Shown(Func<HousePlanDialog> make, Action<HousePlanDialog> test) => Sta(() =>
    {
        var dialog = make();
        (dialog.WindowStartupLocation, dialog.Left, dialog.Top, dialog.ShowActivated) = (WindowStartupLocation.Manual, -6000, -6000, false);
        dialog.Show();
        try { Settle(); test(dialog); }
        finally { dialog.Close(); }
    });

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
