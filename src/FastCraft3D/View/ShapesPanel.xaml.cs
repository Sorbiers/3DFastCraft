using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FastCraft3D.Geometry;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>
/// The shapes that are not worth a ribbon button each, and those somebody has put by: a picture and a name for
/// every one. In the side panel
/// and holding nothing, as the Library is, since all it does is list them.
/// </summary>
public partial class ShapesPanel : ToolPanel
{
    private readonly ShapeCollection collection;

    public ShapesPanel(ShapeCollection collection)
    {
        this.collection = collection;
        InitializeComponent();
        foreach (var shape in ReadyShapes.All)
        {
            var tile = Tile(ReadyShapes.Name(shape), ShapePictures.Image(shape));
            tile.ToolTip = ReadyShapes.About(shape);
            AutomationProperties.SetAutomationId(tile, "Shape." + shape);
            tile.Click += (_, _) => Chosen?.Invoke(shape);
            Tiles.Children.Add(tile);
        }
        ListKept();
    }

    /// <summary>A shape was clicked.</summary>
    public event Action<ReadyShape>? Chosen;

    /// <summary>One of the collection was clicked: its file.</summary>
    public event Action<string>? KeptChosen;

    /// <summary>One of the collection is to go: its file.</summary>
    public event Action<string>? RemoveWanted;

    /// <summary>The Library was asked for instead.</summary>
    public event Action? LibraryWanted;

    private void OnLibrary(object sender, RoutedEventArgs e) => LibraryWanted?.Invoke();

    /// <summary>Lists the collection again as it now is.</summary>
    public void ListKept()
    {
        Kept.Children.Clear();
        foreach (string file in collection.Files())
        {
            string name = ShapeCollection.NameOf(file);
            var tile = Tile(name, Picture(file));
            // Its owner named it, so it is not the app's to translate - unlike the menu on the same tile.
            Lang.SetSkip((StackPanel)tile.Content, true);

            var remove = new MenuItem { Header = "Remove from collection" };
            remove.Click += (_, _) => RemoveWanted?.Invoke(file);
            tile.ContextMenu = new ContextMenu { Items = { remove } };
            tile.Click += (_, _) => KeptChosen?.Invoke(file);
            Kept.Children.Add(tile);
        }
    }

    private static Button Tile(string title, Task<ImageSource?> drawn)
    {
        var picture = new Image { Width = 72, Height = 72, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 4) };
        var name = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");

        var words = new StackPanel();
        words.Children.Add(picture);
        words.Children.Add(name);

        var tile = new Button
        {
            Content = words,
            Width = 92,
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 4, 4),
            Cursor = Cursors.Hand,
            VerticalContentAlignment = VerticalAlignment.Top
        };
        tile.SetResourceReference(StyleProperty, "PlainButton");
        tile.SetResourceReference(BorderBrushProperty, "EdgeCard");
        tile.SetResourceReference(BackgroundProperty, "Card");
        AutomationProperties.SetName(tile, title);

        _ = Show();
        return tile;

        async Task Show() => picture.Source = await drawn;
    }

    private static async Task<ImageSource?> Picture(string file) => ShapePictures.Of(await Task.Run(() => ShapeCollection.Picture(file)));
}
