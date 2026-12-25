using System.Globalization;
using System.Windows.Media;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Text;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;
using Numerics = System.Numerics;

namespace FastCraft3D.Render;

/// <param name="Width">The printable area across X, in millimetres.</param>
/// <param name="Depth">Across Y.</param>
/// <param name="Height">How tall a part the printer takes: what the Z axis is drawn up to.</param>
/// <param name="Axes">The X and Y lines across the plate.</param>
/// <param name="ZAxis">The upright line.</param>
/// <param name="Labels">Distances along the positive X and Y axes.</param>
/// <param name="UnitLabel">What the labels are written in - "mm", "in".</param>
/// <param name="UnitMillimetres">How many millimetres one of those is.</param>
/// <param name="Endless">
/// One even board carried on past the printable area, fading out, with no border round that area and
/// the distances written on past it, as 3D Builder drew its table.
/// </param>
/// <param name="Reflects">Reflections are on. They are drawn under the board, so it has to be seen through.</param>
public readonly record struct PlateLook(
    float Width, float Depth, float Height, bool Axes, bool ZAxis, bool Labels,
    string UnitLabel, float UnitMillimetres, bool Endless = false, bool Reflects = false, bool Dark = false);

/// <summary>
/// The checkerboard build plate.
///
/// Built as two meshes of alternating squares rather than a textured quad: no texture asset to
/// ship or sample, and it stays crisp at any zoom. The squares are 10 mm, so the board doubles
/// as a ruler while modelling.
/// </summary>
public static class BuildPlateVisual
{
    public const float SquareSize = 10f;

    /// <summary>The colours of one theme: the two squares, the line round the bed and the view behind it.</summary>
    /// <param name="Ambient">How much of the light from everywhere the board shows. Little in the dark, where it would lift near-black to grey.</param>
    private sealed record Tones(Color Pale, Color Deep, Color Edge, Color Behind, float Ambient);

    private static readonly Tones Day = new(Color.FromRgb(0xF2, 0xF3, 0xF5), Color.FromRgb(0xDD, 0xDF, 0xE3),
        Color.FromRgb(0x88, 0x8C, 0x92), Color.FromRgb(0xB8, 0xBC, 0xC2), 1f);
    private static readonly Tones Night = new(Color.FromRgb(0x56, 0x5D, 0x67), Color.FromRgb(0x48, 0x4E, 0x57),
        Color.FromRgb(0x8E, 0x96, 0xA0), Color.FromRgb(0x24, 0x27, 0x2C), 0.35f);

    /// <summary>The view behind the plate, which the table fades into.</summary>
    public static Color BackgroundOf(bool dark) => (dark ? Night : Day).Behind;

    private static readonly Color XColour = Color.FromRgb(0xE8, 0x54, 0x62);
    private static readonly Color YColour = Color.FromRgb(0x35, 0xC7, 0x5A);
    private static readonly Color ZColour = Color.FromRgb(0x3B, 0x9C, 0xF0);

