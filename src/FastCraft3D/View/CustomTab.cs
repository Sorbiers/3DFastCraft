using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FastCraft3D.View;

/// <summary>
/// What the Custom tab needs of the ribbon: a name for every button on it, and a copy of a button
/// that does what the original does.
///
/// A copy rather than the button itself, because a button belongs to one place in the tree and
/// the original has to stay where it is. The copy takes the original's bindings - label, icon,
/// tooltip, command, checked state - so it shows and enables exactly as the original does, and
/// takes its click as well: a good many ribbon buttons are a Click handler in the window rather
/// than a command, and those are run by raising the click on the original.
/// </summary>
public static class CustomTab
{
    /// <summary>One button of the ribbon: its name, where it is, and the button itself.</summary>
    public sealed record Entry(string Id, string Tab, string Label, ButtonBase Button);

    /// <summary>
    /// The button a copy is standing in for the click of, while its click is being run. A handler
    /// that opens something beside the button it was clicked on - the recent projects list - asks
    /// for this, since the original may be on a tab that is not showing.
    /// </summary>
    public static FrameworkElement? ClickedCopy { get; private set; }

    /// <summary>Every button on every tab but the custom one, named for the tab it is on and the label it carries.</summary>
    public static List<Entry> Collect(TabControl ribbon, TabItem custom)
    {
        var entries = new List<Entry>();
        var taken = new HashSet<string>();

        foreach (var tab in ribbon.Items.OfType<TabItem>().Where(t => !ReferenceEquals(t, custom)))
        {
            string header = tab.Header?.ToString() ?? "";

            foreach (var button in ButtonsIn(tab.Content as DependencyObject))
            {
                string name = NameOf(button);
                if (name.Length == 0) continue;

                // Two buttons of one label on a tab would be one, so the second is told apart.
                string id = $"{header}/{name}";
                for (int n = 2; !taken.Add(id); n++) id = $"{header}/{name}#{n}";

                entries.Add(new Entry(id, header, button.Content as string ?? name, button));
            }
        }

        return entries;
    }

    /// <summary>
    /// The entries of a ribbon button's own menu - More tools - each as a button of its own, so it
    /// can go on the Custom tab as any other does. Named for the menu: "More tools/Fuse".
    ///
    /// A menu entry cannot stand on a tab itself, so a button is made to its likeness: the same
    /// label, icon, tooltip, and the same bindings for its command, which resolve against the
    /// window's view model wherever the copy is put.
    /// </summary>
    public static IEnumerable<Entry> InMenus(IEnumerable<Entry> buttons)
    {
        foreach (var owner in buttons.Where(b => b.Button.ContextMenu is not null && b.Label == "More tools").ToList())
        {
            foreach (var item in owner.Button.ContextMenu!.Items.OfType<MenuItem>())
            {
                if (item.Header is not string label) continue;

                var button = new Button { Style = owner.Button.Style, Content = label, ToolTip = item.ToolTip, MinWidth = 70 };
                if (item.Icon is System.Windows.Shapes.Path { Data: { } icon }) button.Tag = icon;
                foreach (var (from, to) in new[] { (MenuItem.CommandProperty, ButtonBase.CommandProperty), (MenuItem.CommandParameterProperty, ButtonBase.CommandParameterProperty) })
                {
                    if (BindingOperations.GetBindingBase(item, from) is { } binding) BindingOperations.SetBinding(button, to, binding);
                    else if (item.ReadLocalValue(from) is var local && local != DependencyProperty.UnsetValue) button.SetValue(to, local);
                }

                // Not for the copies, which show wherever they were asked for: it says which mode the entry is in.
                if (BindingOperations.GetBindingBase(item, UIElement.VisibilityProperty) is { } shown)
                    BindingOperations.SetBinding(button, UIElement.VisibilityProperty, shown);

                yield return new Entry($"{owner.Label}/{label}", owner.Label, label, button);
            }
        }
    }

    /// <summary>A Library part as a button: it opens the part's panel, as choosing it in the Library does.</summary>
    public static ButtonBase ForPart(FastCraft3D.Generators.Generator part, System.Windows.Input.ICommand open, System.Windows.Media.Geometry icon)
    {
        var button = new Button
        {
            Content = part.Title,
            Tag = icon,
            ToolTip = part.Summary.Length > 0 ? $"{part.Title} from the Library. {part.Summary}" : $"{part.Title} from the Library",
            Command = open,
            CommandParameter = part,
            MinWidth = 70,
            MaxWidth = 120
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ToolButton");
        return button;
    }

    private static IEnumerable<ButtonBase> ButtonsIn(DependencyObject? parent)
    {
        if (parent is null) yield break;

        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is ButtonBase button) yield return button;
            else foreach (var inner in ButtonsIn(child)) yield return inner;
        }
    }

    /// <summary>
    /// What a button is called: its label - or, for one whose label is worked out, as the recorder's
    /// is, what that label is bound to - or failing both the name it is given in the markup.
    /// </summary>
    private static string NameOf(ButtonBase button)
    {
        // A bound label is read as what it is bound to, not as what it says just now: the
        // recorder's reads Record and then Stop, and a name that changed with it would be lost.
        if (BindingOperations.GetBinding(button, ContentControl.ContentProperty)?.Path?.Path is { Length: > 0 } path) return path;
        if (button.Content is string text && text.Length > 0) return text;

        return System.Windows.Automation.AutomationProperties.GetAutomationId(button) ?? "";
    }

    private static readonly DependencyProperty[] Copied =
    [
        ContentControl.ContentProperty, FrameworkElement.TagProperty, FrameworkElement.ToolTipProperty,
        FrameworkElement.MinWidthProperty, FrameworkElement.WidthProperty,
        ButtonBase.CommandProperty, ButtonBase.CommandParameterProperty, ToggleButton.IsCheckedProperty
    ];

    /// <summary>Whether pressing the button would do anything, wherever its tab is.</summary>
    public static bool CanPress(ButtonBase button) => button.Command?.CanExecute(button.CommandParameter) ?? true;

    /// <summary>
    /// Does what a click on the button does, from somewhere else: raising the click alone reaches a
    /// handler in the window, but neither runs a command nor turns a toggle over.
    /// </summary>
    public static void Press(ButtonBase button)
    {
        if (!CanPress(button)) return;
        if (button is ToggleButton toggle) toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.IsChecked != true);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        button.Command?.Execute(button.CommandParameter);
    }

    /// <summary>A button that looks and acts as <paramref name="source"/> does.</summary>
    public static ButtonBase Mirror(ButtonBase source)
    {
        ButtonBase copy = source is ToggleButton ? new ToggleButton() : new Button();
        copy.Style = source.Style;

        foreach (var property in Copied)
        {
            // A toggle's checked state means nothing on a plain button, and the other way about.
            if (property == ToggleButton.IsCheckedProperty && copy is not ToggleButton) continue;

            if (BindingOperations.GetBindingBase(source, property) is { } binding)
                BindingOperations.SetBinding(copy, property, binding);
            else if (source.ReadLocalValue(property) is var local && local != DependencyProperty.UnsetValue && local is not Expression)
                copy.SetValue(property, local);
        }

        copy.Click += (_, _) =>
        {
            ClickedCopy = copy;
            try { source.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, copy)); }
            finally { ClickedCopy = null; }
        };

        return copy;
    }
}
