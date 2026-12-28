using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FastCraft3D.Geometry.Drawings;

namespace FastCraft3D.View;

/// <summary>Everything written on an ESKD sheet besides the part's name, a box for each place there is for it.</summary>
public partial class SheetTextDialog : Window
{
    private readonly Dictionary<SheetField, TextBox> boxes = [];

    /// <summary>What was typed, without the empty ones.</summary>
    public IReadOnlyDictionary<SheetField, string> Texts { get; private set; }

    public SheetTextDialog(IReadOnlyDictionary<SheetField, string> texts)
    {
        Texts = texts;
        InitializeComponent();

        foreach (var field in Enum.GetValues<SheetField>())
        {
            bool notes = field == SheetField.Notes;
            var label = new TextBlock { Text = NameOf(field), Margin = new Thickness(0, 5, 14, 3), VerticalAlignment = notes ? VerticalAlignment.Top : VerticalAlignment.Center };
            var box = new TextBox { Text = texts.GetValueOrDefault(field, ""), MaxLength = notes ? 1200 : 80, Margin = new Thickness(0, 2, 0, 2) };
            if (notes) (box.AcceptsReturn, box.TextWrapping, box.Height, box.VerticalScrollBarVisibility) = (true, TextWrapping.Wrap, 92, ScrollBarVisibility.Auto);
            AutomationProperties.SetName(box, NameOf(field));

            Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(label, boxes.Count);
            Grid.SetRow(box, boxes.Count);
            Grid.SetColumn(box, 1);
            Fields.Children.Add(label);
            Fields.Children.Add(box);
            boxes[field] = box;
        }
        Loaded += (_, _) => boxes[SheetField.Designation].Focus();
    }

    internal static string NameOf(SheetField field) => field switch
    {
        SheetField.DrawnBy => "Drawn by",
        SheetField.CheckedBy => "Checked by",
        SheetField.ProductionCheck => "Production check",
        SheetField.StandardsCheck => "Standards check",
        SheetField.ApprovedBy => "Approved by",
        SheetField.Letter => "Stage letter",
        SheetField.Notes => "Technical requirements",
        SheetField.Sheet => "Sheet number",
        SheetField.Sheets => "Sheets in all",
        _ => field.ToString()
    };

    private void OnApply(object sender, RoutedEventArgs e)
    {
        Texts = boxes.Where(b => b.Value.Text.Trim().Length > 0).ToDictionary(b => b.Key, b => b.Value.Text.Trim());
        DialogResult = true;
    }
}
