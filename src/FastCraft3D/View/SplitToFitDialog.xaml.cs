using System.Numerics;
using System.Windows;
using System.Windows.Threading;
using FastCraft3D.Geometry;

namespace FastCraft3D.View;

/// <summary>
/// Asks how large a piece may be, and shows where the part would be cut as the numbers change. Only the
/// cuts: making the pieces and their pins is for when they are wanted, as it takes a while on a scan.
/// </summary>
public partial class SplitToFitDialog : ToolPanel
{
    private readonly Mesh world;
    private readonly Action<FitPlan?> preview;
    private readonly DispatcherTimer settle;
    private readonly bool ready;

    /// <param name="preview">Shows the cuts, or takes them away when given null.</param>
    public SplitToFitDialog(string name, Mesh world, FitPieces start, Action<FitPlan?> preview)
    {
        InitializeComponent();
        this.world = world;
        this.preview = preview;

        var size = world.ComputeBounds().Size;
        SubjectText.Text = $"{name}, {Say(size.X)} x {Say(size.Y)} x {Say(size.Z)}, cut into pieces that fit the printer.";
        WidthBox.Put(start.Largest.X);
        DepthBox.Put(start.Largest.Y);
        HeightBox.Put(start.Largest.Z);
        PinsCheck.IsChecked = start.Pins;
        DiameterBox.Put(start.Diameter);
        ReachBox.Put(start.Depth);
        ClearanceBox.Put(start.Clearance);
        ready = true;

        settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        settle.Tick += (_, _) => { settle.Stop(); Show(); };
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Show));
        Closed += (_, _) =>
        {
            settle.Stop();
            preview(null);
        };
    }

    private static string Say(float mm) => $"{mm:0.#} mm";

    /// <summary>Null when the panel was cancelled.</summary>
    public FitPieces? Result { get; private set; }

    /// <summary>The cuts last shown.</summary>
    public FitPlan? Plan { get; private set; }

    private FitPieces? Options(out string problem)
    {
        problem = "Type a size in each box.";
        if (!WidthBox.TryRead(out float width) || !DepthBox.TryRead(out float depth) || !HeightBox.TryRead(out float height)) return null;
        if (MathF.Min(width, MathF.Min(depth, height)) < FitPieces.Least)
        {
            problem = $"A piece has to be {Say(FitPieces.Least)} at least each way.";
            return null;
        }

        var options = new FitPieces(new Vector3(width, depth, height), PinsCheck.IsChecked == true);
        if (!options.Pins) return options;

        if (!DiameterBox.TryRead(out float diameter) || !ReachBox.TryRead(out float reach) || !ClearanceBox.TryRead(out float clearance)) return null;
        if (diameter is < 1 or > 50 || reach is < 1 or > 100 || clearance is < 0 or > 2)
        {
            problem = "A pin is from 1 to 50 mm thick and goes 1 to 100 mm into each piece, with up to 2 mm round it.";
            return null;
        }

        return options with { Diameter = diameter, Depth = reach, Clearance = clearance };
    }

    private void Show()
    {
        PinSizes.IsEnabled = PinsCheck.IsChecked == true;
        Plan = null;
        AcceptButton.IsEnabled = false;
        if (Options(out string problem) is not { } options)
        {
            SummaryText.Text = problem;
            preview(null);
            return;
        }

        if (SplitToFit.Plan(world, options) is not { } plan)
        {
            SummaryText.Text = "It fits in one piece of that size, so there is nothing to split.";
            preview(null);
            return;
        }

        if (plan.Pieces > FitPieces.MostPieces)
        {
            SummaryText.Text = $"That would be {plan.Pieces} pieces, and {FitPieces.MostPieces} is the most.";
            preview(null);
            return;
        }

        static float Most(float[] cuts) => cuts.Zip(cuts.Skip(1), (a, b) => b - a).Max();
        SummaryText.Text = $"At most {plan.Pieces} pieces, {plan.Count.X} x {plan.Count.Y} x {plan.Count.Z}, the largest "
            + $"{Say(Most(plan.X))} x {Say(Most(plan.Y))} x {Say(Most(plan.Z))}."
            + (plan.Turned ? " They print turned a quarter, which takes fewer." : "")
            + " Each piece is stood on a plate, ready to print; Reassemble puts them back together.";
        Plan = plan;
        AcceptButton.IsEnabled = true;
        preview(plan);
    }

    private void OnChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!ready) return;
        settle.Stop();
        settle.Start();
    }

    private void OnPinsClicked(object sender, RoutedEventArgs e) => Show();

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        // What was typed last, not the preview from before it.
        settle.Stop();
        Show();
        if (Plan is null || Options(out _) is not { } options) return;

        Result = options;
        DialogResult = true;
    }
}
