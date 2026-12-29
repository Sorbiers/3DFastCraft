using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Clips;

public enum OrganizerKind
{
    [ShownAs("Desk comb")] Comb,
    [ShownAs("Winder")] Winder,
    [ShownAs("Bundle ring")] Ring
}

/// <summary>
/// Three ways to keep cables in order: a comb that holds their ends at the edge of a desk, a card to wind one on, and
/// a ring to snap round a bundle. All of one outline stood up from the plate, so they print without support.
/// </summary>
public sealed class CableOrganizer : Generator<CableOrganizer.Settings>
{
    public override string Id => "clip.organizer";
    public override int Version => 1;
    public override string Category => "Clips";
    public override string Title => "Cable organizer";
    public override string Summary => "Keeps cables in order: a comb for the edge of a desk, a card to wind a cable on, or a ring round a bundle.";

    public sealed record Settings(
        [Choice("Type")] OrganizerKind Kind = OrganizerKind.Comb,
        [Length("Cable", 2, 20, Hint = "The cable's diameter"), ShowWhen(nameof(Kind), OrganizerKind.Comb, OrganizerKind.Winder)] float Cable = 5f,
        [Count("Cables", 1, 12), ShowWhen(nameof(Kind), OrganizerKind.Comb)] int Count = 5,
        [Length("Depth", 6, 60, Hint = "Along the cables"), ShowWhen(nameof(Kind), OrganizerKind.Comb)] float Depth = 16f,
        [Choice("Screw", Hint = "None for double-sided tape"), ShowWhen(nameof(Kind), OrganizerKind.Comb)] ScrewHole Screw = ScrewHole.None,
        [Length("Length", 30, 200), ShowWhen(nameof(Kind), OrganizerKind.Winder)] float Length = 80f,
        [Length("Width", 25, 120), ShowWhen(nameof(Kind), OrganizerKind.Winder)] float Width = 45f,
        [Length("Thickness", 1.6, 10), ShowWhen(nameof(Kind), OrganizerKind.Winder)] float Thickness = 3f,
        [Length("Bundle", 5, 80, Hint = "The diameter of all the cables together"), ShowWhen(nameof(Kind), OrganizerKind.Ring)] float Bundle = 20f,
        [Wall("Wall", 1.2, 6), ShowWhen(nameof(Kind), OrganizerKind.Ring, OrganizerKind.Comb)] float Wall = 2.4f,
        [Length("Ring width", 4, 40), ShowWhen(nameof(Kind), OrganizerKind.Ring)] float RingWidth = 10f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Phone and USB cables", Default with { Cable = 4 }),
        ("Desk comb, screwed down", Default with { Screw = ScrewHole.M4 }),
        ("Earphone winder", Default with { Kind = OrganizerKind.Winder, Cable = 2.5f, Length = 50, Width = 32, Thickness = 2.4f }),
        ("Extension cord winder", Default with { Kind = OrganizerKind.Winder, Cable = 8, Length = 160, Width = 90, Thickness = 5 }),
        ("Bundle behind a desk", Default with { Kind = OrganizerKind.Ring, Bundle = 30, Wall = 2.4f, RingWidth = 12 })
    ];

    /// <summary>The mouth of a slot, of the cable: narrower, so that it snaps in and stays.</summary>
    private const float Mouth = 0.75f;

