using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Xml.Linq;
using FastCraft3D.Generators;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Ctrl+K: a tool found by what somebody would say they want to do, not by what it is called here.</summary>
public class ToolSearchTests
{
    /// <summary>The ribbon's buttons read out of the markup and named as the Custom tab names them, with the Library's parts.</summary>
    private static readonly IReadOnlyList<FoundTool> Tools = [.. FromTheRibbon(),
        .. GeneratorRegistry.All.Where(g => g.Listed).Select(g => new FoundTool("Library/" + g.Id, g.Title, "Library", g.Summary, g.Category))];

    private static IEnumerable<FoundTool> FromTheRibbon()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml")!;
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var ribbon = XDocument.Load(stream).Descendants().Single(e => (string?)e.Attribute(x + "Name") == "Ribbon");
        var taken = new HashSet<string>();

        foreach (var tab in ribbon.Elements().Where(e => e.Name.LocalName == "TabItem" && (string?)e.Attribute("Header") != "Custom"))
            foreach (var button in tab.Descendants().Where(e => e.Name.LocalName is "Button" or "ToggleButton" or "MenuItem"))
            {
                bool inMenu = button.Name.LocalName == "MenuItem";
                string label = (string?)button.Attribute(inMenu ? "Header" : "Content") ?? "";
                if (label.Length == 0) continue;
                if (label.StartsWith("{Binding ")) label = label[9..^1];
                string where = inMenu ? "More tools" : (string)tab.Attribute("Header")!, id = $"{where}/{label}";
                for (int n = 2; !taken.Add(id); n++) id = $"{where}/{label}#{n}";
                if (!ToolSearch.LeftOut.Contains(id)) yield return ToolSearch.Of(id, label, where, (string?)button.Attribute("ToolTip") ?? "");
            }
    }

    [Theory]
    [InlineData("make a hole", "Tools/Hole")]
    [InlineData("round corners", "Edit/Round")]
    [InlineData("rounded edges", "Edit/Round")]
    [InlineData("fillet", "Edit/Round")]
    [InlineData("chamfer", "Edit/Round")]
    [InlineData("cross-section", "View/Profile")]
    [InlineData("see inside", "View/Profile")]
    [InlineData("cut in half", "Tools/Split")]
    [InlineData("how do I cut it in two", "Tools/Split")]
    [InlineData("join two parts", "Tools/Merge")]
    [InlineData("union", "Tools/Merge")]
    [InlineData("drill", "Tools/Hole")]
    [InlineData("move a hole", "Tools/Edit hole")]
    [InlineData("hollow", "Edit/Hollow")]
    [InlineData("save filament", "Edit/Hollow")]
    [InlineData("hang on the wall", "Tools/Keyhole")]
    [InlineData("engrave", "Tools/Emboss")]
    [InlineData("write on", "Tools/Emboss")]
    [InlineData("letters", "Insert/Text")]
    [InlineData("box", "Insert/Cube")]
    [InlineData("ball", "Insert/Sphere")]
    [InlineData("flip", "Align/Mirror X")]
    [InlineData("colour", "Edit/Color")]
    [InlineData("ruler", "Tools/Measure")]
    [InlineData("fix a broken model", "Tools/Repair")]
    [InlineData("warping", "More tools/Corner tabs")]
    [InlineData("arrange", "Align/Distribute")]
    [InlineData("pattern of copies", "Edit/Repeat")]
    [InlineData("slicer", "File/Open in slicer")]
    [InlineData("report a bug", "File/Feedback")]
    [InlineData("contact", "File/Feedback")]
    [InlineData("send to printer", "File/Open in slicer")]
    [InlineData("save stl", "File/Export STL / OBJ")]
    [InlineData("bed size", "View/Scene")]
    [InlineData("reduce triangles", "Edit/Simplify")]
    [InlineData("gear", "Library/mechanism.gear")]
    [InlineData("hinge", "Library/hinge")]
    [InlineData("holow", "Edit/Hollow")]
    [InlineData("mesure", "Tools/Measure")]
    public void WhatSomebodyWouldSayFindsTheToolFirst(string said, string id)
    {
        var found = ToolSearch.Find(said, Tools);

        Assert.True(found.Count > 0 && found[0].Id.StartsWith(id, StringComparison.Ordinal),
            $"\"{said}\" found {string.Join(", ", found.Take(5).Select(t => t.Id))}");
    }

    [Fact]
    public void EveryToolIsFoundByItsOwnName() => Assert.All(Tools, tool =>
        Assert.Contains(tool.Label, ToolSearch.Find(tool.Label, Tools).Take(2).Select(t => t.Label)));

    [Fact]
    public void AWordNobodyHasForItDoesNotEmptyTheList() =>
        Assert.Equal("Tools/Hole", ToolSearch.Find("hole xylophone", Tools)[0].Id);

    [Fact]
    public void NothingTypedListsThemAllAndNonsenseNone()
    {
        Assert.Equal(Tools.Count, ToolSearch.Find("  ", Tools).Count);
        Assert.Empty(ToolSearch.Find("zzzqqq", Tools));
    }

    /// <summary>A button renamed on the ribbon would lose its everyday words without a sound.</summary>
    [Fact]
    public void EveryButtonGivenWordsIsOnTheRibbonAndEveryButtonThereHasSome()
    {
        var ids = Tools.Where(t => !t.Id.StartsWith("Library/")).Select(t => t.Id).ToHashSet();

        Assert.Empty(ToolSearch.Everyday.Keys.Except(ids));
        Assert.Empty(ids.Except(ToolSearch.Everyday.Keys));
    }

    [Fact]
    public void PressingFromTheSearchRunsTheCommandTheClickAndTheToggle() => OnWindowThread(() =>
    {
        var model = new MainViewModel();
        var button = new Button { Command = model.InsertCommand, CommandParameter = "Cube" };
        int clicks = 0;
        button.Click += (_, _) => clicks++;
        CustomTab.Press(button);
        Assert.Single(model.Scene.Objects);
        Assert.Equal(1, clicks);

        bool was = model.ShowXray;
        var toggle = new ToggleButton { DataContext = model };
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(model.ShowXray)) { Mode = BindingMode.TwoWay });
        CustomTab.Press(toggle);
        Assert.Equal(!was, model.ShowXray);

        model.DeselectAllCommand.Execute(null);
        Assert.False(CustomTab.CanPress(new Button { Command = model.DeleteCommand }));
    });

    /// <summary>
    /// A More tools entry stands in no tree, so its command comes only once it is given the view
    /// model: a button without one looks as if it could be pressed, and does nothing.
    /// </summary>
    [Fact]
    public void AnEntryOfMoreToolsHasItsCommandAndItsModeOnceItIsGivenTheViewModel() => OnWindowThread(() =>
    {
        var item = new MenuItem { Header = "Mold" };
        item.SetBinding(MenuItem.CommandProperty, new Binding(nameof(MainViewModel.MouldCommand)));
        item.SetBinding(System.Windows.UIElement.VisibilityProperty,
            new Binding(nameof(MainViewModel.IsAdvancedMode)) { Converter = new BooleanToVisibilityConverter() });
        var menu = new ContextMenu();
        menu.Items.Add(item);

        var owner = new Button { Content = "More tools", ContextMenu = menu };
        var entry = Assert.Single(CustomTab.InMenus([new CustomTab.Entry("Tools/More tools", "Tools", "More tools", owner)]));
        var model = new MainViewModel();
        entry.Button.DataContext = model;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

        Assert.Same(model.MouldCommand, entry.Button.Command);
        Assert.False(CustomTab.CanPress(entry.Button));
        Assert.Equal(model.IsAdvancedMode, entry.Button.Visibility == System.Windows.Visibility.Visible);
    });

    [Fact]
    public void TheListFollowsWhatIsTypedAndTheLastUsedComeFirst() => OnWindowThread(() =>
    {
        var entries = Tools.Select(t => new ToolFinder.Entry(t, null, () => t.Id != "Tools/Hole", () => { })).ToList();
        var finder = new ToolFinder(entries, ["Edit/Bend"]);
        var list = (ListBox)finder.FindName("Found");
        Assert.Equal("Edit/Bend", ((ToolFinder.Entry)list.SelectedItem).Tool.Id);

        ((TextBox)finder.FindName("Typed")).Text = "make a hole";
        Assert.Equal("Tools/Hole", ((ToolFinder.Entry)list.SelectedItem).Tool.Id);
        Assert.StartsWith("Not available just now", ((TextBlock)finder.FindName("About")).Text);
    });

    private static void OnWindowThread(Action body)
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
