using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FastCraft3D.View;

/// <summary>
/// Scrolls to whatever comes up in a stack of panels, on the panel it is set on. The side panel holds
/// several at once - Overhangs, the grid's settings, a tool - and one opened past the bottom of the
/// window looked as though the button had done nothing.
/// </summary>
public static class OpensInSight
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(OpensInSight), new PropertyMetadata(false, OnChanged));

    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);

    /// <summary>For one of them that comes and goes by itself, as the selection's properties do.</summary>
    public static readonly DependencyProperty LeftAloneProperty = DependencyProperty.RegisterAttached(
        "LeftAlone", typeof(bool), typeof(OpensInSight), new PropertyMetadata(false));

    public static bool GetLeftAlone(DependencyObject d) => (bool)d.GetValue(LeftAloneProperty);
    public static void SetLeftAlone(DependencyObject d, bool value) => d.SetValue(LeftAloneProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel stack || e.NewValue is not true) return;

        // Once it is filled: the panels are not in it yet while the markup is being read.
        stack.Loaded += Watch;

        static void Watch(object sender, RoutedEventArgs e)
        {
            var stack = (Panel)sender;
            stack.Loaded -= Watch;
            foreach (var section in stack.Children.OfType<FrameworkElement>())
            {
                if (GetLeftAlone(section) || GetIsOn(section)) continue;
                section.IsVisibleChanged += (_, shown) =>
                {
                    // After it has been laid out, or it has no height to be brought in.
                    if (shown.NewValue is true) section.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Show(section));
                };
            }
        }
    }

    /// <summary>
    /// Its top at the top when it does not fit, and otherwise as little as brings all of it in. WPF's own
    /// BringIntoView shows the far end of one that is taller than the room there is.
    /// </summary>
    private static void Show(FrameworkElement section)
    {
        DependencyObject? at = section;
        while (at is not null and not ScrollViewer) at = VisualTreeHelper.GetParent(at);
        if (at is not ScrollViewer scroller || !section.IsVisible) return;

        double top = section.TranslatePoint(new Point(), scroller).Y, bottom = top + section.ActualHeight;
        if (top < 0 || section.ActualHeight > scroller.ViewportHeight) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top);
        else if (bottom > scroller.ViewportHeight) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + bottom - scroller.ViewportHeight);
    }
}
