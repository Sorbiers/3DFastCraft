using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;

namespace FastCraft3D.View;

/// <summary>What Melt was asked for.</summary>
/// <param name="Joins">Whether there are parts to flow into each other.</param>
/// <param name="Softens">Whether the shape is softened all over.</param>
/// <param name="Detail">0 to 2, coarse to fine.</param>
public readonly record struct MeltSettings(float AmountMm, bool Joins, bool Softens, int Detail);

/// <summary>What came of it: the mesh, or why there is none.</summary>
/// <param name="Kept">How much of the material is left, 1 being all of it.</param>
public readonly record struct MeltOutcome(Mesh? Mesh, string? Refusal = null, float ApartMm = 0f, float Kept = 1f, int Pieces = 1, bool CameApart = false);

/// <summary>
/// Melts one shape all over or several where they meet, and shows it as the amount is set.
///
/// The preview is worked out beside the window and not in it: a coarse one takes a tenth of a second for most parts and
/// longer for a scan, and a slider that waits for it sticks. It is begun once the amount has been left alone a moment, not
/// at every step of a drag, and what was begun for an earlier one is given up. While it is on its way a bar says so: what
/// was on the plate until then was not to be told from the result.
/// </summary>
public partial class MeltDialog : ToolPanel
{
    /// <summary>The most grid a preview has: more for a large shape, whose detail would be lost on less. The full one has several times that.</summary>
    private long PreviewNodes => least > 0.5f ? 4_000_000 : 1_500_000;

    /// <summary>
    /// With more triangles than this there is no preview: it would be most of a minute behind the slider. Parts that
    /// flow into each other are each measured to the last triangle, and come to that sooner.
    /// </summary>
    private const int MostToShow = 1_000_000, MostToJoinAndShow = 150_000;

    /// <summary>How long the amount is left alone before it is shown.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(300);

    private readonly List<Mesh> worlds;
    private readonly MeasureUnit unit;
    private readonly Action<Mesh?> preview;
    private readonly bool several;
    private readonly int triangles;
    private readonly Bounds box;
    private readonly float least, most;
    private readonly DispatcherTimer soon;
    private readonly Lazy<Melt.Softener> softener;
    private CancellationTokenSource? working;
    private Task last = Task.CompletedTask;
    private bool updating, closed;

    private static int lastDetail = 1;
    private static bool lastAll, lastPreview = true;

    /// <param name="preview">Shown a mesh as it would come out, in the world; null to put back what was there.</param>
    public MeltDialog(IReadOnlyList<SceneObject> objects, MeasureUnit unit, Action<Mesh?> preview)
    {
        InitializeComponent();
        this.unit = unit;
        this.preview = preview;

        worlds = objects.Select(o => o.ToWorldMesh()).ToList();
        several = worlds.Count > 1;
        triangles = worlds.Sum(m => m.TriangleCount);
        box = worlds.Aggregate(Bounds.Empty, (b, m) => b.Union(m.ComputeBounds()));
        softener = new(() => new Melt.Softener(worlds));
        soon = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = Rest };
        soon.Tick += (_, _) => { soon.Stop(); Preview(); };

        SubjectText.Text = several ? $"Melting {objects.Count} objects." : $"Melting {objects[0].Name}, {triangles:N0} triangles.";
        AboutText.Text = several
            ? "The parts become one and flow into each other where they meet, as if clay were pressed into the corner."
            : "Every edge and corner gets rounder and a rough surface gets even. Flat faces stay flat.";
        UnitText.Text = unit.Label;
        AllBox.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
        AllBox.IsChecked = several && lastAll;
        new[] { CoarseChoice, MediumChoice, FineChoice }[lastDetail].IsChecked = true;
        PreviewBox.IsEnabled = CanShow;
        PreviewBox.IsChecked = CanShow && lastPreview;

