using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>
/// Asks how big to make the ground of a LiDAR survey, how fine, how much to raise its heights and
/// which points to take. The choices the survey has no classes for are greyed out.
/// </summary>
public partial class TerrainImportDialog : Window
{
    private readonly LasSurvey survey;
    private readonly float clearance;
    private bool ready;

    /// <summary>The box typed in last, which the other follows while the survey's shape is kept.</summary>
    private bool depthLeads;

    /// <param name="plate">The printer's plate, which a tile starts a little smaller than.</param>
    /// <param name="clearance">The gap round a key: the printer's sliding fit.</param>
    public TerrainImportDialog(LasSurvey survey, TerrainOptions start, (float Width, float Depth)? plate = null, float clearance = 0.2f)
    {
        this.survey = survey;
        this.clearance = clearance;
        InitializeComponent();

        var b = survey.Bounds;
        SubjectText.Text = $"{Path.GetFileName(survey.File)} - {survey.Points:N0} points over "
                         + $"{b.Across:N0} x {b.Along:N0} m, {survey.HighestZ - survey.LowestZ:N0} m from lowest to highest."
                         + (survey.Geographic ? " Its positions are in degrees, taken as metres on the ground." : "");

        BuildingsRadio.IsEnabled = survey.HasGround;
        GroundRadio.IsEnabled = survey.HasGround;
        ClassNote.Text = !survey.Classified
            ? "The points are not sorted into ground, buildings and trees, so they are all taken."
            : !survey.HasGround ? "The points have classes, but none of them is ground." : "";
        ClassNote.Visibility = ClassNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var surface = survey.HasGround ? start.Surface : TerrainSurface.Everything;
        (surface switch
        {
            TerrainSurface.GroundOnly => GroundRadio,
            TerrainSurface.GroundAndBuildings => BuildingsRadio,
            _ => EverythingRadio
        }).IsChecked = true;

        var (across, along) = start.Crop ?? Whole(start.Width);
        ShapeCheck.IsChecked = start.Crop is null;
        WidthBox.Text = Format(across);
        DepthBox.Text = Format(along);

        SeparateCheck.IsEnabled = survey.Kinds.Count > 1;
        SeparateCheck.IsChecked = start.Separate && SeparateCheck.IsEnabled;
        if (survey.Kinds.Count > 1)
        {
            ClassNote.Text = $"In this survey: {string.Join(", ", survey.Kinds.Select(k => TerrainWords.Of(k).Name.ToLowerInvariant()))}.";
            ClassNote.Visibility = Visibility.Visible;
        }

        var size = plate ?? (200f, 200f);
        var tile = start.Tile ?? (MathF.Max(50, size.Item1 - 10), MathF.Max(50, size.Item2 - 10));
        TileCheck.IsChecked = start.Tile is not null;
        TileWidthBox.Text = Format(tile.Across);
        TileDepthBox.Text = Format(tile.Along);
        KeysCheck.IsChecked = start.Keys;
        DetailBox.Text = start.Detail.ToString(CultureInfo.CurrentCulture);
        ExaggerationBox.Text = Format(start.Exaggeration);
        BaseBox.Text = Format(start.Base);

        ready = true;
        Summarise();
    }

    /// <summary>Null until the user confirms.</summary>
    public TerrainOptions? Result { get; private set; }

    /// <summary>The survey's own shape with its longer side this long.</summary>
    private (float Across, float Along) Whole(float longer)
    {
        double most = Math.Max(survey.Bounds.Across, survey.Bounds.Along);
        return ((float)(longer * survey.Bounds.Across / most), (float)(longer * survey.Bounds.Along / most));
    }

    /// <summary>With the shape kept, the box not being typed in made to go with the one that is.</summary>
    private void FollowShape()
    {
        if (ShapeCheck.IsChecked != true || Read(depthLeads ? DepthBox : WidthBox) is not { } led || led <= 0) return;
        double ratio = survey.Bounds.Along / survey.Bounds.Across;
        ready = false;
        if (depthLeads) WidthBox.Text = Format((float)(led / ratio));
        else DepthBox.Text = Format((float)(led * ratio));
        ready = true;
    }

    private static string Format(float value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private static float? Read(TextBox box) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v) && float.IsFinite(v) ? v : null;

