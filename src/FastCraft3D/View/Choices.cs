using System.Windows;
using System.Windows.Controls;

namespace FastCraft3D.View;

/// <summary>
/// The choices of one setting as equal tiles on a grid, so those of one row stand under those of the
/// row above. Too many for the panel's width go on as many even lines as they need: four on two and
/// two, not three and one. In Classic's bar, which is one line, each is as wide as its own name.
///
/// A StackPanel gave each the width of its name, and no two rows of Split's panel lined up.
/// </summary>
public sealed class Choices : Panel
{
    private const double Gap = 4;

    private Rect[] placed = [];

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Lay(available.Width);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (int i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(placed[i]);
        return final;
    }

    private Size Lay(double width)
    {
        placed = new Rect[InternalChildren.Count];
        var shown = Enumerable.Range(0, placed.Length).Where(i => InternalChildren[i].Visibility != Visibility.Collapsed).ToList();
        if (shown.Count == 0) return default;

        double Wanted(int i) => Math.Ceiling(InternalChildren[i].DesiredSize.Width);
        double each = shown.Max(Wanted), high = shown.Max(i => InternalChildren[i].DesiredSize.Height);
        double Across(int n) => n * each + (n - 1) * Gap;

        // One long name among short ones: on one line if they fit it at their own widths.
        bool own = ColumnFlow.GetStrip(this)
                   || (Across(shown.Count) > width && shown.Sum(Wanted) + (shown.Count - 1) * Gap <= width);

        int columns = shown.Count;
        while (!own && columns > 1 && Across(columns) > width) columns--;
        int lines = (shown.Count + columns - 1) / columns;
        columns = (shown.Count + lines - 1) / lines;

        double x = 0, widest = 0;
        for (int n = 0; n < shown.Count; n++)
        {
            if (n % columns == 0) x = 0;
            double wide = own ? Wanted(shown[n]) : each;
            placed[shown[n]] = new Rect(x, n / columns * (high + Gap), wide, high);
            x += wide + Gap;
            widest = Math.Max(widest, x - Gap);
        }

        return new Size(widest, lines * high + (lines - 1) * Gap);
    }
}