    public static IEnumerable<Element3D> Create(PlateLook look)
    {
        var tones = look.Dark ? Night : Day;
        var light = new Mesh();
        var dark = new Mesh();

        float halfX = look.Width / 2f;
        float halfY = look.Depth / 2f;
        int across = (int)MathF.Ceiling(look.Width / SquareSize);
        int along = (int)MathF.Ceiling(look.Depth / SquareSize);

        for (int ix = 0; ix < across; ix++)
        {
            for (int iy = 0; iy < along; iy++)
            {
                float x0 = -halfX + ix * SquareSize;
                float y0 = -halfY + iy * SquareSize;
                float x1 = MathF.Min(x0 + SquareSize, halfX);
                float y1 = MathF.Min(y0 + SquareSize, halfY);

                var target = (ix + iy) % 2 == 0 ? light : dark;
                // Wound counter-clockwise seen from above so the plate is lit from the top.
                target.AddTriangle(
                    new Numerics.Vector3(x0, y0, 0),
                    new Numerics.Vector3(x1, y0, 0),
                    new Numerics.Vector3(x1, y1, 0));
                target.AddTriangle(
                    new Numerics.Vector3(x0, y0, 0),
                    new Numerics.Vector3(x1, y1, 0),
                    new Numerics.Vector3(x0, y1, 0));
            }
        }

        if (look.Endless)
        {
            // The plate drawn as the table is, so that nothing shows where one ends - but see-through
            // while it reflects: solid, it lay over the reflections, and the switch did nothing. The
            // plate alone, as in the other modes; the whole table see-through is what Table warns of.
            yield return look.Reflects ? Tile(light, tones.Pale, tones) : Ground(light, tones.Pale, 1f, tones);
            yield return look.Reflects ? Tile(dark, tones.Deep, tones) : Ground(dark, tones.Deep, 1f, tones);
            if (look.Reflects) yield return Below(tones);
            foreach (var band in Table(halfX, halfY, tones))
                yield return band;
        }
        else
        {
            yield return Tile(light, tones.Pale, tones);
            yield return Tile(dark, tones.Deep, tones);
            yield return Outline(halfX, halfY, tones.Edge);
        }

        if (look.Axes)
        {
            // Each axis in two halves, the negative one paler: which way is plus is then plain
            // from any side, where one colour end to end said only where the line was.
            yield return Line(new(-halfX, 0, 0), new(0, 0, 0), Paler(XColour), 1.4);
            yield return Line(new(0, 0, 0), new(halfX, 0, 0), XColour, 1.8);
            yield return Line(new(0, -halfY, 0), new(0, 0, 0), Paler(YColour), 1.4);
            yield return Line(new(0, 0, 0), new(0, halfY, 0), YColour, 1.8);
        }

        if (look.ZAxis)
            yield return Line(new(0, 0, 0), new(0, 0, look.Height), ZColour, 1.8);

        if (look.Labels && Labels(look) is { TriangleCount: > 0 } writing)
            yield return Writing(writing, look.Dark);
    }

    /// <summary>
    /// What is seen through the plate while it reflects, far under any reflection: the background's own
    /// colour, but lit. Against the background itself, which no lamp reaches, the plate stood out as a
    /// paler square whenever the light was not full on the table round it.
    /// </summary>
    private static MeshGeometryModel3D Below(Tones tones)
    {
        const float half = 20_000f, depth = -3_000f;
        var sheet = new Mesh();
        sheet.AddTriangle(new Numerics.Vector3(-half, -half, depth), new Numerics.Vector3(half, -half, depth), new Numerics.Vector3(half, half, depth));
        sheet.AddTriangle(new Numerics.Vector3(-half, -half, depth), new Numerics.Vector3(half, half, depth), new Numerics.Vector3(-half, half, depth));
        var model = Ground(sheet, tones.Behind, 1f, tones);
        // Nothing falls that far down to shade it.
        ((PhongMaterial)model.Material).RenderShadowMap = false;
        return model;
    }

    /// <summary>How many rings the table fades out in, and how far it reaches past the plate.</summary>
    private const int Bands = 10;

    private static float TableReach(float halfX, float halfY) =>
        Math.Clamp(10f * MathF.Max(halfX, halfY), 600f, 1500f);