    /// <summary>The options as typed, or null with what is wrong.</summary>
    private TerrainOptions? Typed(out string problem)
    {
        problem = "";
        bool whole = ShapeCheck.IsChecked == true, tiled = TileCheck.IsChecked == true;
        float? across = Read(WidthBox), along = Read(DepthBox), tileAcross = Read(TileWidthBox), tileAlong = Read(TileDepthBox);
        float? width = across is { } p && along is { } q && (whole || MathF.Min(p, q) >= TerrainOptions.MinWidth) ? MathF.Max(p, q) : null;
        float? detail = Read(DetailBox), exaggeration = Read(ExaggerationBox), floor = Read(BaseBox);

        if (width is not { } w || w < TerrainOptions.MinWidth || w > TerrainOptions.MaxWidth)
            problem = $"Give a width and a depth from {TerrainOptions.MinWidth:0} to {TerrainOptions.MaxWidth:0} mm.";
        else if (detail is not { } d || d < TerrainOptions.MinDetail || d > TerrainOptions.MaxDetail)
            problem = $"Give a detail from {TerrainOptions.MinDetail} to {TerrainOptions.MaxDetail} samples.";
        else if (exaggeration is not { } e || e < TerrainOptions.MinExaggeration || e > TerrainOptions.MaxExaggeration)
            problem = $"Give a height scale from {TerrainOptions.MinExaggeration:0.#} to {TerrainOptions.MaxExaggeration:0}.";
        else if (floor is not { } f || f < TerrainOptions.MinBase || f > TerrainOptions.MaxBase)
            problem = $"Give a base from {TerrainOptions.MinBase:0.#} to {TerrainOptions.MaxBase:0} mm.";
        else if (tiled && (tileAcross is not > 0 || tileAlong is not > 0))
            problem = "Say how large a tile may be.";
        else
        {
            var typed = new TerrainOptions
            {
                Width = w,
                Crop = whole ? null : (across!.Value, along!.Value),
                Separate = SeparateCheck.IsChecked == true,
                Tile = tiled ? (tileAcross!.Value, tileAlong!.Value) : null,
                Keys = tiled && KeysCheck.IsChecked == true,
                KeyClearance = clearance,
                Detail = (int)MathF.Round(d),
                Exaggeration = e,
                Base = f,
                Surface = GroundRadio.IsChecked == true ? TerrainSurface.GroundOnly
                        : BuildingsRadio.IsChecked == true ? TerrainSurface.GroundAndBuildings
                        : TerrainSurface.Everything
            };

            var (columns, rows, _) = Terrain.Shape(survey.Bounds, typed);
            problem = TerrainParts.Problem(columns, rows, typed) ?? "";
            if (problem.Length == 0) return typed;
        }

        return null;
    }

    private void OnTyped(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        FollowShape();
        Summarise();
    }

    private void OnTextTyped(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        if (sender == WidthBox || sender == DepthBox)
        {
            depthLeads = sender == DepthBox;
            FollowShape();
        }

        Summarise();
    }

    private void Summarise()
    {
        TileWidthBox.IsEnabled = TileDepthBox.IsEnabled = KeysCheck.IsEnabled = TileCheck.IsChecked == true;
        if (Typed(out string problem) is not { } o)
        {
            SummaryText.Text = problem;
            return;
        }

        var b = Terrain.Frame(survey.Bounds, o);
        var (columns, rows, _) = Terrain.Shape(survey.Bounds, o);
        double longer = Math.Max(b.Across, b.Along);
        double mmPerMetre = o.Width / longer;
        double height = o.Base + (survey.HighestZ - survey.LowestZ) * mmPerMetre * o.Exaggeration;
        double across = o.Width * b.Across / longer, along = o.Width * b.Along / longer;
        long triangles = Terrain.Triangles(columns, rows);

        SummaryText.Text = $"{across:0.#} x {along:0.#} mm, up to about {height:0.#} mm high - 1 : {longer * 1000 / o.Width:N0} across. "
                         + $"A sample every {longer / (o.Detail - 1):0.##} m, {triangles:N0} triangles."
                         + (triangles > 1_000_000 ? " That many will make booleans on it slow." : "");

        if (o.Crop is not null)
            SummaryText.Text += $" Cropped to {b.Across:N0} x {b.Along:N0} m round the middle of the survey.";

        if (o.Tile is null) return;
        var (wide, deep, tileAcross, tileAlong) = TerrainParts.Tiles(columns, rows, o);
        SummaryText.Text += wide * deep == 1 ? " It fits on one tile."
            : $" {wide} x {deep} tiles, the largest {tileAcross:0.#} x {tileAlong:0.#} mm, each on a plate of its own{(o.Keys ? ", and one more for the keys" : "")}.";
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (Typed(out _) is not { } options)
        {
            Summarise();
            return;
        }

        Result = options;
        DialogResult = true;
    }
}
