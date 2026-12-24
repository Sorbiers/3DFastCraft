using System.Windows;
using System.Windows.Media;

namespace FastCraft3D.View;

/// <summary>
/// The small drawing on a choice in a tool's panel, in two parts laid over each other on a 24 by 24
/// square: what is there, filled, and its lines. Not in Tag, as the ribbon's icons are: some of the
/// choices already keep their value there.
/// </summary>
public static class Pictogram
{
    public static readonly DependencyProperty SolidProperty = DependencyProperty.RegisterAttached(
        "Solid", typeof(System.Windows.Media.Geometry), typeof(Pictogram), new PropertyMetadata(null));

    public static System.Windows.Media.Geometry? GetSolid(DependencyObject d) => (System.Windows.Media.Geometry?)d.GetValue(SolidProperty);
    public static void SetSolid(DependencyObject d, System.Windows.Media.Geometry? value) => d.SetValue(SolidProperty, value);

    public static readonly DependencyProperty LinesProperty = DependencyProperty.RegisterAttached(
        "Lines", typeof(System.Windows.Media.Geometry), typeof(Pictogram), new PropertyMetadata(null));

    public static System.Windows.Media.Geometry? GetLines(DependencyObject d) => (System.Windows.Media.Geometry?)d.GetValue(LinesProperty);
    public static void SetLines(DependencyObject d, System.Windows.Media.Geometry? value) => d.SetValue(LinesProperty, value);

    /// <summary>The picture by itself, its name left to the tooltip and the heading of its column. In Classic's bar, which has no headings, the name shows.</summary>
    public static readonly DependencyProperty AloneProperty = DependencyProperty.RegisterAttached(
        "Alone", typeof(bool), typeof(Pictogram), new PropertyMetadata(false));

    public static bool GetAlone(DependencyObject d) => (bool)d.GetValue(AloneProperty);
    public static void SetAlone(DependencyObject d, bool value) => d.SetValue(AloneProperty, value);
}
