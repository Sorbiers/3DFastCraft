using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Mechanisms;

/// <summary>What the gear sets here are built from: a plain spur gear standing at the origin, and how two mesh.</summary>
internal static class Spur
{
    public static Mesh Gear(float module, int teeth, float thickness, float bore, float turn = 0f)
    {
        var made = Gears.Build(new GearOptions
        {
            Kind = GearKind.Gear, Module = module, Teeth = teeth, Thickness = thickness,
            Bore = bore > 0 ? BoreShape.Round : BoreShape.None, BoreSize = MathF.Max(bore, 0.5f)
        });

        if (made.Parts.Count == 0) throw new Refusal(made.Refusal ?? $"A {teeth}-tooth gear could not be made.");
        return turn == 0f ? made.Parts[0].Mesh : Shapes.Turned(made.Parts[0].Mesh, turn);
    }

    /// <summary>
    /// How far round a gear of <paramref name="teeth"/> is turned to mesh with one at the origin at
    /// no turn, its centre along plus X: half a turn less half a tooth, so a gap faces the other's
    /// tooth. It is the rule the gear tool's own pairs are laid by.
    /// </summary>
    public static float Meshing(int teeth) => MathF.PI - MathF.PI / teeth;

    public static float Apart(float module, int a, int b) => module * (a + b) / 2f;
}

/// <summary>
/// A compound gear train to a ratio: a pinion driving a larger gear on each shaft, the larger one
/// carrying the next pinion stacked on it. The tooth counts are searched for, and what the train
/// comes to is said beside the ratio asked for.
/// </summary>
public sealed class GearTrain : Generator<GearTrain.Settings>
{
    public override string Id => "mechanism.gear-train";
    public override int Version => 1;
    public override string Category => "Mechanisms";
    public override string Title => "Gear train";
    public override string Summary => "Compound spur gears to a ratio, the tooth counts found for you.";

