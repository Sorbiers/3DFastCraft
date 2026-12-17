using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>The settings of Make printable: the height to scale to, the base to cut flat, and the detail.</summary>
public partial class PrintableDialog : ToolPanel
{
    private readonly float heightNow, longestNow, areaNow;
    private bool updating;

    /// <summary>Remembered for the session: a second figure for the same set wants the same size.</summary>
    private static float lastHeight = 80f, lastBase = 1f;
    private static int lastResolution = WindingMerge.DefaultResolution;

    public PrintableDialog(IReadOnlyList<SceneObject> objects)
    {
        InitializeComponent();

        var worlds = objects.Select(o => o.ToWorldMesh()).ToList();
        var box = worlds.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
        heightNow = box.Size.Z;
        longestNow = Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z));
        areaNow = worlds.Sum(m => m.ComputeSurfaceArea());

        SubjectText.Text = (objects.Count == 1 ? objects[0].Name : $"{objects.Count} objects")
                           + $", {box.Size.X:0.#} × {box.Size.Y:0.#} × {box.Size.Z:0.#} mm now.";

        HeightBox.Text = lastHeight.ToString("0.##", CultureInfo.CurrentCulture);
        BaseBox.Text = lastBase.ToString("0.##", CultureInfo.CurrentCulture);
        ResolutionSlider.Minimum = WindingMerge.MinimumResolution;
        ResolutionSlider.Maximum = WindingMerge.MaximumResolution;
        ResolutionSlider.Value = lastResolution;
        Describe();
    }

    public float HeightMm { get; private set; }
    public float BaseMm { get; private set; }
    public int? Result { get; private set; }

    private int Resolution => (int)Math.Round(ResolutionSlider.Value);

    private float? Typed(TextBox box, float least) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v) && v >= least ? v : null;

    private void OnTyped(object sender, TextChangedEventArgs e) => Describe();
    private void OnResolutionDragged(object sender, RoutedPropertyChangedEventArgs<double> e) => Describe();

    private void OnResolutionTyped(object sender, TextChangedEventArgs e)
    {
        if (updating || !int.TryParse(ResolutionBox.Text, out int wanted)) return;
        ResolutionSlider.Value = Math.Clamp(wanted, WindingMerge.MinimumResolution, WindingMerge.MaximumResolution);
    }

    private void Describe()
    {
        if (SummaryText is null || HeightBox is null || BaseBox is null || ResolutionBox is null || AcceptButton is null) return;

        updating = true;
        try { ResolutionBox.Text = Resolution.ToString(CultureInfo.CurrentCulture); }
        finally { updating = false; }

        var height = Typed(HeightBox, 1f);
        var cut = Typed(BaseBox, 0f);
        AcceptButton.IsEnabled = false;
        if (heightNow <= 0)
        {
            SummaryText.Text = "The model is flat - there is no height to scale.";
            return;
        }
        if (height is not { } h || h > 2000)
        {
            SummaryText.Text = "Type a height from 1 to 2000 mm.";
            return;
        }
        if (cut is not { } c || c >= h * 0.5f)
        {
            SummaryText.Text = "Type how much to cut off the bottom - 0 for none, and less than half the height.";
            return;
        }

        float scale = h / heightNow;
        float voxel = longestNow * scale / Resolution;
        long triangles = VoxelRebuild.EstimateTriangles(areaNow * scale * scale, voxel);
        SummaryText.Text = $"Scaled ×{scale:0.###} to {h:0.#} mm tall, {(c > 0 ? $"{c:0.##} mm cut off the bottom" : "the bottom left as it is")}. "
                           + $"Detail of {voxel:0.###} mm: anything thinner is lost. About {triangles:N0} triangles.";
        AcceptButton.IsEnabled = true;
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (Typed(HeightBox, 1f) is not { } h || Typed(BaseBox, 0f) is not { } c) return;
        lastHeight = HeightMm = h;
        lastBase = BaseMm = c;
        lastResolution = Resolution;
        Result = Resolution;
        DialogResult = true;
    }
}
