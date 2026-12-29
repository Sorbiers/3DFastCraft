using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The app in other languages: how a phrase is found, how it gets on the screen, and that the files hold together.</summary>
public class LanguageTests
{
    private static Phrases French(params (string English, string Said)[] phrases) =>
        new("fr", "Français", phrases.Select(p => KeyValuePair.Create(p.English, p.Said)));

    private static void RunSta(Action body)
    {
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failed = ExceptionDispatchInfo.Capture(ex); }
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failed?.Throw();
    }

    [Fact]
    public void APhraseIsFoundByItsEnglishAndOneWithoutATranslationIsLeftAsItIs()
    {
        var french = French(("Cube", "Cube FR"), ("Cut it in two", "Couper en deux"));
        Assert.Equal("Couper en deux", french.Of("Cut it in two"));
        Assert.Equal("Couper en deux", french.Of("Cut it\r\n              in two")); // as the markup wraps it
        Assert.Equal("Couper en deux ", french.Of("Cut it in two "));
        Assert.Equal("Nobody did this one", french.Of("Nobody did this one"));
        Assert.Equal("12.5", french.Of("12.5"));
    }

    [Fact]
    public void WhatIsPutIntoAPhraseIsPutIntoItsTranslation()
    {
        var french = French(("Deleted {0} object{1}", "Objets supprimés : {0}"), ("{0} made by {1}", "{1} : {0:t}"), ("Union", "Réunion"), ("{0} mm", "{0} millimètres"));
        Assert.Equal("Objets supprimés : 3", french.Of("Deleted 3 objects"));
        Assert.Equal("Objets supprimés : 1", french.Of("Deleted 1 object"));
        Assert.Equal("Union : Réunion", french.Of("Union made by Union"));
        Assert.Equal("12 millimètres", french.Of("12 mm"));
    }

    [Fact]
    public void SeveralPhrasesOneAfterAnotherAreEachFound()
    {
        var french = French(("It is done.", "C'est fait."), ("Nothing was lost. Go on.", "Rien n'est perdu. Continuez."), ("Moved {0}.", "{0} déplacé."));
        Assert.Equal("C'est fait. Rien n'est perdu. Continuez.", french.Of("It is done. Nothing was lost. Go on."));
        Assert.Equal("Box 1 déplacé. C'est fait.", french.Of("Moved Box 1. It is done."));
        Assert.Equal("C'est fait.\n\nUnknown", french.Of("It is done.\n\nUnknown"));
    }

    [Fact]
    public void WhatIsHungOnTheEndOfAPhraseIsFoundWithItsDashOrComma()
    {
        var french = French(("Split {0} into {1}", "{0} coupé en {1}"), ("- fewer than asked", "- moins que demandé"), (", with {0} pins", ", avec {0} goupilles"),
            ("{0} to {1}", "de {0} à {1}"));
        Assert.Equal("Box coupé en 2 - moins que demandé", french.Of("Split Box into 2 - fewer than asked"));
        Assert.Equal("Box coupé en 2, avec 3 goupilles", french.Of("Split Box into 2, with 3 pins"));

        // A menu's tooltip is the names of what is in it, and not one phrase with a "to" in it.
        var russian = Phrases.Load("ru")!;
        Assert.Equal("Заполнить, Разделить под стол, Угловые лапки", russian.Of("Fill up, Split to fit, Corner tabs"));
        Assert.Equal("Cube - 20 x 20 x 20 мм - треугольников: 12", russian.Of("Cube - 20 x 20 x 20 mm - 12 triangles"));

        // Two numbers, and not every sentence there is a "to" in.
        Assert.Equal("de 0.8 à 3", french.Of("0.8 to 3"));
        Assert.Equal("Turn on Drop to the build plate to lift it", french.Of("Turn on Drop to the build plate to lift it"));
    }

    [Fact]
    public void AWordWithSeveralMeaningsIsToldApart()
    {
        var french = French(("Back", "Retour"), ("Back|side", "Arrière"));
        Assert.Equal("Retour", french.Of("Back"));
        Assert.Equal("Arrière", french.Of("Back", "side"));
        Assert.Equal("Retour", french.Of("Back", "nobody knows"));
    }

    [Fact]
    public void EverythingInAWindowChangesLanguageAndBack() => RunSta(() =>
    {
        var french = French(("Cube", "Cube FR"), ("Cut", "Couper"), ("Ready", "Prêt"), ("Moved {0}", "{0} déplacé"), ("Pick a face", "Choisir une face"));
        var button = new Button { Content = "Cut" };
        var bound = new TextBlock { DataContext = new Said("Ready") };
        bound.SetBinding(TextBlock.TextProperty, new Binding("Text"));
        var named = new TextBlock { Text = "Cube" };
        Lang.SetSkip(named, true);
        var run = new Run("Pick a face");
        var runs = new TextBlock(run);
        var combo = new ComboBox { ItemsSource = new[] { "Cut", "Cube" }, SelectedIndex = 0 };
        var window = new Window
        {
            Title = "Ready", ShowInTaskbar = false, ShowActivated = false, Left = -4000, Top = -4000,
            Content = new StackPanel { Children = { button, bound, named, runs, combo } }
        };
        window.Show();
        window.UpdateLayout();
        try
        {
            Lang.SetCurrent(window, french);
            window.UpdateLayout();
            Assert.Equal(["Couper", "Prêt", "Cube", "Couper"], new[] { Words(button), bound.Text, named.Text, Words(combo) });
            Assert.Equal(("Prêt", "Choisir une face"), (window.Title, run.Text));

            // What the rest of the app reads is as it was.
            Assert.Equal("Cut", button.Content);
            Assert.Equal("Ready", Lang.English(bound));

            // A text that changes while it is shown, and one put in later.
            ((Said)bound.DataContext).Text = "Moved Box";
            Assert.Equal("Box déplacé", bound.Text);
            button.Content = "Cube";
            window.UpdateLayout();
            Assert.Equal("Cube FR", Words(button));
            var late = new TextBlock { Text = "Cut" };
            ((StackPanel)window.Content).Children.Add(late);
            Assert.Equal("Couper", late.Text);

            Lang.SetCurrent(window, null);
            window.UpdateLayout();
            Assert.Equal(["Cube", "Moved Box", "Cut", "Cut"], new[] { Words(button), bound.Text, late.Text, Words(combo) });
            Assert.Equal(("Ready", "Pick a face"), (window.Title, run.Text));
            ((Said)bound.DataContext).Text = "Ready";
            Assert.Equal("Ready", bound.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ATooltipAndAMenuSpeakItOnceTheyAreOpen() => RunSta(() =>
    {
        var french = French(("Cut", "Couper"));
        var tip = new ToolTip { Content = "Cut" };
        var menu = new ContextMenu { Items = { new MenuItem { Header = "Cut" } } };
        foreach (Popuped open in new[] { new Popuped(tip, on => tip.IsOpen = on), new Popuped(menu, on => menu.IsOpen = on) })
        {
            open.Turn(true);
            Lang.SetCurrent(open.What, french);
            open.What.UpdateLayout();
            Assert.Equal("Couper", Words(open.What));
            open.Turn(false);
        }
    });

    /// <summary>
    /// What the markup says and no pack has is English in the middle of another language. The words of the
    /// code are not all to be found from outside it, so this is for the markup alone.
    /// </summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void EveryPhraseOfTheMarkupIsInThePack(string code)
    {
        var pack = Pack(code);
        var missing = new SortedSet<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(Source(), "FastCraft3D"), "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")))
        {
            string text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", "", RegexOptions.Singleline);
            foreach (Match found in Regex.Matches(text, "\\s(?:Content|Text|ToolTip|Header|Title|Hint|AutomationProperties\\.Name)=\"([^\"{][^\"]*)\""))
            {
                string phrase = Phrases.OneLine(WebUtility.HtmlDecode(found.Groups[1].Value));
                if (Regex.IsMatch(phrase, "[A-Za-z]{2}") && !pack.ContainsKey(phrase) && !Names.Contains(phrase)) missing.Add($"{Path.GetFileName(file)}: {phrase}");
            }
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void EveryPhraseOfTheLibraryIsInThePack(string code)
    {
        var pack = Phrases.Load(code)!;
        var said = GeneratorRegistry.All.SelectMany(g => new[] { g.Title, g.Category, g.Summary, g.Caution }
            .Concat(g.Presets.Select(p => p.Name))
            .Concat(g.Parameters.SelectMany(p => new[] { p.Label, p.Hint, p.Group, p.Unit }.Concat(p.Choices.Select(c => c.Label)))));

        // Those a list shows by the name they have in the code.
        said = said.Concat(Enum.GetNames<TextProjection>()).Concat(Enum.GetNames<PatternDirection>())
            .Concat(Enum.GetValues<TextureKind>().Select(TextureOptions.NameOf))
            .Concat(ReadyShapes.All.SelectMany(s => new[] { ReadyShapes.Name(s), ReadyShapes.About(s) }));

        // Changed by the pack or, where the word is the same in both, at least in it.
        var listed = Pack(code);
        var missing = said.Where(s => s is not null && Regex.IsMatch(s, "[A-Za-z]{2}") && !Same().IsMatch(s))
            .Where(s => pack.Of(s!) == s && !listed.ContainsKey(Phrases.OneLine(s!))).Distinct().Order().ToList();
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    /// <summary>Sizes and trade names: "M8", "Tr8 x 1.5", "CR2032", "USB-C", "PETG".</summary>
    private static Regex Same() => new(@"^(M\d|Tr\d|x \d|CR\d|[A-Z0-9 .,/x-]+$|°|Raspberry|Arduino|USB|Micro-USB)");

    /// <summary>The same in every language, so left out of the packs. The Accepts are names for scripts.</summary>
    private static readonly HashSet<string> Names =
        ["DistributeAccept", "HoleAccept", "HoleAdd", "LithophaneAccept", "MouldAccept", "RepeatAccept", "TextObjectAccept",
         "3DFastCraft", "Claude Code", "mcp.json", "github.com/Sorbiers/3DFastCraft", "ko-fi.com/sorbiers", "Issues", "Discussions"];

    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void APackHasNoPhraseTwiceAndPutsInOnlyWhatTheEnglishHas(string code)
    {
        // Pack reads it as a list, for a dictionary would quietly keep the last of two.
        var twice = Listed(code).GroupBy(p => Phrases.OneLine(p.Key)).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, "Twice: " + string.Join(" / ", twice));

        foreach (var (english, said) in Listed(code))
        {
            var has = Regex.Matches(english, @"\{(\d+)\}").Select(m => m.Groups[1].Value).ToHashSet();
            var puts = Regex.Matches(said, @"\{(\d+)(?::t)?\}").Select(m => m.Groups[1].Value);
            Assert.True(puts.All(has.Contains), $"{english} -> {said}");
            Assert.DoesNotMatch(@"\{(?!\d+(:t)?\})", said);
        }
    }

    /// <summary>The box they stand in can be typed in, so nothing but their own phrase puts them in another language.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void TheNamedScalesAreInThePackAndStillBeginWithTheirNumber(string code)
    {
        var pack = Phrases.Load(code)!;
        foreach (string scale in new MainViewModel { LeavesTheComputerAlone = true }.ModelScales.Where(s => s.Any(char.IsLower)))
        {
            string said = pack.Of(scale);
            Assert.NotEqual(scale, said);
            Assert.StartsWith(scale[..(scale.IndexOf('(') + 1)], said);
            Assert.NotEqual("9 x 6 x 3 m at 1:" + scale, pack.Of("9 x 6 x 3 m at 1:" + scale));
        }
    }

    /// <summary>What they say of what was made, and why something cannot be: put together from numbers, so not among the settings above.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void WhatTheSceneryAndCablePartsSayIsInThePack(string code)
    {
        var pack = Phrases.Load(code)!;
        var said = new List<string>();
        foreach (string id in new[] { "scenery.pole", "scenery.sign", "electrical.box", "clip.organizer" })
        {
            var g = GeneratorRegistry.Find(id)!;
            foreach (var settings in Sweep.Quick(g).Concat(g.Presets.Select(p => p.Settings)))
            {
                var made = g.Make(settings, Printer.Default);
                said.AddRange(made.Notes.Concat(made.Parts.Select(p => p.Name)).Concat(g.Readouts(settings, 87)));
                if (made.Refusal is { } refusal) said.Add(refusal);
            }
        }
        var missing = said.Distinct().Where(s => pack.Of(s) == s && s != "Lid").Order().ToList();
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("es")]
    public void WhatIsSaidOfACutterThatMissesIsInThePack(string code)
    {
        var pack = Phrases.Load(code)!;
        foreach (string said in new[]
        {
            "Nothing was cut: Qx7 and Zb4 do not touch. The gap is 1.5 mm.", "Nothing was cut: Qx7 and Zb4 do not overlap.",
            "Nothing was cut: Qx7 touches none of the 3 objects. The nearest is 1.5 mm away.", "Nothing was cut: Qx7 overlaps none of the 3 objects.",
            "The Qx7 does not reach Zb4 - nothing was changed", "Subtract Qx7 from 2 object(s), does not reach Zb4: all watertight",
            "Subtract Qx7 from 2 object(s), 0.2 mm tolerance, cutter kept, does not reach 4 others: all watertight"
        })
        {
            string put = pack.Of(said);
            foreach (string english in new[] { "Nothing", " touch ", "touches", "reach", "changed", "Subtract", "watertight", " kept", "overlap" }) Assert.DoesNotContain(english, put);
            Assert.Contains("Qx7", put);
        }
    }

    [Fact]
    public void ThePacksComeWithTheAppAndSayWhatTheyAreCalled()
    {
        var all = Phrases.All();
        Assert.Contains(("fr", "Français"), all);
        Assert.Contains(("ru", "Русский"), all);
        Assert.Null(Phrases.Load("xx"));

        var russian = Phrases.Load("ru")!;
        Assert.Equal("Удалить объектов: 3", russian.Of("Delete 3 objects"));
        Assert.Equal("Отменить: Удалить объект (Ctrl+Z)", russian.Of("Undo Delete object (Ctrl+Z)"));
        Assert.Equal("Светлая", russian.Of("Light", "theme"));
        Assert.Equal("Свет", russian.Of("Light"));
    }

    private static Dictionary<string, string> Pack(string code) => new(Listed(code).DistinctBy(p => p.Key));

    private static List<KeyValuePair<string, string>> Listed(string code)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Source(), "FastCraft3D", "Languages", code + ".json")));
        return [.. file.RootElement.GetProperty("phrases").EnumerateObject().Select(p => KeyValuePair.Create(p.Name, p.Value.GetString()!))];
    }

    private static string Source([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));

    private sealed record Popuped(FrameworkElement What, Action<bool> Turn);

    /// <summary>The first text drawn in it.</summary>
    private static string Words(DependencyObject at)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
            if (child is TextBlock { Text.Length: > 0 } text) return text.Text;
            if (Words(child) is { Length: > 0 } inside) return inside;
        }
        return "";
    }

    private sealed class Said(string text) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Text
        {
            get => text;
            set { text = value; PropertyChanged?.Invoke(this, new(nameof(Text))); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}