    public sealed record Settings(
        [Number("Ratio", 1.1, 2000, UnitText = "to 1", Hint = "Turns of the first shaft to one of the last")] float Ratio = 12f,
        [Count("Stages", 1, 4, Hint = "Pairs of gears. A stage much over 6 to 1 wants a very large gear.")] int Stages = 2,
        [Length("Module", 0.5, 4)] float Module = 1.5f,
        [Count("Pinion", 8, 30, UnitText = "teeth", Hint = "The small gear of every stage")] int Pinion = 12,
        [Count("Largest", 20, 150, UnitText = "teeth", Hint = "The most teeth any gear may have")] int Largest = 60,
        [Length("Thickness", 3, 20)] float Thickness = 6f,
        [Length("Bore", 0, 10, Hint = "The shafts' diameter. Nought for no holes.")] float Bore = 3f,
        [Clearance("Shaft fit", 0, 1, Fit = PrinterFit.Press, WhenMissing = 0, Hint = "Added all round the bore, so that a shaft of the size typed goes in: printed holes come out small. Nought makes the hole exactly that size.")] float ShaftFit = 0.1f,
        [Toggle("Working model", Group = "Working model", Hint = "A model to turn by hand: every shaft's gears keyed on a D-shaft through a base, a crank on the first")] bool Demo = false,
        [Toggle("Lay out for printing", Hint = "On: the parts side by side, ready to print. Off: put down assembled, as the preview shows it.")] bool Organise = true);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Clock, 12 to 1", Default with { Ratio = 12, Stages = 2 }),
        ("Winch, 50 to 1", Default with { Ratio = 50, Stages = 3, Module = 1 })
    ];

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        double each = s.Pinion * Math.Pow(s.Ratio, 1.0 / s.Stages);
        if (each > s.Largest)
            yield return $"{s.Stages} stages would each need a gear of {each:0} teeth, more than {s.Largest}. More stages, or allow larger gears.";
        if (s.Largest <= s.Pinion) yield return "The largest gear has to have more teeth than the pinion.";
        if (Hole(s) > s.Module * (s.Pinion - 2.5f) - 2) yield return "The bore is wider than the pinion's roots allow.";
        if (s.Demo && new Demo(printer, s.Bore).HoleRadius * 2 > s.Module * (s.Pinion - 2.5f) - 2)
            yield return "The pinion is too small for a D-shaft: more teeth on the pinion, or a larger module.";
    }

    private static float Hole(Settings s) => s.Bore > 0 ? s.Bore + 2 * s.ShaftFit : 0;

    protected override bool Shows(Settings s, string parameter) =>
        parameter != nameof(Settings.ShaftFit) || s.Bore > 0 && !s.Demo;

    /// <summary>The larger gear of each stage, for the ratio nearest the one asked for.</summary>
    public static int[] Teeth(Settings s)
    {
        int p = s.Pinion;
        double target = s.Ratio;
        int guess = (int)Math.Round(p * Math.Pow(target, 1.0 / s.Stages));

        int[]? best = null;
        double bestError = double.MaxValue;
        var chosen = new int[s.Stages];

        // Every stage but the last within a few teeth of an even share; the last fills in the rest.
        void Search(int stage, double sofar)
        {
            if (stage == s.Stages - 1)
            {
                int last = Math.Clamp((int)Math.Round(target * p / sofar), p + 1, s.Largest);
                chosen[stage] = last;
                double ratio = sofar * last / p;
                double error = Math.Abs(ratio - target) / target;
                if (error < bestError - 1e-12 || (Math.Abs(error - bestError) < 1e-12 && chosen.Sum() < best!.Sum()))
                {
                    bestError = error;
                    best = chosen.ToArray();
                }

                return;
            }

            for (int b = Math.Max(p + 1, guess - 6); b <= Math.Min(s.Largest, guess + 6); b++)
            {
                chosen[stage] = b;
                Search(stage + 1, sofar * b / p);
            }
        }

        Search(0, 1.0);
        return best ?? Enumerable.Repeat(Math.Clamp(guess, p + 1, s.Largest), s.Stages).ToArray();
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        var driven = Teeth(s);
        float m = s.Module, t = s.Thickness;

        var shafts = new List<float> { 0f };
        for (int k = 0; k < s.Stages; k++) shafts.Add(shafts[^1] + Spur.Apart(m, s.Pinion, driven[k]));

        // In a demo the gears are bored by the D-shafts they go on, so none of their own.
        float bore = s.Demo ? 0f : Hole(s);
        var pinion = Spur.Gear(m, s.Pinion, t, bore);
        var parts = new List<(string, string, Mesh, Matrix4x4?)>();
        float lift = s.Demo ? Mechanisms.Demo.Lift : 0f;

        for (int j = 0; j <= s.Stages; j++)
        {
            token.ThrowIfCancellationRequested();

            // A shaft carries the larger gear of the stage before it and the pinion of the next,
            // stacked, the larger one underneath; each part printed from its lowest gear.
            var gears = new List<Mesh>();
            int lowest = j == 0 ? 0 : j - 1;
            if (j > 0) gears.Add(Spur.Gear(m, driven[j - 1], t, bore, Spur.Meshing(driven[j - 1])));
            if (j < s.Stages) gears.Add(Shapes.Moved(pinion, 0, 0, (j - lowest) * t));

            string name = j == 0 ? "Input pinion" : j == s.Stages ? "Output gear" : $"Shaft {j + 1} gears";
            parts.Add((name, $"shaft {j + 1}", Shapes.Union(gears), Matrix4x4.CreateTranslation(shafts[j], 0, lift + lowest * t)));
        }


        double ratio = driven.Aggregate(1.0, (r, b) => r * b / s.Pinion);
        var notes = new List<string>
        {
            $"{ratio:0.###} to 1, {(ratio - s.Ratio) / s.Ratio * 100:+0.##;-0.##;0}% from {s.Ratio:0.###}.",
            $"Stages {string.Join(", ", driven.Select(b => $"{s.Pinion}:{b}"))}; shafts {string.Join(", ", shafts.Select(x => $"{x:0.##}"))} mm along."
        };

        // Every shaft turns about its own axis, where the train goes together; the first drives.
        var turning = shafts.Select((x, j) => new MovingPart(j, Geometry.Motion.Joint.Revolute, new Vector2(x, 0))).ToList();
        var layers = Enumerable.Range(0, s.Stages).Select(k => lift + k * t + t / 2f).ToList();

        if (s.Demo)
        {
            // Each shaft's gears keyed on a D-shaft of its own, a crank on the first.
            var demo = new Demo(printer, s.Bore);
            foreach (var (name, role, mesh, together) in parts) demo.Lying(name, role, MeshTransform.Transformed(mesh, together!.Value));
            for (int j = 0; j <= s.Stages; j++) demo.Upright(new Vector2(shafts[j], 0), [j], handle: j == 0);

            token.ThrowIfCancellationRequested();
            var built = demo.Finish(token);
            notes.Add($"Shafts are {demo.Size:0.#} mm D-shafts, in from under the base; press each shaft's gears onto it, then the crank onto the first.");
            return new Generated(built, notes) { Motion = new Mechanism(turning, 0, layers, Riders: demo.Riders), LaidOut = s.Organise };
        }

        return new Generated(Shapes.InARow(parts), notes) { Motion = new Mechanism(turning, 0, layers), LaidOut = s.Organise };
    }
}

