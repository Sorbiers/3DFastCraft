using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FastCraft3D.View;

/// <summary>
/// One tab's buttons, kept on one line: when the window is too narrow the groups marked with
/// <see cref="RibbonGroup"/> fold into a drop-down button each, the last one first, and open out
/// again when there is room. Only when folding all of them is not enough does the row wrap.
///
/// WPF's own ToolBar has an overflow, but it takes buttons off the end one at a time, so what is in
/// it changes with every width, and Left of Align could be in it while Right was not.
/// </summary>
public sealed class RibbonRow : Panel
{
    private Rect[] placed = [];
    private bool stale;

    /// <summary>What a folded group holds has changed, so its width when open is not known any more.</summary>
    internal void Reconsider()
    {
        stale = true;
        InvalidateMeasure();
    }

    /// <summary>In another language the buttons are as wide as its words, and what a folded group remembers of its width was the last one's.</summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == Lang.CurrentProperty) Reconsider();
    }

    protected override Size MeasureOverride(Size available)
    {
        var groups = InternalChildren.OfType<RibbonGroup>().Where(g => !g.AlwaysMenu).ToList();
        if (stale) foreach (var group in groups) group.Fold(false);
        stale = false;

        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren) child.Measure(unlimited);
        double total = InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width);

        bool folded = false;
        for (int i = groups.Count - 1; i >= 0 && total > available.Width; i--)
        {
            var group = groups[i];
            if (group.IsFolded || group.DesiredSize.Width == 0) continue;

            total -= group.OpenWidth = group.DesiredSize.Width;
            group.Fold(true);
            group.Measure(unlimited);
            total += group.DesiredSize.Width;
            folded = true;
        }

        for (int i = 0; i < groups.Count && !folded; i++)
        {
            var group = groups[i];
            if (!group.IsFolded) continue;
            if (total - group.DesiredSize.Width + group.OpenWidth > available.Width) break;

            total -= group.DesiredSize.Width;
            group.Fold(false);
            group.Measure(unlimited);
            total += group.DesiredSize.Width;
        }

        return Lay(available.Width);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Lay(final.Width);
        for (int i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(placed[i]);
        return final;
    }

    private Size Lay(double width)
    {
        placed = new Rect[InternalChildren.Count];
        double x = 0, y = 0, line = 0, widest = 0;
        int first = 0;

        for (int i = 0; i < placed.Length; i++)
        {
            var size = InternalChildren[i].DesiredSize;
            // Half a pixel's grace: the widths are rounded to the screen's own, one by one.
            if (x > 0 && x + size.Width > width + 0.5)
            {
                EndLine(i);
                y += line;
                x = line = 0;
            }

            placed[i] = new Rect(x, y, size.Width, size.Height);
            x += size.Width;
            line = Math.Max(line, size.Height);
            widest = Math.Max(widest, x);
        }

        EndLine(placed.Length);
        return new Size(widest, y + line);

        void EndLine(int end)
        {
            for (; first < end; first++) placed[first].Height = line;
        }
    }
}

