using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FastCraft3D.View;

/// <summary>What the person asked for: one of the two, or whichever Windows has its apps in.</summary>
public enum ThemeChoice { Light, Dark, Windows }

/// <summary>
/// Light or dark, for the whole app at once and while it runs.
///
/// The colours are in Light.xaml and Dark.xaml under the same names, and XAML asks for them by name.
/// Whatever draws with a colour of its own - the 3D view - asks <see cref="IsDark"/> and listens to
/// <see cref="Changed"/>.
/// </summary>
public static class Theme
{
    private static ThemeChoice choice;
    private static bool dark;
    private static bool following;

    /// <summary>For a test, which shares the process with others on threads of their own.</summary>
    [ThreadStatic] private static bool? here;

    private static readonly List<(WeakReference<ThemeTones> Tones, Dispatcher Owner)> taken = [];

    public static bool IsDark => here ?? dark;

    /// <summary>Raised on the window's thread once the new colours are in place.</summary>
    public static event Action? Changed;

    public static void Use(ThemeChoice wanted)
    {
        choice = wanted;
        if (wanted == ThemeChoice.Windows && !following)
        {
            // Only once somebody asks for it: the event keeps a window of its own for the whole process.
            following = true;
            var owner = Dispatcher.CurrentDispatcher;
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == UserPreferenceCategory.General && choice == ThemeChoice.Windows) owner.BeginInvoke(() => Set(WindowsIsDark()));
            };
        }

        Set(wanted == ThemeChoice.Dark || wanted == ThemeChoice.Windows && WindowsIsDark());
    }

    /// <summary>Has every window opened from now on wear a title bar to match, which Windows draws and not the app.</summary>
    public static void DressTitleBars() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (IsDark && sender is Window window) TitleBar(window);
        }));

    private static void Set(bool wanted)
    {
        if (dark == wanted) return;
        dark = wanted;
        Retone(_ => true);
        if (Application.Current is { } app)
            foreach (Window window in app.Windows) TitleBar(window);
        Changed?.Invoke();
    }

    /// <summary>One thread in a theme of its own until it is given back; null for the app's.</summary>
    internal static void UseHere(bool? wanted)
    {
        here = wanted;
        Retone(owner => owner == Dispatcher.CurrentDispatcher);
    }

    internal static void Take(ThemeTones tones)
    {
        lock (taken)
        {
            taken.RemoveAll(t => !t.Tones.TryGetTarget(out _));
            taken.Add((new(tones), Dispatcher.CurrentDispatcher));
        }
    }

    private static void Retone(Func<Dispatcher, bool> whose)
    {
        List<(WeakReference<ThemeTones> Tones, Dispatcher Owner)> all;
        lock (taken) all = taken.Where(t => whose(t.Owner)).ToList();
        foreach (var (reference, owner) in all)
        {
            if (!reference.TryGetTarget(out var tones)) continue;
            // Another window's thread draws with its own.
            if (owner.CheckAccess()) tones.Fill();
            else owner.BeginInvoke(tones.Fill);
        }
    }

    /// <summary>What Windows' settings say for apps. Light when it says nothing.</summary>
    private static bool WindowsIsDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException)
        {
            return false;
        }
    }

    private static void TitleBar(Window window)
    {
        const int immersiveDarkMode = 20;
        var handle = new WindowInteropHelper(window).Handle;
        int on = IsDark ? 1 : 0;
        // Refused by a Windows from before it had this: its title bar stays as it is.
        if (handle != IntPtr.Zero) _ = DwmSetWindowAttribute(handle, immersiveDarkMode, ref on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

/// <summary>
/// The theme's colours as a dictionary to merge: Light.xaml or Dark.xaml, changed for the other when the
/// theme is. Every window has its own by way of Dialogs.xaml, and what stands in none - a menu, a part of
/// the main window shown in a test - has the application's.
/// </summary>
public sealed class ThemeTones : ResourceDictionary
{
    public ThemeTones()
    {
        Fill();
        Theme.Take(this);
    }

    internal void Fill()
    {
        var tones = new ResourceDictionary { Source = new Uri($"/3DFastCraft;component/View/{(Theme.IsDark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (MergedDictionaries.Count == 0) MergedDictionaries.Add(tones);
        else MergedDictionaries[0] = tones;
    }
}

/// <summary>
/// Whether a box has its usual edge, a grey, and not the red a tool gives it for a number it cannot take:
/// only the usual one is lit under the pointer. It was compared with the edge's own brush until there were
/// two of those, and a trigger cannot be given a colour that changes to compare with.
/// </summary>
public sealed class NeutralEdge : IValueConverter
{
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        value is SolidColorBrush { Color: var c } && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 48;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