/// <summary>
/// A planetary set: sun, planets, ring, and a carrier with pins for the planets. The planets only
/// all mesh at once when the sun's and ring's teeth together divide by the number of planets, so
/// that is checked, with a sun size that works offered in its place.
/// </summary>
public sealed class Planetary : Generator<Planetary.Settings>
{
    public override string Id => "mechanism.planetary";
    public override int Version => 1;
    public override string Category => "Mechanisms";
    public override string Title => "Planetary gear set";
    public override string Summary => "Sun, planets, ring and carrier, with the tooth counts checked so every planet meshes.";

    public sealed record Settings(
        [Length("Module", 0.5, 3)] float Module = 1.5f,
        [Count("Sun", 8, 60, UnitText = "teeth")] int Sun = 12,
        [Count("Planet teeth", 8, 60, UnitText = "teeth")] int Planet = 12,
        [Count("Planets", 2, 8)] int Planets = 3,
        [Length("Thickness", 3, 20)] float Thickness = 8f,
        [Length("Ring rim", 2, 10)] float Rim = 3f,
        [Length("Sun bore", 0, 10, Hint = "The sun's shaft. Nought for no hole.")] float Bore = 5f,
        [Clearance("Shaft fit", 0, 1, Fit = PrinterFit.Press, WhenMissing = 0, Hint = "Added all round the bore, so that a shaft of the size typed goes in: printed holes come out small. Nought makes the hole exactly that size.")] float ShaftFit = 0.1f,
        [Length("Planet pins", 1.5, 8, Hint = "The carrier's pins, and the planets' bores round them")] float Pin = 3f,
        [Clearance("Fit", 0.05, 1, Hint = "Round each planet's pin, and under the carrier")] float Fit = 0.25f,
        [Length("Output shaft", 0, 20, Group = "Output", Hint = "The diameter of a shaft out of the carrier, to take the slow turn off by: a D-shaped hole through the carrier and the shaft that goes in it. Nought for none.")] float Output = 0f,
        [Length("Output length", 5, 100, Group = "Output", Hint = "How far the shaft stands out of the carrier")] float OutputLength = 20f,
        [Toggle("Working model", Group = "Working model", Hint = "A model to turn by hand: the ring held in a cup on a base, the sun on a D-shaft with a crank, the carrier turning over the planets")] bool Demo = false,
        [Toggle("Lay out for printing", Hint = "On: the parts side by side, ready to print. Off: put down assembled, as the preview shows it.")] bool Organise = true);

    private static float Hole(Settings s) => s.Bore > 0 ? s.Bore + 2 * s.ShaftFit : 0;

    protected override bool Shows(Settings s, string parameter) => parameter switch
    {
        nameof(Settings.ShaftFit) => (s.Bore > 0 || s.Output > 0) && !s.Demo,
        // The working model's crank comes up through the carrier, where the shaft would be.
        nameof(Settings.Output) => !s.Demo,
        nameof(Settings.OutputLength) => s.Output > 0 && !s.Demo,
        _ => true
    };

