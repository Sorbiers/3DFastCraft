using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using FastCraft3D.Geometry.Drawings;

namespace FastCraft3D.Generators;

/// <summary>A part with a face, which is what is chosen by when its settings are: a door, a window. Its panel draws it from the front.</summary>
public interface IHasFront
{
    /// <summary>The same settings with it standing, its face towards -Y, however it is to be printed.</summary>
    object Standing(object settings);

    /// <summary>The same settings with what goes into its depth no deeper than there is depth for: leaf, sashes, panels and glass.</summary>
    object Settled(object settings);
}

/// <summary>A preset taken for its looks and not for its size.</summary>
public static class Looks
{
    /// <summary>
    /// A preset as large as the one there is. A preset of a door is a door of 25 mm, and chosen for one that stood in
    /// its wall it left a hole over it: there it says what the door is like, and how large it is has been settled.
    /// The frame, the bars and the rest are grown or shrunk with it.
    /// </summary>
    public static object Fitted(Generator generator, object preset, object now, Printer printer)
    {
        var shape = generator.Shape;
        float Of(object settings, string name) => (float)shape.Read(settings, name);
        float by = MathF.Min(Of(now, "Width") / Of(preset, "Width"), Of(now, "Height") / Of(preset, "Height"));

        object As(float grown)
        {
            var values = shape.Values(preset);
            for (int i = 0; i < values.Length; i++)
                if (generator.Parameters[i].IsLength) values[i] = (float)values[i] * grown;
            var settings = shape.From(values);
            foreach (string kept in new[] { "Width", "Height", "Depth", "Flat" }) settings = shape.With(settings, kept, shape.Read(now, kept));
            return shape.Sane(((IHasFront)generator).Settled(shape.Sane(settings)));
        }

        // A narrow one with many panes wants thinner bars than its size alone would give it.
        var tries = new[] { 1f, 0.75f, 0.5f, 0.35f }.Select(t => As(by * t)).ToList();
        return tries.FirstOrDefault(s => generator.Problems(s, printer).Count == 0) ?? tries[0];
    }
}

/// <summary>What is seen of a part from the front: its faces, from the furthest to the nearest, and the lines of a drawing of it. Worked out away from the window.</summary>
public sealed class Front
{
    private Front(List<(Color Color, List<Vector2> Triangles)> faces, List<Line2> lines, Rect reach, Vector2 size) =>
        (Faces, Lines, Reach, Size) = (faces, lines, reach, size);

    internal List<(Color Color, List<Vector2> Triangles)> Faces { get; }
    internal List<Line2> Lines { get; }

    /// <summary>All of it, trim and shutters too, Y up.</summary>
    internal Rect Reach { get; }

    /// <summary>The width and height of its frame.</summary>
    internal Vector2 Size { get; }

    /// <summary>Null for a part that has no front, or settings nothing can be made of.</summary>
    public static Front? Of(Generator generator, object settings, Printer printer, CancellationToken token = default)
    {
        if (generator is not IHasFront part) return null;
        var made = generator.Make(part.Standing(settings), printer, token);
        if (made.IsRefused || made.Parts.Count == 0) return null;

        // As its settings say, where they do: a sill hangs under the frame and is wider, and written with it the
        // width was not the one in the box beside it.
        var whole = made.Parts[0].Mesh.ComputeBounds().Size;
        float Said(string name, float measured) =>
            generator.Parameters.Any(p => p.Name == name && p.IsLength) && generator.Shape.Read(settings, name) is float set && MathF.Abs(set - measured) < measured * 0.25f ? set : measured;
        return Of(made, new Vector2(Said("Width", whole.X), Said("Height", whole.Z)), token);
    }

    private static Front Of(Generated made, Vector2 size, CancellationToken token)
    {
        // By how far back they are, in steps no eye can tell apart, so that what lies in one plane is one shape.
        var planes = new Dictionary<(int Depth, int Part, int Tone), List<Vector2>>();
        var bounds = made.Parts.Select(p => p.Mesh.ComputeBounds()).ToList();
        float near = bounds.Min(b => b.Min.Y), far = bounds.Max(b => b.Max.Y);
        for (int n = 0; n < made.Parts.Count; n++)
        {
            token.ThrowIfCancellationRequested();
            var mesh = made.Parts[n].Mesh;
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                var (a, b, c) = (mesh.Positions[mesh.Indices[t]], mesh.Positions[mesh.Indices[t + 1]], mesh.Positions[mesh.Indices[t + 2]]);
                var normal = Vector3.Cross(b - a, c - a);
                float length = normal.Length();
                if (length < 1e-9f || normal.Y / length > -0.05f) continue;
                var key = ((int)MathF.Round((a.Y + b.Y + c.Y) / 3 * 100), n, (int)MathF.Round(-normal.Y / length * 8));
                if (!planes.TryGetValue(key, out var plane)) planes[key] = plane = [];
                plane.AddRange([new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z)]);
            }
        }

        // Further back is a little darker, and so is what leans away.
        Color Toned((int Depth, int Part, int Tone) key)
        {
            float back = far > near ? (key.Depth / 100f - near) / (far - near) : 0f;
            float light = (1f - 0.22f * back) * (0.75f + 0.25f * key.Tone / 8f);
            var color = Own(made.Parts[key.Part]);
            return Color.FromRgb((byte)(color.X * 255 * light), (byte)(color.Y * 255 * light), (byte)(color.Z * 255 * light));
        }

        var faces = planes.OrderByDescending(p => p.Key.Depth).Select(p => (Toned(p.Key), p.Value)).ToList();
        var drawn = ViewDrawing.Build(made.Parts.Select(p => p.Mesh).ToList(), DrawingView.Front, resolution: 700, token: token);
        return new Front(faces, drawn.Visible, new Rect(drawn.Min.X, drawn.Min.Y, drawn.Size.X, drawn.Size.Y), size);
    }

    private static Vector3 Own(GeneratedPart part) =>
        part.Colour is { } own ? own
        : part.Role == "door" ? new(0.75f, 0.55f, 0.36f)
        : part.Role?.StartsWith("shutter", StringComparison.Ordinal) == true ? new(0.47f, 0.62f, 0.55f)
        : new(0.95f, 0.94f, 0.90f);
}