    /// <summary>
    /// The table round the plate, as 3D Builder had it: the same squares carried on in every
    /// direction, in rings that fade to nothing, so the board has no edge to be seen. The squares
    /// stay in step with the plate's own, and the plate keeps its outline, so the printable area
    /// still shows. Rings rather than a fade per vertex: a phong material takes one colour, and ten
    /// steps a few squares wide read as a smooth fade at any distance the camera usually is.
    ///
    /// Solid, each ring already the colour the see-through plate would show over the background,
    /// faded further toward it. See-through, the table put the whole view through the ordered
    /// transparency pass, and on a maximized window with an NVIDIA card that pass was still running
    /// when the frame was handed over: the squares went missing, or the view came up black.
    ///
    /// It reaches about ten half-plates out, a metre and a half at most: ten-millimetre squares to the horizon
    /// would be millions of triangles, and past that the board is a few pixels a square anyway.
    /// </summary>
    private static IEnumerable<MeshGeometryModel3D> Table(float halfX, float halfY, Tones tones)
    {
        float reach = TableReach(halfX, halfY);
        float inner = MathF.Max(halfX, halfY);
        if (reach <= inner + SquareSize) yield break; // a plate that big is its own table

        int count = (int)MathF.Ceiling(reach / SquareSize);

        var lights = Enumerable.Range(0, Bands).Select(_ => new Mesh()).ToArray();
        var darks = Enumerable.Range(0, Bands).Select(_ => new Mesh()).ToArray();

        // Squares counted from the plate's corner, so the pattern runs on unbroken across its edge.
        for (int ix = -count; ix < count; ix++)
        {
            for (int iy = -count; iy < count; iy++)
            {
                float x0 = -halfX + ix * SquareSize;
                float y0 = -halfY + iy * SquareSize;
                float x1 = x0 + SquareSize;
                float y1 = y0 + SquareSize;

                // Whatever the plate covers is the plate's: the table only fills round it. A
                // square cut by the plate's edge is cut to the part outside it.
                if (x0 >= -halfX && x1 <= halfX && y0 >= -halfY && y1 <= halfY) continue;

                float cx = (x0 + x1) / 2f, cy = (y0 + y1) / 2f;
                float distance = MathF.Sqrt(cx * cx + cy * cy) - inner;
                int band = (int)(MathF.Max(distance, 0f) / (reach - inner) * Bands);
                if (band >= Bands) continue;

                bool lit = (((ix + iy) % 2) + 2) % 2 == 0;
                var target = lit ? lights[band] : darks[band];
                foreach (var (a0, b0, a1, b1) in OutsidePlate(x0, y0, x1, y1, halfX, halfY))
                {
                    target.AddTriangle(new Numerics.Vector3(a0, b0, 0), new Numerics.Vector3(a1, b0, 0), new Numerics.Vector3(a1, b1, 0));
                    target.AddTriangle(new Numerics.Vector3(a0, b0, 0), new Numerics.Vector3(a1, b1, 0), new Numerics.Vector3(a0, b1, 0));
                }
            }
        }

        for (int band = 0; band < Bands; band++)
        {
            // From as solid as the plate at its edge to nothing at the far ring.
            float fade = 1f - (band + 0.5f) / Bands;
            if (lights[band].TriangleCount > 0) yield return Ground(lights[band], tones.Pale, fade, tones);
            if (darks[band].TriangleCount > 0) yield return Ground(darks[band], tones.Deep, fade, tones);
        }
    }

    /// <summary>
    /// The part of a square outside the plate, as up to four rectangles. Only the squares along the
    /// plate's edge are cut at all, and only when the plate is not a whole number of squares.
    /// </summary>
    private static IEnumerable<(float X0, float Y0, float X1, float Y1)> OutsidePlate(
        float x0, float y0, float x1, float y1, float halfX, float halfY)
    {
        if (x1 <= -halfX || x0 >= halfX || y1 <= -halfY || y0 >= halfY)
        {
            yield return (x0, y0, x1, y1);
            yield break;
        }

        if (x0 < -halfX) yield return (x0, y0, -halfX, y1);
        if (x1 > halfX) yield return (halfX, y0, x1, y1);
        float left = MathF.Max(x0, -halfX), right = MathF.Min(x1, halfX);
        if (y0 < -halfY) yield return (left, y0, right, -halfY);
        if (y1 > halfY) yield return (left, halfY, right, y1);
    }

    /// <summary>
    /// How solid the board is. Enough to read as a surface from above, little enough to see a
    /// part through it from below - which is where you look to check what a cut left behind, and
    /// an opaque board simply hid it.
    /// </summary>
    private const float Solidity = 0.55f;

