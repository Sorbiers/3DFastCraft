using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry.Engraving;

namespace FastCraft3D.View;

/// <summary>A picture, faint, with the shapes traced from it over it: what will be made, and what of the picture is left out.</summary>
public sealed class TracePreview : FrameworkElement
{
    private static readonly Color Blue = Color.FromRgb(0x1F, 0x6F, 0xD1);

    private BitmapSource? picture;
    private Size samples;
    private IReadOnlyList<TextShape> shapes = [];
    private System.Windows.Vector middle;
    private List<Vector2>? plate;

    public TracePreview() => ClipToBounds = true;

    /// <param name="across">How many samples the picture was traced at, across and down.</param>
    public void Show(BitmapSource shown, Size across)
    {
        (picture, samples, shapes) = (shown, across, []);
        InvalidateVisual();
    }

    /// <param name="found">With Y up, about their own middle.</param>
    /// <param name="at">Where in the picture that middle is, in its samples.</param>
    public void Trace(IReadOnlyList<TextShape> found, System.Windows.Vector at)
    {
        (shapes, middle) = (found, at);
        InvalidateVisual();
    }

    /// <param name="outline">What it is to stand on, in millimetres about the middle of the shapes; null for nothing.</param>
    /// <param name="samplesEach">Samples of the picture to one of them.</param>
    public void StandOn(List<Vector2>? outline, float samplesEach)
    {
        plate = outline?.ConvertAll(p => p * samplesEach);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext to)
    {
        to.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (picture is null || samples.Width <= 0) return;

        // The base may reach past the picture, and is wanted whole.
        var all = new Rect(new Size(samples.Width, samples.Height));
        if (plate is not null) all.Union(new Rect(
            new Point(middle.X + plate.Min(p => p.X), middle.Y - plate.Max(p => p.Y)), new Point(middle.X + plate.Max(p => p.X), middle.Y - plate.Min(p => p.Y))));
        double z = Math.Min((ActualWidth - 16) / all.Width, (ActualHeight - 16) / all.Height);
        var corner = new Point((ActualWidth - all.Width * z) / 2 - all.X * z, (ActualHeight - all.Height * z) / 2 - all.Y * z);
        to.PushOpacity(0.35);
        to.DrawImage(picture, new Rect(corner, new Size(samples.Width * z, samples.Height * z)));
        to.Pop();
        if (shapes.Count == 0) return;

        Point On(Vector2 p) => new(corner.X + (middle.X + p.X) * z, corner.Y + (middle.Y - p.Y) * z);
        void Loop(StreamGeometryContext into, IReadOnlyList<Vector2> loop)
        {
            into.BeginFigure(On(loop[0]), true, true);
            into.PolyLineTo(loop.Skip(1).Select(On).ToList(), true, false);
        }

        if (plate is not null)
        {
            var under = new StreamGeometry();
            using (var into = under.Open()) Loop(into, plate);
            to.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x30, Blue.R, Blue.G, Blue.B)), new Pen(new SolidColorBrush(Blue), 1.5), under);
        }
        var traced = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var into = traced.Open())
            foreach (var loop in shapes.SelectMany(s => s.Holes.Prepend(s.Outline)))
                Loop(into, loop);
        to.DrawGeometry(new SolidColorBrush(Color.FromArgb(0xB0, Blue.R, Blue.G, Blue.B)), new Pen(new SolidColorBrush(Blue), 1), traced);
    }
}
