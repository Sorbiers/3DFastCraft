using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

/// <summary>The window's own ribbon, read out of its markup and laid out at different widths.</summary>
[Collection("Tool panels")]
public class RibbonRowTests(ITestOutputHelper output)
{
    private static readonly string[] Tabs = ["Insert", "Edit", "Align", "Tools", "Print", "File", "View"];

    [Fact]
    public void OnANarrowWindowTheGroupsFoldAndTheTabKeepsToOneLine() => OnTheRibbon((ribbon, window, model) =>
    {
        foreach (string mode in new[] { "Beginner", "Advanced" })
        {
            Choose(model, mode);
            foreach (string name in Tabs)
            {
                var tab = Select(ribbon, name);
                var row = (Panel)tab.Content;

                int least = 0;
                for (int width = 2406; width >= 700; width -= 20)
                {
                    Resize(window, width);
                    if (row.ActualHeight > 90) break;
                    least = width;
                }
                output.WriteLine($"{mode} {name}: one line down to {least}");

                Resize(window, 2400);
                Assert.All(Groups(row).Where(g => !g.AlwaysMenu), g => Assert.False(g.IsFolded));
                Assert.True(least <= 1366, $"{name} takes two lines at {least}");
            }
        }
    });

    [Fact]
    public void WhatFoldsKeepsItsNameAndStillRuns() => OnTheRibbon((ribbon, window, model) =>
    {
        Choose(model, "Advanced");
        var custom = ribbon.Items.OfType<TabItem>().Single(t => (string)t.Header == "Custom");
        var wide = CustomTab.Collect(ribbon, custom).Select(e => e.Id).ToList();

        foreach (string name in Tabs)
        {
            Select(ribbon, name);
            Resize(window, 1000);
        }

        var narrow = CustomTab.Collect(ribbon, custom);
        Assert.Equal(wide, narrow.Select(e => e.Id));
        Assert.Contains("File/Shortcuts", wide);
        Assert.Contains("Align/Spread#3", wide);
        Assert.Contains("Tools/Split to fit", wide);
        Assert.Contains("Print/Open in slicer", wide);
        // What Ctrl+K leaves out is called by these names, or it would be found after all.
        Assert.All(ToolSearch.LeftOut, id => Assert.Contains(id, wide));

        var insert = Groups((Panel)Select(ribbon, "Insert").Content).Single();
        Assert.True(insert.IsFolded);
        var cube = narrow.Single(e => e.Id == "Insert/Cube").Button;
        Assert.Same(model.InsertCommand, cube.Command);

        // Folded in one mode, open in the next if that has room for it.
        var align = (Panel)Select(ribbon, "Align").Content;
        Assert.Contains(Groups(align), g => g.IsFolded);
        Choose(model, "Beginner");
        Settle();
        Assert.DoesNotContain(Groups(align), g => g.IsFolded);
    });

    /// <summary>For looking at: FC_RIBBON names a folder to put pictures of every tab in.</summary>
    [Fact]
    public void Pictures()
    {
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        OnTheRibbon((ribbon, window, model) =>
        {
            Choose(model, "Advanced");
            var custom = (Panel)ribbon.FindName("CustomPanel");
            Select(ribbon, "Custom");
            var store = new FastCraft3D.Generators.LibraryPictures(folder);
            foreach (var part in FastCraft3D.Generators.GeneratorRegistry.All.Where(g => g.Title is "Door" or "Window" or "Dormer" or "Box with a lid"))
                custom.Children.Insert(0, CustomTab.ForPart(part, model.InsertGeneratedCommand, (System.Windows.Media.Geometry)ribbon.FindResource("IconLibrary"), store));
            for (var until = DateTime.UtcNow.AddSeconds(20); DateTime.UtcNow < until && custom.Children.OfType<Button>().Any(b => b.Command == model.InsertGeneratedCommand && b.Tag is not ImageSource); Thread.Sleep(20)) Settle();
            Settle(); Save(custom, Path.Combine(folder, "Custom.png"));
            foreach (string name in Tabs)
                foreach (int width in new[] { 1920, 1366 })
                {
                    var row = (Panel)Select(ribbon, name).Content;
                    Resize(window, width);
                    Save(ribbon, Path.Combine(folder, $"{name}-{width}.png"));
                    if (width != 1366) continue;
                    foreach (var group in Groups(row).Where(g => g.IsFolded))
                    {
                        group.Sheet.Measure(new Size(2000, 2000));
                        group.Sheet.Arrange(new Rect(group.Sheet.DesiredSize));
                        group.Sheet.UpdateLayout();
                        Save(group.Sheet, Path.Combine(folder, $"{name}-menu-{group.Header.Trim('.')}.png"));
                    }
                }
        });
    }