    /// <summary>
    /// A ring of the table: solid, in the colour the see-through plate shows over the background,
    /// taken the given part of the way back toward the background.
    /// </summary>
    private static MeshGeometryModel3D Ground(Mesh mesh, Color colour, float fade, Tones tones)
    {
        byte Mix(byte tile, byte back) => (byte)Math.Round(back + (Solidity * tile + (1 - Solidity) * back - back) * fade);
        var shown = Color.FromRgb(Mix(colour.R, tones.Behind.R), Mix(colour.G, tones.Behind.G), Mix(colour.B, tones.Behind.B));

        return new MeshGeometryModel3D
        {
            Geometry = MeshConverter.ToGeometry(mesh),
            Material = new PhongMaterial
            {
                DiffuseColor = shown.ToColor4(),
                SpecularColor = new SharpDX.Color4(0, 0, 0, 1),
                AmbientColor = new SharpDX.Color4(0.55f * tones.Ambient, 0.55f * tones.Ambient, 0.58f * tones.Ambient, 1f),
                RenderShadowMap = true
            },
            DepthBias = 8,
            // Drawn from above only: solid, it would otherwise hide the part from below, which is
            // where you look to see what a cut left - the reason the plate is see-through.
            CullMode = SharpDX.Direct3D11.CullMode.Back,
            IsHitTestVisible = false
        };
    }

    private static MeshGeometryModel3D Tile(Mesh mesh, Color colour, Tones tones)
    {
        var shade = colour.ToColor4();
        shade.Alpha = Solidity;

        return new MeshGeometryModel3D
        {
            Geometry = MeshConverter.ToGeometry(mesh),
            Material = new PhongMaterial
            {
                DiffuseColor = shade,
                SpecularColor = new SharpDX.Color4(0, 0, 0, 1),
                AmbientColor = new SharpDX.Color4(0.55f * tones.Ambient, 0.55f * tones.Ambient, 0.58f * tones.Ambient, 1f),

                // So a part standing on the board shows in shadow when Shadows is on. Off costs
                // nothing extra - the viewport's own IsShadowMappingEnabled is what runs the pass.
                RenderShadowMap = true
            },
            // The flag as well as the alpha: it is what puts the board through the ordered
            // transparency pass instead of straight into the depth buffer.
            IsTransparent = true,

            // Held a hair further from the camera than everything else, so a part standing on
            // the board does not fight it for pixels. Their surfaces are in the same place by
            // definition - that is what standing on the plate means - and seen from underneath
            // the two tore into stripes. Moving the board down instead would have to be by more
            // than the depth buffer can tell apart, which is a hundredth of a millimetre up
            // close and most of a millimetre across a metre-high model; a bias is measured in
            // what the buffer can tell apart, so one number covers every distance.
            DepthBias = 8,

            // The plate is one-sided geometry viewed from both above and below.
            CullMode = SharpDX.Direct3D11.CullMode.None,
            IsHitTestVisible = false
        };
    }

    /// <summary>
    /// One stretch of an axis.
    ///
    /// The checkerboard says how far, but not from where: every square looks like every other, so
    /// the one point every typed coordinate is measured from was the one point on the plate you
    /// could not see. Coloured as the axis indicator in the corner and the manipulator arrows are,
    /// since the whole point is that red is X and green is Y wherever you meet them.
    /// </summary>
    private static LineGeometryModel3D Line(SharpDX.Vector3 from, SharpDX.Vector3 to, Color colour, double thickness)
    {
        var builder = new LineBuilder();
        builder.AddLine(from, to);

        return new LineGeometryModel3D
        {
            Geometry = builder.ToLineGeometry3D(),
            Color = colour,
            Thickness = thickness,

            // No bias of its own, while the board carries eight: the line and the board are in
            // the same plane by definition, and without that difference they would fight for
            // every pixel along their whole length.
            IsHitTestVisible = false
        };
    }

    /// <summary>Halfway to the plate's own grey.</summary>
    private static Color Paler(Color colour) => Color.FromRgb(
        (byte)((colour.R + 0xE6) / 2), (byte)((colour.G + 0xE8) / 2), (byte)((colour.B + 0xEC) / 2));

