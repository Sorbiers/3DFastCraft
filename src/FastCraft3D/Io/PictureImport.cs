using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Geometry.Sketches;

namespace FastCraft3D.Io;

/// <summary>What the shapes of a picture stand on, to be one piece.</summary>
public enum PictureBase
{
    None,
    Rectangle,
    Round,

    /// <summary>Round the shapes themselves, as a sticker is cut.</summary>
    Outline
}

/// <param name="Width">Across what was traced, in millimetres; the depth follows from its proportions.</param>
/// <param name="Thickness">How thick the solid is, standing up off the plate.</param>
/// <param name="Separate">One object per shape rather than one for the whole picture. A base is one of its own then, to print in another color.</param>
/// <param name="BaseThickness">The base's own; the picture stands on top of it by <paramref name="Thickness"/>.</param>
/// <param name="Margin">How far the base reaches past the picture.</param>
public readonly record struct PictureImportOptions(float Width, float Thickness, bool Separate, PictureBase Base = PictureBase.None, float BaseThickness = 2f, float Margin = 3f)
{
    public static PictureImportOptions Default => new(50f, 2f, false);
}

/// <summary>
/// A picture brought in as a solid: what is dark in it, holes and all, lying flat on the plate as thick as asked. The
/// same as a drawing is, once it has been traced.
/// </summary>
public static class PictureImport
{
    /// <summary>Past this it is a photo, not a drawing: it takes minutes to make and is not worth printing.</summary>
    public const int MostOutlines = 1000, MostPoints = 15000;

    /// <summary>The shapes in a picture's ink, in its samples with Y up and the middle of them on the origin.</summary>
    /// <param name="middle">Where in the picture that middle is, Y down.</param>
    /// <param name="much">There is more in it than can be made a solid of, and nothing is given back.</param>
    public static List<TextShape> Shapes(Greyscale ink, float dark, float thinnest, out bool much, out Vector2 middle, CancellationToken token = default)
    {
        middle = default;
        var loops = WallTrace.Curves(ink, dark, thinnest, token);
        much = loops.Count > MostOutlines || loops.Sum(l => l.Count) > MostPoints;
        if (much || loops.Count == 0) return [];

        var (min, max) = loops.SelectMany(l => l).Aggregate((Min: new Vector2(float.MaxValue), Max: new Vector2(float.MinValue)),
            (r, p) => (Vector2.Min(r.Min, p), Vector2.Max(r.Max, p)));
        var at = middle = (min + max) / 2;
        return Polygon2.Nest(loops.ConvertAll(l => l.ConvertAll(p => new Vector2(p.X - at.X, at.Y - p.Y))))
            .Select(s => new TextShape(s.Outline, s.Holes)).ToList();
    }

