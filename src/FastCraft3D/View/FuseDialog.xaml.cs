using System.Windows;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>
/// Asks how finely to fuse. As Rebuild's panel does, it works in voxels across the parts, which
/// is what the time goes by, and says the millimetres, which is what says whether a detail stays.
/// </summary>
public partial class FuseDialog : Window
{
    private readonly float longestSideMm;
    private readonly float surfaceAreaMm2;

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

    private void OnResolutionChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsInitialized) Describe();
    }

    private void Describe()
    {
        if (SummaryText is null || ResolutionText is null) return;

        float voxel = longestSideMm / Resolution;
        ResolutionText.Text = $"{Resolution} across";
        SummaryText.Text = $"Detail of {voxel:0.###} mm: anything thinner than that is lost, and edges round by about as much. "
                         + $"About {VoxelRebuild.EstimateTriangles(surfaceAreaMm2, voxel):N0} triangles.";
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        last = Resolution;
        Result = Resolution;
        DialogResult = true;
    }
}
