using System.Windows;
using System.Windows.Media;

namespace FastCraft3D.View;

internal static class Tree
{
    /// <summary>
    /// What an element stands in, whatever it is. A click on text with a bold word or a run in it comes
    /// from the piece of text and not from its block, and that is no visual: asked for its visual parent,
    /// WPF throws, and a click in the chat or on a panel's reading took the app down.
    /// </summary>
    public static DependencyObject? Above(DependencyObject at) =>
        at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);

    /// <summary>
    /// Gives a property back what ReadLocalValue said it had. One that asks for a resource by name has to be
    /// told to ask again: what was read is the asking itself, which WPF attaches once and then refuses.
    /// </summary>
    public static void GiveBack(DependencyObject owner, DependencyProperty property, object before)
    {
        if (before == DependencyProperty.UnsetValue) owner.ClearValue(property);
        else if (NameAskedFor(before) is { } key && owner is FrameworkElement element) element.SetResourceReference(property, key);
        else owner.SetValue(property, before);
    }

    /// <summary>The name of the resource a local value asks for, or null for a value of its own or none.</summary>
    public static object? NameAskedFor(object value) =>
        value is Expression and not System.Windows.Data.BindingExpressionBase
        && new System.Windows.Markup.ResourceReferenceExpressionConverter().ConvertTo(value, typeof(System.Windows.Markup.MarkupExtension)) is DynamicResourceExtension asked
            ? asked.ResourceKey : null;
}
