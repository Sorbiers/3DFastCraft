using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Light and dark: the same names in both, no colour left out of them, and a change of mind that reaches what is open.</summary>
[Collection("Tool panels")]
public class ThemeTests
{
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

    private static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source(), pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static Dictionary<string, Color> Colours(string theme) =>
        Regex.Matches(File.ReadAllText(Path.Combine(Source(), "FastCraft3D", "View", theme + ".xaml")), "<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#\\w+)\"")
            .ToDictionary(m => m.Groups[1].Value, m => (Color)ColorConverter.ConvertFromString(m.Groups[2].Value));

    [Fact]
    public void BothThemesHaveTheSameNamesAndEveryNameAskedForIsOne()
    {
        var light = Colours("Light");
        var dark = Colours("Dark");
        Assert.Equal(light.Keys.Order(), dark.Keys.Order());

        var asked = Files("*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), "(?:Foreground|Background|Fill|Stroke|BorderBrush|Value|Color)=\"\\{(Dynamic|Static)Resource (\\w+)\\}\"")
            .Select(m => (File: Path.GetFileName(f), Kind: m.Groups[1].Value, Name: m.Groups[2].Value))).ToList();
        // One asked for once and for all would stay as it was when the theme changes.
        Assert.Empty(asked.Where(a => a.Kind == "Static" && light.ContainsKey(a.Name)));

