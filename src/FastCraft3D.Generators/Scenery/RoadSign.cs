using System.Numerics;
using FastCraft3D.Generators.Calibration;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Scenery;

public enum SignKind
{
    [ShownAs("Stop sign")] Stop,
    Yield,
    [ShownAs("Speed limit, round")] SpeedRound,
    [ShownAs("Speed limit, rectangular")] SpeedRectangular,
    [ShownAs("Warning, triangle")] WarningTriangle,
    [ShownAs("Warning, diamond")] WarningDiamond,
    [ShownAs("No entry")] NoEntry,
    [ShownAs("Railroad crossing")] Crossing,
    [ShownAs("Blank board")] Blank
}

/// <summary>
/// A road sign on its post, printed on its back with what is on it raised, each color a part of its own. Letters are
/// drawn in pixels a nozzle can lay, as on the test prints: a typeface seven millimetres wide has strokes it cannot.
/// </summary>
public sealed class RoadSign : Generator<RoadSign.Settings>
{
    public override string Id => "scenery.sign";
    public override int Version => 1;
    public override string Category => "Model railroad";
    public override string Title => "Road sign";
    public override string Summary => "A road sign on its post for a model railroad or a street: stop, yield, speed limit, warning, railroad crossing or a blank board.";

    public sealed record Settings(
        [Choice("Sign")] SignKind Sign = SignKind.Stop,
        [Count("Speed", 5, 130), ShowWhen(nameof(Sign), SignKind.SpeedRound, SignKind.SpeedRectangular)] int Speed = 50,
        [Length("Sign width", 3, 120, Hint = "Of the model. A stop sign 75 cm wide is 8.6 mm at 1:87.")] float Size = 9f,
        [Length("Height", 3, 250, Hint = "From the ground to the lower edge of the sign")] float Height = 24f,
        [Length("Post width", 0.8, 12)] float Post = 1.6f,
        [Length("Thickness", 0.6, 6, Hint = "Of the sign and its post")] float Thickness = 1.2f,
        [Length("Raised by", 0.2, 2, Hint = "How far the letters and the border stand out")] float Relief = 0.4f,
        [Toggle("Colors as parts", Hint = "The border and the letters as parts of their own, for a printer with several filaments. Off, it is one part to paint.")] bool Colours = true,
        [Choice("Stands on", Group = "Foot", Hint = "A foot to glue down, or a spike to push into foam")] FootKind Foot = FootKind.Round,
        [Length("Foot size", 4, 60, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Round)] float FootSize = 9f,
        [Length("Foot thickness", 0.8, 8, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Round)] float FootThickness = 1.6f,
        [Clearance("Foot fit", 0, 0.6, Group = "Foot", Fit = PrinterFit.Press), ShowWhen(nameof(Foot), FootKind.Round)] float Fit = 0.1f,
        [Length("Spike length", 3, 40, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Spike)] float Spike = 8f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Stop, HO", Default),
        ("Speed limit 50, HO", Default with { Sign = SignKind.SpeedRound, Size = 8 }),
        ("Railroad crossing, HO", Default with { Sign = SignKind.Crossing, Size = 14, Height = 26, Post = 2 }),
        ("Warning, N", Default with { Sign = SignKind.WarningTriangle, Size = 6, Height = 13, Post = 1, Thickness = 1, FootSize = 6, FootThickness = 1.2f }),
        ("Stop, O", Default with { Size = 16, Height = 44, Post = 2.4f, Thickness = 1.6f, FootSize = 15, FootThickness = 2.4f }),
        ("Stop, 1:12", Default with { Size = 63, Height = 175, Post = 6, Thickness = 3, Relief = 0.8f, FootSize = 50, FootThickness = 4 }),
    ];

    private static readonly Vector3 Red = new(0.78f, 0.12f, 0.13f), White = new(0.95f, 0.95f, 0.94f), Black = new(0.12f, 0.12f, 0.13f), Yellow = new(0.98f, 0.79f, 0.10f);