/// <summary>Draws a <see cref="Front"/> as large as it fits, with its width and height, and the real ones at the scale of the model.</summary>
public sealed class FrontView : FrameworkElement
{
    private Front? front;
    private DisplayUnit unit = DisplayUnit.Millimetre;
    private float scale = 1f;

    /// <summary>Whether its sizes are written beside it. Not on a small one.</summary>
    public bool Sizes { get; set; } = true;

    public FrontView()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => InvalidateVisual();
    }

    public bool IsEmpty => front is null;

    public void Show(Front? shown, DisplayUnit measured, float modelScale)
    {
        (front, unit, scale) = (shown, measured, modelScale);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext to)
    {
        if (front is not { Reach: { Width: > 0, Height: > 0 } } seen) return;
        var ink = TryFindResource("InkSoft") as Brush ?? Brushes.DimGray;
        var line = new Pen(TryFindResource("Ink") as Brush ?? Brushes.Black, 0.8);

        double left = Sizes ? 26 : 4, below = Sizes ? 24 : 4;
        double z = Math.Min((ActualWidth - left - 6) / seen.Reach.Width, (ActualHeight - below - 6) / seen.Reach.Height);
        if (!(z > 0)) return;
        double x0 = left + (ActualWidth - left - 6 - seen.Reach.Width * z) / 2, y0 = ActualHeight - below;
        Point On(Vector2 p) => new(x0 + (p.X - seen.Reach.X) * z, y0 - (p.Y - seen.Reach.Y) * z);

        foreach (var (color, triangles) in seen.Faces)
        {
            var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var into = shape.Open())
                for (int t = 0; t + 2 < triangles.Count; t += 3)
                {
                    into.BeginFigure(On(triangles[t]), true, true);
                    into.PolyLineTo([On(triangles[t + 1]), On(triangles[t + 2])], true, false);
                }
            // Its own edge drawn too, or the seams between the triangles show as hairs.
            var fill = new SolidColorBrush(color);
            to.DrawGeometry(fill, new Pen(fill, 0.6), shape);
        }

        var lines = new StreamGeometry();
        using (var into = lines.Open())
            foreach (var (a, b) in seen.Lines)
            {
                into.BeginFigure(On(a), false, false);
                into.LineTo(On(b), true, false);
            }
        to.DrawGeometry(null, line, lines);
        if (!Sizes) return;

        // The frame's own sizes: under it, and up its left side.
        var pen = new Pen(ink, 0.8);
        double middle = x0 + (0 - seen.Reach.X) * z, half = seen.Size.X * z / 2, y = y0 + 6;
        to.DrawLine(pen, new(middle - half, y), new(middle + half, y));
        foreach (double x in new[] { middle - half, middle + half }) to.DrawLine(pen, new(x, y - 3), new(x, y + 3));
        var across = Text(Said(seen.Size.X), ink);
        to.DrawText(across, new(Math.Clamp(middle - across.Width / 2, 0, Math.Max(0, ActualWidth - across.Width)), y + 3));

        double side = x0 - 7, up = seen.Size.Y * z;
        to.DrawLine(pen, new(side, y0), new(side, y0 - up));
        foreach (double at in new[] { y0, y0 - up }) to.DrawLine(pen, new(side - 3, at), new(side + 3, at));
        var tall = Text(Said(seen.Size.Y), ink);
        to.PushTransform(new RotateTransform(-90, side - 3, y0 - up / 2));
        to.DrawText(tall, new(side - 3 - tall.Width / 2, y0 - up / 2 - tall.Height));
        to.Pop();
    }

    private FormattedText Text(string said, Brush ink) =>
        new(said, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>"14 mm", and at a scale "14 mm = 0.6 m": what it is on the model and in the house.</summary>
    private string Said(float millimetres)
    {
        string own = $"{(millimetres / unit.Millimetres).ToString("0.##", CultureInfo.CurrentCulture)} {unit.Label}";
        if (scale <= 1.5f) return own;
        bool feet = unit.Label is "in" or "ft";
        return $"{own} = {(millimetres * scale / (feet ? 304.8f : 1000f)).ToString("0.##", CultureInfo.CurrentCulture)} {(feet ? "ft" : "m")}";
    }
}
