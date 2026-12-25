using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FastCraft3D.View;

/// <summary>What becomes of a part of a tool's panel while it is in Classic's bar.</summary>
public enum InBar
{
    /// <summary>Shown, in the bar's colours.</summary>
    Shown,

    /// <summary>Left out: a note, or a setting 3D Builder never asked for. It keeps its value.</summary>
    Hidden,

    /// <summary>A boxed note shown as plain text on the bar, without its box.</summary>
    Plain,

    /// <summary>A stack of rows laid side by side.</summary>
    Across
}

/// <summary>
/// Dresses a tool's panel for Classic's blue bar and takes it all off again.
///
/// The panels are shared with the side panel of the other modes, so nothing here is written into
/// them but two marks: <see cref="InProperty"/>, what to leave out, and <see cref="TextProperty"/>,
/// a shorter or plainer name for the bar. The rest is found by walking the panel: text turned white,
/// Cancel and Apply given an icon and moved to the front. Every change is written down as the way
/// to undo it, bindings included, so a panel goes back exactly as it was. Switches, sliders and
/// round choices need none of this - the bar has styles for them, which they pick up by being in it.
/// </summary>
public static class BarSkin
{
    public static readonly DependencyProperty InProperty = DependencyProperty.RegisterAttached(
        "In", typeof(InBar), typeof(BarSkin), new PropertyMetadata(InBar.Shown));

    public static InBar GetIn(DependencyObject d) => (InBar)d.GetValue(InProperty);
    public static void SetIn(DependencyObject d, InBar value) => d.SetValue(InProperty, value);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(BarSkin), new PropertyMetadata(null));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    /// <summary>
    /// A name bound to the view model counts before it has arrived: started in Classic, the panels
    /// are dressed while the window is still being put together, and nothing is bound yet.
    /// </summary>
    private static bool IsRenamed(DependencyObject d) =>
        GetText(d) is not null || BindingOperations.IsDataBound(d, TextProperty);

    /// <summary>The row that ends a tool: buttons only, one of them the way out.</summary>
    public static bool IsActions(UIElement row) =>
        row is Panel panel && panel.Children.Count > 0
        && panel.Children.OfType<UIElement>().All(c => c is Button)
        && panel.Children.OfType<Button>().Any(IsWayOut);

    private static bool IsWayOut(Button button) =>
        button.IsCancel || button.Content is "Cancel" or "Done" or "Close";

    /// <summary>Dresses everything under an element; what is returned takes it off again.</summary>
    public static Action Dress(DependencyObject root)
    {
        var undo = new List<Action>();
        Walk(root, undo);
        return () =>
        {
            for (int i = undo.Count - 1; i >= 0; i--) undo[i]();
            undo.Clear();
        };
    }

    private static void Walk(DependencyObject parent, List<Action> undo)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>().ToList())
        {
            if (child is ToolPanel) continue; // dresses itself as it arrives

            var place = GetIn(child);
            if (place == InBar.Hidden)
            {
                Change(child, UIElement.VisibilityProperty, Visibility.Collapsed, undo);
                continue;
            }

            if (place == InBar.Across && child is StackPanel rows)
            {
                Change(rows, StackPanel.OrientationProperty, Orientation.Horizontal, undo);
                foreach (var row in rows.Children.OfType<FrameworkElement>())
                    Change(row, FrameworkElement.MarginProperty, new Thickness(0, 0, 20, 0), undo);
            }

            // Told by its ground being one of the theme's, not by what colour that is: a panel dressed before it
            // is in the window has not been given one yet.
            if (child is Border box && Tree.NameAskedFor(box.ReadLocalValue(Border.BackgroundProperty)) is not null)
            {
                if (place != InBar.Plain) continue; // its writing was chosen for that ground, and reads as it is

                Change(box, Border.BackgroundProperty, Brushes.Transparent, undo);
                Change(box, Border.BorderThicknessProperty, new Thickness(0), undo);
            }

            // Rows lie on one line in the bar, so the gaps that kept them apart down the panel only
            // push them off its middle.
            if (parent is ColumnFlow)
                Change(child, FrameworkElement.MarginProperty, new Thickness(child.Margin.Left, 0, child.Margin.Right, 0), undo);

            if (IsRenamed(child))
            {
                var name = new Binding { Source = child, Path = new PropertyPath(TextProperty) };
                if (child is TextBlock) Change(child, TextBlock.TextProperty, name, undo);
                else if (child is ContentControl) Change(child, ContentControl.ContentProperty, name, undo);
            }

            if (child is TextBlock)
            {
                Change(child, TextBlock.ForegroundProperty, Brushes.White, undo);
                if (!double.IsNaN(child.Width)) Change(child, FrameworkElement.WidthProperty, double.NaN, undo);
            }

            if (IsActions(child)) DressActions((Panel)child, undo);
            else if (child is not (ContentControl or TextBox or ComboBox) || child is ScrollViewer) Walk(child, undo);
        }
    }

    /// <summary>
    /// Cancel first, then Apply, icon over name, with a line after the last. The panels have them the
    /// other way round, so the row is read from the right while each button still reads from the left.
    /// </summary>
    private static void DressActions(Panel row, List<Action> undo)
    {
        Change(row, FrameworkElement.FlowDirectionProperty, FlowDirection.RightToLeft, undo);

        var buttons = row.Children.OfType<Button>().ToList();
        foreach (var button in buttons)
        {
            string icon = IsWayOut(button) ? "IconBack" : button.Content is "Clear" ? "IconDelete" : "IconCheck";
            Change(button, FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight, undo);
            Change(button, FrameworkElement.MarginProperty, new Thickness(0), undo);
            Change(button, Control.BorderThicknessProperty, new Thickness(0, 0, button == buttons[0] ? 1 : 0, 0), undo);
            Keep(button, FrameworkElement.StyleProperty, undo);
            button.SetResourceReference(FrameworkElement.StyleProperty, "BarAction");
            Keep(button, FrameworkElement.TagProperty, undo);
            button.SetResourceReference(FrameworkElement.TagProperty, icon);

            if (IsRenamed(button))
                Change(button, ContentControl.ContentProperty,
                    new Binding { Source = button, Path = new PropertyPath(TextProperty) }, undo);
        }
    }

    private static void Change(DependencyObject owner, DependencyProperty property, object value, List<Action> undo)
    {
        Keep(owner, property, undo);
        if (value is BindingBase binding) BindingOperations.SetBinding(owner, property, binding);
        else owner.SetValue(property, value);
    }

    private static void Keep(DependencyObject owner, DependencyProperty property, List<Action> undo)
    {
        var bound = BindingOperations.GetBindingBase(owner, property);
        var before = owner.ReadLocalValue(property);
        undo.Add(() =>
        {
            if (bound is not null) BindingOperations.SetBinding(owner, property, bound);
            else Tree.GiveBack(owner, property, before);
        });
    }
}
