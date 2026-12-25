using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>
/// Every build plate of the project side by side, each a picture with its parts on it. A click shows
/// that plate in the view.
///
/// Pictures rather than several plates in the view itself: there the parts of one plate would be moved,
/// snapped and dropped among those of another, and where a part stands would no longer say where it prints.
/// </summary>
public partial class PlatesDialog : Window
{
    private const int PicturePx = 380;

    private readonly CancellationTokenSource closed = new();

    /// <param name="shown">The plate shown now, or null while they all are.</param>
    /// <param name="length">A length as the app says it.</param>
    public PlatesDialog(IReadOnlyList<PlateOverview> plates, Vector3 printer, int? shown, Func<float, string> length)
    {
        InitializeComponent();
        Hint.Text = plates.Count > 1 ? "Click a plate to see it by itself."
            : "Everything is on one plate. Right-click an object and choose Plate to put it on another.";
        AllButton.Visibility = plates.Count > 1 || shown is not null ? Visibility.Visible : Visibility.Collapsed;

        var tiles = plates.Select(p => new Tile(p, p.Number == shown, length)).ToList();
        Tiles.ItemsSource = tiles;
        Closed += (_, _) => closed.Cancel();
        Drawn = Draw(tiles, printer);
    }

    /// <summary>The plate clicked, or null: see <see cref="WantsAll"/>.</summary>
    public int? Chosen { get; private set; }

    /// <summary>All of them asked for.</summary>
    public bool WantsAll { get; private set; }

    /// <summary>Done once every picture is in its place. The window is there before them: a heavy plate takes a moment.</summary>
    internal Task Drawn { get; }

    private async Task Draw(IReadOnlyList<Tile> tiles, Vector3 printer)
    {
        // What the pictures are of is taken now, on the thread the scene belongs to.
        var wanted = tiles.Select(t => (Tile: t, Parts: t.Plate.Objects
            .Select(o => (o.Mesh, o.Transform * Matrix4x4.CreateTranslation(t.Plate.By), o.Colour)).ToList())).ToList();
        bool dark = Theme.IsDark;
        foreach (var (tile, parts) in wanted)
        {
            var png = await Task.Run(() => closed.IsCancellationRequested ? null : PlatePicture.Png(parts, printer.X, printer.Y, PicturePx, dark));
            if (closed.IsCancellationRequested) return;
            tile.Picture = VersionsDialog.Decode(png);
        }
    }

    private void OnPlate(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Tile tile }) return;
        Chosen = tile.Plate.Number;
        DialogResult = true;
    }

    private void OnAll(object sender, RoutedEventArgs e)
    {
        WantsAll = true;
        DialogResult = true;
    }

    internal sealed class Tile(PlateOverview plate, bool isShown, Func<float, string> length) : INotifyPropertyChanged
    {
        private const int MostNames = 12;
        private BitmapSource? picture;

        public event PropertyChangedEventHandler? PropertyChanged;

        public PlateOverview Plate => plate;
        public bool IsShown => isShown;
        public bool Fits => plate.Fits;
        public string Title => $"Plate {plate.Number}";

        public string Detail => $"{(plate.Objects.Count == 1 ? "1 object" : $"{plate.Objects.Count} objects")}\n"
            + $"{length(plate.Size.X)} x {length(plate.Size.Y)} x {length(plate.Size.Z)}";

        public string Names => string.Join("\n", plate.Objects.Take(MostNames).Select(o => o.Name))
            + (plate.Objects.Count > MostNames ? $"\nand {plate.Objects.Count - MostNames} more" : "");

        public BitmapSource? Picture
        {
            get => picture;
            set
            {
                picture = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
            }
        }
    }
}
