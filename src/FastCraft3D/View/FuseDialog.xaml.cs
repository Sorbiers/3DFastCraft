using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>
/// Asks how finely to fuse. As Rebuild's panel does, it works in voxels across the parts, which
/// is what the time goes by, and says the millimetres, which is what says whether a detail stays.
/// A panel rather than a window so that the browser and MCP can read and fill it, as they do Rebuild's.
/// </summary>
public partial class FuseDialog : ToolPanel
{
    private readonly float longestSideMm;
    private readonly float surfaceAreaMm2;
    private bool updating;

    /// <summary>Remembered for the session: the same parts fused again want the same detail.</summary>
    private static int last = WindingMerge.DefaultResolution;

    public FuseDialog(IReadOnlyList<SceneObject> objects)
    {
        InitializeComponent();

        var worlds = objects.Select(o => o.ToWorldMesh()).ToList();
        var box = worlds.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
        longestSideMm = Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z));
        surfaceAreaMm2 = worlds.Sum(m => m.ComputeSurfaceArea());

        SubjectText.Text = objects.Count == 1
            ? $"Fusing {objects[0].Name}, {longestSideMm:0.#} mm at its longest."
            : $"Fusing {objects.Count} objects, {longestSideMm:0.#} mm at their longest together.";

        ResolutionSlider.Minimum = WindingMerge.MinimumResolution;
        ResolutionSlider.Maximum = WindingMerge.MaximumResolution;
        ResolutionSlider.Value = last;
        Describe();
    }

    /// <summary>Voxels along the longest side; null until the user confirms.</summary>
    public int? Result { get; private set; }

    private int Resolution => (int)Math.Round(ResolutionSlider.Value);

    private void OnResolutionDragged(object sender, RoutedPropertyChangedEventArgs<double> e) => Describe();

    private void OnResolutionTyped(object sender, TextChangedEventArgs e)
    {
        if (updating || !int.TryParse(ResolutionBox.Text, out int wanted)) return;
        ResolutionSlider.Value = Math.Clamp(wanted, WindingMerge.MinimumResolution, WindingMerge.MaximumResolution);
    }

    private void Describe()
    {
        if (SummaryText is null || ResolutionBox is null) return;

        float voxel = longestSideMm > 0 ? longestSideMm / Resolution : 0;
        SummaryText.Text = $"Detail of {voxel:0.###} mm: anything thinner than that is lost, and edges round by about as much. "
                         + $"About {VoxelRebuild.EstimateTriangles(surfaceAreaMm2, voxel):N0} triangles.";

        updating = true;
        try { ResolutionBox.Text = Resolution.ToString(CultureInfo.CurrentCulture); }
        finally { updating = false; }
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        last = Resolution;
        Result = Resolution;
        DialogResult = true;
    }
}