        var written = Files("*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), "x:Key=\"(\\w+)\"").Select(m => m.Groups[1].Value)).ToHashSet();
        Assert.Empty(asked.Where(a => !written.Contains(a.Name)));

        var inCode = Files("*.cs").SelectMany(f => Regex.Matches(File.ReadAllText(f), "(?:Foreground|Background|BorderBrush|Line)Property, (?:\\w+ \\? )?\"(\\w+)\"(?: : \"(\\w+)\")?")
            .SelectMany(m => m.Groups.Values.Skip(1)).Where(g => g.Success).Select(g => g.Value)).ToHashSet();
        Assert.NotEmpty(inCode);
        Assert.Empty(inCode.Where(n => !light.ContainsKey(n)));
    }

    /// <summary>
    /// A colour written into a window is the same in the dark. These are meant to be: Classic's blue bar and what
    /// is on it, the axes, paint and paper, red for trouble, white on blue.
    /// </summary>
    private static readonly Dictionary<string, int> WrittenOut = new()
    {
        ["AboutDialog.xaml"] = 1, ["ChatPanel.xaml"] = 2, ["ColourDialog.xaml"] = 13, ["Controls.xaml"] = 1, ["Dialogs.xaml"] = 3,
        ["DrawingWindow.xaml"] = 3, ["FilamentsDialog.xaml"] = 1, ["LithophaneDialog.xaml"] = 1, ["MainWindow.xaml"] = 67,
        ["ModeDialog.xaml"] = 3, ["StartDialog.xaml"] = 2,
    };

    [Fact]
    public void NoWindowHasAColourOfItsOwnThatIsNotOnTheList()
    {
        var found = Files("*.xaml").Where(f => Path.GetFileName(f) is not ("Light.xaml" or "Dark.xaml" or "Icons.xaml"))
            .Select(f => (Name: Path.GetFileName(f), Count: Regex.Matches(Regex.Replace(File.ReadAllText(f), "<!--.*?-->", "", RegexOptions.Singleline),
                "=\"(#[0-9A-Fa-f]{6,8}|White|Black|Gray|LightGray|Red|DarkRed)\"").Count))
            .Where(f => f.Count > 0).OrderBy(f => f.Name, StringComparer.Ordinal);
        Assert.Equal(WrittenOut.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => (w.Key, w.Value)), found);
    }

    /// <summary>
    /// Windows draws its own lists and buttons in light colours whatever the theme. In the side panel and in the
    /// dialogs a style reaches every one of them; anywhere else in the main window each has to ask for it.
    /// </summary>
    [Fact]
    public void NoListOrButtonInTheMainWindowIsLeftAsWindowsDrawsIt()
    {
        string text = Regex.Replace(File.ReadAllText(Path.Combine(Source(), "FastCraft3D", "MainWindow.xaml")), "<!--(?! The side panel's edge).*?-->", "", RegexOptions.Singleline);
        int side = text.IndexOf("x:Name=\"SidePanel\"", StringComparison.Ordinal), end = text.IndexOf("<!-- The side panel's edge", StringComparison.Ordinal);
        Assert.InRange(side, 1, end);
        var plain = Regex.Matches(text, "<(ComboBox|Button|ToggleButton)\\s(?:[^<>\"]|\"[^\"]*\")*>")
            .Where(m => !m.Value.Contains("Style=") && !(m.Groups[1].Value == "ComboBox" && m.Index > side && m.Index < end))
            // With a template or a style written inside it.
            .Where(m => !Regex.IsMatch(text[(m.Index + m.Length)..], $"^\\s*<{m.Groups[1].Value}\\.(Template|Style)>"))
            .Select(m => Regex.Replace(m.Value, "\\s+", " ")).ToList();
        Assert.Empty(plain);
    }

    private static double Lightness(Color c)
    {
        static double One(byte v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B);
    }

    private static double Contrast(Color a, Color b)
    {
        double x = Lightness(a), y = Lightness(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Fact]
    public void WordsCanBeReadInTheDarkOnWhateverTheyStandOn()
    {
        var dark = Colours("Dark");
        string[] grounds = ["Window", "Card", "Ribbon", "Panel", "Well", "Strip", "Over"];
        foreach (string ground in grounds)
        {
            foreach (string ink in new[] { "InkPlain", "InkStrong", "Ink", "InkHeading", "InkMid", "InkSoft", "ChoiceInk", "InkAccent", "InkLink", "InkError", "InkWarn", "InkGood" })
                Assert.True(Contrast(dark[ink], dark[ground]) >= 4.5, $"{ink} on {ground}: {Contrast(dark[ink], dark[ground]):0.0}");
            foreach (string ink in new[] { "InkDim", "InkFaint" })
                Assert.True(Contrast(dark[ink], dark[ground]) >= 3.5, $"{ink} on {ground}: {Contrast(dark[ink], dark[ground]):0.0}");
        }
        foreach (string lit in new[] { "Hover", "Pressed", "ButtonGround", "ButtonHover", "ButtonPressed", "ChoiceHover", "ChoiceChosen", "ModeHover", "ModeOn", "RowPressed" })
            Assert.True(Contrast(dark["Ink"], dark[lit]) >= 4.5, $"Ink on {lit}: {Contrast(dark["Ink"], dark[lit]):0.0}");
        Assert.True(Contrast(dark["InkNote"], dark["Note"]) >= 4.5);
        Assert.True(Contrast(Colors.White, dark["SwitchOn"]) >= 4);
    }

    [Fact]
    public void ABlackPartsDotAndAWhiteOnesCanBothBeSeenInTheObjectList()
    {
        foreach (string theme in new[] { "Light", "Dark" })
        {
            var tones = Colours(theme);
            Color ring = tones["EdgeDot"], under = tones["Card"];
            byte Over(byte top, byte below) => (byte)((top * ring.A + below * (255 - ring.A)) / 255);
            var seen = Color.FromRgb(Over(ring.R, under.R), Over(ring.G, under.G), Over(ring.B, under.B));
            Assert.True(Contrast(seen, under) >= 1.5, $"{theme}: {Contrast(seen, under):0.0}");
        }
    }

    [Fact]
    public void AnOpenWindowChangesWithTheTheme() => RunSta(() =>
    {
        try
        {
            Theme.UseHere(false);
            var window = new ExportSessionDialog(3) { Left = -6000, Top = -6000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
            var box = new TextBox();
            ((Panel)window.Content).Children.Add(box);
            window.Show();
            Color Ground() => ((SolidColorBrush)window.Background).Color;
            Color Box() => ((SolidColorBrush)box.Background).Color;
            Assert.Equal(Colours("Light")["Window"], Ground());

            Theme.UseHere(true);
            Assert.Equal(Colours("Dark")["Window"], Ground());
            Assert.Equal(Colours("Dark")["Card"], Box());
            Assert.Equal(Colours("Dark")["InkPlain"], ((SolidColorBrush)window.Foreground).Color);

            Theme.UseHere(false);
            Assert.Equal(Colours("Light")["Window"], Ground());
            window.Close();
        }
        finally { Theme.UseHere(null); }
    });

    [Fact]
    public void ThePanelIsGivenBackColoursThatStillFollowTheTheme() => RunSta(() =>
    {
        try
        {
            Theme.UseHere(false);
            var text = new TextBlock { Text = "Depth" };
            var panel = new StackPanel { Children = { text } };
            panel.Resources.MergedDictionaries.Add(new ThemeTones());
            text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

            // Into Classic's bar and out of it, twice: what was read the first time is given back the second.
            for (int i = 0; i < 2; i++)
            {
                var undress = BarSkin.Dress(panel);
                Assert.Equal(Colors.White, ((SolidColorBrush)text.Foreground).Color);
                undress();
                Assert.Equal(Colours("Light")["Ink"], ((SolidColorBrush)text.Foreground).Color);
            }
            Theme.UseHere(true);
            Assert.Equal(Colours("Dark")["Ink"], ((SolidColorBrush)text.Foreground).Color);
        }
        finally { Theme.UseHere(null); }
    });

    [Fact]
    public void TheChoiceIsRememberedAndLightIsWhatItStartsAs() => RunSta(() =>
    {
        var model = new MainViewModel();
        Assert.Equal("Light", model.ThemeName);
        Assert.Null(model.Remembered.Theme);

        foreach (string name in model.ThemeNames)
        {
            model.ThemeName = name;
            var next = new MainViewModel();
            next.ApplySettings(model.Remembered);
            Assert.Equal(name, next.ThemeName);
        }
        model.ApplySettings(new RememberedSettings(200, 200, 200, "mm", Theme: "Mauve"));
        Assert.Equal(ThemeChoice.Light, model.ThemeChoice);
    });
}
