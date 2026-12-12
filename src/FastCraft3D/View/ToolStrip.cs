using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FastCraft3D.View;

/// <summary>
/// Classic mode's tool bar, after 3D Builder: while a tool is in hand its settings take the place
/// of the ribbon, laid out across the window, instead of standing in the side panel.
///
/// The tools' panels are not written twice. The same panels - every one marked
/// <see cref="IsSectionProperty"/> in the side panel - are lifted out of it into the bar when
/// Classic is chosen and put back where they were when it is left, so their bindings, names and
/// handlers are the ones Beginner and Advanced use. Laid out across rather than down by
/// <see cref="ColumnFlow"/> and <see cref="ToolPanel"/>, which read <see cref="ColumnFlow.StripProperty"/>
/// inherited from the bar.
/// </summary>
public sealed class ToolStrip
{
    public static readonly DependencyProperty IsSectionProperty = DependencyProperty.RegisterAttached(
        "IsSection", typeof(bool), typeof(ToolStrip), new PropertyMetadata(false));

    public static bool GetIsSection(DependencyObject d) => (bool)d.GetValue(IsSectionProperty);
    public static void SetIsSection(DependencyObject d, bool value) => d.SetValue(IsSectionProperty, value);

    /// <summary>Where a section lives in the side panel, and how it looked there.</summary>
    private sealed class Home(FrameworkElement section, DependencyObject parent, int index)
    {
        public FrameworkElement Section { get; } = section;
        public DependencyObject Parent { get; } = parent;
        public int Index { get; } = index;
        public List<(DependencyProperty Property, object Value)> Look { get; } = [];
    }

    private readonly List<Home> homes = [];
    private readonly List<Action> undress = [];
    private readonly Panel host;
    private readonly FrameworkElement bar;
    private readonly DependencyPropertyDescriptor visibility =
        DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement));
    private bool inBar;

    /// <param name="side">The side panel, searched for the sections once.</param>
    /// <param name="host">Where the sections go in the bar.</param>
    /// <param name="bar">The bar itself: shown while one of its sections is, and only then.</param>
    public ToolStrip(DependencyObject side, Panel host, FrameworkElement bar)
    {
        this.host = host;
        this.bar = bar;
        Find(side);
    }

    private void Find(DependencyObject parent)
    {
        var children = LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().ToList();
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i] is FrameworkElement section && GetIsSection(section))
                homes.Add(new Home(section, parent, parent is Panel panel ? panel.Children.IndexOf(section) : 0));
            else
                Find(children[i]);
        }
    }

    /// <summary>Puts the sections in the bar, or back in the side panel.</summary>
    public void Place(bool inStrip)
    {
        if (inStrip == inBar) return;
        inBar = inStrip;

        if (inStrip)
        {
            foreach (var home in homes)
            {
                Detach(home);
                Restyle(home);
                undress.Add(BarSkin.Dress(home.Section));
                host.Children.Add(home.Section);
                visibility.AddValueChanged(home.Section, OnSectionShown);
            }
        }
        else
        {
            foreach (var off in undress) off();
            undress.Clear();

            foreach (var home in homes)
            {
                visibility.RemoveValueChanged(home.Section, OnSectionShown);
                host.Children.Remove(home.Section);
                foreach (var (property, value) in home.Look)
                {
                    if (value == DependencyProperty.UnsetValue) home.Section.ClearValue(property);
                    else home.Section.SetValue(property, value);
                }
                home.Look.Clear();
            }

            // In the order they were taken out, so each goes back to the place it had.
            foreach (var home in homes.OrderBy(h => h.Index)) Attach(home);
        }

        OnSectionShown(this, EventArgs.Empty);
    }

    private void OnSectionShown(object? sender, EventArgs e) =>
        bar.Visibility = inBar && homes.Any(h => h.Section.Visibility == Visibility.Visible)
            ? Visibility.Visible
            : Visibility.Collapsed;

    /// <summary>
    /// The bar is one band of colour, so each section gives up its own box: the rounded blue border
    /// and the gap above it that set it apart in the side panel. Kept, to give back.
    /// </summary>
    private static void Restyle(Home home)
    {
        if (home.Section is not Border border) return;

        Keep(FrameworkElement.MarginProperty, new Thickness(0));
        Keep(Border.BorderThicknessProperty, new Thickness(0));
        Keep(Border.BackgroundProperty, Brushes.Transparent);
        Keep(Border.PaddingProperty, new Thickness(0, 2, 0, 2));

        void Keep(DependencyProperty property, object value)
        {
            home.Look.Add((property, border.ReadLocalValue(property)));
            border.SetValue(property, value);
        }
    }

    private static void Detach(Home home)
    {
        switch (home.Parent)
        {
            case Panel panel: panel.Children.Remove(home.Section); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
    }

    private static void Attach(Home home)
    {
        switch (home.Parent)
        {
            case Panel panel: panel.Children.Insert(Math.Min(home.Index, panel.Children.Count), home.Section); break;
            case Decorator decorator: decorator.Child = home.Section; break;
            case ContentControl content: content.Content = home.Section; break;
        }
    }
}
