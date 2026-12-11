using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace FastCraft3D.View;

/// <summary>
/// A tool's settings, shown in the side panel rather than in a window of their own.
///
/// These tools used to ask in a dialog, and a dialog shuts the scene away: the model could not be
/// turned to see the preview from another side while the numbers were being chosen. In the panel
/// the viewport stays live and everything else stands down, as it does for Split.
///
/// It keeps the shape of a dialog - ShowDialog, DialogResult, Close, OnClosed - so each tool's code
/// reads as it did. ShowDialog waits in a nested dispatcher frame, which is what Window.ShowDialog
/// does as well; the difference is only that the main window is left enabled.
/// </summary>
public class ToolPanel : UserControl
{
    private DispatcherFrame? frame;
    private bool? result;
    private bool closed;

    public ToolPanel()
    {
        // A Cancel button closed a dialog by being marked IsCancel, which only a Window acts on.
        // The mark is kept, and read here.
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Button { IsCancel: true }) DialogResult = false;
        }));
    }

    /// <summary>
    /// In Classic's tool bar a panel lays its rows out across rather than down - see ToolStrip. Its
    /// root is the stack of rows every tool panel has; each row is centred on the bar's height, a
    /// slider given a width it no longer gets from the stack, and a note kept narrow enough to wrap.
    /// What is changed is written down and put back when the panel leaves the bar.
    /// </summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ColumnFlow.StripProperty) LayAcross((bool)e.NewValue);
    }

    private readonly List<(DependencyObject Owner, DependencyProperty Property, object Value)> beforeStrip = [];

    /// <summary>The rows in the order the panel had them, while the bar has moved its buttons to the end.</summary>
    private List<UIElement>? orderBeforeStrip;

    private void LayAcross(bool across)
    {
        foreach (var (owner, property, value) in beforeStrip)
        {
            if (value == DependencyProperty.UnsetValue) owner.ClearValue(property);
            else owner.SetValue(property, value);
        }
        beforeStrip.Clear();

        if (orderBeforeStrip is not null && Content is StackPanel stack)
        {
            stack.Children.Clear();
            foreach (var row in orderBeforeStrip) stack.Children.Add(row);
            orderBeforeStrip = null;
        }

        if (!across || Content is not StackPanel { Orientation: Orientation.Vertical } root) return;

        // Buttons last, as every other panel in the bar has them: down the side panel a note under
        // the buttons reads as a footnote, across the bar it came after Apply and Cancel.
        var rows = root.Children.OfType<UIElement>().ToList();
        var buttons = rows.Where(r => r is Panel p && p.Children.Count > 0
                                      && p.Children.OfType<UIElement>().All(c => c is Button)).ToList();
        if (buttons.Count > 0 && rows.IndexOf(buttons[^1]) < rows.Count - 1)
        {
            orderBeforeStrip = rows;
            root.Children.Clear();
            foreach (var row in rows.Except(buttons).Concat(buttons)) root.Children.Add(row);
        }

        Change(root, StackPanel.OrientationProperty, Orientation.Horizontal);
        foreach (var row in root.Children.OfType<FrameworkElement>())
        {
            Change(row, MarginProperty, new Thickness(0, 0, 14, 0));
            Change(row, VerticalAlignmentProperty, VerticalAlignment.Center);
            if (row is Slider && double.IsNaN(row.Width)) Change(row, WidthProperty, 150.0);
            if (row is TextBlock { TextWrapping: not TextWrapping.NoWrap } or Border) Change(row, MaxWidthProperty, 280.0);
        }

        void Change(DependencyObject owner, DependencyProperty property, object value)
        {
            var before = owner.ReadLocalValue(property);
            if (before is System.Windows.Data.BindingExpressionBase) return; // bound: leave it to its binding
            beforeStrip.Add((owner, property, before));
            owner.SetValue(property, value);
        }
    }

    /// <summary>Puts a panel in the window, or takes it away when given null. Set by the main window.</summary>
    public static Action<ToolPanel?>? Host { get; set; }

    /// <summary>The panel being shown, if any.</summary>
    public static ToolPanel? Open { get; private set; }

    /// <summary>The heading the panel is shown under.</summary>
    public string Title { get; set; } = "";

    /// <summary>
    /// Whether the tool is still being proved out, which puts a mark beside its heading.
    ///
    /// Said plainly rather than left to be discovered. A tool that works on the models it was
    /// written against and has not yet met everybody else's is worth using and worth checking
    /// afterwards, and the difference between that and a settled tool should not be something
    /// anyone has to infer from how new it looks.
    /// </summary>
    public bool IsBeta { get; set; }

    /// <summary>
    /// Whether the scene stands down while the panel is open: true for a tool with a preview, which
    /// a change behind it would pull from under. False for a panel that only lists things - the
    /// Library - which is shown with <c>Host</c> and left open, not waited on with ShowDialog, so
    /// the plate stays workable beside it.
    /// </summary>
    public bool HoldsScene { get; set; } = true;

    /// <summary>Setting it closes the panel, as it closes a dialog.</summary>
    public bool? DialogResult
    {
        get => result;
        set
        {
            result = value;
            Close();
        }
    }

    public event EventHandler? Closed;

    /// <summary>Shows the panel and waits until it is accepted or cancelled.</summary>
    public bool? ShowDialog()
    {
        if (Host is null) throw new InvalidOperationException("There is no window to show the panel in.");
        if (closed) return result;

        Open = this;
        Host(this);
        try
        {
            frame = new DispatcherFrame();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            Open = null;
            Host(null);
        }

        return result;
    }

    public void Close()
    {
        if (closed) return;
        closed = true;

        OnClosed(EventArgs.Empty);
        if (frame is not null) frame.Continue = false;
    }

    protected virtual void OnClosed(EventArgs e) => Closed?.Invoke(this, e);
}