    /// <summary>The thinnest shaft that is not a wire, and how near to the middle its flat is, as the working models' shafts have it.</summary>
    private const float LeastOutput = 3f, OutputFlat = 0.35f;

    /// <summary>The widest output shaft that leaves the carrier 1.6 mm between its hole and the planets' pins.</summary>
    private static float WidestOutput(Settings s) =>
        MathF.Floor(2f * (2f * (Spur.Apart(s.Module, s.Sun, s.Planet) - s.Pin / 2f - 1.6f - s.ShaftFit))) / 2f;

    public static int Ring(Settings s) => s.Sun + 2 * s.Planet;

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        // Whatever is offered instead is tried against every rule first: the nearest sun to share its
        // teeth out was offered alone, and two times in three the planets then ran into each other.
        string sun = Nearest(8, 60, s.Sun, z => Runs(s with { Sun = z })) is { } z ? $"Try a sun of {z}." : "Try fewer planets.";

        if (!Shares(s))
            yield return $"The planets would not all mesh: sun and ring teeth together, {s.Sun + Ring(s)}, have to divide by {s.Planets}. {sun}";
        if (!Clear(s)) yield return $"The planets would run into each other. {sun}";
        if (!Rolls(s))
            yield return $"The ring's teeth would dig into planets of {s.Planet} teeth at this size. "
                         + (Nearest(8, 60, s.Planet, p => Runs(s with { Planet = p })) is { } planet ? $"Try planets of {planet} teeth, or a smaller module." : "Try a smaller module.");

