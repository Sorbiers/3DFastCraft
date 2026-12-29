using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The app's windows all look one way: nothing in them is left as Windows draws it.</summary>
[Collection("Tool panels")]
public class DialogLookTests
{
    private static readonly Dictionary<Type, Func<Window>> Made = new()
    {
        [typeof(AboutDialog)] = () => new AboutDialog(),
        [typeof(AiLinkDialog)] = () => new AiLinkDialog("http://localhost:8766/abcdef/mcp", () => Task.FromResult(""), () => Task.CompletedTask),
        [typeof(ChoiceDialog)] = () => (Window)Activator.CreateInstance(typeof(ChoiceDialog), BindingFlags.NonPublic | BindingFlags.Instance, null,
            ["Which one?", "There are several.", (IReadOnlyList<string>)["The first", "The second", "The third"], 1], null)!,
        [typeof(ColourDialog)] = () => new ColourDialog(new Vector3(0.2f, 0.5f, 0.8f)),
        [typeof(DrawingWindow)] = () => new DrawingWindow([Primitives.Box(40, 30, 20)], "Bracket", "mm", 1f, 87f),
        [typeof(DropDialog)] = () => new DropDialog("House"),
        [typeof(ExportDialog)] = () =>
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Box", Primitives.Box(20, 20, 20)) { IsSelected = true });
            scene.Objects.Add(new SceneObject("Lid", Primitives.Box(20, 20, 20)) { Plate = 2 });
            return new ExportDialog(scene);
        },
        [typeof(ExportSessionDialog)] = () => new ExportSessionDialog(12),
        [typeof(FeedbackDialog)] = () => new FeedbackDialog("Advanced"),
        [typeof(FilamentsDialog)] = () => new FilamentsDialog([new(new Vector3(1, 0, 0), "PLA red"), new(new Vector3(0, 0, 1), "PETG blue")]),
        [typeof(HousePlanDialog)] = () => HousePlanDialogTests.Open(HousePlanTests.House()),
        [typeof(ModeDialog)] = () => new ModeDialog(),
        [typeof(PartStyleDialog)] = () => new PartStyleDialog(new FastCraft3D.Generators.Buildings.Window(), new FastCraft3D.Generators.Buildings.Window().Defaults(), GeneratorContext.Default, "For all the windows of the house."),
        [typeof(PictureImportDialog)] = () => PictureImportTests.Open(PictureTraceTests.Disc(20, 230)),
        [typeof(PlatesDialog)] = () => new PlatesDialog(PlateOverview.Of(PlatesTests.Several(), new(200, 200, 200)), new(200, 200, 200), 2, mm => $"{mm:0.#} mm"),
        [typeof(PrinterProfilesDialog)] = () => new PrinterProfilesDialog(new PrinterProfiles([Printer.Default with { Name = "PLA" }], "PLA")),
        [typeof(ProjectDialog)] = () => new ProjectDialog("House", "3 objects\n120 x 80 x 40 mm", "For the garden", "House.3dfp", true, null),
        [typeof(ProjectFileDialog)] = () => new ProjectFileDialog(),
        [typeof(StartDialog)] = () => new StartDialog([new(@"C:\Models\House.3mf")], [new(@"C:\Models\Box.3mf"), new(@"C:\Models\Lamp.3mf")], _ => { }),
        [typeof(SvgImportDialog)] = () => new SvgImportDialog("logo.svg", 1.5f, 4, new SvgImportOptions()),
        [typeof(TerrainImportDialog)] = () => new TerrainImportDialog(
            new LasSurvey("village.las", "1.4", 6, 1000, new(0, 0, 0, 200, 100, 20), 100, 120, true, true, true, false) { Kinds = [TerrainMatter.Ground, TerrainMatter.Road] },
            TerrainOptions.Default with { Width = 300 }, (250, 210)),
        [typeof(ToolFinder)] = () => new ToolFinder([new(new("a", "Hole", "Tools", "Cut a screw hole", ""), null, () => true, () => { }), new(new("b", "Round", "Tools", "Round the edges", ""), null, () => true, () => { })], []),
        [typeof(VersionNameDialog)] = () => new VersionNameDialog(),
        [typeof(SheetTextDialog)] = () => new SheetTextDialog(new Dictionary<FastCraft3D.Geometry.Drawings.SheetField, string> { [FastCraft3D.Geometry.Drawings.SheetField.Material] = "PETG" }),
    };

    // Each wants a file or a server of its own, or is looked at elsewhere.
    private static readonly HashSet<Type> LeftOut = [typeof(SessionDialog), typeof(VersionsDialog), typeof(WebLinkDialog), typeof(SettingsDialog), typeof(MainWindow)];

    /// <summary>For looking at as well: FC_RIBBON names a folder to put a picture of each in.</summary>
    [Fact]
    public void NothingInAWindowIsLeftAsWindowsDrawsIt()
    {
        Assert.Empty(typeof(ToolFinder).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(Window)) && !t.IsAbstract && !Made.ContainsKey(t) && !LeftOut.Contains(t)));

        Sta(() =>
        {
            var plain = new List<string>();
            foreach (var (type, make) in Made)
            {
                var window = make();
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                (window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated) = (-6000, -6000, false, false);
                window.Show();
                Settle();
                try
                {
                    var content = (FrameworkElement)window.Content;
                    foreach (var control in All<Control>(content).Where(c => c is Button or CheckBox or RadioButton or TextBox or ComboBox or ListBox && c.TemplatedParent is null))
                        if (DependencyPropertyHelper.GetValueSource(control, Control.TemplateProperty).BaseValueSource is BaseValueSource.DefaultStyle)
                            plain.Add($"{type.Name}: {control.GetType().Name} {control.Name} {(control as ContentControl)?.Content}");
                    if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder) Save(content, Path.Combine(folder, $"dialog-{type.Name}.png"));
                }
                finally { window.Close(); }
            }
            Assert.True(plain.Count == 0, string.Join(Environment.NewLine, plain));
        });
    }

    /// <summary>The page wants a tall window to show all its settings, and on a low one they scroll while Print stays in sight.</summary>
    [Fact]
    public void OnALowWindowBlueprintsButtonsStayInSight() => Sta(() =>
    {
        var window = Made[typeof(DrawingWindow)]();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated, window.Height) = (-6000, -6000, false, false, 520);
        window.Show();
        Settle();
        try
        {
            var print = (FrameworkElement)window.FindName("PrintButton");
            double bottom = print.TranslatePoint(new Point(0, print.ActualHeight), (UIElement)window.Content).Y;
            Assert.InRange(bottom, 1, ((FrameworkElement)window.Content).ActualHeight);
        }
        finally { window.Close(); }
    });

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private static IEnumerable<T> All<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var inner in All<T>(child)) yield return inner;
        }
    }

    private static void Save(FrameworkElement what, string file)
    {
        var area = new Rect(0, 0, what.ActualWidth + what.Margin.Left + what.Margin.Right, what.ActualHeight + what.Margin.Top + what.Margin.Bottom);
        var drawn = new DrawingVisual();
        using (var context = drawn.RenderOpen())
        {
            context.DrawRectangle((Brush)new ThemeTones()["Window"], null, area);
            context.DrawRectangle(new VisualBrush(what), null, new Rect(new Point(what.Margin.Left, what.Margin.Top), what.RenderSize));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(area.Width), (int)Math.Ceiling(area.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        png.Save(to);
    }

    private static void Sta(Action body)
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
}
