using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry.Engraving;

namespace FastCraft3D.View;

/// <summary>
/// A floor plan with what was found on it: the picture, the walls over it, and the doors and windows in their
/// colors, to be clicked on. The wheel zooms about the pointer and the right button drags the plan.
/// </summary>
public sealed class PlanView : FrameworkElement
{
    private static readonly Color Orange = Color.FromRgb(0xE8, 0x76, 0x2C), Blue = Color.FromRgb(0x1F, 0x86, 0xE0), Grey = Color.FromRgb(0x8A, 0x92, 0x9C),
        Dark = Color.FromRgb(0x3C, 0x44, 0x4E), Red = Color.FromRgb(0xD0, 0x30, 0x50);

    private BitmapSource? picture;
    private HousePlan? plan;
    private readonly List<Vector2> marks = [];
    private bool measuring;
    private PlanOpening? under;
    private Vector2 pointer;

    // From the picture's samples to the screen; nought for as large as it fits.
    private double zoom;
    private Point corner;
    private Point? pulled;

    public PlanView()
    {
        ClipToBounds = true;
        Focusable = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>An opening was clicked on.</summary>
    public event Action<PlanOpening>? Clicked;

    /// <summary>The second end of a length was marked.</summary>
    public event Action? Marked;

    /// <summary>The ends of the length being measured, in the picture's samples: none, one or two.</summary>
    public IReadOnlyList<Vector2> Marks => marks;

    /// <summary>While on, a click marks an end of a length and leaves the openings alone.</summary>
    public bool Measuring
    {
        get => measuring;
        set
        {
            measuring = value;
            marks.Clear();
            under = null;
            Cursor = value ? Cursors.Cross : null;
            InvalidateVisual();
        }
    }

    /// <summary>Each opening with its number, for a picture of a plan to be talked about.</summary>
    private bool numbered;

    /// <summary>A plan with its numbers as a picture, so many pixels on its longer side.</summary>
    internal static byte[] Png(HousePlan plan, Io.PictureReader.Shown picture, int longer)
    {
        var copy = new BitmapImage();
        copy.BeginInit();
        copy.CacheOption = BitmapCacheOption.OnLoad;
        copy.StreamSource = new System.IO.MemoryStream(picture.Png);
        copy.EndInit();

        double by = (double)longer / Math.Max(plan.Ink.Width, plan.Ink.Height);
        var size = new Size(Math.Ceiling(plan.Ink.Width * by) + 24, Math.Ceiling(plan.Ink.Height * by) + 24);
        var view = new PlanView { numbered = true };
        view.Show(copy, plan);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();

        var drawn = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        drawn.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(drawn));
        using var png = new System.IO.MemoryStream();
        encoder.Save(png);
        return png.ToArray();
    }

    public static Brush BrushOf(OpeningKind kind) => new SolidColorBrush(ColorOf(kind));

    private static Color ColorOf(OpeningKind kind) => kind switch
    {
        OpeningKind.Door => Orange,
        OpeningKind.Window => Blue,
        OpeningKind.Open => Grey,
        _ => Dark
    };

    public void Show(BitmapSource shown, HousePlan its)
    {
        (picture, plan, zoom, under) = (shown, its, 0, null);
        marks.Clear();
        InvalidateVisual();
    }

    private double Zoom
    {
        get
        {
            if (plan is null) return 1;
            double fits = Math.Max(0.01, Math.Min((ActualWidth - 24) / plan.Ink.Width, (ActualHeight - 24) / plan.Ink.Height));
            if (zoom > 0) return zoom;
            corner = new Point((ActualWidth - plan.Ink.Width * fits) / 2, (ActualHeight - plan.Ink.Height * fits) / 2);
            return fits;
        }
    }

    private Point On(Vector2 p) => new(corner.X + p.X * Zoom, corner.Y + p.Y * Zoom);
    private Vector2 From(Point p) => new((float)((p.X - corner.X) / Zoom), (float)((p.Y - corner.Y) / Zoom));

