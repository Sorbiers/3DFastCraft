using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace FastCraft3D.Tests;

/// <summary>
/// WPF's controls made ready on one thread before any test runs.
///
/// Tests that open windows run on threads of their own, several at once. Two of them using the
/// controls for the first time in the process could each hold what the other waited for: one reading
/// markup, with the lock on WPF's list of known types and wanting ScrollViewer; the other setting
/// ScrollViewer up, and wanting that list. The run then hung, and was reported as passed with a dozen
/// tests missing. The app's own window has loaded all of it long before there is a second thread.
/// </summary>
internal static class WpfFirstUse
{
    [ModuleInitializer]
    internal static void GetReady()
    {
        foreach (var type in typeof(Control).Assembly.GetExportedTypes())
            if (type.IsSubclassOf(typeof(FrameworkElement)) && !type.ContainsGenericParameters)
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);

        // For looking at the pictures FC_RIBBON saves: all of them in the dark.
        if (Environment.GetEnvironmentVariable("FC_DARK") == "1") FastCraft3D.View.Theme.Use(FastCraft3D.View.ThemeChoice.Dark);
    }
}
