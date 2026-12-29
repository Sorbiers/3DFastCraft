using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Scenery;

public enum PoleKind
{
    [ShownAs("Telegraph pole")] Telegraph,
    [ShownAs("Street lamp")] Street,
    [ShownAs("Street lamp, two arms")] Double,
    [ShownAs("Lantern")] Lantern
}

/// <summary>
/// A pole beside a road or a track: a telegraph pole with its crossarms, or a lamp, with a channel for the wire of a
/// light if wanted. Printed lying down, every part of it from the plate up, so there is nothing to support.
/// </summary>
public sealed class Pole : Generator<Pole.Settings>
{
    public override string Id => "scenery.pole";
    public override int Version => 1;
    public override string Category => "Model railroad";
    public override string Title => "Pole and lamp";
    public override string Summary => "A telegraph pole, a street lamp or a lantern for a model railroad, with a channel for an LED's wire if wanted.";

    public sealed record Settings(
        [Choice("Type")] PoleKind Kind = PoleKind.Telegraph,
        [Length("Height", 10, 250, Hint = "Of the model, from the ground. 1:87 is 11.5 mm to a meter.")] float Height = 86f,
        [Length("Thickness", 0.8, 12, Hint = "At the ground")] float Thickness = 2.4f,
        [Number("Thinner at the top", 0, 50, UnitText = "%", Hint = "Compared with the ground")] float Taper = 25f,
        [Count("Crossarms", 1, 6), ShowWhen(nameof(Kind), PoleKind.Telegraph)] int Arms = 2,
        [Length("Crossarm length", 4, 80), ShowWhen(nameof(Kind), PoleKind.Telegraph)] float ArmLength = 24f,
        [Count("Insulators", 0, 10, Hint = "On each crossarm"), ShowWhen(nameof(Kind), PoleKind.Telegraph)] int Insulators = 4,
        [Length("Arm reach", 3, 80, Hint = "From the pole to the lamp"), ShowWhen(nameof(Kind), PoleKind.Street, PoleKind.Double)] float Reach = 16f,
        [Length("Lamp size", 2, 30), ShowWhen(nameof(Kind), PoleKind.Street, PoleKind.Double, PoleKind.Lantern)] float Lamp = 7f,
        [Length("Wire channel", 0, 3, Hint = "A groove up the back for the wires of a small LED, and a hollow for it in the lamp. 0 for none."),
         ShowWhen(nameof(Kind), PoleKind.Street, PoleKind.Double, PoleKind.Lantern)] float Channel = 0f,
        [Choice("Stands on", Group = "Foot", Hint = "A foot to glue down, or a spike to push into foam")] FootKind Foot = FootKind.Round,
        [Length("Foot size", 4, 60, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Round)] float FootSize = 14f,
        [Length("Foot thickness", 0.8, 8, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Round)] float FootThickness = 2f,
        [Clearance("Foot fit", 0, 0.6, Group = "Foot", Fit = PrinterFit.Press), ShowWhen(nameof(Foot), FootKind.Round)] float Fit = 0.1f,
        [Length("Spike length", 3, 40, Group = "Foot"), ShowWhen(nameof(Foot), FootKind.Spike)] float Spike = 12f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Telegraph pole, HO", Default),
        ("Street lamp, HO", Default with { Kind = PoleKind.Street, Height = 80 }),
        ("Street lamp with an LED, HO", Default with { Kind = PoleKind.Street, Height = 80, Thickness = 3, Channel = 1 }),
        ("Lantern, HO", Default with { Kind = PoleKind.Lantern, Height = 46, Thickness = 2, Lamp = 6, FootSize = 10 }),
        ("Telegraph pole, N", Default with { Height = 47, Thickness = 1.6f, ArmLength = 13, Insulators = 2, FootSize = 9, FootThickness = 1.4f }),
        ("Telegraph pole, O", Default with { Height = 156, Thickness = 4.4f, ArmLength = 44, FootSize = 24, FootThickness = 3 }),
    ];

    /// <summary>The thinnest thing worth laying: two lines of a fine nozzle side by side, or one fat one of a coarse.</summary>
    private static float Line(Printer printer) => MathF.Max(MathF.Min(2f * printer.Nozzle, 0.8f), 1.2f * printer.Nozzle);

    /// <summary>Across the flats at a height.</summary>
    private static float At(Settings s, float y) => s.Thickness * (1f - s.Taper / 100f * Math.Clamp(y / s.Height, 0f, 1f));

    private static float Groove(Settings s) => s.Kind == PoleKind.Telegraph ? 0f : s.Channel;

    /// <summary>What is made of the crossarms: how tall, how thick, how wide a peg, and from one arm to the next.</summary>
    private static (float Tall, float Thick, float Peg, float Pitch) Arm(Settings s, Printer printer)
    {
        float top = At(s, s.Height), line = Line(printer);
        float tall = MathF.Max(line, 0.5f * s.Thickness), peg = MathF.Max(line, 0.35f * s.Thickness);
        return (tall, MathF.Max(line, 0.6f * top), peg, tall + 2.8f * peg);
    }

