using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>
/// Shows the app in another language, by changing the words where they are drawn and nowhere before.
///
/// Every window is given the language, every element in it inherits that, and each text on the way in is
/// looked up by its English. So the markup, the view models and the generators all go on in English, and
/// with them what the ribbon's buttons are kept by, what a model reads over MCP and what the tests say.
/// A mark on every phrase was the other way, at more than three thousand places, and each new one would
/// have had to be remembered.
///
/// In English nothing here is run: no element has a language to inherit.
/// </summary>
public static class Lang
{
    /// <summary>The app's language; null for English.</summary>
    public static Phrases? Now { get; private set; }

    /// <summary>What an element is shown in. Set on a window, inherited by what is in it.</summary>
    public static readonly DependencyProperty CurrentProperty = DependencyProperty.RegisterAttached(
        "Current", typeof(Phrases), typeof(Lang),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, _) => Say(d)));

    /// <summary>For what people named themselves - an object, a file, what was said in the chat - which is not the app's to translate.</summary>
    public static readonly DependencyProperty SkipProperty = DependencyProperty.RegisterAttached(
        "Skip", typeof(bool), typeof(Lang),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, (d, _) => Say(d)));

    /// <summary>Which meaning of a word that has several: "side" for the Back of an object. See <see cref="Phrases"/>.</summary>
    public static readonly DependencyProperty AsProperty = DependencyProperty.RegisterAttached(
        "As", typeof(string), typeof(Lang),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, _) => Say(d)));

    public static Phrases? GetCurrent(DependencyObject d) => (Phrases?)d.GetValue(CurrentProperty);
    public static void SetCurrent(DependencyObject d, Phrases? value) => d.SetValue(CurrentProperty, value);
    public static bool GetSkip(DependencyObject d) => (bool)d.GetValue(SkipProperty);
    public static void SetSkip(DependencyObject d, bool value) => d.SetValue(SkipProperty, value);
    public static string? GetAs(DependencyObject d) => (string?)d.GetValue(AsProperty);
    public static void SetAs(DependencyObject d, string? value) => d.SetValue(AsProperty, value);

    private sealed record Kept(string English, string Shown);

    private static readonly DependencyProperty KeptTextProperty = DependencyProperty.RegisterAttached("KeptText", typeof(Kept), typeof(Lang));
    private static readonly DependencyProperty KeptNameProperty = DependencyProperty.RegisterAttached("KeptName", typeof(Kept), typeof(Lang));

    /// <summary>
    /// Bound to the element's own text, to be told when it changes. DependencyPropertyDescriptor tells
    /// as well, and keeps alive every element it was ever asked about.
    /// </summary>
    private static readonly DependencyProperty HeardProperty = DependencyProperty.RegisterAttached(
        "Heard", typeof(string), typeof(Lang), new PropertyMetadata(null, (d, _) => Show(d)));

    /// <summary>Has every window, menu and tooltip opened from now on speak the app's language.</summary>
    public static void TeachWindows()
    {
        // A menu and a tooltip stand in windows of their own, which inherit nothing.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(Teach));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(Teach));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(Teach));
    }

    // A scene worked on from a browser has windows too, on threads of their own, and the browser reads English.
    private static void Teach(object sender, RoutedEventArgs e)
    {
        if (sender is DependencyObject d && Application.Current is { } app && app.Dispatcher == d.Dispatcher && GetCurrent(d) != Now) SetCurrent(d, Now);
    }

    /// <summary>Changes the language of all that is open.</summary>
    public static void Use(Phrases? wanted)
    {
        Now = wanted;
        if (Application.Current is not { } app) return;
        foreach (Window window in app.Windows) SetCurrent(window, wanted);
    }

    /// <summary>A phrase for a box of Windows' own, which no element shows.</summary>
    public static string Of(string english) => Now?.Of(english) ?? english;

    /// <summary>What a text says in English, whatever it is shown in.</summary>
    public static string English(TextBlock text) =>
        text.GetValue(KeptTextProperty) is Kept kept && kept.Shown == text.Text ? kept.English : text.Text ?? "";

    private static void Say(DependencyObject d)
    {
        if (TextOf(d) is { } property)
        {
            // One made of several runs says nothing itself, and setting its text would drop them.
            if (d is TextBlock block && LogicalTreeHelper.GetChildren(block).OfType<DependencyObject>().Any()) return;

            // Text a run is bound to goes both ways unless told otherwise, so the translation would be written back.
            if (d is Run && BindingOperations.IsDataBound(d, property)) return;

            if (GetCurrent(d) is null)
            {
                BindingOperations.ClearBinding(d, HeardProperty);
                Show(d);
                d.ClearValue(KeptTextProperty);
            }
            else
            {
                if (!BindingOperations.IsDataBound(d, HeardProperty)) BindingOperations.SetBinding(d, HeardProperty, new Binding
                {
                    Path = new PropertyPath(property),
                    RelativeSource = RelativeSource.Self,
                    Mode = BindingMode.OneWay
                });

                // The binding may come to life only later.
                Show(d);
            }
        }

        if (d is Control or Image) Name((FrameworkElement)d);
    }

    private static DependencyProperty? TextOf(DependencyObject d) => d switch
    {
        TextBlock => TextBlock.TextProperty,
        Run => Run.TextProperty,
        Window => Window.TitleProperty,
        _ => null
    };

    private static void Show(DependencyObject d)
    {
        if (TextOf(d) is { } property) Put(d, property, KeptTextProperty, d.GetValue(property) as string);
    }

    /// <summary>What a screen reader calls it: by its name or, for a button without one, by what is written on it.</summary>
    private static void Name(FrameworkElement element)
    {
        string? name = element.GetValue(AutomationProperties.NameProperty) as string;
        if (string.IsNullOrEmpty(name))
        {
            if (GetCurrent(element) is null || element is not ButtonBase { Content: string written }) return;
            name = written;
        }
        Put(element, AutomationProperties.NameProperty, KeptNameProperty, name);
    }

    private static void Put(DependencyObject d, DependencyProperty property, DependencyProperty keptIn, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        string english = d.GetValue(keptIn) is Kept kept && kept.Shown == text ? kept.English : text;
        string shown = GetSkip(d) ? english : GetCurrent(d)?.Of(english, GetAs(d)) ?? english;

        // Kept first: setting the text is heard, and has to be known for what it is.
        d.SetValue(keptIn, new Kept(english, shown));
        if (shown != text) d.SetCurrentValue(property, shown);
    }
}