    private static float HoleOf(ScrewHole screw) => screw switch { ScrewHole.M3 => 3.4f, ScrewHole.M4 => 4.5f, _ => 0f };

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        if (s.Kind == OrganizerKind.Comb && s.Depth < HoleOf(s.Screw) + 2.4f)
            yield return $"The comb is too narrow for {s.Screw} screws: it wants a depth of {HoleOf(s.Screw) + 2.4f:0.#} mm or more, or no screw holes.";
        if (s.Kind == OrganizerKind.Winder && s.Width < 2f * (s.Cable + 5f) + 6f)
            yield return $"Too narrow for that cable: at least {2f * (s.Cable + 5f) + 6f:0.#} mm wide.";
        else if (s.Kind == OrganizerKind.Winder && s.Length < 3f * s.Cable + 16f)
            yield return $"Too short for that cable: at least {3f * s.Cable + 16f:0.#} mm long.";
        if (s.Kind == OrganizerKind.Ring && s.Wall > 0.3f * s.Bundle)
            yield return $"The wall is too thick to spring open round that bundle: at most {0.3f * s.Bundle:0.#} mm.";
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token) => s.Kind switch
    {
        OrganizerKind.Winder => Winder(s),
        OrganizerKind.Ring => Ring(s),
        _ => Comb(s)
    };

    private static Generated Comb(Settings s)
    {
        const float strip = 3f;
        float r = s.Cable / 2f + 0.15f, pitch = 2f * r + s.Wall, half = (s.Count * pitch + s.Wall) / 2f, up = strip + r, top = up + 1.5f * r + 1f;
        float hole = HoleOf(s.Screw), tab = hole > 0 ? hole + 7f : 0f;
        var pieces = new List<Mesh> { Shapes.Box(-half - tab, 0, 0, half + tab, strip, s.Depth), Shapes.Box(-half, 0, 0, half, top, s.Depth) };
        var cuts = new List<Mesh>();
        for (int i = 0; i < s.Count; i++)
        {
            float x = (i - (s.Count - 1) / 2f) * pitch, mouth = s.Cable * Mouth / 2f;
            cuts.Add(Shapes.Cylinder(r, -1, s.Depth + 1, new Vector2(x, up)));
            cuts.Add(Shapes.Box(x - mouth, up, -1, x + mouth, top + 1f, s.Depth + 1));
        }
        if (hole > 0) foreach (int side in new[] { -1, 1 }) cuts.Add(Shapes.RodAlongY(hole / 2f, -1, strip + 1, side * (half + tab / 2f), s.Depth / 2f));

        return new Generated([new GeneratedPart("Desk comb", Shapes.Subtract(Shapes.Union(pieces), cuts), Role: "organizer")],
            ["Printed standing on its end, as it lies here. PETG springs better than PLA and lasts longer."]);
    }

    private static Generated Winder(Settings s)
    {
        float ear = s.Cable + 5f, bay = MathF.Min(0.22f * s.Length, s.Length / 2f - s.Cable - 4f), r = s.Cable / 2f + 0.1f, inner = s.Width - 2f * ear;
        var card = Shapes.Prism(Shapes.RoundedRect(s.Width, s.Length, MathF.Min(4f, ear / 2f)), 0, s.Thickness);
        var cuts = new List<Mesh>();
        foreach (int end in new[] { -1, 1 })
        {
            // Where the cable goes round, its corners eased for the cable's sake.
            cuts.Add(Shapes.Prism(Shapes.RoundedRect(inner, 2f * bay, MathF.Min(3f, inner / 4f), new Vector2(0, end * s.Length / 2f)), -1, s.Thickness + 1));
            // And a slot in one ear at each end to hold the cable's own end.
            float x = end * (s.Width / 2f - ear / 2f), y = end * (s.Length / 2f - MathF.Min(bay, r + 3f));
            cuts.Add(Shapes.Cylinder(r, -1, s.Thickness + 1, new Vector2(x, y)));
            cuts.Add(Shapes.Box(x, y - s.Cable * Mouth / 2f, -1, end * (s.Width / 2f + 1f), y + s.Cable * Mouth / 2f, s.Thickness + 1));
        }
        return new Generated([new GeneratedPart("Cable winder", Shapes.Subtract(card, cuts), Role: "organizer")],
            ["Wind the cable loosely, and unwind a power cord before use: wound up, it gets hot."]);
    }

    private static Generated Ring(Settings s)
    {
        float r = s.Bundle / 2f, outside = r + s.Wall, mouth = 0.3f * s.Bundle / 2f;
        var ring = Shapes.Subtract(Shapes.Tube(outside, r, 0, s.RingWidth), Shapes.Box(-mouth, 0, -1, mouth, outside + 1f, s.RingWidth + 1f));
        return new Generated([new GeneratedPart("Cable ring", ring, Role: "organizer")],
            ["Print it in PETG or TPU: PLA snaps when it is sprung open a few times."]);
    }
}