        if (s.Pin + 2 * s.Fit > s.Module * (s.Planet - 2.5f) - 2) yield return "The planets are too small for their pins.";
        if (s.Output > 0 && !s.Demo && (s.Output < LeastOutput || s.Output > WidestOutput(s)))
            yield return WidestOutput(s) < LeastOutput ? "There is no room between the planets' pins for an output shaft: a larger module, or more teeth."
                : $"An output shaft here is from {LeastOutput:0.#} to {MathF.Min(20f, WidestOutput(s)):0.#} mm.";
        if (Hole(s) > s.Module * (s.Sun - 2.5f) - 2) yield return "The sun's bore is wider than its roots allow.";
        if (s.Demo && new Demo(printer, s.Bore).HoleRadius * 2 > s.Module * (s.Sun - 2.5f) - 2)
            yield return "The sun is too small for a D-shaft: more teeth on the sun, or a larger module.";
        if (s.Demo && s.Rim < 2.5f) yield return "A working model keys the ring into its cup by notches in its rim: a rim of 2.5 mm at least.";
    }

    /// <summary>The least room a ring's tooth is left in a planet's: under it, a printed set grinds.</summary>
    private const double LeastRoom = 0.02;

    private static bool Shares(Settings s) => (s.Sun + Ring(s)) % s.Planets == 0;

    private static bool Clear(Settings s) =>
        (s.Planet + 2) * s.Module < 2 * Spur.Apart(s.Module, s.Sun, s.Planet) * MathF.Sin(MathF.PI / s.Planets);

    private static bool Rolls(Settings s)
    {
        var gear = new GearOptions();
        return Gears.RoomInRing(s.Module, Ring(s), s.Planet, gear.PressureAngle, gear.Backlash) >= LeastRoom;
    }

    private static bool Runs(Settings s) => Shares(s) && Clear(s) && Rolls(s);

    private static int? Nearest(int least, int most, int to, Func<int, bool> works) =>
        Enumerable.Range(least, most - least + 1).OrderBy(n => Math.Abs(n - to)).Where(works).Select(n => (int?)n).FirstOrDefault();

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        float m = s.Module, t = s.Thickness;
        int ring = Ring(s);
        float apart = Spur.Apart(m, s.Sun, s.Planet);

        var parts = new List<(string, string, Mesh, Matrix4x4?)>
        {
            ("Sun", "sun", Spur.Gear(m, s.Sun, t, s.Demo ? 0f : Hole(s)), Matrix4x4.Identity)
        };

        for (int i = 0; i < s.Planets; i++)
        {
            token.ThrowIfCancellationRequested();

            // Planet i is the first carried round by its angle, then turned by as much as the sun
            // held still turns it: that is what keeps every planet in mesh with the same sun.
            float angle = 2f * MathF.PI * i / s.Planets;
            float turn = Spur.Meshing(s.Planet) + angle * (1f + (float)s.Sun / s.Planet);
            var at = new Vector2(apart * MathF.Cos(angle), apart * MathF.Sin(angle));
            parts.Add(($"Planet {i + 1}", $"planet {i + 1}", Spur.Gear(m, s.Planet, t, s.Pin + 2 * s.Fit, turn),
                Matrix4x4.CreateTranslation(at.X, at.Y, 0)));
        }

        var ringGear = Gears.Build(new GearOptions { Kind = GearKind.Ring, Module = m, Teeth = ring, Thickness = t, Rim = s.Rim });
        if (ringGear.Parts.Count == 0) throw new Refusal(ringGear.Refusal ?? "The ring could not be made.");

        // Turned so the planet at nought, turned as it is, sits in the ring's teeth.
        float ringTurn = MathF.PI * (s.Planet - 1) / ring;
        parts.Add(("Ring", "ring", Shapes.Turned(ringGear.Parts[0].Mesh, ringTurn), Matrix4x4.Identity));

        // The carrier: a disc over the planets, their pins hanging from it. Printed disc down.
        // Thicker with a shaft in it, which has that much to turn it by.
        bool output = s.Output > 0 && !s.Demo;
        float disc = output ? MathF.Max(3f, 0.8f * s.Output) : 3f;
        float lift = t + s.Fit;
        // In a demo the sun's shaft runs up through the carrier to the crank, so the carrier's middle clears it.
        var demo = s.Demo ? new Demo(printer, s.Bore) : null;
        float middle = demo is null ? Hole(s) / 2f + 1f : demo.HoleRadius;
        var carrierPieces = new List<Mesh>
        {
            output ? Shapes.Cylinder(apart + s.Pin + 2f, 0, disc) : Shapes.Tube(apart + s.Pin + 2f, middle, 0, disc)
        };
        for (int i = 0; i < s.Planets; i++)
        {
            float angle = 2f * MathF.PI * i / s.Planets;
            carrierPieces.Add(Shapes.Cylinder(s.Pin / 2f, disc - 0.01f, disc + t - 0.5f, new Vector2(apart * MathF.Cos(angle), apart * -MathF.Sin(angle))));
        }

        var carrier = Shapes.Union(carrierPieces);
        if (output)
            carrier = Shapes.Subtract(carrier, Shapes.Prism(Demo.D(s.Output / 2f + s.ShaftFit, OutputFlat * s.Output + s.ShaftFit, default), -1, disc + 1));

        // A pointer cut through the disc, to watch the carrier go round by.
        if (demo is not null)
            carrier = Shapes.Subtract(carrier, Shapes.Prism([new(apart + s.Pin / 2f + 0.5f, -1.5f), new(apart + s.Pin / 2f + 0.5f, 1.5f), new(apart + s.Pin + 1.5f, 0)], -1, disc + 1));
        parts.Add(("Carrier", "carrier", carrier, Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, lift + disc)));

        // Turned over about X the carrier's D keeps its flat on the same side, so the shaft goes in as it is.
        if (output)
            parts.Add(("Output shaft", "output", Shapes.Prism(Demo.D(s.Output / 2f, OutputFlat * s.Output, default), 0, disc + s.OutputLength), Matrix4x4.CreateTranslation(0, 0, lift)));

        double reduction = 1.0 + (double)ring / s.Sun;

        // Shown with the carrier held: the sun drives, each planet turns on its pin, the ring
        // turns the other way. Held rather than the ring, since a held carrier is what the
        // motion check can turn - nothing here pushes a carrier round.
        var moving = new List<MovingPart> { new(0, Geometry.Motion.Joint.Revolute, Vector2.Zero) };
        for (int i = 0; i < s.Planets; i++)
        {
            float angle = 2f * MathF.PI * i / s.Planets;
            moving.Add(new(1 + i, Geometry.Motion.Joint.Revolute, new Vector2(apart * MathF.Cos(angle), apart * MathF.Sin(angle))));
        }

        moving.Add(new(1 + s.Planets, Geometry.Motion.Joint.Revolute, Vector2.Zero));

        var said = $"Ring {ring} teeth. Ring held, sun driving: the carrier turns once for every {reduction:0.##} turns of the sun.";
        if (demo is not null) return Demonstrate(s, demo, parts, said, token);

        var notes = new List<string> { said };
        if (output)
            notes.Add($"The output shaft presses into the carrier until its end is level with the underside. The sun's own shaft has to come from the other side and stop level with the sun, as the carrier is closed over it.");

        return new Generated(Shapes.InARow(parts), notes)
        {
            Motion = new Mechanism(moving, 0, [t / 2f]),
            LaidOut = s.Organise
        };
    }

    /// <summary>
    /// The set as a model to turn by hand: the ring keyed into a cup on the base by three notches
    /// in its rim, the planets on a floor inside it, the sun keyed on a D-shaft through the base
    /// with a crank on top, and the carrier turning over the planets on its pins, held down by the
    /// crank above it. The ring stays put and the carrier goes round, which the motion check
    /// cannot turn - so this one has no Turn it.
    /// </summary>
    private static Generated Demonstrate(Settings s, Demo demo, List<(string Name, string Role, Mesh Mesh, Matrix4x4? Together)> parts, string said, CancellationToken token)
    {
        float lift = Demo.Lift, t = s.Thickness, c = demo.Run;
        var at = Matrix4x4.CreateTranslation(0, 0, lift);

        var ringMesh = MeshTransform.Transformed(parts.First(p => p.Role == "ring").Mesh, at);
        float outer = ringMesh.ComputeBounds().Size.X / 2f;
        var notches = new List<Mesh>();
        for (int k = 0; k < 3; k++)
        {
            float a = 2f * MathF.PI * k / 3f + MathF.PI / 6f;
            var along = new Vector2(MathF.Cos(a), MathF.Sin(a));
            var across = new Vector2(-along.Y, along.X);
            List<Vector2> Slot(float from, float to, float half) =>
                [along * from - across * half, along * to - across * half, along * to + across * half, along * from + across * half];

            notches.Add(Shapes.Prism(Slot(outer - 1.5f, outer + 1f, 1.5f), lift - 1, lift + t + 1));
            demo.AddToBase(Shapes.Prism(Slot(outer - 1.5f + c, outer + c + 0.5f, 1.5f - c), Demo.Plate - 0.01f, lift + t - 1f));
        }

        foreach (var (name, role, mesh, together) in parts)
        {
            var world = MeshTransform.Transformed(mesh, together!.Value * at);
            if (role == "ring") world = Shapes.Subtract(world, notches);
            Matrix4x4.Invert(together!.Value * at, out var back);
            demo.Placed(name, role, world, back);
        }

        // The cup: a floor under the ring and the planets, a wall round the ring.
        demo.AddToBase(Shapes.Cylinder(outer, Demo.Plate - 0.01f, Demo.Deck));
        demo.AddToBase(Shapes.Tube(outer + c + 2.5f, outer + c, Demo.Plate - 0.01f, lift + t - 1f));
        demo.Upright(Vector2.Zero, [0], handle: true);

        token.ThrowIfCancellationRequested();
        var built = demo.Finish(token);
        return new Generated(built,
        [
            said,
            $"The sun goes on a {demo.Size:0.#} mm D-shaft, in from under the base. Drop the ring into its cup, notches on the keys, the planets inside it, the carrier over them on its pins, and the crank on top holds it all down.",
            "The pointer cut in the carrier shows it going round."
        ]) { LaidOut = s.Organise };
    }
}
