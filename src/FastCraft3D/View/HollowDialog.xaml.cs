using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <param name="WallMm">How thick to leave the wall.</param>
/// <param name="Resolution">Voxels along the model's longest side.</param>
/// <param name="Open">A side to leave open, so the cavity reaches daylight.</param>
/// <param name="Method">How the shell is made.</param>
public readonly record struct HollowSettings(float WallMm, int Resolution, OpenSide Open, HollowMethod Method);

/// <summary>
/// Asks how thick a wall to leave.
///
/// Two numbers, and they are not independent: the wall is measured on a grid, so a wall much
/// finer than a couple of voxels cannot be held accurately. The dialog says so rather than
/// letting someone ask for a 0.5 mm wall at a resolution that can only place it to the nearest
/// millimetre.
/// </summary>
public partial class HollowDialog : ToolPanel
{
    private readonly float longestSideMm;
    private readonly float thinnestMm;
    private readonly float surfaceAreaMm2;
    private bool updating;

    /// <summary>
    /// Classic's panel: the wall alone, as 3D Builder asked for, with the outside kept, nothing left
    /// open, and the detail set from the wall - fine enough that the wall is at least two voxels -
    /// since there is no slider to raise it.
    /// </summary>
    private readonly bool simple;

    public HollowDialog(IReadOnlyList<SceneObject> objects, bool simple = false)
    {
        InitializeComponent();
        this.simple = simple;
        if (simple)
        {
            MethodRow.Visibility = Visibility.Collapsed;
            DetailRow.Visibility = Visibility.Collapsed;
            DetailSlider.Visibility = Visibility.Collapsed;
            OpenRow.Visibility = Visibility.Collapsed;
        }

        longestSideMm = objects.Max(o => Longest(o));
        thinnestMm = objects.Min(o => Thinnest(o));
        surfaceAreaMm2 = objects.Sum(o => o.ToWorldMesh().ComputeSurfaceArea());

        SubjectText.Text = objects.Count == 1
            ? $"Hollowing {objects[0].Name}, {thinnestMm:0.#} mm across at its thinnest."
            : $"Hollowing {objects.Count} objects, the thinnest {thinnestMm:0.#} mm across.";

        WallSlider.Value = Math.Clamp(thinnestMm / 8f, 1.2f, 4f);
        DetailSlider.Value = VoxelRebuild.DefaultResolution;

        Describe();
    }

    /// <summary>The chosen settings, or null when the dialog was cancelled.</summary>
    public HollowSettings? Result { get; private set; }

    private float Wall => (float)WallSlider.Value;
    private int Resolution => (int)Math.Round(DetailSlider.Value);
    private HollowMethod Method => (HollowMethod)Math.Max(MethodBox.SelectedIndex, 0);

    private static float Longest(SceneObject o)
    {
        var s = o.WorldBounds.Size;
        return Math.Max(s.X, Math.Max(s.Y, s.Z));
    }

    private static float Thinnest(SceneObject o)
    {
        var s = o.WorldBounds.Size;
        return Math.Min(s.X, Math.Min(s.Y, s.Z));
    }

    private void Describe()
    {
        if (!IsInitialized) return;

        // Changing the slider calls back here, and with the same value the second time, so this settles.
        if (simple && longestSideMm > 0)
            DetailSlider.Value = Math.Clamp(Math.Ceiling(longestSideMm * 2 / Wall / 10) * 10,
                VoxelRebuild.DefaultResolution, DetailSlider.Maximum);

        float voxel = longestSideMm > 0 ? longestSideMm / Resolution : 0;

        // Shrink has no grid, so the detail means nothing to it.
        bool gridded = Method != HollowMethod.Shrink;
        DetailSlider.IsEnabled = gridded;
        DetailLabel.Opacity = DetailText.Opacity = gridded ? 1 : 0.45;

        DetailText.Text = voxel > 0 ? $"{Resolution} voxels, {voxel:0.###} mm each" : $"{Resolution}";

        // A wall the part has no room for, and a wall the grid cannot measure, are the two ways
        // this goes wrong; both are worth saying before rather than after.
        string warning =
            Wall * 2 >= thinnestMm
                ? $"A {Wall:0.#} mm wall on both sides leaves nothing in a part {thinnestMm:0.#} mm "
                  + "thick - it will come back solid."
                : gridded && voxel > 0 && Wall < voxel * 2
                    ? $"A {Wall:0.#} mm wall is thinner than two voxels at this detail, so it will "
                      + (simple ? "come out uneven. Thicken the wall." : "come out uneven. Raise the detail or thicken the wall.")
                    : Wall < 1f
                        ? $"{Wall:0.#} mm is a thin wall - fine on resin, fragile on FDM."
                        : Method switch
                        {
                            HollowMethod.Shrink => "Shrink is exact on both surfaces, but a feature thinner than "
                                                   + "two walls folds the offset - such a part is left as it was.",
                            HollowMethod.KeepOutside => $"The outside stays as it is; the cavity adds about "
                                                        + $"{VoxelRebuild.EstimateTriangles(surfaceAreaMm2, voxel):N0} triangles.",
                            _ => $"About {VoxelRebuild.EstimateTriangles(surfaceAreaMm2, voxel) * 2:N0} "
                                 + "triangles - the outside and the cavity both."
                        };

        WarningText.Text = warning + Environment.NewLine + Environment.NewLine
                           + "The cavity is sealed. A resin print needs a drain hole, which a "
                           + "cylinder and Subtract will cut.";

        updating = true;
        try { WallBox.Put(Wall); }
        finally { updating = false; }
    }

    private void OnWallDragged(object sender, RoutedPropertyChangedEventArgs<double> e) => Describe();

    private void OnMethodChanged(object sender, SelectionChangedEventArgs e) => Describe();

    private void OnWallTyped(object sender, TextChangedEventArgs e)
    {
        if (updating) return;
        if (!WallBox.TryRead(out float typed)) return;

        WallSlider.Value = Math.Clamp(typed, WallSlider.Minimum, WallSlider.Maximum);
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        Result = new HollowSettings(Wall, Resolution, (OpenSide)Math.Max(OpenBox.SelectedIndex, 0), Method);
        DialogResult = true;
    }
}
