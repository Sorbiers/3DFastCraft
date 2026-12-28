using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FastCraft3D.Geometry;

namespace FastCraft3D.View;

/// <summary>
/// Stretch's choices: along which axis, where the plane stands and how much longer or shorter, with the
/// result on the plate as they are set. See <see cref="MeshStretch"/>.
/// </summary>
public partial class StretchDialog : ToolPanel
{
    /// <summary>Remembered for the session: how much. Not where, which is another part's business.</summary>
    private static float lastBy = 10f;

    private readonly IReadOnlyList<Mesh> worlds;
    private readonly Action<IReadOnlyList<Mesh>?> preview;
    private readonly Action<Axis, float> planeMoved;
    private readonly DispatcherTimer settle;
    private readonly Bounds bounds;
    private readonly Dictionary<Axis, List<MeshStretch.Span>> straight = [];
    private Axis axis;
    private float at;
    private float by;
    private bool updating;
    private IReadOnlyList<Mesh>? made;

    /// <param name="worlds">The parts in plate coordinates, stretched together by one plane.</param>
    /// <param name="preview">Shows the changed parts, or puts the originals back when given null.</param>
    /// <param name="planeMoved">Told where the plane is, each time it is moved.</param>
    public StretchDialog(string subject, IReadOnlyList<Mesh> worlds, Action<IReadOnlyList<Mesh>?> preview, Action<Axis, float> planeMoved)
    {
        this.worlds = worlds;
        this.preview = preview;
        this.planeMoved = planeMoved;
        bounds = worlds.Select(w => w.ComputeBounds()).Aggregate(Bounds.Empty, (a, b) => a.Union(b));

        settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            ShowPreview();
        };

        updating = true;
        InitializeComponent();
        SubjectText.Text = $"Make {subject} longer or shorter at a plane. The two sides move apart or together as they are, with their corners and holes; only the walls between them change.";

        // The way it is longest: a case is wanted longer more often than wider or taller.
        var size = bounds.Size;
        axis = size.Z > size.X && size.Z > size.Y ? Axis.Z : size.Y > size.X ? Axis.Y : Axis.X;
        (axis switch { Axis.X => AxisX, Axis.Y => AxisY, _ => AxisZ }).IsChecked = true;
        by = lastBy;
        TurnTo(axis);
        updating = false;

        ShowPreview();
    }

    /// <summary>The parts as they came out, in the order they were given; null when cancelled.</summary>
    public IReadOnlyList<Mesh>? Result { get; private set; }

    public Axis Along => axis;

    public float By => by;

    /// <summary>The plane, as the arrows in the view have it: in plate coordinates.</summary>
    public void MovePlane(float to) => SetAt(to);

    private float Start => Of(bounds.Min);

    private float Size => Of(bounds.Size);

    private float Of(System.Numerics.Vector3 v) => axis switch { Axis.X => v.X, Axis.Y => v.Y, _ => v.Z };

    private List<MeshStretch.Span> Spans => straight.TryGetValue(axis, out var known) ? known : straight[axis] = MeshStretch.Straight(worlds, axis);

    private MeshStretch.Span? Here => Spans.Where(s => s.Holds(at)).Select(s => (MeshStretch.Span?)s).FirstOrDefault();

    private void TurnTo(Axis way)
    {
        axis = way;
        updating = true;
        AtSlider.Minimum = 0;
        AtSlider.Maximum = Size;
        AtSlider.SmallChange = 0.5;
        AtSlider.LargeChange = 5;
        updating = false;
        SetAt(Spans.Count > 0 ? Spans.MaxBy(s => s.Length).Middle : Start + Size / 2f);
        SetBy(by);
    }

    /// <param name="typed">The box it was typed in, left as it is: rewritten, the point of "12.5" went as it was typed.</param>
    private void SetAt(float to, object? typed = null)
    {
        // Never at the very end, where there is nothing on one side to be moved apart from the other.
        float edge = MathF.Min(0.01f, Size / 4f);
        at = Math.Clamp(to, Start + edge, Start + Size - edge);
        updating = true;
        AtSlider.Value = at - Start;
        if (typed != AtBox) AtBox.Text = Shown(at - Start);
        updating = false;
        planeMoved(axis, at);
        Later();
    }

    private void SetBy(float amount, object? typed = null)
    {
        by = amount;
        updating = true;
        if (typed != ByBox) ByBox.Text = Shown(by);
        if (typed != LengthBox) LengthBox.Text = Shown(Size + by);
        updating = false;
        Later();
    }

    private static string Shown(float value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private void ShowPreview()
    {
        settle.Stop();
        var here = Here;
        string where = here is { } span
            ? $"Straight here for {span.Length:0.##} mm, so it can be made up to {span.Spare:0.##} mm shorter."
            : Spans.Count > 0
                ? "Not straight here. Longer, what the plane goes through is drawn out: a round hole becomes a slot. Shorter is not possible."
                : $"Nothing is straight along {axis}, so it can only be made longer, and what the plane goes through is drawn out.";

        made = null;
        string? problem = null;
        if (MathF.Abs(by) < 1e-3f) problem = "Type how much longer, or below zero how much shorter.";
        else
        {
            var results = worlds.Select(w => MeshStretch.Stretch(w, axis, at, by, here)).ToList();
            if (results.FirstOrDefault(r => r.Mesh is null).Refusal is { } refusal) problem = $"Cannot be done: {refusal}.";
            else made = [.. results.Select(r => r.Mesh!)];
        }

        ProblemText.Text = problem ?? "";
        ProblemText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        AcceptButton.IsEnabled = made is not null;
        StraightButton.IsEnabled = Spans.Count > 0;
        SummaryText.Text = where;
        preview(made);
    }

    private void Later()
    {
        settle.Stop();
        settle.Start();
    }

    private void OnAxisChanged(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        TurnTo(AxisX.IsChecked == true ? Axis.X : AxisY.IsChecked == true ? Axis.Y : Axis.Z);
    }

    private void OnAtDragged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating) SetAt(Start + (float)AtSlider.Value);
    }

    private void OnAtTyped(object sender, TextChangedEventArgs e)
    {
        if (!updating && Typed(AtBox) is { } to) SetAt(Start + to, AtBox);
    }

    private void OnByTyped(object sender, TextChangedEventArgs e)
    {
        if (!updating && Typed(ByBox) is { } amount) SetBy(amount, ByBox);
    }

    private void OnLengthTyped(object sender, TextChangedEventArgs e)
    {
        if (!updating && Typed(LengthBox) is { } length) SetBy(length - Size, LengthBox);
    }

    private static float? Typed(TextBox box) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float value) && float.IsFinite(value) ? value : null;

    private void OnToStraight(object sender, RoutedEventArgs e)
    {
        if (Spans.Count > 0) SetAt(Spans.MaxBy(s => s.Length).Middle);
    }

    protected override void OnClosed(EventArgs e)
    {
        settle.Stop();
        preview(null);
        base.OnClosed(e);
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        ShowPreview();
        if (made is null) return;

        lastBy = by;
        Result = made;
        DialogResult = true;
    }
}
