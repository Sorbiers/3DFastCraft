using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Mechanisms;

/// <summary>A compression spring with flat ends, to a diameter and a length.</summary>
public sealed class Spring : Generator<Spring.Settings>
{
    /// <summary>What is left between two coils at their closest, so that they print apart.</summary>
    private const float LeastGap = 0.3f;

    public override string Id => "mechanism.spring";
    public override int Version => 1;
    public override string Category => "Mechanisms";
    public override string Title => "Spring";
    public override string Summary => "A spring to push with, its ends flat so that it stands.";

    public sealed record Settings(
        [Length("Diameter", 5, 120, Size = SizeAxis.XY, Hint = "Over the outside of the coils")] float Diameter = 20f,
        [Length("Length", 5, 200, Size = SizeAxis.Z, Hint = "How tall it stands with nothing pushing on it")] float Length = 40f,
        [Length("Wire", 1, 15, Hint = "How thick the wire is. Twice as thick is about sixteen times as stiff.")] float Wire = 2.4f,
        [Number("Turns", 2, 40, Hint = "The flat ends included. More turns make a softer spring.")] float Turns = 6f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Pen spring, larger than life", Default with { Diameter = 12, Length = 50, Wire = 1.6f, Turns = 10 }),
        ("Soft and wide", Default with { Diameter = 40, Length = 60, Wire = 3, Turns = 6 }),
        ("Short and stiff", Default with { Diameter = 25, Length = 30, Wire = 4, Turns = 3.5f })
    ];

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        if (s.Diameter < 3f * s.Wire) yield return $"The wire is too thick to wind this small: a diameter of at least {3f * s.Wire:0.#} mm.";
        else if (ReadyShapes.SpringGap(s.Wire, s.Turns, s.Length) < LeastGap)
        {
            float most = MathF.Floor(10f * (s.Length * (1f - ReadyShapes.SpringEnd) / (s.Wire + LeastGap) + 2f * ReadyShapes.SpringEnd)) / 10f;
            yield return most >= 2f
                ? $"The coils would touch. At most {most:0.#} turns in this length, or a thinner wire."
                : "The coils would touch. Make it longer, or the wire thinner.";
        }
    }

    protected override IEnumerable<string> Describe(Settings s, float modelScale)
    {
        // Pushed shut, every turn lies on the one below.
        yield return $"Pushes in by up to {MathF.Max(0f, s.Length - s.Wire * s.Turns):0.#} mm";
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        var notes = new List<string> { "Print it standing, with support between the coils. PETG or nylon springs back; PLA stays bent after a while." };
        if (s.Wire < 3f * printer.Nozzle) notes.Add($"The wire is under three lines thick and will break easily: {3f * printer.Nozzle:0.#} mm or more is better.");
        return new Generated([new GeneratedPart($"Spring {s.Diameter:0.#} x {s.Length:0.#}", ReadyShapes.Spring(s.Diameter, s.Wire, s.Turns, s.Length), Role: "spring")], notes);
    }
}
