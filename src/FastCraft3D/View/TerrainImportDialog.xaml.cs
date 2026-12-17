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
    private bool ready;

    public TerrainImportDialog(LasSurvey survey, TerrainOptions start)
    {
        this.survey = survey;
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

        WidthBox.Text = Format(start.Width);
        DetailBox.Text = start.Detail.ToString(CultureInfo.CurrentCulture);
        ExaggerationBox.Text = Format(start.Exaggeration);
        BaseBox.Text = Format(start.Base);

        ready = true;
        Summarise();
    }

    /// <summary>Null until the user confirms.</summary>
    public TerrainOptions? Result { get; private set; }

    private static string Format(float value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private static float? Read(TextBox box) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v) && float.IsFinite(v) ? v : null;

    /// <summary>The options as typed, or null with what is wrong.</summary>
    private TerrainOptions? Typed(out string problem)
    {
        problem = "";
        float? width = Read(WidthBox), detail = Read(DetailBox), exaggeration = Read(ExaggerationBox), floor = Read(BaseBox);

        if (width is not { } w || w < TerrainOptions.MinWidth || w > TerrainOptions.MaxWidth)
            problem = $"Give a width from {TerrainOptions.MinWidth:0} to {TerrainOptions.MaxWidth:0} mm.";
        else if (detail is not { } d || d < TerrainOptions.MinDetail || d > TerrainOptions.MaxDetail)
            problem = $"Give a detail from {TerrainOptions.MinDetail} to {TerrainOptions.MaxDetail} samples.";
        else if (exaggeration is not { } e || e < TerrainOptions.MinExaggeration || e > TerrainOptions.MaxExaggeration)
            problem = $"Give a height scale from {TerrainOptions.MinExaggeration:0.#} to {TerrainOptions.MaxExaggeration:0}.";
        else if (floor is not { } f || f < TerrainOptions.MinBase || f > TerrainOptions.MaxBase)
            problem = $"Give a base from {TerrainOptions.MinBase:0.#} to {TerrainOptions.MaxBase:0} mm.";
        else
            return new TerrainOptions
            {
                Width = w,
                Detail = (int)MathF.Round(d),
                Exaggeration = e,
                Base = f,
                Surface = GroundRadio.IsChecked == true ? TerrainSurface.GroundOnly
                        : BuildingsRadio.IsChecked == true ? TerrainSurface.GroundAndBuildings
                        : TerrainSurface.Everything
            };

        return null;
    }

    private void OnTyped(object sender, RoutedEventArgs e)
    {
        if (ready) Summarise();
    }

    private void OnTextTyped(object sender, TextChangedEventArgs e)
    {
        if (ready) Summarise();
    }

    private void Summarise()
    {
        if (Typed(out string problem) is not { } o)
        {
            SummaryText.Text = problem;
            return;
        }

        var b = survey.Bounds;
        var (columns, rows, _) = Terrain.Shape(b, o);
        double longer = Math.Max(b.Across, b.Along);
        double mmPerMetre = o.Width / longer;
        double height = o.Base + (survey.HighestZ - survey.LowestZ) * mmPerMetre * o.Exaggeration;
        double across = o.Width * b.Across / longer, along = o.Width * b.Along / longer;
        long triangles = Terrain.Triangles(columns, rows);

        SummaryText.Text = $"{across:0.#} x {along:0.#} mm, up to about {height:0.#} mm high - 1 : {longer * 1000 / o.Width:N0} across. "
                         + $"A sample every {longer / (o.Detail - 1):0.##} m, {triangles:N0} triangles."
                         + (triangles > 1_000_000 ? " That many will make booleans on it slow." : "");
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
