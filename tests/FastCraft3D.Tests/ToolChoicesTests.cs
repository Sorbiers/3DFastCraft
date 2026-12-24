using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using FastCraft3D.View;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The choices in the tools' panels: a picture on each, and all of them on one grid.</summary>
public class ToolChoicesTests
{
    private static string Resource(string name)
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>The tools' panels, those in the window's markup and those in files of their own.</summary>
    private static IEnumerable<(string Where, XElement Panel)> Panels()
    {
        foreach (var section in XDocument.Parse(Resource("MainWindow.xaml")).Descendants()
                     .Where(e => e.Attributes().Any(a => a.Name.LocalName == "ToolStrip.IsSection" && a.Value == "True")))
            yield return ("MainWindow", section);

        foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("View/") && n.EndsWith("Dialog.xaml")))
            if (XDocument.Parse(Resource(name)).Root is { Name.LocalName: "ToolPanel" } panel)
                yield return (name, panel);
    }

    [Fact]
    public void EveryRoundChoiceInAToolHasAPictureAndStandsOnTheGrid()
    {
        var panels = Panels().ToList();
        Assert.True(panels.Count > 30, $"only {panels.Count} panels found");

        foreach (var (where, panel) in panels)
            foreach (var choice in panel.Descendants().Where(e => e.Name.LocalName == "RadioButton"))
            {
                string style = (string?)choice.Attribute("Style") ?? "", label = (string?)choice.Attribute("Content") ?? "";
                bool pictured = choice.Attributes().Any(a => a.Name.LocalName == "Pictogram.Lines") || style.Contains("HalfRadio") || style.Contains("BothHalvesRadio");
                Assert.True(pictured, $"{where}: {label} has no picture");
                Assert.True(choice.Parent!.Name.LocalName == "Choices" || style.Contains("PictureOnlyRadio"), $"{where}: {label} is not in a Choices");
            }
    }

    /// <summary>A name asked for by DynamicResource and not there is no error: the tile is empty.</summary>
    [Fact]
    public void EveryPictureAskedForIsThere()
    {
        var there = Regex.Matches(Resource("View/Icons.xaml"), "x:Key=\"(Pic\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        var asked = Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.EndsWith(".xaml")).Select(Resource)
            .SelectMany(t => Regex.Matches(t, "(?:Static|Dynamic)Resource (Pic[A-Z]\\w+)\\}").Select(m => m.Groups[1].Value)).Where(n => !n.StartsWith("Picture")).ToHashSet();

        Assert.True(asked.Count > 60);
        Assert.Empty(asked.Except(there));
        Assert.Empty(there.Except(asked));
    }

    [Fact]
    public void TilesAreEqualAndTooManyForTheWidthGoOnEvenLines() => OnWindowThread(() =>
    {
        Point[] Lay(double width, params double[] names)
        {
            var choices = new Choices();
            foreach (double name in names) choices.Children.Add(new Border { Width = name, Height = 50 });
            choices.Measure(new Size(width, double.PositiveInfinity));
            choices.Arrange(new Rect(choices.DesiredSize));
            Assert.True(choices.DesiredSize.Width <= width);
            return [.. choices.Children.Cast<Border>().Select(b => VisualOffset(b))];
        }

        // The border is centred in its cell, so its middle says where the cell is.
        Assert.Equal([26, 82, 138], Lay(240, 52, 40, 30).Select(p => p.X));
        Assert.Equal([(50, 25), (154, 25), (50, 79), (154, 79)], Lay(240, 100, 60, 52, 80).Select(p => ((int)p.X, (int)p.Y)));
        // One long name among short ones is no reason for a second line.
        Assert.All(Lay(240, 90, 60, 70), p => Assert.Equal(25, p.Y));
    });

    private static Point VisualOffset(FrameworkElement e) => e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), (UIElement)e.Parent);

    private static void OnWindowThread(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