    /// <summary>The same, of every tool's panel with all its rows showing, in the side panel and in Classic's bar.</summary>
    [Fact]
    public void PicturesOfThePanels()
    {
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        OnTheRibbon((ribbon, window, model) =>
        {
            ribbon.Visibility = Visibility.Collapsed;
            window.Height = 1600;
            model.Scene.Objects.Add(new FastCraft3D.Model.SceneObject("Box", FastCraft3D.Geometry.Primitives.Box(20, 20, 20)) { IsSelected = true });
            model.RefreshSelection();
            model.BeginSplitCommand.Execute(null);

            var root = (Grid)window.Content;
            var side = (Border)root.FindName("SidePanel");
            var stack = (StackPanel)side.Child;
            var bar = root.Children.OfType<Border>().Single(b => b.Name == "ClassicToolBar");
            var host = (StackPanel)((ScrollViewer)bar.Child).Content;
            bar.Visibility = Visibility.Visible;
            Resize(window, 2500);

            var sections = stack.Children.OfType<Border>().ToList();
            foreach (var section in sections) section.Visibility = Visibility.Collapsed;
            for (int i = 0; i < sections.Count; i++)
            {
                sections[i].Visibility = Visibility.Visible;
                Settle(); Save(sections[i], Path.Combine(folder, $"side-{i:00}.png"));
                sections[i].Visibility = Visibility.Collapsed;
            }

            foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("View/") && n.EndsWith("Dialog.xaml")))
            {
                string text = Resource(name);
                if (!text.TrimStart('\uFEFF').StartsWith("<view:ToolPanel")) continue;
                text = Loose(Regex.Replace(text, "\\sx:Class=\"[^\"]*\"", "")).Replace("clr-namespace:FastCraft3D.View\"", "clr-namespace:FastCraft3D.View;assembly=3DFastCraft\"");
                var box = new Border { Background = (Brush)new ThemeTones()["Panel"], Padding = new Thickness(10) };
                stack.Children.Add(box);
                box.Child = (UIElement)XamlReader.Parse(text);
                Settle(); Save(box, Path.Combine(folder, "tool-" + name[5..^11] + ".png"));
                stack.Children.Remove(box);
                var panel = box.Child;
                box.Child = null;
                host.Children.Add(panel);
                Settle(); Save(bar, Path.Combine(folder, "bar-" + name[5..^11] + ".png"));
                host.Children.Remove(panel);
            }

            var strip = new ToolStrip(side, host, bar);
            strip.Place(true);
            for (int i = 0; i < sections.Count - 1; i++)
            {
                sections[i].Visibility = Visibility.Visible;
                Settle(); Save(bar, Path.Combine(folder, $"bar-{i:00}.png"));
                sections[i].Visibility = Visibility.Collapsed;
            }
        });
    }

    /// <summary>
    /// With Overhangs and the grid's settings open, which take most of the window, a tool came up below
    /// them past its bottom edge, and nothing scrolled.
    /// </summary>
    [Fact]
    public void AToolOpenedWithOtherPanelsOpenIsInSightAndAllOfThemCanBeReached() => OnTheRibbon((ribbon, window, model) =>
    {
        ribbon.Visibility = Visibility.Collapsed;
        var root = (Grid)window.Content;
        var side = (Border)root.FindName("SidePanel");
        window.Height = root.Height = side.Height = 700;
        root.Children.OfType<Border>().Single(b => b.Name == "ClassicToolBar").Visibility = Visibility.Collapsed;
        model.Scene.Objects.Add(new FastCraft3D.Model.SceneObject("Box", FastCraft3D.Geometry.Primitives.Box(20, 20, 20)) { IsSelected = true });
        model.RefreshSelection();
        model.IsGridPanelOpen = true;
        Settle();
        model.ShowOverhangs = true;
        Settle();

        var scroller = (ScrollViewer)root.FindName("SideScroller");
        Assert.True(scroller.ScrollableHeight > 0, "nothing to scroll");
        Assert.Equal(Visibility.Visible, scroller.ComputedVerticalScrollBarVisibility);
        Assert.True(scroller.ActualHeight + scroller.TranslatePoint(new Point(), side).Y <= 700, "it runs past the window");
        AssertInSight("OverhangsPanel");

        scroller.ScrollToEnd();
        Settle();
        model.Scene.Objects[0].IsSelected = true;
        model.RefreshSelection();
        model.BeginSplitCommand.Execute(null);
        Settle();
        AssertInSight("SplitPanel");
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder) Save(side, Path.Combine(folder, "side-whole.png"));

        // And one of those that stay open while working, asked for the same way.
        model.IsProfileOpen = true;
        Settle();
        AssertInSight("ProfilePanel");
        side.Height = 1100;
        window.Height = root.Height = 1100;
        Settle();
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } again) Save(side, Path.Combine(again, "side-profile.png"));
        side.Height = window.Height = root.Height = 700;

        void AssertInSight(string id)
        {
            var panel = Under<Border>(scroller).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id);
            Assert.True(panel.IsVisible, id);
            double top = panel.TranslatePoint(new Point(), scroller).Y;
            Assert.InRange(top, -1, scroller.ViewportHeight - Math.Min(panel.ActualHeight, scroller.ViewportHeight - 1));
        }
    }, wholeSide: true);

    private static IEnumerable<T> Under<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var inner in Under<T>(child)) yield return inner;
        }
    }

    private static string Resource(string name)
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>Markup without what only the compiler can read: the handlers.</summary>
    private static string Loose(string markup) =>
        Regex.Replace(markup, "\\s(Click|SelectionChanged|ValueChanged|TextChanged|Opened|Checked|Unchecked|Preview\\w+|Mouse\\w+|LostFocus|KeyDown|Drop|Drag\\w+)=\"On\\w+\"", "").Replace(" x:Shared=\"False\"", "");

    private static void Save(FrameworkElement what, string file)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(what.ActualWidth), (int)Math.Ceiling(what.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        png.Save(to);
    }

    private static IEnumerable<RibbonGroup> Groups(Panel row) => row.Children.OfType<RibbonGroup>();

    private static void Choose(MainViewModel model, string mode) =>
        model.UiMode = model.UiModes.Single(m => m.Level == Enum.Parse<UiLevel>(mode));

    private static TabItem Select(TabControl ribbon, string name)
    {
        var tab = ribbon.Items.OfType<TabItem>().Single(t => (string)t.Header == name);
        tab.IsSelected = true;
        Settle();
        return tab;
    }

    private static void Resize(Window window, double width)
    {
        ((FrameworkElement)window.Content).Width = width;
        Settle();
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    /// <summary>Not the window itself, which has a 3D view in it: its resources and its ribbon, without the clicks.</summary>
    private static void OnTheRibbon(Action<TabControl, Window, MainViewModel> test, bool wholeSide = false)
    {
        string text = Resource("MainWindow.xaml");
        string resources = Regex.Match(text, "<Window.Resources>(.*?)</Window.Resources>", RegexOptions.Singleline).Groups[1].Value;
        int from = text.IndexOf("<TabControl x:Name=\"Ribbon\"", StringComparison.Ordinal);
        int custom = text.IndexOf("x:Name=\"CustomTabItem\"", from, StringComparison.Ordinal);
        string ribbon = text[from..(text.IndexOf("</TabControl>", custom, StringComparison.Ordinal) + "</TabControl>".Length)];
        string bar = Between("<Border x:Name=\"ClassicToolBar\"", "<!-- Classic or Advanced:");
        // Every row of every tool at once, whatever it waits for.
        string tools = string.Concat(Regex.Matches(text, "^( +)<Border view:ToolStrip.IsSection=\"True\" Margin.*?^\\1</Border>", RegexOptions.Singleline | RegexOptions.Multiline)
            .Select(m => Regex.Replace(Regex.Replace(m.Value, "<Border.Style>.*?</Border.Style>", "", RegexOptions.Singleline), "\\sVisibility=\"\\{Binding[^\"]*\"", "")));
        bar = Regex.Replace(bar, "MinHeight=\"[^\"]*\"", "");
        string Between(string first, string next)
        {
            int start = text.IndexOf(first, StringComparison.Ordinal);
            return text[start..text.IndexOf(next, start, StringComparison.Ordinal)];
        }
        const string switches = "<Style TargetType=\"CheckBox\" BasedOn=\"{StaticResource SwitchCheck}\" /><Style TargetType=\"ComboBox\" BasedOn=\"{StaticResource FieldList}\" /><Style TargetType=\"TextBox\" BasedOn=\"{StaticResource FieldBox}\" />";
        const string ground = "{DynamicResource Ribbon}";
        // And the properties of what is selected, under the list of objects.
        int at = text.LastIndexOf("<Expander", text.IndexOf("\"PropertiesSection\"", StringComparison.Ordinal), StringComparison.Ordinal);
        tools += $"<Border Margin=\"0,10,0,0\" Padding=\"10\" Background=\"{ground}\">{text[at..(text.IndexOf("</Expander>", at, StringComparison.Ordinal) + 11)]}</Border>";
        string side = wholeSide ? Between("<Border x:Name=\"SidePanel\"", "<!-- The side panel's edge") : $"""
            <Border x:Name="SidePanel" Width="280" HorizontalAlignment="Left" VerticalAlignment="Top" Background="{ground}">
              <Border.Resources>{switches}</Border.Resources>
              <StackPanel>{tools}</StackPanel>
            </Border>
            """;
        string markup = $"""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                  xmlns:view="clr-namespace:FastCraft3D.View;assembly=3DFastCraft" xmlns:model="clr-namespace:FastCraft3D.Model;assembly=3DFastCraft">
              <Grid.Resources><ResourceDictionary>
                <ResourceDictionary.MergedDictionaries><ResourceDictionary Source="pack://application:,,,/3DFastCraft;component/View/Icons.xaml" /><ResourceDictionary Source="pack://application:,,,/3DFastCraft;component/View/Controls.xaml" /></ResourceDictionary.MergedDictionaries>
                {resources}
              </ResourceDictionary></Grid.Resources>
              {ribbon}
              {side}
              {bar}
            </Grid>
            """;
        markup = Loose(markup);

        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = new MainViewModel();
                var root = (Grid)XamlReader.Parse(markup);
                root.VerticalAlignment = VerticalAlignment.Top;
                root.HorizontalAlignment = HorizontalAlignment.Left;
                var window = new Window
                {
                    Content = root, DataContext = model, Width = 2600, Height = 400, Left = -6000, Top = -6000, ShowActivated = false,
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Foreground = (System.Windows.Media.Brush)root.FindResource("InkPlain"); // as the main window has it
                window.Show();
                try { test(root.Children.OfType<TabControl>().Single(), window, model); }
                finally { window.Close(); }
            }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