    /// <summary>How large the shapes are, in the units they are in.</summary>
    public static Vector2 Size(IReadOnlyList<TextShape> shapes)
    {
        if (shapes.Count == 0) return default;
        var points = shapes.SelectMany(s => s.Outline).ToList();
        return new(points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
    }

    /// <summary>
    /// The solids, one for each shape or one for the lot. Traced shapes never lie over one another, so putting them
    /// together is all it takes; on a base they are joined to it. The base, where it is one of its own, comes first.
    /// Null when they would not join closed.
    /// </summary>
    public static List<(Mesh Mesh, bool IsBase)>? Build(IReadOnlyList<TextShape> shapes, PictureImportOptions options)
    {
        float wide = Size(shapes).X;
        if (wide <= 0f) return [];
        float scale = Scale(shapes, options), thick = MathF.Max(options.Thickness, SvgImport.MinimumThickness);
        var sized = shapes.Select(s => new TextShape(s.Outline.Select(p => p * scale).ToList(),
            s.Holes.Select(h => (IReadOnlyList<Vector2>)h.Select(p => p * scale).ToList()).ToList())).ToList();

        var under = BaseOutline(shapes, options);
        float low = under is null ? 0f : MathF.Max(options.BaseThickness, SvgImport.MinimumThickness);
        var plate = under is null ? null : TextSolid.Extrude([new TextShape(under, [])], 0f, low);

        if (options.Separate)
        {
            var apart = sized.Select(s => (Mesh: TextSolid.Extrude([s], low, low + thick), IsBase: false)).Where(m => m.Mesh.TriangleCount > 0).ToList();
            return plate is null ? apart : [(plate, true), .. apart];
        }

        // Let half way into the base, to join through it and not along its top.
        var whole = TextSolid.Extrude(sized, low / 2, low + thick);
        if (whole.TriangleCount == 0) return [];
        if (plate is null) return [(whole, false)];
        return ManifoldCsg.UnionAll([plate, whole]) is { TriangleCount: > 0 } joined && joined.CheckHealth().IsPrintable ? [(joined, false)] : null;
    }

    private static float Scale(IReadOnlyList<TextShape> shapes, PictureImportOptions options) => MathF.Max(options.Width, SvgImport.MinimumSize) / Size(shapes).X;

    /// <summary>The outline of the base in millimetres, about the same middle as the shapes; null for none.</summary>
    public static List<Vector2>? BaseOutline(IReadOnlyList<TextShape> shapes, PictureImportOptions options)
    {
        if (options.Base == PictureBase.None || Size(shapes) is not { X: > 0f, Y: > 0f } size) return null;
        float scale = Scale(shapes, options), margin = MathF.Max(options.Margin, 0f);
        var half = size * scale / 2 + new Vector2(margin);
        switch (options.Base)
        {
            case PictureBase.Round:
                float radius = shapes.SelectMany(s => s.Outline).Max(p => p.Length()) * scale + margin;
                return Sketch.Circle(Vector2.Zero, radius);
            case PictureBase.Rectangle:
                if (margin < 0.05f) return [new(-half.X, -half.Y), new(half.X, -half.Y), half, new(-half.X, half.Y)];
                var corners = new List<Vector2>();
                for (int c = 0; c < 4; c++)
                {
                    var middle = new Vector2((c is 0 or 3 ? 1 : -1) * (half.X - margin), (c < 2 ? 1 : -1) * (half.Y - margin));
                    for (int i = 0; i <= 8; i++)
                    {
                        float angle = MathF.PI / 2 * (c + i / 8f);
                        corners.Add(middle + margin * new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
                    }
                }
                return corners;
            default:
                return Round(shapes, scale, margin);
        }
    }

    /// <summary>
    /// The shapes gone round at a distance, all of them in one line. Where they are too far apart for that, what is
    /// between them is filled in: gone round by more, until it is one, and back again to the margin. A name in
    /// separate letters was a plate for each otherwise, which is what a base is there to prevent.
    /// </summary>
    private static List<Vector2>? Round(IReadOnlyList<TextShape> shapes, float scale, float margin)
    {
        var size = Size(shapes) * scale;
        float step = MathF.Max(size.X, size.Y) / 400f;
        margin = MathF.Max(margin, step);
        var loops = shapes.Select(s => s.Outline.Select(p => p * scale / step).ToList()).ToList();
        for (float reach = margin; ; reach *= 1.5f)
        {
            float round = reach / step;
            int edge = (int)round + 3, w = (int)(size.X / step) + 2 * edge, h = (int)(size.Y / step) + 2 * edge;
            var corner = new Vector2(w, h) / 2;
            // Each by itself: a shape within the hole of another would be taken out of it again.
            var inside = new bool[w * h];
            foreach (var loop in loops)
            {
                var filled = PlanOpenings.Filled([loop.ConvertAll(p => p + corner)], w, h);
                for (int i = 0; i < inside.Length; i++) inside[i] |= filled[i];
            }

            var away = Distance(inside, w, h);
            if (reach > margin)
            {
                var grown = away.Select(d => d > round).ToArray();
                var back = Distance(grown, w, h);
                float by = (reach - margin) / step;
                // Positive out of what is left when it has gone back.
                for (int i = 0; i < away.Length; i++) away[i] = by - back[i];
            }
            else
            {
                for (int i = 0; i < away.Length; i++) away[i] -= round;
            }

            var edges = PictureTrace.Loops(new Greyscale(w, h, away.Select(d => Math.Clamp(0.5f - d / 4f, 0f, 1f)).ToArray()), 0.5f);
            var outer = Polygon2.Nest(edges).Select(s => s.Outline).ToList();
            if (outer.Count > 1 && reach < 2 * (size.X + size.Y)) continue;
            if (outer.Count == 0) return null;
            return PictureTrace.Straightened(outer.MaxBy(l => MathF.Abs(Polygon2.SignedArea(l)))!, 0.2f).ConvertAll(p => (p - corner) * step);
        }
    }

    /// <summary>How far each sample is from the nearest that is set: along the rows, and then down the columns by the lowest of the parabolas standing on them.</summary>
    private static float[] Distance(bool[] set, int w, int h)
    {
        const float far = 1e12f;
        var squares = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int near = -1;
            for (int x = 0; x < w; x++)
            {
                if (set[y * w + x]) near = x;
                squares[y * w + x] = near < 0 ? far : (float)(x - near) * (x - near);
            }
            near = -1;
            for (int x = w - 1; x >= 0; x--)
            {
                if (set[y * w + x]) near = x;
                if (near >= 0) squares[y * w + x] = MathF.Min(squares[y * w + x], (float)(near - x) * (near - x));
            }
        }

        var column = new float[h];
        var stands = new int[h];
        var from = new double[h + 1];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++) column[y] = squares[y * w + x];
            int k = -1;
            for (int y = 0; y < h; y++)
            {
                if (column[y] >= far) continue;
                double meets = double.NegativeInfinity;
                while (k >= 0)
                {
                    int s = stands[k];
                    meets = (column[y] + (double)y * y - column[s] - (double)s * s) / (2.0 * (y - s));
                    if (meets > from[k]) break;
                    k--;
                    meets = double.NegativeInfinity;
                }
                k++;
                stands[k] = y;
                from[k] = meets;
                from[k + 1] = double.PositiveInfinity;
            }
            for (int y = 0, at = 0; y < h; y++)
            {
                if (k < 0) { squares[y * w + x] = MathF.Sqrt(far); continue; }
                while (from[at + 1] < y) at++;
                squares[y * w + x] = MathF.Sqrt((float)(y - stands[at]) * (y - stands[at]) + column[stands[at]]);
            }
        }
        return squares;
    }
}
