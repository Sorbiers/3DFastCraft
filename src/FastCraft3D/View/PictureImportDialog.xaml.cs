using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>What a picture brought in is for.</summary>
public enum PictureUse { Solid, Sketch, Lithophane, House }

/// <summary>
/// Asks what to make of a picture. A solid of its dark parts is made here, seen as it is set; the other three things
/// a picture is good for have tools of their own, and this is where somebody who has dropped one finds them.
/// </summary>
public partial class PictureImportDialog : Window
{
    private readonly PictureReader.Shown picture;
    private CancellationTokenSource? work;
    private bool loading = true, much, traced;
    private float aspect = 1f;

    public PictureImportDialog(PictureReader.Shown picture, PictureImportOptions start)
    {
        this.picture = picture;
        InitializeComponent();
        SubjectText.Text = picture.Name;
        SeparateCheck.IsChecked = start.Separate;
        WidthBox.Put(start.Width);
        ThicknessBox.Put(start.Thickness);
        BaseBox.SelectedIndex = (int)start.Base;
        BaseThicknessBox.Put(start.BaseThickness);
        MarginBox.Put(start.Margin);
        BasePart.Visibility = start.Base == PictureBase.None ? Visibility.Collapsed : Visibility.Visible;
        ShapeCheck.Visibility = picture.Inks.Shape is null ? Visibility.Collapsed : Visibility.Visible;
        ShapeCheck.IsChecked = picture.Inks.ShapeFirst;

        var copy = new BitmapImage();
        copy.BeginInit();
        copy.CacheOption = BitmapCacheOption.OnLoad;
        copy.StreamSource = new MemoryStream(picture.Png);
        copy.EndInit();
        copy.Freeze();
        Preview.Show(copy, new Size(picture.Ink.Width, picture.Ink.Height));
        Closed += (_, _) => work?.Cancel();
        loading = false;
        Work = Trace(guess: true, TimeSpan.Zero);
    }

    /// <summary>What it is to be used for. Solid until another is chosen.</summary>
    public PictureUse Use { get; private set; } = PictureUse.Solid;

    /// <summary>Null until a solid is accepted.</summary>
    public PictureImportOptions? Result { get; private set; }

    public IReadOnlyList<TextShape> Shapes { get; private set; } = [];

    /// <summary>The last tracing, to be waited on.</summary>
    internal Task Work { get; private set; }

    /// <param name="guess">Find how dark ink is in it first: another picture, or another side of this one.</param>
    private async Task Trace(bool guess, TimeSpan after)
    {
        work?.Cancel();
        var mine = work = new CancellationTokenSource();
        var ink = picture.Inks.Take(ShapeCheck.IsChecked == true, InvertCheck.IsChecked == true);
        float dark = (float)DarkSlider.Value, thinnest = (float)ThinnestSlider.Value;
        traced = false;
        Tell();
        try
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, mine.Token);
            var (level, shapes, more, middle) = await Task.Run(() =>
            {
                float at = guess ? PictureTrace.Threshold(ink) : dark;
                var found = PictureImport.Shapes(ink, at, thinnest, out bool over, out var centre, mine.Token);
                return (at, found, over, centre);
            }, mine.Token);
            if (mine.IsCancellationRequested) return;

            loading = true;
            DarkSlider.Value = level;
            (Shapes, much, traced) = (shapes, more, true);
            if (PictureImport.Size(shapes) is { X: > 0, Y: > 0 } size)
            {
                aspect = size.X / size.Y;
                if (WidthBox.TryRead(out float width)) DepthBox.Put(width / aspect);
            }
            loading = false;
            Preview.Trace(shapes, new System.Windows.Vector(middle.X, middle.Y));
            Tell();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SummaryText.Text = $"The picture could not be traced: {ex.Message}";
        }
    }

    private void OnSlide(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!loading) Work = Trace(guess: false, TimeSpan.FromMilliseconds(120));
    }

    private void OnInk(object sender, RoutedEventArgs e)
    {
        if (!loading) Work = Trace(guess: true, TimeSpan.Zero);
    }

    private void OnSeparate(object sender, RoutedEventArgs e)
    {
        if (!loading) Tell();
    }

    private void OnWidthTyped(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        loading = true;
        if (WidthBox.TryRead(out float width) && width > 0f) DepthBox.Put(width / aspect);
        loading = false;
        Tell();
    }

    private void OnDepthTyped(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        loading = true;
        if (DepthBox.TryRead(out float depth) && depth > 0f) WidthBox.Put(depth * aspect);
        loading = false;
        Tell();
    }

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        if (!loading) Tell();
    }

    private void OnBase(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        BasePart.Visibility = BaseBox.SelectedIndex <= 0 ? Visibility.Collapsed : Visibility.Visible;
        Tell();
    }

    private PictureImportOptions? Asked() =>
        WidthBox.TryRead(out float width) && width is >= SvgImport.MinimumSize and <= 2000f
        && ThicknessBox.TryRead(out float thick) && thick is >= SvgImport.MinimumThickness and <= 500f
        && BaseThicknessBox.TryRead(out float under) && under is >= SvgImport.MinimumThickness and <= 500f
        && MarginBox.TryRead(out float margin) && margin is >= 0f and <= 500f
            ? new(width, thick, SeparateCheck.IsChecked == true, (PictureBase)Math.Max(0, BaseBox.SelectedIndex), under, margin) : null;

    private void Tell()
    {
        var asked = Asked();
        ImportButton.IsEnabled = traced && Shapes.Count > 0 && asked is not null;
        var under = traced && asked is { } put ? PictureImport.BaseOutline(Shapes, put) : null;
        Preview.StandOn(under, under is null ? 1f : PictureImport.Size(Shapes).X / asked!.Value.Width);
        SummaryText.Text =
            !traced ? "Tracing the picture..."
            : much ? "There is too much detail in it for a solid. Raise Thinnest line - or for a photo, take Lithophane."
            : Shapes.Count == 0 ? "Nothing dark enough in it. Move Darkness down, or try Invert."
            : asked is not { } o ? "Some of the numbers cannot be read."
            : under is not null ? $"{under.Max(p => p.X) - under.Min(p => p.X):0.##} x {under.Max(p => p.Y) - under.Min(p => p.Y):0.##} x {o.BaseThickness + o.Thickness:0.##} mm with its base{(o.Separate ? $", as {Shapes.Count + 1} objects" : "")}."
            : o.Separate && Shapes.Count > 1 ? $"{o.Width:0.##} x {o.Width / aspect:0.##} x {o.Thickness:0.##} mm, as {Shapes.Count} objects."
            : $"{o.Width:0.##} x {o.Width / aspect:0.##} x {o.Thickness:0.##} mm, lying flat on the plate.";
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (!ImportButton.IsEnabled || Asked() is not { } asked) return;
        Result = asked;
        DialogResult = true;
    }

    private void OnSketch(object sender, RoutedEventArgs e) => For(PictureUse.Sketch);
    private void OnLithophane(object sender, RoutedEventArgs e) => For(PictureUse.Lithophane);
    private void OnHouse(object sender, RoutedEventArgs e) => For(PictureUse.House);

    private void For(PictureUse use)
    {
        Use = use;
        DialogResult = true;
    }
}