    /// <summary>The arm of a lamp: how wide and thick, and the radius it comes out of the pole by.</summary>
    private static (float Wide, float Thick, float Bend) Bracket(Settings s, Printer printer)
    {
        float top = At(s, s.Height), line = Line(printer), c = Groove(s);
        float wide = MathF.Max(line, MathF.Max(0.6f * top, c > 0 ? c + line : 0f));
        return (wide, MathF.Max(line, MathF.Max(0.6f * top, c > 0 ? c + 0.6f : 0f)), MathF.Max(wide, MathF.Min(0.6f * s.Reach, 0.25f * s.Height)));
    }

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        float top = At(s, s.Height), line = Line(printer);
        if (top < line - 1e-3f) yield return $"The pole is too thin at the top for your nozzle, which wants {line:0.##} mm. Make it thicker, or taper it less.";
        else if (s.Height < 5f * s.Thickness) yield return $"Too short for its thickness: at least {5f * s.Thickness:0.#} mm high.";
        else if (Groove(s) > 0 && top < Groove(s) + line - 1e-3f) yield return $"The pole is too thin for that wire channel: it wants {Groove(s) + line:0.##} mm at the top.";
        else if (Standing.Problem(s.Foot, s.FootSize, s.Thickness, s.Thickness, s.Fit) is { } foot) yield return foot;
        else if (s.Kind == PoleKind.Telegraph)
        {
            var arm = Arm(s, printer);
            if (s.ArmLength < 2f * s.Thickness) yield return $"The crossarms are too short for the pole: at least {2f * s.Thickness:0.#} mm.";
            else if (s.Insulators > 1 && (s.ArmLength - arm.Peg) / (s.Insulators - 1) < 1.8f * arm.Peg) yield return "That many insulators do not fit on a crossarm. Fewer, or a longer one.";
            else if (s.Arms * arm.Pitch > 0.6f * s.Height) yield return "That many crossarms do not fit on the pole.";
        }
        else if (s.Kind == PoleKind.Lantern)
        {
            if (s.Height < 4f * s.Lamp) yield return $"The lantern is too large for the pole: at most {s.Height / 4f:0.#} mm.";
            else if (s.Lamp < 1.6f * top) yield return $"The lantern is too small for the pole: at least {1.6f * top:0.#} mm.";
        }
        else
        {
            var (wide, _, bend) = Bracket(s, printer);
            if (s.Reach < bend + wide) yield return $"The arm is too short for its thickness: at least {bend + wide:0.#} mm.";
            else if (s.Lamp < 2f * wide) yield return $"The lamp is too small for its arm: at least {2f * wide:0.#} mm.";
            else if (bend + 2f * s.Lamp > 0.8f * s.Height) yield return "The pole is too short for that lamp and arm.";
        }
    }

    protected override IEnumerable<string> Describe(Settings s, float modelScale) => Standing.Real(s.Height, modelScale);

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        float c = Groove(s), end = s.Height;
        var pieces = new List<Mesh>();
        var cuts = new List<Mesh>();

        if (s.Kind == PoleKind.Telegraph) Crossarms(s, printer, pieces);
        else if (s.Kind == PoleKind.Lantern) end = Lantern(s, c, pieces, cuts);
        else end = Brackets(s, printer, c, pieces, cuts);

        // Eight-sided, a flat of it on the plate all the way up however it tapers.
        List<Vector2> Section(float y) => Shapes.Polygon(At(s, y), 8, new Vector2(0, At(s, y) / 2f));
        pieces.Add(Standing.Laid(Shapes.Loft([(0f, Section(0)), (end, Section(end))])));
        if (s.Foot == FootKind.Spike) pieces.Add(Standing.Spike(0.8f * s.Thickness, 0.8f * s.Thickness, s.Spike));

        if (c > 0)
        {
            List<Vector2> Slot(float y) => Shapes.Rect(-c / 2f, At(s, y) - c, c / 2f, s.Thickness + 5f);
            cuts.Add(Standing.Laid(Shapes.Loft([(-1f, Slot(0)), (0f, Slot(0)), (end, Slot(end)), (end + 0.5f, Slot(end))])));
        }

        token.ThrowIfCancellationRequested();
        var pole = Shapes.Subtract(Shapes.Union(pieces), cuts);

        string name = s.Kind switch { PoleKind.Telegraph => "Telegraph pole", PoleKind.Lantern => "Lantern", _ => "Street lamp" };
        var parts = Standing.Set([new GeneratedPart(name, pole, Role: "pole")], s.Foot, s.FootSize, s.FootThickness,
            Shapes.Polygon(s.Thickness + 2f * s.Fit, 8), s.Thickness, s.Spike);

        var notes = new List<string> { "Printed lying down, so that it does not snap between its layers." };
        if (c > 0) notes.Add("Lay the LED's wires in the channel, with a drop of glue here and there. Use a low-voltage LED with its resistor.");
        return new Generated(parts, notes);
    }

    private static void Crossarms(Settings s, Printer printer, List<Mesh> pieces)
    {
        var (tall, thick, peg, pitch) = Arm(s, printer);
        for (int i = 0; i < s.Arms; i++)
        {
            float y = s.Height - tall - i * pitch;
            pieces.Add(Shapes.Box(-s.ArmLength / 2f, y - tall / 2f, 0, s.ArmLength / 2f, y + tall / 2f, thick));
            for (int n = 0; n < s.Insulators; n++)
            {
                float x = s.Insulators == 1 ? -s.ArmLength / 2f + peg / 2f : (n / (s.Insulators - 1f) - 0.5f) * (s.ArmLength - peg);
                // The one in the middle would be inside the pole.
                if (MathF.Abs(x) < s.Thickness / 2f + 0.8f * peg) continue;
                pieces.Add(Shapes.Box(x - peg / 2f, y, 0, x + peg / 2f, y + tall / 2f + 1.4f * peg, 0.9f * thick));
            }
        }
    }

    /// <summary>One arm, or one to each side. Returns where the pole ends and they begin.</summary>
    private static float Brackets(Settings s, Printer printer, float c, List<Mesh> pieces, List<Mesh> cuts)
    {
        var (wide, thick, bend) = Bracket(s, printer);
        float end = s.Height - bend, half = wide / 2f, L = s.Lamp, tall = MathF.Max(0.4f * L, wide);
        float deep = MathF.Max(0.5f * L, thick), under = s.Height + half - tall;
        const float into = 1f;

        // Up out of the pole, round, and along: a strip so wide either side of that line.
        List<Vector2> Strip(float by, float to)
        {
            const int steps = 16;
            var outer = new List<Vector2> { new(-by, end - into) };
            var inner = new List<Vector2> { new(by, end - into) };
            for (int i = 0; i <= steps; i++)
            {
                float a = MathF.PI - MathF.PI / 2f * i / steps;
                var way = new Vector2(MathF.Cos(a), MathF.Sin(a));
                outer.Add(new Vector2(bend, end) + (bend + by) * way);
                inner.Add(new Vector2(bend, end) + (bend - by) * way);
            }
            outer.Add(new(to, s.Height + by));
            inner.Add(new(to, s.Height - by));
            inner.Reverse();
            return [.. outer, .. inner];
        }

        foreach (int side in s.Kind == PoleKind.Double ? new[] { 1, -1 } : [1])
        {
            List<Vector2> To(IEnumerable<Vector2> outline) => outline.Select(p => new Vector2(p.X * side, p.Y)).ToList();
            pieces.Add(Shapes.Prism(To(Strip(half, s.Reach + 0.2f * L)), 0, thick));
            pieces.Add(Shapes.Prism(To([
                new(s.Reach, under), new(s.Reach + L, under), new(s.Reach + L, under + 0.5f * tall),
                new(s.Reach + 0.8f * L, under + tall), new(s.Reach, under + tall)]), 0, deep));
            if (c <= 0) continue;

            cuts.Add(Shapes.Prism(To(Strip(c / 2f, s.Reach + 0.4f * L)), thick - c, deep + 5f));
            // Open below, for the light, and at the back, for the wires.
            float sill = MathF.Min(0.6f, 0.25f * deep);
            cuts.Add(Shapes.Prism(To(Shapes.Rect(s.Reach + 0.2f * L, under - 1f, s.Reach + 0.8f * L, under + 0.6f * tall)), sill, deep + 5f));
        }
        return end;
    }

    /// <summary>A lantern on the top. Returns where the pole ends.</summary>
    private static float Lantern(Settings s, float c, List<Mesh> pieces, List<Mesh> cuts)
    {
        float L = s.Lamp, low = s.Height - 1.1f * L, deep = MathF.Max(0.7f * L, At(s, low));
        List<Vector2> Glass(float by) => [new(-0.3f * L * by, low + 1.1f * L * (1 - by)), new(0.3f * L * by, low + 1.1f * L * (1 - by)), new(0.5f * L * by, low + 1.1f * L * by), new(-0.5f * L * by, low + 1.1f * L * by)];
        pieces.Add(Shapes.Prism([
            new(-0.3f * L, low), new(0.3f * L, low), new(0.5f * L, s.Height), new(0.62f * L, s.Height), new(0.15f * L, s.Height + 0.4f * L),
            new(-0.15f * L, s.Height + 0.4f * L), new(-0.62f * L, s.Height), new(-0.5f * L, s.Height)], 0, deep));
        if (c > 0)
        {
            // Hollow from the back, with a thin front that lets the light through.
            cuts.Add(Shapes.Prism(Glass(0.75f), MathF.Min(0.8f, 0.3f * deep), deep + 5f));
            cuts.Add(Shapes.Box(-c / 2f, low - 0.5f, At(s, low) - c, c / 2f, low + 0.5f * L, deep + 5f));
        }
        return low + 0.2f * L;
    }
}