    protected override void OnRender(DrawingContext to)
    {
        to.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (plan is null) return;

        double z = Zoom;
        if (picture is not null)
        {
            to.PushOpacity(0.55);
            to.DrawImage(picture, new Rect(corner.X, corner.Y, plan.Ink.Width * z, plan.Ink.Height * z));
            to.Pop();
        }

        if (plan.Now is { } found)
        {
            var walls = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var into = walls.Open())
                foreach (var loop in found.Walls) Outline(into, loop);
            to.DrawGeometry(Clear(Dark, 0xC8), new Pen(new SolidColorBrush(Dark), 1), walls);

            foreach (var (opening, kind) in plan.Openings())
            {
                var shape = new StreamGeometry();
                using (var into = shape.Open()) Outline(into, opening.Corners());
                bool over = opening == under;
                var edge = new Pen(new SolidColorBrush(ColorOf(kind)), over ? 3 : 1.5);
                if (kind == OpeningKind.Open) edge.DashStyle = DashStyles.Dash;
                to.DrawGeometry(Clear(ColorOf(kind), (byte)(kind == OpeningKind.Open ? 0x30 : over ? 0xFF : 0xC0)), edge, shape);
            }
        }

        if (numbered && plan.Now is not null)
        {
            int n = 0;
            foreach (var (opening, kind) in plan.InOrder())
            {
                var number = new FormattedText($"{++n}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 17, Brushes.Black, 1);
                var at = On(opening.Middle);
                double round = Math.Max(13, number.Width / 2 + 6);
                to.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(ColorOf(kind)), 3), at, round, round);
                to.DrawText(number, new Point(at.X - number.Width / 2, at.Y - number.Height / 2));
            }
        }

        if (!measuring || marks.Count == 0) return;
        var pen = new Pen(new SolidColorBrush(Red), 2);
        var ends = marks.Count == 2 ? marks : [marks[0], pointer];
        to.DrawLine(pen, On(ends[0]), On(ends[1]));
        foreach (var end in ends)
        {
            var at = On(end);
            to.DrawLine(pen, at + new System.Windows.Vector(-7, 0), at + new System.Windows.Vector(7, 0));
            to.DrawLine(pen, at + new System.Windows.Vector(0, -7), at + new System.Windows.Vector(0, 7));
        }
    }

    private void Outline(StreamGeometryContext into, IReadOnlyList<Vector2> loop)
    {
        into.BeginFigure(On(loop[0]), true, true);
        into.PolyLineTo(loop.Skip(1).Select(On).ToList(), true, false);
    }

    private static SolidColorBrush Clear(Color color, byte alpha) => new(Color.FromArgb(alpha, color.R, color.G, color.B));

    /// <summary>The opening at a place, or near enough: a wall on a large plan is a few points thick.</summary>
    internal PlanOpening? At(Point p)
    {
        var at = From(p);
        float slack = (float)(6 / Zoom);
        return plan?.Openings().Select(o => o.Opening).Where(o =>
                MathF.Abs(Vector2.Dot(at - o.Middle, o.Along)) <= o.Long / 2 + slack / 2 && MathF.Abs(Vector2.Dot(at - o.Middle, o.Across)) <= MathF.Max(o.Thick / 2, slack))
            .OrderBy(o => o.Long * o.Thick).FirstOrDefault();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Press(e.GetPosition(this));
        e.Handled = true;
    }

    /// <summary>A click, for a test to make as well.</summary>
    internal void Press(Point p)
    {
        if (measuring)
        {
            if (marks.Count == 2) marks.Clear();
            var at = From(p);
            if (marks.Count == 1 && Vector2.Distance(marks[0], at) < 2) return;
            marks.Add(at);
            pointer = at;
            InvalidateVisual();
            Marked?.Invoke();
        }
        else if (At(p) is { } opening)
        {
            Clicked?.Invoke(opening);
            InvalidateVisual();
        }
    }

    internal Point PlaceOf(Vector2 sample) => On(sample);

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        zoom = Zoom;
        pulled = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        pulled = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (pulled is { } from)
        {
            corner += p - from;
            pulled = p;
            InvalidateVisual();
            return;
        }

        pointer = From(p);
        if (measuring)
        {
            if (marks.Count == 1) InvalidateVisual();
            return;
        }
        var over = At(p);
        if (over == under) return;
        under = over;
        Cursor = over is null ? null : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (under is null) return;
        under = null;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var p = e.GetPosition(this);
        var held = From(p);
        zoom = Math.Clamp(Zoom * Math.Pow(1.2, e.Delta / 120.0), 0.05, 40);
        corner = new Point(p.X - held.X * zoom, p.Y - held.Y * zoom);
        InvalidateVisual();
        e.Handled = true;
    }
}
