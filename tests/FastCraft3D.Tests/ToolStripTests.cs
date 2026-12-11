using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FastCraft3D.View;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Classic's tool bar: the side panel's tool panels moved into a bar over the ribbon and laid out
/// across, then put back exactly where and as they were.
/// </summary>
public class ToolStripTests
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

    private static Border Section(string name, Visibility shown)
    {
        var section = new Border
        {
            Name = name, Margin = new Thickness(0, 10, 0, 0), Background = Brushes.AliceBlue,
            BorderThickness = new Thickness(1), Visibility = shown
        };
        ToolStrip.SetIsSection(section, true);
        return section;
    }

    [Fact]
    public void SectionsGoToTheBarAndComeBackInTheirPlacesAsTheyWere() => RunSta(() =>
    {
        var side = new Grid();
        var other = new TextBlock();
        var first = Section("First", Visibility.Collapsed);
        var second = Section("Second", Visibility.Visible);
        side.Children.Add(first);
        side.Children.Add(other);
        side.Children.Add(second);

        var host = new StackPanel();
        var bar = new Border { Visibility = Visibility.Collapsed };
        var strip = new ToolStrip(side, host, bar);

        strip.Place(true);

        Assert.Equal([first, second], host.Children.Cast<UIElement>());
        Assert.Equal([other], side.Children.Cast<UIElement>());
        Assert.Equal(new Thickness(0), second.Margin);
        Assert.Equal(Visibility.Visible, bar.Visibility);

        // The bar follows its sections: none shown, no bar.
        second.Visibility = Visibility.Collapsed;
        Assert.Equal(Visibility.Collapsed, bar.Visibility);

        strip.Place(false);

        Assert.Empty(host.Children);
        Assert.Equal([first, other, second], side.Children.Cast<UIElement>());
        Assert.Equal(new Thickness(0, 10, 0, 0), second.Margin);
        Assert.Equal(new Thickness(1), second.BorderThickness);
        Assert.Equal(Brushes.AliceBlue, second.Background);
        Assert.Equal(Visibility.Collapsed, bar.Visibility);
    });

    /// <summary>Across: the title first, the settings after it, the buttons last, none taller than the strip allows.</summary>
    [Fact]
    public void AStripLaysTheTitleSettingsAndButtonsAcross() => RunSta(() =>
    {
        var flow = new ColumnFlow();
        ColumnFlow.SetStrip(flow, true);
        var title = new TextBlock { Text = "Extrude down", FontWeight = FontWeights.SemiBold };
        var settings = Enumerable.Range(0, 6).Select(_ => new Border { Height = 30, Width = 120 }).ToList();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(new Button { Content = "Apply", Width = 60, Height = 24 });

        flow.Children.Add(title);
        foreach (var s in settings) flow.Children.Add(s);
        flow.Children.Add(buttons);

        flow.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        flow.Arrange(new Rect(flow.DesiredSize));

        double Left(UIElement e) => e.TranslatePoint(new Point(0, 0), flow).X;

        Assert.True(flow.DesiredSize.Height <= flow.StripHeight + 0.5, $"{flow.DesiredSize.Height} tall");
        Assert.True(Left(settings[0]) > Left(title));
        Assert.True(Left(settings[^1]) > Left(settings[0]), "the settings wrapped into a second column");
        Assert.True(Left(buttons) > Left(settings[^1]));
    });
}