    /// <summary>A border so the printable area is unmistakable even when the plate is empty.</summary>
    private static LineGeometryModel3D Outline(float halfX, float halfY, Color colour)
    {
        var builder = new LineBuilder();
        var corners = new[]
        {
            new SharpDX.Vector3(-halfX, -halfY, 0), new SharpDX.Vector3(halfX, -halfY, 0),
            new SharpDX.Vector3(halfX, halfY, 0), new SharpDX.Vector3(-halfX, halfY, 0)
        };
        for (int i = 0; i < 4; i++)
            builder.AddLine(corners[i], corners[(i + 1) % 4]);

        return new LineGeometryModel3D
        {
            Geometry = builder.ToLineGeometry3D(),
            Color = colour,
            Thickness = 1.2,
            IsHitTestVisible = false
        };
    }

    /// <summary>
    /// The step between labels, in the unit they are written in: a round 1, 2 or 5 times a power
    /// of ten, giving about four along half the plate - 50 mm on a 200 mm bed, 1 in on the same bed
    /// in inches.
    /// </summary>
    public static float LabelStep(float halfSpanMm, float unitMillimetres)
    {
        float span = halfSpanMm / MathF.Max(unitMillimetres, 1e-6f);
        float rough = span / 4f;
        if (!(rough > 0f)) return 1f;

        float power = MathF.Pow(10f, MathF.Floor(MathF.Log10(rough)));
        foreach (float nice in new[] { 1f, 2f, 5f, 10f })
            if (nice * power >= rough) return nice * power;

        return 10f * power;
    }

    /// <summary>
    /// The distances along the positive X and Y axes, as flat lettering lying on the board: in
    /// front of the X axis and to the left of the Y axis, so they never sit on a line.
    /// </summary>
    private static Mesh Labels(PlateLook look)
    {
        var pieces = new List<Mesh>();
        float halfX = look.Width / 2f, halfY = look.Depth / 2f;
        float height = MathF.Max(MathF.Min(look.Width, look.Depth) / 40f, 2f);
        float gap = height * 0.8f;

        float step = LabelStep(MathF.Max(halfX, halfY), look.UnitMillimetres);
        float stepMm = step * look.UnitMillimetres;

        // On an endless table they go on past the plate, half way to where it has faded out.
        if (look.Endless)
        {
            float far = TableReach(halfX, halfY) / 2f;
            halfX = MathF.Max(halfX, far);
            halfY = MathF.Max(halfY, far);
        }

        for (int i = 0; i * stepMm <= halfX + 1e-3f; i++)
            Add(Text(i * step), i * stepMm, -gap - height / 2f, centred: true);

        for (int i = 1; i * stepMm <= halfY + 1e-3f; i++)
            Add(Text(i * step), -gap, i * stepMm, centred: false);

        return Mesh.Combine(pieces);

        string Text(float value) =>
            value.ToString("0.###", CultureInfo.CurrentCulture) + " " + look.UnitLabel;

        void Add(string text, float x, float y, bool centred)
        {
            var glyphs = GlyphOutlines.Build(text, "Segoe UI", height, bold: false);
            if (glyphs.Count == 0) return;

            var shapes = glyphs.Select(g => new TextShape(g.Outline, g.Holes)).ToList();
            var flat = TextSolid.Extrude(shapes, 0f, 0.04f);
            var reach = flat.ComputeBounds();

            // Centred under its tick on the X axis; ending just short of the Y axis beside its own.
            float shiftX = centred ? x - reach.Center.X : x - reach.Max.X;
            float shiftY = y - reach.Center.Y;
            pieces.Add(MeshTransform.Transformed(flat, Numerics.Matrix4x4.CreateTranslation(shiftX, shiftY, 0.02f)));
        }
    }

    private static MeshGeometryModel3D Writing(Mesh mesh, bool dark) => new()
    {
        Geometry = MeshConverter.ToGeometry(mesh),
        Material = new PhongMaterial
        {
            DiffuseColor = dark ? new SharpDX.Color4(0.66f, 0.69f, 0.73f, 1f) : new SharpDX.Color4(0.36f, 0.38f, 0.42f, 1f),
            AmbientColor = dark ? new SharpDX.Color4(0.45f, 0.46f, 0.48f, 1f) : new SharpDX.Color4(0.30f, 0.31f, 0.34f, 1f),
            SpecularColor = new SharpDX.Color4(0, 0, 0, 1)
        },
        IsHitTestVisible = false
    };
}
