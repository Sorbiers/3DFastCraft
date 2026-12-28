using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FastCraft3D.View;

/// <summary>
/// Ctrl+K: type what you want to do, and press Enter on the tool that does it.
///
/// A window rather than a panel over the plate, so that while it is up the keyboard is all its own:
/// in the main window a letter typed is a tool's key and Delete takes the selection away.
/// </summary>
public partial class ToolFinder : Window
{
    /// <summary>A tool with what it takes to show and start it.</summary>
    /// <param name="Can">Whether it would do anything just now: many want something selected.</param>
    public sealed record Entry(FoundTool Tool, System.Windows.Media.Geometry? Icon, Func<bool> Can, Action Run)
    {
        public double Opacity => Can() ? 1 : 0.45;
    }

    private readonly IReadOnlyList<Entry> entries;
    private readonly List<string> recent;
    private bool closing;

    /// <param name="recent">The ids last used, the latest first: listed first while nothing is typed, and added to here.</param>
    public ToolFinder(IReadOnlyList<Entry> entries, List<string> recent)
    {
        this.recent = recent;
        // Those last used come first, and among equals too, which is all the order there is to go by.
        this.entries = [.. entries.OrderBy(e => recent.IndexOf(e.Tool.Id) is >= 0 and var at ? at : int.MaxValue)];

        InitializeComponent();
        Loaded += (_, _) => Typed.Focus();
        Closing += (_, _) => closing = true;
        // A click anywhere else puts it away, as it does a menu.
        Deactivated += (_, _) => { if (!closing) Close(); };
        Show("");
    }

    private void OnTyped(object sender, TextChangedEventArgs e) => Show(Typed.Text);

    private void Show(string typed)
    {
        var byId = entries.ToDictionary(e => e.Tool.Id);
        Found.ItemsSource = ToolSearch.Find(typed, [.. entries.Select(e => ToolSearch.In(Lang.Now, e.Tool))]).Select(t => byId[t.Id]).ToList();
        Found.SelectedIndex = Found.Items.Count > 0 ? 0 : -1;
        if (Found.Items.Count == 0) About.Text = "Nothing here does that by that name. Try another word for it.";
    }

    private void OnChosen(object sender, SelectionChangedEventArgs e)
    {
        if (Found.SelectedItem is not Entry entry) return;

        Found.ScrollIntoView(entry);
        About.Text = (entry.Can() ? "" : "Not available just now - it may want something selected first. ") + entry.Tool.Tip;
    }

    private void OnClicked(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Found, (DependencyObject)e.OriginalSource) is ListBoxItem) Start();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
            case Key.K when Keyboard.Modifiers == ModifierKeys.Control: Close(); break;
            case Key.Enter: Start(); break;
            case Key.Down: Step(1); break;
            case Key.Up: Step(-1); break;
            case Key.PageDown: Step(8); break;
            case Key.PageUp: Step(-8); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Step(int by)
    {
        if (Found.Items.Count > 0) Found.SelectedIndex = Math.Clamp(Found.SelectedIndex + by, 0, Found.Items.Count - 1);
    }

    private void Start()
    {
        // One that is greyed out stays listed, with why under the list: to say nothing answers to
        // "make a hole" because nothing is selected would send somebody looking for it elsewhere.
        if (Found.SelectedItem is not Entry entry || !entry.Can()) return;

        recent.Remove(entry.Tool.Id);
        recent.Insert(0, entry.Tool.Id);
        if (recent.Count > 8) recent.RemoveAt(8);

        // Once this has gone and the main window has the keyboard back, which the tool may want at once.
        Owner?.Dispatcher.BeginInvoke(entry.Run);
        Close();
    }
}
