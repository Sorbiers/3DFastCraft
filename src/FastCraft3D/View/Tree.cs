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
}
