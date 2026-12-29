using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>
/// What Rebuild does. Scratch and Printable work out what is inside and lay a new surface round it - see
/// <see cref="WindingMerge"/> - and were tools of their own, Fuse and Make printable, that nobody could tell from it.
/// </summary>
public enum RebuildMode { KeepShape, Scratch, Printable }

/// <summary>
/// Chooses how to rebuild a model's surface, and how finely.
///
/// The one number that matters is how big a voxel is, because that is the size of the smallest
/// feature that survives. The dialog works in voxels across the model - which is what governs
/// the cost - but says the millimetres, because that is what tells someone whether their
/// lettering is about to disappear.
/// </summary>
public partial class RebuildDialog : ToolPanel
{
    private readonly float longestSideMm, longestTogetherMm, heightNow;
    private readonly float surfaceAreaMm2;
    private readonly bool several;
    private bool updating;

    /// <param name="open">Which of the three it opens with; what was last used, when nothing asks for one.</param>
    /// <param name="asOne">Whether all of them are to come out as one; what was last used, likewise.</param>
    public RebuildDialog(IReadOnlyList<SceneObject> objects, RebuildMode? open = null, bool? asOne = null)
    {
        InitializeComponent();

        var worlds = objects.Select(o => o.ToWorldMesh()).ToList();
        var box = worlds.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
        longestSideMm = Longest(objects);
        longestTogetherMm = Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z));
        heightNow = box.Size.Z;
        several = objects.Count > 1;

        // The triangle count follows the area being covered, not the model's bulk.
        surfaceAreaMm2 = worlds.Sum(m => m.ComputeSurfaceArea());

        SubjectText.Text = objects.Count == 1
            ? $"Rebuilding {objects[0].Name}, {longestSideMm:0.#} mm at its longest."
            : $"Rebuilding {objects.Count} objects, up to {longestSideMm:0.#} mm at their longest.";

        ResolutionSlider.Minimum = WindingMerge.MinimumResolution;
        ResolutionSlider.Maximum = WindingMerge.MaximumResolution;
        ResolutionSlider.Value = lastResolution;

        MergeBox.IsChecked = merge;
        EvenBox.IsChecked = even;
        EvenSizeBox.Text = evenMm.ToString("0.##", CultureInfo.CurrentCulture);
        OnEvenChanged(this, new RoutedEventArgs());

        AsOneBox.IsChecked = asOne ?? lastAsOne;
        // The size it has, unless it is one that only a file in the wrong unit has: these come a metre tall or a millimetre.
        HeightBox.Text = (heightNow is >= 5f and <= 500f ? heightNow : 80f).ToString("0.##", CultureInfo.CurrentCulture);
        BaseBox.Text = lastBase.ToString("0.##", CultureInfo.CurrentCulture);

        ((open ?? last) switch { RebuildMode.Scratch => ScratchChoice, RebuildMode.Printable => PrintableChoice, _ => ShapeChoice }).IsChecked = true;
        OnModeChanged(this, new RoutedEventArgs());
    }

    /// <summary>
    /// Remembered for the session. Keeping the shape comes first, since it costs nothing; once
    /// someone has needed another, or merging, the same model will need it again.
    /// </summary>
    private static RebuildMode last;
    private static bool merge, even, lastAsOne;
    private static float evenMm = 2f, lastBase = 1f;
    private static int lastResolution = WindingMerge.DefaultResolution;

    /// <summary>What was chosen.</summary>
    public RebuildMode Mode { get; private set; }

    /// <summary>From scratch: whether everything selected comes out as one solid.</summary>
    public bool AsOne { get; private set; }

    /// <summary>Make printable: how tall, and how much is cut off the bottom.</summary>
    public float HeightMm { get; private set; }
    public float BaseMm { get; private set; }

    private RebuildMode Chosen => ScratchChoice.IsChecked == true ? RebuildMode.Scratch : PrintableChoice.IsChecked == true ? RebuildMode.Printable : RebuildMode.KeepShape;

    /// <summary>For keeping the shape: the size to cut the triangles to, or null to leave them as few as they come.</summary>
    public float? EvenEdgeMm { get; private set; }

    private float? TypedEvenMm =>
        float.TryParse(EvenSizeBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float mm) && mm >= 0.1f ? mm : null;

    private void OnEvenChanged(object sender, RoutedEventArgs e)
    {
        if (EvenText is null || EvenSizeBox is null) return;

        EvenSizeBox.IsEnabled = EvenBox.IsChecked == true;
        if (EvenBox.IsChecked != true)
        {
            EvenText.Text = "Off: as few triangles as the corners allow.";
            return;
        }

        if (TypedEvenMm is not { } mm)
        {
            EvenText.Text = "Type a size of 0.1 mm or more.";
            return;
        }

        long triangles = EvenTriangles.Estimate(surfaceAreaMm2, mm);
        EvenText.Text = (triangles > EvenTriangles.MostTriangles
                ? $"About {triangles:N0} triangles - too many; choose a larger size. "
                : $"About {triangles:N0} triangles, all close to {mm:0.##} mm. ")
            + "The shape does not change. For Twist, Bend or a texture; a printer gains nothing from it.";
    }

    /// <summary>For keeping the shape: how flat a face has to be to be filled as one.</summary>
    public float Tolerance { get; private set; } = OutlineRebuild.ToleranceMm;

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (ShapePanel is null || ScratchPanel is null || AcceptButton is null) return;

        var mode = Chosen;
        ShapePanel.Visibility = Shown(mode == RebuildMode.KeepShape);
        ScratchPanel.Visibility = Shown(mode != RebuildMode.KeepShape);
        PrintablePanel.Visibility = Shown(mode == RebuildMode.Printable);
        AsOneBox.Visibility = Shown(mode == RebuildMode.Scratch && several);
        AboutText.Text = mode == RebuildMode.Printable
            ? "For a model made by an AI or a scan: one closed solid whatever state its surface is in, with a flat base, stood on the plate."
            : "Works out what is inside the model and lays a new closed surface round it. It mends anything: holes, overlaps, faces through each other. Edges round off by about the detail below.";
        AcceptButton.Content = mode == RebuildMode.Printable ? "Make printable" : "Rebuild";
        Describe();
    }

    private static Visibility Shown(bool it) => it ? Visibility.Visible : Visibility.Collapsed;

    private void OnAsOneChanged(object sender, RoutedEventArgs e) => Describe();
    private void OnTyped(object sender, TextChangedEventArgs e) => Describe();

    private static float? Typed(TextBox box, float least) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v) && v >= least ? v : null;

    /// <summary>The chosen resolution, or null when the dialog was cancelled.</summary>
    public int? Result { get; private set; }

    private int Resolution => (int)Math.Round(ResolutionSlider.Value);

    private static float Longest(IReadOnlyList<SceneObject> objects)
    {
        float longest = 0;
        foreach (var o in objects)
        {
            var size = o.WorldBounds.Size;
            longest = Math.Max(longest, Math.Max(size.X, Math.Max(size.Y, size.Z)));
        }

        return longest;
    }

    private void Describe()
    {
        if (WarningText is null || ResolutionBox is null || AcceptButton is null) return;

        updating = true;
        try { ResolutionBox.Text = Resolution.ToString(CultureInfo.CurrentCulture); }
        finally { updating = false; }

        AcceptButton.IsEnabled = true;
        if (Chosen == RebuildMode.KeepShape) return;

        bool printable = Chosen == RebuildMode.Printable;
        float scale = 1f;
        string size = "";
        if (printable)
        {
            string? wrong = null;
            if (heightNow <= 0) wrong = "The model is flat - there is no height to scale.";
            else if (Typed(HeightBox, 1f) is not { } h || h > 2000) wrong = "Type a height from 1 to 2000 mm.";
            else if (Typed(BaseBox, 0f) is not { } c || c >= h * 0.5f) wrong = "Type how much to cut off the bottom - 0 for none, and less than half the height.";
            else if (MathF.Abs(h - heightNow) >= 0.01f)
            {
                scale = h / heightNow;
                size = $"Scaled ×{scale:0.###} to {h:0.#} mm tall." + Environment.NewLine;
            }
            else size = "The size stays as it is." + Environment.NewLine;

            if (wrong is not null)
            {
                WarningText.Text = wrong;
                AcceptButton.IsEnabled = false;
                return;
            }
        }

        float across = printable || several && AsOneBox.IsChecked == true ? longestTogetherMm : longestSideMm;
        float voxel = across > 0 ? across * scale / Resolution : 0;

        long triangles = VoxelRebuild.EstimateTriangles(surfaceAreaMm2 * scale * scale, voxel);

        string detail = voxel > 1f
            ? $"Detail finer than {voxel:0.##} mm goes - that is coarse, and lettering or engraving "
              + "will go with it."
            : voxel > 0.3f
                ? $"Detail finer than {voxel:0.##} mm goes. Fine enough for shapes, not for engraving."
                : $"Detail finer than {voxel:0.##} mm goes, so most of it survives.";

        // The count is the part worth reading. It quadruples every time the detail doubles, and a
        // plain cube at the finest setting is a third of a million triangles.
        string cost = triangles > 400_000
            ? $"About {triangles:N0} triangles - very heavy, and slow to work with afterwards."
            : triangles > 120_000
                ? $"About {triangles:N0} triangles - heavy."
                : $"About {triangles:N0} triangles.";

        WarningText.Text = size + detail + Environment.NewLine + cost;
    }

    private void OnResolutionDragged(object sender, RoutedPropertyChangedEventArgs<double> e) => Describe();

    private void OnResolutionTyped(object sender, TextChangedEventArgs e)
    {
        if (updating) return;
        if (!int.TryParse(ResolutionBox.Text, out int wanted)) return;

        ResolutionSlider.Value = Math.Clamp(
            wanted, WindingMerge.MinimumResolution, WindingMerge.MaximumResolution);
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        Mode = last = Chosen;
        if (Mode == RebuildMode.Printable)
        {
            if (Typed(HeightBox, 1f) is not { } h || Typed(BaseBox, 0f) is not { } c) return;
            // What was typed is rounded; the size it had is kept to the last digit.
            HeightMm = MathF.Abs(h - heightNow) < 0.01f ? heightNow : h;
            BaseMm = lastBase = c;
        }
        AsOne = Mode == RebuildMode.Scratch && several && AsOneBox.IsChecked == true;
        if (Mode == RebuildMode.Scratch && several) lastAsOne = AsOne;
        if (Mode != RebuildMode.KeepShape) lastResolution = Resolution;

        merge = MergeBox.IsChecked == true;
        even = EvenBox.IsChecked == true;
        if (TypedEvenMm is { } typed) evenMm = typed;
        EvenEdgeMm = even && Mode == RebuildMode.KeepShape ? evenMm : null;
        Tolerance = merge ? OutlineRebuild.MergeToleranceMm : OutlineRebuild.ToleranceMm;
        Result = Resolution;
        DialogResult = true;
    }
}