    /// <summary>How tall the sign is.</summary>
    private static float Tall(Settings s) => s.Sign switch
    {
        SignKind.Yield or SignKind.WarningTriangle => 0.866f * s.Size,
        SignKind.SpeedRectangular => 1.25f * s.Size,
        SignKind.Blank => 0.6f * s.Size,
        _ => s.Size
    };

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        if (s.Post > 0.5f * s.Size) yield return $"The post is too wide for the sign: at most {0.5f * s.Size:0.#} mm.";
        else if (Standing.Problem(s.Foot, s.FootSize, s.Post, s.Thickness, s.Fit) is { } foot) yield return foot;
        else if (s.Foot == FootKind.Round && s.Height < s.FootThickness + 1f) yield return "The sign would stand in its foot. Make the post longer, or the foot thinner.";
    }

    protected override IEnumerable<string> Describe(Settings s, float modelScale) => Standing.Real(s.Height + Tall(s), modelScale);

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        float S = s.Size, T = s.Thickness, line = printer.Nozzle, edge = MathF.Max(line, 0.05f * S);
        var middle = new Vector2(0, s.Height + Tall(s) / 2f);
        var notes = new List<string>();

        List<Vector2> Outline(float by) => s.Sign switch
        {
            SignKind.Stop => Shapes.Polygon(S * by, 8, middle),
            SignKind.SpeedRound or SignKind.NoEntry => Shapes.Circle(S * by / 2f, middle, Shapes.Sides(S / 2f)),
            SignKind.Yield => Triangle(-by),
            SignKind.WarningTriangle => Triangle(by),
            SignKind.WarningDiamond => [middle + new Vector2(0, -S * by / 2f), middle + new Vector2(S * by / 2f, 0), middle + new Vector2(0, S * by / 2f), middle + new Vector2(-S * by / 2f, 0)],
            _ => Shapes.Rect(-S / 2f + (1 - by) * S / 2f, middle.Y - Tall(s) / 2f + (1 - by) * S / 2f, S / 2f - (1 - by) * S / 2f, middle.Y + Tall(s) / 2f - (1 - by) * S / 2f)
        };

        // About where its corners balance, so that a smaller one is as far in from every side. Less than nought points down.
        List<Vector2> Triangle(float by)
        {
            var about = middle - new Vector2(0, MathF.Sign(by) * Tall(s) / 6f);
            float r = S / MathF.Sqrt(3f) * by;
            return [about + r * new Vector2(0, 1), about + r * new Vector2(-0.8660254f, -0.5f), about + r * new Vector2(0.8660254f, -0.5f)];
        }

        Mesh plate;
        if (s.Sign == SignKind.Crossing)
        {
            var board = Shapes.Box(-S / 2f, -0.085f * S, 0, S / 2f, 0.085f * S, T);
            plate = Shapes.Union(new[] { 45f, -45f }.Select(a => Shapes.Moved(Shapes.Turned(board, a * MathF.PI / 180f), 0, middle.Y, 0)).ToList());
        }
        else plate = Shapes.Prism(Outline(1f), 0, T);
        var pieces = new List<Mesh> { plate, Shapes.Box(-s.Post / 2f, 0, 0, s.Post / 2f, middle.Y, T) };
        if (s.Foot == FootKind.Spike) pieces.Add(Standing.Spike(s.Post, T, s.Spike));

        Mesh Ring(float outer, float inner) => Shapes.Prism(Outline(outer), [Outline(inner)], T, T + s.Relief);
        float thin = MathF.Max(0.3f, 0.94f - 2f * edge / S);
        // The sides of a triangle and a diamond are nearer the middle than its corners, so the same border takes more off.
        float slanted = MathF.Max(0.3f, 0.94f - 2f * edge / S * (s.Sign == SignKind.WarningDiamond ? 1.414f : 1.732f));

        Mesh? Text(string text, float wide, float tall, float y)
        {
            float pixel = PixelText.Fit(text, wide, tall, float.MaxValue);
            if (pixel < 0.75f * line)
            {
                notes.Add("The letters would be finer than your nozzle can lay, so they are left out. A larger sign has them.");
                return null;
            }
            var letters = Shapes.Union(PixelText.Boxes(text, pixel, T - 0.1f, T + s.Relief));
            return Shapes.Moved(Shapes.Intersect(letters, Shapes.Box(-S, -S, T, S, S, T + s.Relief + 1f)), 0, y, 0);
        }

        List<Mesh> Mark(float tall, float y)
        {
            float w = MathF.Max(line, 0.16f * tall);
            return [Shapes.Box(-w / 2f, y - 0.15f * tall, T, w / 2f, y + 0.5f * tall, T + s.Relief), Shapes.Box(-w / 2f, y - 0.5f * tall, T, w / 2f, y - 0.5f * tall + MathF.Min(w, 0.25f * tall), T + s.Relief)];
        }

        // What is raised, first in the second filament and then in the third.
        string speed = s.Speed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (Vector3, (Vector3 Colour, List<Mesh> Raised), (Vector3 Colour, List<Mesh> Raised)) painted = s.Sign switch
        {
            SignKind.Stop => (Red, (White, Some(Ring(0.94f, thin), Text("STOP", 0.76f * S, 0.4f * S, middle.Y))), (White, [])),
            SignKind.Yield => (White, (Red, Some(Ring(0.94f, 0.6f))), (White, [])),
            SignKind.SpeedRound => (White, (Red, Some(Ring(0.94f, 0.74f))), (Black, Some(Text(speed, 0.56f * S, 0.4f * S, middle.Y)))),
            SignKind.SpeedRectangular => (White, (Black, Some(Ring(0.94f, thin), Text(speed, 0.66f * S, 0.6f * S, middle.Y))), (White, [])),
            SignKind.WarningTriangle => (White, (Red, Some(Ring(0.94f, MathF.Min(0.7f, slanted)))), (Black, Mark(0.34f * S, middle.Y - Tall(s) / 8f))),
            SignKind.WarningDiamond => (Yellow, (Black, Some([Ring(0.94f, slanted), .. Mark(0.42f * S, middle.Y)])), (White, [])),
            SignKind.NoEntry => (Red, (White, [Shapes.Box(-0.35f * S, middle.Y - 0.09f * S, T, 0.35f * S, middle.Y + 0.09f * S, T + s.Relief)]), (White, [])),
            SignKind.Blank => (White, (Black, Some(Ring(0.94f, thin))), (White, [])),
            _ => (White, (White, []), (White, []))
        };
        var (ground, first, second) = painted;

        token.ThrowIfCancellationRequested();
        var parts = new List<GeneratedPart>();
        if (s.Colours)
        {
            parts.Add(new GeneratedPart("Road sign", Shapes.Union(pieces), Role: "sign") { Colour = ground });
            if (first.Raised.Count > 0) parts.Add(new GeneratedPart("Sign border", Shapes.Union(first.Raised), Role: "border") { Colour = first.Colour, Filament = 2 });
            if (second.Raised.Count > 0) parts.Add(new GeneratedPart("Sign letters", Shapes.Union(second.Raised), Role: "letters") { Colour = second.Colour, Filament = 3 });
        }
        else
        {
            // Raised out of the sign and not only laid on it, or the two would share a face and nothing more.
            var raised = first.Raised.Concat(second.Raised).Select(m => MeshTransform.Transformed(m, Matrix4x4.CreateTranslation(0, 0, -T) * Matrix4x4.CreateScale(1, 1, (s.Relief + 0.2f) / s.Relief) * Matrix4x4.CreateTranslation(0, 0, T - 0.2f)));
            parts.Add(new GeneratedPart("Road sign", Shapes.Union([.. pieces, .. raised]), Role: "sign") { Colour = ground });
        }

        notes.Add("Printed on its back. Without several filaments, change the color at the height where the letters begin, or paint them.");
        return new Generated(Standing.Set(parts, s.Foot, s.FootSize, s.FootThickness,
            Shapes.Rect(-s.Post / 2f - s.Fit, -T / 2f - s.Fit, s.Post / 2f + s.Fit, T / 2f + s.Fit), T, s.Spike), notes);
    }

    private static List<Mesh> Some(params Mesh?[] pieces) => pieces.OfType<Mesh>().ToList();
}
