using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using FastCraft3D.View;

namespace FastCraft3D.Web;

/// <summary>
/// Any of the app's own tool panels, read as data.
///
/// There are two dozen of them - Custom, Smooth, Hollow, Hole, Text - and every part in the Library
/// has one besides. Each could be described by hand as those in WebTools are, and would have to be
/// again whenever it changed. So the panel itself is opened, where nobody sees it, and what stands
/// on it is read off: its boxes, its ticks, what it says. What a client types is put in the box, and
/// the panel does the rest as it does in the app.
/// </summary>
internal static class WebPanel
{
    /// <summary>
    /// Presses a panel's own button for what it is there to do: Repeat, Simplify, Add. Every one
    /// of them stands just before the panel's Cancel, so that is the one taken. False when the
    /// panel has none - a list to pick from, or a tool that waits for clicks.
    /// </summary>
    public static bool Accept(DependencyObject panel)
    {
        var buttons = Reader.Buttons(panel).Where(b => b.IsVisible).ToList();
        int cancel = buttons.FindIndex(b => b is Button { IsCancel: true });
        if (cancel <= 0 || buttons[cancel - 1] is not Button { IsEnabled: true, IsCancel: false } accept) return false;

        accept.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, accept));
        return true;
    }

    /// <summary>
    /// A window that is never shown, for panels to stand in: some wait until they are loaded before
    /// they listen to their own boxes, and a list has no rows until it is laid out.
    /// </summary>
    public sealed class Stage : IDisposable
    {
        private readonly HwndSource window = new(new HwndSourceParameters("3DFastCraft web panel", 360, 4000) { WindowStyle = 0, ExtendedWindowStyle = NoActivate });
        private readonly Border floor = new();

        /// <summary>WS_EX_NOACTIVATE: never the window in front.</summary>
        private const int NoActivate = 0x08000000;

        /// <summary>
        /// A panel puts the caret in its first box as it opens, and here that made this window, which
        /// nobody sees, the one being typed in: a person writing a letter while a model made a part lost
        /// the letter's next words, and a space among them stood in the part's first box. A panel read
        /// for a client has no use for the caret, so it is never given it.
        /// </summary>
        public Stage()
        {
            floor.AddHandler(System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent,
                new System.Windows.Input.KeyboardFocusChangedEventHandler((_, e) => e.Handled = true), true);
            window.RootVisual = floor;
        }

        public void Show(ToolPanel? panel)
        {
            floor.Child = panel;
            floor.UpdateLayout();
        }

        public void Dispose() => window.Dispose();
    }

    public static WebTool Describe(ToolPanel panel)
    {
        panel.UpdateLayout();
        var reader = new Reader();
        reader.Read(panel.Content as DependencyObject, "p", 0, true);
        return new("panel", panel.Title, "", "", null, true, true, reader.Fields);
    }

    private sealed class Reader
    {
        public List<WebField> Fields { get; } = [];

        private int rows;

        /// <summary>A label waiting for what it is the label of.</summary>
        private (string Text, string? Tip, int Row)? label;

        /// <summary>The name a line of axis boxes shares, "Center" of "Center X Y".</summary>
        private (string Text, int Row)? named;

        /// <param name="id">Where it stands, so a box keeps its name when a row above it comes or goes.</param>
        public void Read(DependencyObject? at, string id, int row, bool enabled)
        {
            if (at is null) return;
            if (at is UIElement element)
            {
                if (element.Visibility != Visibility.Visible) return;
                enabled = enabled && element.IsEnabled;
            }

            switch (at)
            {
                case TextBlock text: Words(text, id, row); return;
                case TextBox box: Box(box, id, row, enabled); return;
                case Selector list: List(list, id, row, enabled); return;
                case RadioButton radio: Tick(radio, "radio", id, row, enabled); return;
                case ToggleButton toggle: Tick(toggle, "check", id, row, enabled); return;
                case ButtonBase button: Press(button, id, row, enabled); return;
                case Slider slider: Slide(slider, id, row, enabled); return;
                case ItemsControl items:
                    int i = 0;
                    foreach (var inside in Below<ButtonBase>(items)) Press(inside, $"{id}.{i++}", 0, enabled);
                    return;
            }

            if (at is Expander fold)
            {
                Fields.Add(new(id, $"{fold.Header}", "button", null, Row: row) { Take = _ => fold.IsExpanded = !fold.IsExpanded });
                if (!fold.IsExpanded) return;
            }

            // What stands side by side there is kept on one line here.
            bool isLine = row == 0 && IsLine(at);
            if (isLine) row = ++rows;

            int child = 0;
            foreach (object inside in LogicalTreeHelper.GetChildren(at))
                Read(inside as DependencyObject, $"{id}.{child++}", row, enabled);

            // Words alone on a line are the label of nothing.
            if (isLine && label is { } left)
            {
                label = null;
                Fields.Add(new(id, left.Text, "note", null, Row: row, Tip: left.Tip));
            }
        }

        private static bool IsLine(DependencyObject at) => at switch
        {
            StackPanel stack => stack.Orientation == Orientation.Horizontal,
            DockPanel => true,
            Grid grid => grid.ColumnDefinitions.Count > 1 && grid.RowDefinitions.Count < 2,
            // Of boxes and ticks. One of whole blocks is columns, which there is no room for here.
            WrapPanel wrap => !wrap.Children.OfType<Panel>().Any(),
            Choices => true,
            _ => false
        };

        /// <summary>What a box is called: the label before it on its line, or standing alone above it.</summary>
        private (string Text, string? Tip) Called(int row)
        {
            var was = label;
            label = null;
            return was is { } l && (l.Row == row || l.Row == 0) ? (l.Text, l.Tip) : ("", null);
        }

        private void Words(TextBlock block, string id, int row)
        {
            string text = Said(block);
            if (text.Length == 0) return;

            if (block.FontWeight.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight() && row == 0)
            {
                Fields.Add(new(id, text, "note", "heading"));
                return;
            }

            // "mm" after a box is the box's. "Y" is the next one's.
            if (row != 0 && label is null && text.Length < 24 && !(text.Length == 1 && char.IsLetter(text[0]))
                && Fields.LastOrDefault() is { Kind: "number" or "text", Unit: null } before && before.Row == row)
            {
                Fields[^1] = before with { Unit = text };
                return;
            }

            // "Center" then "X" before a box is the box's name, "Center X". Taken for what a slider
            // stands at, it left the box with no name at all and a model could only set it by its id.
            if (row != 0 && text.Length == 1 && char.IsLetter(text[0]))
            {
                if (label is { } axisOf && axisOf.Row == row)
                {
                    label = ($"{axisOf.Text} {text}", axisOf.Tip, row);
                    named = (axisOf.Text, row);
                    return;
                }

                // And the boxes after it on that line: "Center X ... Z" is "Center Z", not a "Z" as
                // the growth's Z is.
                if (label is null && named is { } line && line.Row == row)
                {
                    label = ($"{line.Text} {text}", null, row);
                    return;
                }
            }

            // What a slider stands at, beside the slider's name.
            if (label is { } name && name.Row == row && row != 0)
            {
                label = null;
                Fields.Add(new(id, $"{name.Text}: {text}", "note", null, Row: row));
                return;
            }

            if (row != 0 && text.Length < 28)
            {
                label = (text, block.ToolTip as string, row);
                return;
            }

            Fields.Add(new(id, text, "note", null, Row: row));
        }

        private void Box(TextBox box, string id, int row, bool enabled)
        {
            var (name, tip) = Called(row);
            if (box.IsReadOnly)
            {
                if (box.Text.Length > 0) Fields.Add(new(id, box.Text, "note", null, Row: row));
                return;
            }

            // A server in one country and a browser in another do not agree on what divides a number.
            string mark = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            bool isNumber = box.Tag is "number" || Units.GetLength(box) || NumberField.GetWhole(box) || box.Width <= 90;
            Fields.Add(new(id, name, isNumber ? "number" : "text", isNumber ? box.Text.Replace(mark, ".") : box.Text, Row: row,
                Enabled: enabled, Tip: tip ?? box.ToolTip as string)
            {
                Take = text =>
                {
                    box.Text = isNumber ? text.Replace(".", mark) : text;
                    box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

                    // Some take what was typed only when the box is left.
                    box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, box));
                }
            });
        }

        private void List(Selector list, string id, int row, bool enabled)
        {
            var (name, tip) = Called(row);
            var choices = list.Items.Cast<object?>().Select((item, i) => new WebChoice($"{i}", NameOf(list, item))).ToList();
            Fields.Add(new(id, name, "choice", $"{list.SelectedIndex}", choices, Row: row, Enabled: enabled, Tip: tip ?? list.ToolTip as string)
            {
                Take = text => list.SelectedIndex = int.Parse(text, CultureInfo.InvariantCulture)
            });
        }

        private static string NameOf(ItemsControl list, object? item)
        {
            if (item is ContentControl { Content: { } content }) item = content;
            if (item is TextBlock block) return Said(block);
            if (item is not null && list.DisplayMemberPath is { Length: > 0 } member)
                item = item.GetType().GetProperty(member)?.GetValue(item);
            return item?.ToString() ?? "";
        }

        private void Tick(ToggleButton box, string kind, string id, int row, bool enabled)
        {
            string caption = Caption(box);
            var (name, _) = Called(row);
            if (name.Length > 0 && caption.Length > 0) Fields.Add(new(id + "n", name, "note", null, Row: row));
            Fields.Add(new(id, caption.Length > 0 ? caption : name, kind, box.IsChecked == true, Row: row, Enabled: enabled, Tip: box.ToolTip as string,
                Picture: PictureOf(box))
            {
                Take = text =>
                {
                    bool on = kind == "radio" || text == "true";
                    if (box.IsChecked == on) return;
                    box.IsChecked = on;
                    box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, box));
                }
            });
        }

        /// <summary>
        /// The names of the drawings on it. Read as they are asked for in the markup and not from what was
        /// found: there is nowhere for them to be found in a panel that stands in no window of the app's.
        /// </summary>
        private static string? PictureOf(DependencyObject box)
        {
            static string Name(DependencyObject box, DependencyProperty part) =>
                box.ReadLocalValue(part) is Expression asked
                && new System.Windows.Markup.ResourceReferenceExpressionConverter().ConvertTo(asked, typeof(System.Windows.Markup.MarkupExtension)) is DynamicResourceExtension { ResourceKey: string key }
                && key.StartsWith("Pic") ? key[3..] : "-";

            string solid = Name(box, Pictogram.SolidProperty), lines = Name(box, Pictogram.LinesProperty);
            return lines == "-" && solid == "-" ? null : $"{solid} {lines}";
        }

        private void Press(ButtonBase button, string id, int row, bool enabled)
        {
            string caption = Caption(button);
            if (caption.Length == 0) return;
            bool can = button.Command is null || button.Command.CanExecute(button.CommandParameter);
            Fields.Add(new(id, caption, "button", button is Button { IsCancel: true } ? "cancel" : null, Row: row,
                Enabled: enabled && can, Tip: button.ToolTip as string)
            {
                Take = _ =>
                {
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
                    if (button.Command?.CanExecute(button.CommandParameter) == true) button.Command.Execute(button.CommandParameter);
                }
            });
        }

        private void Slide(Slider slider, string id, int row, bool enabled)
        {
            var (name, tip) = Called(row);
            Fields.Add(new(id, name, "slider", slider.Value, Row: row, Enabled: enabled, Tip: tip ?? slider.ToolTip as string,
                Min: slider.Minimum, Max: slider.Maximum,
                Step: slider.IsSnapToTickEnabled ? slider.TickFrequency : (slider.Maximum - slider.Minimum) / 200)
            {
                Take = text =>
                {
                    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
                        slider.Value = value;
                }
            });
        }

        private static string Said(TextBlock block) =>
            string.Join(' ', Lang.English(block).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static string Caption(ContentControl control) => control.Content switch
        {
            string text => text,
            TextBlock block => Said(block),
            // No words of its own: its name is the label before it. Looked for in the template, a switch
            // gave the "Off" or "On" it stands at for a name, and a model could not set it by the real one.
            null => "",
            // Drawn from a template, or put together of several: every word on it, in order.
            _ => string.Join(" - ", Below<TextBlock>(control).Select(Said).Where(t => t.Length > 0))
        };

        public static IEnumerable<ButtonBase> Buttons(DependencyObject at) => Below<ButtonBase>(at);

        private static IEnumerable<T> Below<T>(DependencyObject at) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is T found) yield return found;
                else foreach (var inside in Below<T>(child)) yield return inside;
            }
        }
    }
}