/// <summary>
/// Buttons of a tab that fold into one drop-down button together, by themselves in a
/// <see cref="RibbonRow"/> that is too narrow, or always with <see cref="AlwaysMenu"/>.
///
/// They are the same buttons wherever they show, moved rather than copied, so their names, clicks
/// and bindings - and their places on the Custom tab and in the search - do not depend on how wide
/// the window is.
/// </summary>
[ContentProperty(nameof(Items))]
public sealed class RibbonGroup : FrameworkElement
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(RibbonGroup), new PropertyMetadata("", (d, e) => ((RibbonGroup)d).button.Content = e.NewValue));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(System.Windows.Media.Geometry), typeof(RibbonGroup), new PropertyMetadata(null, (d, e) => ((RibbonGroup)d).button.Tag = e.NewValue));

    public static readonly DependencyProperty TipProperty = DependencyProperty.Register(
        nameof(Tip), typeof(string), typeof(RibbonGroup), new PropertyMetadata(null, (d, e) => ((RibbonGroup)d).button.ToolTip = e.NewValue));

    public static readonly DependencyProperty AlwaysMenuProperty = DependencyProperty.Register(
        nameof(AlwaysMenu), typeof(bool), typeof(RibbonGroup), new PropertyMetadata(false, (d, e) => ((RibbonGroup)d).Fold((bool)e.NewValue)));

    private readonly RibbonItems items = new();
    private readonly ToggleButton button = new();
    private readonly Popup popup;
    private readonly Border sheet;

    public RibbonGroup()
    {
        sheet = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 8, 8),
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.25 }
        };
        sheet.SetResourceReference(Border.BackgroundProperty, "Ribbon");
        sheet.SetResourceReference(Border.BorderBrushProperty, "EdgeStrong");
        popup = new Popup { Child = sheet, PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };

        AddLogicalChild(popup);
        AddLogicalChild(items);
        AddVisualChild(items);
        items.ShownChanged += OnShownChanged;

        button.SetResourceReference(StyleProperty, "RibbonMenuButton");
        // Checked and not Click, so it opens for a screen reader and the keyboard as well. Out of the
        // mouse's reach while the menu is open: the press that closes a menu would end as a click on
        // its own button and open it again.
        button.Checked += (_, _) =>
        {
            popup.IsOpen = true;
            button.IsHitTestVisible = false;
        };
        button.Unchecked += (_, _) => popup.IsOpen = false;
        popup.Closed += (_, _) =>
        {
            button.IsHitTestVisible = true;
            button.IsChecked = false;
        };
        Unloaded += (_, _) => popup.IsOpen = false;
        sheet.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => popup.IsOpen = false), handledEventsToo: true);
    }

    /// <summary>What the drop-down button is called.</summary>
    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }

    public System.Windows.Media.Geometry? Icon { get => (System.Windows.Media.Geometry?)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>The drop-down button's tooltip.</summary>
    public string? Tip { get => (string?)GetValue(TipProperty); set => SetValue(TipProperty, value); }

    /// <summary>Folded whatever the width.</summary>
    public bool AlwaysMenu { get => (bool)GetValue(AlwaysMenuProperty); set => SetValue(AlwaysMenuProperty, value); }

    /// <summary>How many buttons go on a line of the menu. A divider starts another line as well.</summary>
    public int Columns { get => items.Columns; set => items.Columns = value; }

    public UIElementCollection Items => items.Children;

    public bool IsFolded { get; private set; }

    /// <summary>How wide the group was when it was folded.</summary>
    internal double OpenWidth { get; set; }

    /// <summary>The menu's own contents, for a test to lay out without opening it.</summary>
    internal FrameworkElement Sheet => sheet;

    internal void Fold(bool fold)
    {
        if (fold == IsFolded) return;
        IsFolded = fold;

        if (fold)
        {
            RemoveVisualChild(items);
            RemoveLogicalChild(items);
            items.InMenu = true;
            sheet.Child = items;
            AddVisualChild(button);
        }
        else
        {
            popup.IsOpen = false;
            RemoveVisualChild(button);
            sheet.Child = null;
            items.InMenu = false;
            AddLogicalChild(items);
            AddVisualChild(items);
        }

        InvalidateMeasure();
    }

    private void OnShownChanged()
    {
        InvalidateMeasure();
        if (IsFolded && !AlwaysMenu) (VisualParent as RibbonRow)?.Reconsider();
    }

    private UIElement Face => IsFolded ? button : items;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => Face;

    protected override IEnumerator LogicalChildren
    {
        get
        {
            if (!IsFolded) yield return items;
            yield return popup;
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        // All of them may belong to another mode.
        if (!items.AnyShown)
        {
            Face.Measure(default);
            return default;
        }

        Face.Measure(available);
        return Face.DesiredSize;
    }

    protected override Size ArrangeOverride(Size final)
    {
        Face.Arrange(new Rect(items.AnyShown ? final : default));
        return final;
    }
}

/// <summary>The buttons of a <see cref="RibbonGroup"/>: a row on the ribbon, rows of equal buttons in its menu.</summary>
internal sealed class RibbonItems : Panel
{
    private static readonly DependencyPropertyDescriptor Shown =
        DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(UIElement));

    private Rect[] placed = [];

    public int Columns { get; set; } = 6;

    public bool InMenu { get; set; }

    public bool AnyShown => InternalChildren.OfType<ButtonBase>().Any(b => b.Visibility == Visibility.Visible);

    /// <summary>A button came or went with the mode. Listened for, as a menu that is shut is not laid out.</summary>
    public event Action? ShownChanged;

    protected override void OnVisualChildrenChanged(DependencyObject added, DependencyObject removed)
    {
        base.OnVisualChildrenChanged(added, removed);
        if (added is not null) Shown.AddValueChanged(added, OnShown);
        if (removed is not null) Shown.RemoveValueChanged(removed, OnShown);
    }

    private void OnShown(object? sender, EventArgs e) => ShownChanged?.Invoke();

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Lay();
    }

    protected override Size ArrangeOverride(Size final)
    {
        Lay();
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var at = placed[i];
            if (!InMenu) at.Height = final.Height;
            InternalChildren[i].Arrange(at);
        }
        return final;
    }

    private Size Lay()
    {
        placed = new Rect[InternalChildren.Count];
        double x = 0, y = 0, line = 0, widest = 0;
        int across = 0;
        double each = InMenu ? InternalChildren.OfType<ButtonBase>().Select(b => b.DesiredSize.Width).DefaultIfEmpty().Max() : 0;

        for (int i = 0; i < placed.Length; i++)
        {
            var child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed) continue;

            if (InMenu && (child is Separator || across == Columns))
            {
                y += line;
                x = line = across = 0;
                if (child is Separator) continue;
            }

            double width = InMenu && child is ButtonBase ? each : child.DesiredSize.Width;
            placed[i] = new Rect(x, y, width, child.DesiredSize.Height);
            x += width;
            line = Math.Max(line, child.DesiredSize.Height);
            widest = Math.Max(widest, x);
            if (child is ButtonBase) across++;
        }

        // The letter before a line of buttons - X, Y, Z - stands in the middle of it.
        if (InMenu)
            for (int i = 0; i < placed.Length; i++)
                if (InternalChildren[i] is TextBlock && placed[i].Width > 0)
                    placed[i].Height = InternalChildren.OfType<ButtonBase>().Max(b => b.DesiredSize.Height);

        return new Size(widest, y + line);
    }
}