        float start = several ? Melt.Suggested(worlds) : Melt.SuggestedAmount(box, triangles);
        least = Melt.LeastAmount(box);
        var size = box.Size;
        most = Math.Clamp(MathF.Min(size.X, MathF.Min(size.Y, size.Z)) / 2f, start * 2f, Melt.LargestWidth);
        AmountSlider.Minimum = several ? Melt.SmallestWidth : least;
        AmountSlider.Maximum = most;
        AmountSlider.Value = start;
        AmountBox.Text = unit.From(start).ToString("0.##", CultureInfo.CurrentCulture);
        Changed();
    }

    /// <summary>Null until the user confirms.</summary>
    public MeltSettings? Result { get; private set; }

    private bool CanShow => triangles <= (several ? MostToJoinAndShow : MostToShow);

    private bool Softens => !several || AllBox.IsChecked == true;

    private float Smallest => Softens ? MathF.Max(least, several ? Melt.SmallestWidth : 0f) : Melt.SmallestWidth;

    private float? Typed =>
        float.TryParse(AmountBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v)
        && unit.To(v) + 1e-4f is var mm && mm >= Smallest && mm <= Melt.LargestWidth + 1e-3f ? unit.To(v) : null;

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        if (updating || AmountSlider is null) return;
        updating = true;
        if (Typed is { } mm) AmountSlider.Value = mm;
        updating = false;
        Changed();
    }

    private void OnDragged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating || AmountBox is null) return;
        updating = true;
        // In steps that are read at a glance, finer where the amount is small.
        double step = e.NewValue < 2 ? 0.05 : e.NewValue < 10 ? 0.1 : 0.5;
        AmountBox.Text = unit.From((float)(Math.Round(e.NewValue / step) * step)).ToString("0.##", CultureInfo.CurrentCulture);
        updating = false;
        Changed();
    }

    private void OnChanged(object sender, RoutedEventArgs e) => Changed();

    private void Changed()
    {
        if (soon is null || AcceptButton is null || SummaryText is null) return;

        working?.Cancel();
        AcceptButton.IsEnabled = Typed is not null;
        if (Typed is null)
        {
            soon.Stop();
            SummaryText.Text = $"Type an amount from {unit.From(Smallest):0.##} to {unit.From(Melt.LargestWidth):0.##} {unit.Label}."
                               + (Softens && least > 0.4f ? " A shape this large cannot be worked out any finer." : "");
            Working(false);
            preview(null);
            return;
        }

        soon.Stop();
        if (PreviewBox.IsChecked != true)
        {
            Working(false);
            preview(null);
            SummaryText.Text = CanShow ? "Preview is off - press Melt to see the result."
                : $"No preview for more than {(several ? MostToJoinAndShow : MostToShow):N0} triangles - press Melt to see the result.";
            return;
        }
        Working(true);
        soon.Start();
    }

    private void Preview()
    {
        if (closed || Typed is not { } mm || PreviewBox.IsChecked != true) return;

        var token = (working = new CancellationTokenSource()).Token;
        var asked = new MeltSettings(mm, several, Softens, 0);

        // One after another: the one given up may still be at something that cannot be stopped.
        last = last.ContinueWith(_ =>
        {
            if (token.IsCancellationRequested) return;
            MeltOutcome made;
            var told = new Told(p => Dispatcher.BeginInvoke(() => { if (!closed && !token.IsCancellationRequested) SummaryText.Text = $"Building the preview: {p.Stage}"; }));
            try { made = Work(worlds, asked, several ? null : softener, PreviewNodes, token, told); }
            catch (Exception ex) { made = new(null, ex.Message); }
            if (!token.IsCancellationRequested) Dispatcher.BeginInvoke(() => Show(made, token));
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Show(MeltOutcome made, CancellationToken token)
    {
        if (closed || token.IsCancellationRequested) return;
        Working(false);
        preview(made.Mesh);
        SummaryText.Text = Outcome(made, unit, box);
    }

    /// <summary>That a preview is on its way. The words stay after it, until what came of it is told.</summary>
    private void Working(bool on)
    {
        WorkingBar.IsIndeterminate = on;
        WorkingBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) SummaryText.Text = "Building the preview...";
    }

    /// <summary>Straight on: Progress would post to a context there may not be.</summary>
    private sealed class Told(Action<WorkProgress> told) : IProgress<WorkProgress>
    {
        private string last = "";

        public void Report(WorkProgress p)
        {
            if (string.IsNullOrEmpty(p.Stage) || p.Stage == last) return;
            last = p.Stage;
            told(p);
        }
    }

    /// <summary>What came of it, in a line or two.</summary>
    private static string Outcome(MeltOutcome made, MeasureUnit unit, Bounds was)
    {
        if (made.Mesh is not { } mesh) return Refused(made, unit);

        var now = mesh.ComputeBounds().Size;
        string L(float mm) => unit.From(mm).ToString("0.##");
        string said = $"Size {L(now.X)} × {L(now.Y)} × {L(now.Z)} {unit.Label}, was {L(was.Size.X)} × {L(was.Size.Y)} × {L(was.Size.Z)}.";
        if (made.CameApart) said += Environment.NewLine + $"It comes apart into {made.Pieces} pieces - try less.";
        else if (made.Kept < 0.85f) said += Environment.NewLine + $"{(1f - made.Kept) * 100f:0}% of the material goes: thin walls get thinner. Try less.";
        return said;
    }

    /// <summary>Why there is nothing, and what would help.</summary>
    public static string Refused(MeltOutcome made, MeasureUnit unit) => made.ApartMm > 0
        ? $"The parts are {unit.From(made.ApartMm):0.##} {unit.Label} apart - to reach across, Melt over has to be more than {unit.From(2f * made.ApartMm):0.##} {unit.Label}."
        : $"Not melted - {made.Refusal}.";

    /// <summary>The work itself, for the preview and for the result.</summary>
    /// <param name="ready">The one shape made ready before, when there is one.</param>
    /// <param name="nodes">For a preview, the most points its grid may have; null for the result.</param>
    public static MeltOutcome Work(IReadOnlyList<Mesh> worlds, MeltSettings asked, Lazy<Melt.Softener>? ready, long? nodes,
                                   CancellationToken token, IProgress<WorkProgress>? progress)
    {
        var made = new MeltOutcome();
        if (asked.Joins)
        {
            var joined = Melt.Join(worlds, asked.AmountMm, Melt.Steps[asked.Detail], token, progress);
            if (joined.Mesh is null && !asked.Softens) return new(null, joined.Refusal, joined.ApartMm);
            made = new(joined.Mesh, Pieces: joined.Pieces);
            if (!asked.Softens) return made;
        }

        // Parts with no corner between them, or too far apart, are softened as they stand.
        var one = asked.Joins ? new Melt.Softener(made.Mesh is { } mesh ? [mesh] : worlds, token) : ready?.Value ?? new Melt.Softener(worlds, token);
        var soft = nodes is { } few ? one.Look(asked.AmountMm, few, token, progress) : one.Make(asked.AmountMm, Melt.SoftSteps[asked.Detail], token, progress);
        return soft.Mesh is null ? new(null, "nothing would be left of it") : new(soft.Mesh, Kept: soft.Kept, Pieces: soft.Pieces, CameApart: soft.Pieces > soft.PiecesBefore);
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (Typed is not { } mm) return;
        lastDetail = CoarseChoice.IsChecked == true ? 0 : FineChoice.IsChecked == true ? 2 : 1;
        if (CanShow) lastPreview = PreviewBox.IsChecked == true;
        if (several) lastAll = AllBox.IsChecked == true;
        Result = new(mm, several, Softens, lastDetail);
        DialogResult = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        soon.Stop();
        working?.Cancel();
        // What was asked for stays in sight while it is worked out in full; the caller puts the parts back.
        if (Result is null) preview(null);
        base.OnClosed(e);
    }
}
