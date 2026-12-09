using System.ComponentModel;
using System.Numerics;
using System.Windows;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>The project's filaments, one row each: the number, the colour it prints in, and its name.</summary>
public partial class FilamentsDialog : Window
{
    private readonly List<Row> rows;

    public FilamentsDialog(IReadOnlyList<FilamentSlot> slots)
    {
        InitializeComponent();
        rows = slots.Select((s, i) => new Row(i + 1, s.Colour, s.Name)).ToList();
        Rows.ItemsSource = rows;
    }

    /// <summary>The table as saved, or null when the dialog was cancelled.</summary>
    public IReadOnlyList<FilamentSlot>? Result { get; private set; }

    private void OnPickColour(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Row row }) return;

        var dialog = new ColourDialog(row.Colour) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } picked) row.Colour = picked;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        Result = rows.Select(r => new FilamentSlot(r.Colour, r.Name.Trim())).ToList();
        DialogResult = true;
    }

    private sealed class Row(int number, Vector3 colour, string name) : INotifyPropertyChanged
    {
        private Vector3 colour = colour;

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Number { get; } = number;

        public Vector3 Colour
        {
            get => colour;
            set
            {
                colour = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Colour)));
            }
        }

        public string Name { get; set; } = name;
    }
}
