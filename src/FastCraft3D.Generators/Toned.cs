using System.Windows;

namespace FastCraft3D.Generators;

/// <summary>
/// Colours by the names the app has them under, light or dark: "Ink", "Card". This library knows nothing
/// of the app, and shown without it a panel is in WPF's own.
/// </summary>
internal static class Toned
{
    public static T With<T>(this T element, DependencyProperty property, string colour) where T : FrameworkElement
    {
        element.SetResourceReference(property, colour);
        return element;
    }
}
