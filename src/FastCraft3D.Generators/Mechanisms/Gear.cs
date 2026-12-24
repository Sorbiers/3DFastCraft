using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Motion;

namespace FastCraft3D.Generators.Mechanisms;

/// <summary>
/// A gear, a ring, a rack, a bevel, a worm or a ratchet, with a partner in mesh with it or a
/// frame for a cut-away gear to drive, built by <see cref="Gears"/>.
///
/// The settings are <see cref="GearOptions"/> laid flat: a tick box and a count where the options
/// have a count that is nought for "none", and the mate's own shaft as settings of its own. A row
/// that means nothing for the kind in hand is taken away rather than greyed - six kinds share the
/// panel and no one of them uses half its rows - and <see cref="Shows"/> is where that is decided,
/// rule for rule as the gear's own panel did before it moved here.
/// </summary>
public sealed class Gear : Generator<Gear.Settings>
{
    public override string Id => "mechanism.gear";
    public override int Version => 1;
    public override string Category => "Mechanisms";
    public override string Title => "Gear";
    public override string Summary => "Involute teeth, cut as a gear cutter would cut them, with a partner made already in mesh.";
    public override bool IsBeta => false;

    public sealed record Settings(
        [Choice("Kind")] GearKind Kind = GearKind.Gear,
        [Choice("Tooth form", Hint = "Helical teeth wind round as they rise: quieter and smoother. Herringbone goes one way to the middle and back, with no sideways push.")]
        ToothForm Form = ToothForm.Straight,
        [Length("Module", 0.2, 10, Hint = "The size of a tooth. Gears only mesh with gears of the same module. The pitch diameter is the module times the teeth; 1 to 2 prints well on a 0.4 mm nozzle.")]
        float Module = 1.5f,
        [Count("Teeth", 1, 400, Hint = "On a rack, how many teeth long it is")] int Teeth = 20,
        [Length("Thickness", 0.5, 200, Hint = "The width of the teeth, along Z. For a worm, its length.")] float Thickness = 8f,
        [Angle("Pressure angle", 10, 30, Hint = "20 degrees is the standard almost everywhere. Two gears must share it to mesh.")] float PressureAngle = 20f,
        [Angle("Helix angle", 0, 45, Hint = "How far the teeth lean. The partner made here leans the other way, as it has to.")] float HelixAngle = 20f,
        [Length("Backlash", 0, 2, Hint = "Play between the teeth, along the pitch circle, shared between the two gears")] float Backlash = 0.15f,
        [Length("Rim", 0.5, 50, Hint = "Round a ring gear's teeth; under a rack's; round a frame")] float Rim = 3f,
        [Length("Chamfer", 0, 5, Hint = "Taken off the tips' edges top and bottom, so the first layer does not flare into the next tooth")] float Chamfer = 0f,

        [Toggle("Cut away", Group = "Cut away", Hint = "Teeth over only part of the rim: a sector that drives something back and forth")] bool Partial = false,
        [Count("Teeth kept", 1, 400, UnitText = "teeth", Group = "Cut away")] int KeptTeeth = 5,
        [Toggle("Frame", Group = "Cut away", Hint = "A frame round the cut-away gear that it drives back and forth")] bool Frame = false,
        [Choice("Frame ends", Group = "Cut away")] FrameEnds FrameEnds = FrameEnds.Round,
        [Length("Frame clearance", 0.1, 1, Group = "Cut away", Hint = "The gap all round between the gear and the frame")] float FrameClearance = 0.25f,
        [Length("Lock height", 0, 30, Group = "Cut away", Hint = "How tall the lock over the frame stands. Nought for none.")] float LockHeight = 3f,

        [Angle("Cone angle", 5, 85, Group = "Bevel", Hint = "Half the cone's angle. With a mate asked for, it comes from the two tooth counts instead.")] float ConeAngle = 45f,
        [Length("Worm diameter", 0, 200, Group = "Worm", Hint = "Over the worm's crests. Nought chooses one from the module.")] float WormDiameter = 0f,
        [Length("Undercut", 0, 20, Group = "Ratchet", Hint = "How far each tooth's face leans back, so the pawl is pulled in rather than pushed out")] float Undercut = 4f,
        [Toggle("Pawl", Group = "Ratchet", Hint = "A pawl to hold it, made beside it")] bool WithPawl = false,

        [Toggle("Mate", Group = "Mate", Hint = "A partner made already in mesh with it: a gear, the gear inside a ring or on a rack, a bevel's mate, a worm's wheel")] bool HasPartner = false,
        [Count("Mate teeth", 6, 400, UnitText = "teeth", Group = "Mate")] int PartnerTeeth = 40,
        [Length("Mate thickness", 0, 200, Group = "Mate", Hint = "Nought for the gear's own - or, for a worm's wheel, the width the worm asks for")] float MateThickness = 0f,
        [Choice("Mate bore", Group = "Mate")] BoreShape MateBore = BoreShape.Round,
        [Length("Mate bore size", 0.5, 100, Group = "Mate", Hint = "Across the flats of a hexagon; the diameter of anything else")] float MateBoreSize = 5f,
        [Length("Mate flat", 0.1, 100, Group = "Mate", Hint = "For a D-shaft, from the flat to the far side")] float MateBoreFlat = 4.5f,
        [Length("Mate hub", 0, 300, Group = "Mate", Hint = "The hub's diameter. Nought for none.")] float MateHubDiameter = 0f,
        [Length("Mate hub height", 0, 100, Group = "Mate")] float MateHubHeight = 0f,
        [Length("Mate set screw", 0, 20, Group = "Mate", Hint = "The set screw's hole through the hub. Nought for none.")] float MateSetScrew = 0f,

        [Choice("Bore", Group = "Shaft")] BoreShape Bore = BoreShape.Round,
        [Length("Bore size", 0.5, 100, Group = "Shaft", Hint = "Across the flats of a hexagon; the diameter of anything else")] float BoreSize = 5f,
        [Length("Flat", 0.1, 100, Group = "Shaft", Hint = "For a D-shaft, from the flat to the far side - the dimension a supplier quotes")] float BoreFlat = 4.5f,
        [Length("Hub", 0, 300, Group = "Shaft", Hint = "The hub's diameter. Nought for none.")] float HubDiameter = 0f,
        [Length("Hub height", 0, 100, Group = "Shaft")] float HubHeight = 0f,
        [Length("Set screw", 0, 20, Group = "Shaft", Hint = "The set screw's hole through the hub. Nought for none.")] float SetScrew = 0f,
        [Clearance("Shaft fit", 0, 1, Group = "Shaft", Fit = PrinterFit.Press, WhenMissing = 0, Hint = "Added all round the bore, so that a shaft of the size typed goes in: printed holes come out small. Nought makes the hole exactly that size.")] float ShaftFit = 0.1f,
        [Toggle("Working model", Group = "Working model", Hint = "A model to print and turn by hand: each gear keyed on a D-shaft the bore's size through a base, a crank or a handwheel to turn it, and guides for a ring, a rack or a frame")] bool Demo = false,
        [Toggle("Lay out for printing", Hint = "On: the parts side by side, ready to print. Off: put down assembled, as the preview shows it.")] bool Organise = true);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Pair, 2:1", Default with { Teeth = 15, HasPartner = true, PartnerTeeth = 30 }),
        ("Rack and pinion", Default with { Kind = GearKind.Rack, Teeth = 30, HasPartner = true, PartnerTeeth = 16 }),
        ("Bevel pair", Default with { Kind = GearKind.Bevel, HasPartner = true, PartnerTeeth = 20 }),
        ("Worm and wheel", Default with { Kind = GearKind.Worm, HasPartner = true, PartnerTeeth = 30 }),
        ("Reciprocating frame", Default with { Teeth = 24, Partial = true, KeptTeeth = 6, Frame = true })
    ];

    protected override bool Shows(Settings s, string parameter)
    {
        bool cut = s.Kind is GearKind.Gear or GearKind.Ring or GearKind.Rack;
        bool cutAway = s.Kind == GearKind.Gear && s.Partial;
        bool framed = cutAway && s.Frame;
        bool partnered = s.HasPartner && s.Kind != GearKind.Ratchet && !framed;
        bool shaft = s.Kind is GearKind.Gear or GearKind.Bevel or GearKind.Ratchet or GearKind.Worm || partnered;
        bool hubbed = shaft && s.Kind != GearKind.Bevel;

        // A frame is a mate too, but one with no shaft in it.
        bool mate = framed || partnered;
        bool mateShaft = mate && !framed && s.Kind != GearKind.Bevel;

        return parameter switch
        {
            nameof(Settings.Teeth) => s.Kind != GearKind.Worm,
            nameof(Settings.Form) or nameof(Settings.Chamfer) => cut,
            nameof(Settings.HelixAngle) => cut && s.Form != ToothForm.Straight,
            nameof(Settings.PressureAngle) or nameof(Settings.Backlash) => s.Kind != GearKind.Ratchet,
            nameof(Settings.Rim) => s.Kind is GearKind.Ring or GearKind.Rack || framed,
            nameof(Settings.Partial) => s.Kind == GearKind.Gear,
            nameof(Settings.KeptTeeth) or nameof(Settings.Frame) => cutAway,
            nameof(Settings.FrameEnds) or nameof(Settings.FrameClearance) or nameof(Settings.LockHeight) => framed,
            nameof(Settings.ConeAngle) => s.Kind == GearKind.Bevel && !partnered,
            nameof(Settings.WormDiameter) => s.Kind == GearKind.Worm,
            nameof(Settings.Undercut) or nameof(Settings.WithPawl) => s.Kind == GearKind.Ratchet,
            nameof(Settings.HasPartner) => s.Kind != GearKind.Ratchet && !framed,
            nameof(Settings.PartnerTeeth) => partnered,
            nameof(Settings.MateThickness) => mate,
            nameof(Settings.MateBore) or nameof(Settings.MateBoreSize) => mate && !framed,
            nameof(Settings.MateBoreFlat) => mate && !framed && s.MateBore == BoreShape.DShaft,
            nameof(Settings.MateHubDiameter) or nameof(Settings.MateHubHeight) => mateShaft,
            nameof(Settings.MateSetScrew) => mateShaft && s.MateHubDiameter > 0 && s.MateHubHeight > 0,
            nameof(Settings.Bore) => shaft,
            nameof(Settings.BoreSize) => shaft && s.Bore != BoreShape.None,
            nameof(Settings.BoreFlat) => shaft && s.Bore == BoreShape.DShaft,
            nameof(Settings.ShaftFit) => !(s.Demo && Demonstrable(s))
                && (shaft && s.Bore != BoreShape.None || mate && !framed && s.MateBore != BoreShape.None),
            nameof(Settings.HubDiameter) or nameof(Settings.HubHeight) => hubbed,
            nameof(Settings.SetScrew) => hubbed && s.HubDiameter > 0 && s.HubHeight > 0,
            nameof(Settings.Demo) => Demonstrable(s),
            _ => true
        };
    }

    /// <summary>
    /// A mate starts with the gear's own shaft, so a pair that wants two of a kind needs nothing
    /// typed and a pair that does not has somewhere to type it.
    /// </summary>
    protected override Settings Adjust(Settings before, Settings after, string changed) =>
        changed == nameof(Settings.HasPartner) && after.HasPartner && !before.HasPartner
            ? after with
            {
                MateBore = after.Bore,
                MateBoreSize = after.BoreSize,
                MateBoreFlat = after.BoreFlat,
                MateHubDiameter = after.HubDiameter,
                MateHubHeight = after.HubHeight,
                MateSetScrew = after.SetScrew
            }
            : after;

    /// <summary>
    /// Past this, a gear is bigger than any printer's plate several times over and takes minutes
    /// to build. Made to a scale, it is better made small and scaled up afterwards.
    /// </summary>
    public const float LargestAcross = 600f;

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        // A rack's teeth run along it, so its length is the pitch's worth of each.
        float across = s.Kind == GearKind.Rack ? MathF.PI * s.Module * s.Teeth : s.Module * s.Teeth;
        if (across > LargestAcross)
            yield return $"That is {across:0} mm {(s.Kind == GearKind.Rack ? "long" : "across")}, bigger than any printer takes. "
                         + "Made to a scale, make it small and scale it up afterwards.";

        if (s.HasPartner && s.Module * s.PartnerTeeth > LargestAcross)
            yield return $"The mate would be {s.Module * s.PartnerTeeth:0} mm across, bigger than any printer takes.";

        if (s.Kind == GearKind.Ring && s.HasPartner && !Rolls(s))
        {
            int? more = Enumerable.Range(s.PartnerTeeth, Math.Max(0, s.Teeth - 2 - s.PartnerTeeth)).Where(n => Rolls(s with { PartnerTeeth = n })).Select(n => (int?)n).FirstOrDefault();
            yield return $"The ring's teeth would dig into a mate of {s.PartnerTeeth} teeth at this size. "
                         + (more is { } n ? $"At least {n} teeth, a smaller module, or more backlash." : "A smaller module, or more backlash.");
        }
    }

    /// <summary>Whether a ring's mate has room for the tips of the ring's teeth; see <see cref="Gears.RoomInRing"/>.</summary>
    private static bool Rolls(Settings s)
    {
        var gear = Options(s).Sane();
        return gear.PartnerTeeth <= 0 || Gears.RoomInRing(gear.Module, gear.Teeth, gear.PartnerTeeth, gear.PressureAngle, gear.Backlash) >= 0.02 * Math.Min(1.0, gear.Backlash / 0.15);
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        var asked = Options(s);
        var gear = asked.Sane();

        token.ThrowIfCancellationRequested();
        var result = Gears.Build(gear);

        var notes = Gears.Describe(gear);
        if (Tight(s) is { } tight) notes.Insert(0, tight);
        if (asked.Teeth != gear.Teeth) notes.Add($"Teeth are held to {gear.Teeth}.");
        if (asked.Chamfer > gear.Chamfer + 1e-3f) notes.Add($"The chamfer is held to {gear.Chamfer:0.##} mm.");
        notes.AddRange(result.Notes);

        if (result.Parts.Count == 0) return Generated.Refused(result.Refusal ?? "No gear was made.");

        if (gear.Kind == GearKind.Gear && gear.KeptTeeth > 0 && gear.Frame && Turned(gear) is { } jam)
            return Generated.Refused(jam);

        if (s.Demo && Demonstrable(s)) return Demonstrate(s, printer, token);

        var parts = result.Parts.Select((part, i) => new GeneratedPart(
            part.Name, part.Mesh, part.InMesh, part.Anchors,
            Role: i switch { 0 => "gear", 1 => "mate", _ => $"part {i + 1}" },
            Pivot: PivotOf(part, Turns(gear, i)))).ToList();

        var motion = MotionOf(gear, parts.Select(p => new Vector2(p.Pivot.X, p.Pivot.Y)).ToList(), parts);
        return new Generated(parts, notes) { Motion = motion, LaidOut = s.Organise };
    }

    /// <summary>The least play printed teeth turn with. Drawn, a pair turns with none: it is the plastic that wants the room.</summary>
    public const float LeastBacklash = 0.1f;

    /// <summary>
    /// Said rather than refused: a gear with no play is right for one cut in metal or drawn for a
    /// picture. Turn it cannot find it out, as it turns the teeth as drawn and not as printed.
    /// </summary>
    private static string? Tight(Settings s) =>
        s.Kind != GearKind.Ratchet && s.Backlash < LeastBacklash - 1e-4f
            ? $"Too little backlash to print: teeth come out a little wide, and the gears bind. Give them {LeastBacklash:0.##} mm or more; {new Settings().Backlash:0.##} is a good start."
            : null;

    /// <summary>
    /// Which kinds a demonstration model is made for: anything with something to turn. A ring, a
    /// rack, a bevel and a worm need their mate, or there is nothing for the handle to drive.
    /// </summary>
    private static bool Demonstrable(Settings s) => s.Kind switch
    {
        GearKind.Gear or GearKind.Ratchet => true,
        GearKind.Ring or GearKind.Rack or GearKind.Bevel or GearKind.Worm => s.HasPartner,
        _ => false
    };

    /// <summary>
    /// The set as a model to print and turn by hand: every gear keyed on a D-shaft through a
    /// base, the first turned by a crank - or a handwheel, on a shaft lying down - and whatever
    /// has no shaft held where it runs: a ring by posts and a keeper over it, a rack or a frame in
    /// a channel, a pawl on a pin with a spring of its own pressing it in.
    /// </summary>
    private static Generated Demonstrate(Settings s, Printer printer, CancellationToken token)
    {
        var demo = new Demo(printer, s.BoreSize);

        // Bored round to the shaft's size, so each shaft's axis is marked; the D is cut
        // over it, a hair wider than the circle, when the shafts go in.
        var gear = (Options(s) with
        {
            Bore = BoreShape.Round, BoreSize = demo.Size, SetScrew = 0,
            MateBore = BoreShape.Round, MateBoreSize = demo.Size, MateSetScrew = 0
        }).Sane();

        token.ThrowIfCancellationRequested();
        var result = Gears.Build(gear, token);
        if (result.Parts.Count == 0) return Generated.Refused(result.Refusal ?? "No gear was made.");
        if (gear.Kind == GearKind.Gear && gear.KeptTeeth > 0 && gear.Frame && Turned(gear) is { } jam) return Generated.Refused(jam);

        var notes = Gears.Describe(gear);
        if (Tight(s) is { } tight) notes.Insert(0, tight);
        notes.AddRange(result.Notes);

        Matrix4x4 Place(GearPart p, float lift) => (p.InMesh ?? Matrix4x4.Identity) * Matrix4x4.CreateTranslation(0, 0, lift);
        Anchor? Axis(GearPart p, float lift) =>
            p.Anchors?.FirstOrDefault(a => a.Kind == AnchorKind.Bore) is { Size: > 0 } a ? a.Through(Place(p, lift)) : null;

        // A shaft lying down wants room under it for its handwheel, and its gear clear of the base.
        float lift = Demo.Lift;
        if (gear.Kind is GearKind.Bevel or GearKind.Worm)
            foreach (var p in result.Parts)
                if (Axis(p, lift) is { } a && MathF.Abs(a.Along.Z) < 0.5f)
                {
                    float low = MeshTransform.Transformed(p.Mesh, Place(p, lift)).ComputeBounds().Min.Z;
                    lift += MathF.Max(0, MathF.Max(Demo.Plate + 17f - a.At.Z, Demo.Lift - low));
                }

        var places = result.Parts.Select(p => Place(p, lift)).ToList();
        for (int i = 0; i < result.Parts.Count; i++)
        {
            var p = result.Parts[i];
            Matrix4x4.Invert(places[i], out var toPrint);
            demo.Placed(p.Name, i switch { 0 => "gear", 1 => "mate", _ => $"part {i + 1}" }, MeshTransform.Transformed(p.Mesh, places[i]), toPrint);
        }

        var axes = result.Parts.Select(p => Axis(p, lift)).ToList();
        Vector2 Flat(Anchor a) => new(a.At.X, a.At.Y);
        var world = demo.Pieces;
        float c = demo.Run;

        switch (gear.Kind)
        {
            case GearKind.Gear when gear.KeptTeeth > 0 && gear.Frame && world.Count > 1:
            {
                demo.Upright(Flat(axes[0]!.Value), [0], handle: true);

                // The frame slides in a channel, on a bed with the gear's circle taken out of it.
                var f = world[1].World.ComputeBounds();
                float travel = f.Size.X / 2f + 5f, tip = gear.Module * (gear.Teeth + 2) / 2f;
                float x0 = f.Min.X - travel, x1 = f.Max.X + travel;
                var bed = Shapes.Subtract(Shapes.Box(x0, f.Min.Y, Demo.Plate - 0.01f, x1, f.Max.Y, f.Min.Z - Demo.Gap),
                    Shapes.Cylinder(tip + 1.5f, -1, f.Max.Z + 1, Flat(axes[0]!.Value)));
                demo.AddToBase(bed);
                demo.AddToBase(Shapes.Box(x0, f.Min.Y - c - 2.5f, Demo.Plate - 0.01f, x1, f.Min.Y - c, f.Max.Z - 0.5f));
                demo.AddToBase(Shapes.Box(x0, f.Max.Y + c, Demo.Plate - 0.01f, x1, f.Max.Y + c + 2.5f, f.Max.Z - 0.5f));
                notes.Add("The frame slides in from the end of its channel.");
                break;
            }

            case GearKind.Gear:
                for (int i = 0; i < world.Count; i++)
                    if (axes[i] is { } a) demo.Upright(Flat(a), [i], handle: i == 0);
                break;

            case GearKind.Ring:
            {
                if (axes.Count < 2 || axes[1] is not { } pinion) return Generated.Refused("There is no pinion for the ring to run with.");
                demo.Upright(Flat(pinion), [1], handle: true);

                // The ring on a bed under its rim, kept round by posts and held down by a keeper
                // pressed onto them.
                var r = world[0].World.ComputeBounds();
                var middle = new Vector2(r.Center.X, r.Center.Y);
                float outer = r.Size.X / 2f, inner = gear.Module * (gear.Teeth - 2) / 2f;
                float post = 2f, round = outer + c + post, keeper = r.Max.Z + Demo.Gap;

                demo.AddToBase(Shapes.Tube(outer, inner + 0.5f, Demo.Plate - 0.01f, r.Min.Z - Demo.Gap, middle));
                var holes = new List<Mesh>();
                for (int k = 0; k < 6; k++)
                {
                    var at = middle + round * new Vector2(MathF.Cos(MathF.PI * k / 3f), MathF.Sin(MathF.PI * k / 3f));
                    demo.AddToBase(Shapes.Cylinder(post, Demo.Plate - 0.01f, keeper + 2.2f, at, 24));
                    holes.Add(Shapes.Cylinder(post + demo.Grip, keeper - 1, keeper + 4, at, 24));
                }

                var ring = Shapes.Subtract(Shapes.Tube(round + post + 3f, MathF.Max(outer - 2f, inner + 1f), keeper, keeper + 2.5f, middle), holes);
                demo.Lying("Ring keeper", "keeper", ring);
                notes.Add("Drop the ring into place inside the posts, then press the keeper down onto the posts over it.");
                break;
            }

            case GearKind.Rack:
            {
                if (axes.Count < 2 || axes[1] is not { } pinion) return Generated.Refused("There is no pinion for the rack to run with.");
                demo.Upright(Flat(pinion), [1], handle: true);

                // A channel along the rack: a bed, a rail along its back, and a post on its teeth's
                // side either side of the pinion, each joined to the rail over the rack by a bridge
                // - not a lip, which would print hanging in the air. It slides in from an end.
                var r = world[0].World.ComputeBounds();
                var at = Flat(pinion);
                float length = r.Size.X, x0 = r.Min.X - length / 2f, x1 = r.Max.X + length / 2f, top = r.Max.Z;
                float tip = gear.Module * (gear.PartnerTeeth + 2) / 2f, boss = demo.HoleRadius + 3f;
                bool pinionAbove = at.Y > r.Center.Y;
                float back = pinionAbove ? r.Min.Y : r.Max.Y, front = pinionAbove ? r.Max.Y : r.Min.Y, way = pinionAbove ? -1 : 1;

                float bedFront = pinionAbove ? MathF.Min(front, at.Y - boss) : MathF.Max(front, at.Y + boss);
                demo.AddToBase(Box2(x0, back, x1, bedFront, Demo.Plate - 0.01f, r.Min.Z - Demo.Gap));
                demo.AddToBase(Box2(x0, back + way * c, x1, back + way * (c + 2.5f), Demo.Plate - 0.01f, top + Demo.Gap + 1.5f));
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = at.X + side * (tip + 6f);
                    demo.AddToBase(Box2(x - 2, front - way * (c + 3f), x + 2, front - way * c, Demo.Plate - 0.01f, top + Demo.Gap + 1.5f));
                    demo.AddToBase(Box2(x - 2, back + way * (c + 2.5f), x + 2, front - way * (c + 3f), top + Demo.Gap, top + Demo.Gap + 1.5f));
                }

                demo.Cover(x0, r.Min.Y, x1, r.Max.Y);
                notes.Add("Slide the rack into its channel from one end, then turn it into mesh with the pinion.");
                break;
            }

            case GearKind.Bevel:
            {
                if (axes.Count < 2 || axes[0] is not { } upright || axes[1] is not { } lying) return Generated.Refused("There is no mate for the bevel to run with.");
                demo.Upright(Flat(upright), [0]);

                // The handwheel on the mate's shaft, on the far side from the other gear.
                var mid = world[1].World.ComputeBounds().Center;
                var along = lying.Along;
                if (Vector2.Dot(new Vector2(along.X, along.Y), new Vector2(mid.X, mid.Y) - Flat(upright)) < 0) along = -along;
                demo.Lying(lying.At, along, [1], Demo.Supports.Outside, handle: true);
                break;
            }

            case GearKind.Worm:
            {
                if (axes.Count < 2 || axes[0] is not { } worm || axes[1] is not { } wheel) return Generated.Refused("There is no wheel for the worm to drive.");
                demo.Upright(Flat(wheel), [1]);
                demo.Lying(worm.At, worm.Along, [0], Demo.Supports.Ends, handle: true);
                break;
            }

            case GearKind.Ratchet:
            {
                demo.Upright(Flat(axes[0]!.Value), [0], handle: true);
                if (world.Count > 1 && axes[1] is { } pivot) HoldPawl(demo, world[1], Flat(pivot), Flat(axes[0]!.Value), gear);
                break;
            }
        }

        token.ThrowIfCancellationRequested();
        var parts = demo.Finish(token);

        notes.Add($"Shafts are {demo.Size:0.#} mm D-shafts: press each part onto its shaft - they grip it, {2 * demo.Grip:0.##} mm over - and the shaft turns in its hole with {2 * demo.Run:0.##} mm to spare.");
        notes.Add("Upright shafts go in from under the base, their heads in the pockets; the crank goes on last.");

        var motion = MotionOf(gear, axes.Take(result.Parts.Count).Select(a => a is { } x ? Flat(x) : Vector2.Zero).ToList(), parts, lift);
        return new Generated(parts, notes)
        {
            Motion = motion is null ? null : motion with { Riders = demo.Riders },
            LaidOut = s.Organise
        };

        static Mesh Box2(float xa, float ya, float xb, float yb, float z0, float z1) =>
            Shapes.Box(MathF.Min(xa, xb), MathF.Min(ya, yb), z0, MathF.Max(xa, xb), MathF.Max(ya, yb), z1);
    }

    /// <summary>
    /// A pawl on a pin standing from the base, a cap pressed on over it, and a spring of its own: a
    /// thin tail from its boss, away from the wheel, lying against a post. Pushed out by a tooth,
    /// the pawl bends its tail against the post, which sends it back in behind the tooth.
    /// </summary>
    private static void HoldPawl(Demo demo, DemoPiece pawl, Vector2 pivot, Vector2 wheel, GearOptions gear)
    {
        var b = pawl.World.ComputeBounds();
        float pin = gear.BoreSize / 2f - demo.Run, boss = MathF.Max(gear.BoreSize / 2f + 1.6f, 3f);

        // Which way the pawl turns to go in: the way that brings its point, nearest the wheel, nearer.
        var point = pawl.World.Positions.MinBy(p => Vector2.Distance(new Vector2(p.X, p.Y), wheel));
        var hook = new Vector2(point.X, point.Y);
        var arm = hook - pivot;
        var toward = wheel - hook;
        float turn = MathF.Sign(arm.X * toward.Y - arm.Y * toward.X);
        if (turn == 0) turn = 1;

        var tail = Vector2.Normalize(pivot - wheel);
        var side = new Vector2(-tail.Y, tail.X);
        float length = 14f, width = 1.2f;
        var from = pivot + tail * (boss - 0.5f);
        var to = pivot + tail * (boss + length);
        pawl.World = Shapes.Union(pawl.World, Shapes.Prism(
            [from - side * width / 2f, to - side * width / 2f, to + side * width / 2f, from + side * width / 2f], b.Min.Z, b.Max.Z));

        // The post on the side that pushes the pawl the way it goes in.
        var post = to - tail * 2.5f - side * turn * (width / 2f + 2f + 0.05f);
        demo.AddToBase(Shapes.Cylinder(2f, Demo.Plate - 0.01f, b.Max.Z, post, 24));

        demo.AddToBase(Shapes.Cylinder(pin + 2.5f, Demo.Plate - 0.01f, b.Min.Z - Demo.Gap, pivot));
        demo.AddToBase(Shapes.Cylinder(pin, Demo.Plate - 0.01f, b.Max.Z + Demo.Gap + 2.2f, pivot, 32));
        demo.Lying("Pawl cap", "cap", Shapes.Subtract(Shapes.Cylinder(pin + 2.5f, b.Max.Z + Demo.Gap, b.Max.Z + Demo.Gap + 2.5f, pivot, 32), Shapes.Cylinder(pin + demo.Grip, b.Max.Z, b.Max.Z + 4f, pivot, 32)));
    }

    /// <summary>
    /// How the set turns, for the ones that do in the flat: a pair, a gear in a ring, a pinion on a
    /// rack, a cut-away gear in its frame. A bevel and a worm turn out of the plane, and a
    /// ratchet's pawl is held by nothing but friction here, so those have none.
    /// </summary>
    /// <param name="centres">Where each of the gear's own parts turns, as the set goes together.</param>
    private static Mechanism? MotionOf(GearOptions gear, IReadOnlyList<Vector2> centres, IReadOnlyList<GeneratedPart> parts, float lift = 0)
    {
        if (centres.Count != 2 || parts.Count < 2) return null;

        float layer = lift + MathF.Min(gear.Thickness, gear.MateThickness ?? gear.Thickness) / 2f;
        MovingPart Turning(int i, double reach = 0.3) => new(i, Joint.Revolute, centres[i], Reach: reach);
        MovingPart Sliding(int i) => new(i, Joint.Prismatic, default, Vector2.UnitX, Reach: 3);

        return gear.Kind switch
        {
            GearKind.Gear when gear.KeptTeeth > 0 && gear.Frame => new Mechanism([Turning(0), Sliding(1)], 0,
                gear.LockHeight > 0 ? [lift + gear.Thickness / 2f, lift + gear.Thickness + gear.LockHeight / 2f] : [lift + gear.Thickness / 2f], Reach: 3),
            GearKind.Gear => new Mechanism([Turning(0), Turning(1)], 0, [layer]),
            GearKind.Ring => new Mechanism([Turning(0), Turning(1)], 1, [layer]),
            GearKind.Rack => new Mechanism([Sliding(0), Turning(1)], 1, [layer]),
            _ => null
        };
    }

    /// <summary>
    /// A reciprocating frame, turned a whole turn each way by the motion check: the gear turning,
    /// the frame sliding only when pushed. The frame's first version passed every static test and
    /// jammed both ways round the moment it was turned; this is the check that caught it, run on
    /// every frame made rather than on the one in the tests. Null when it runs clear.
    /// </summary>
    private static string? Turned(GearOptions gear)
    {
        if (Gears.PlanFrame(gear, out _) is not { } plan) return null;

        // Thinned: the outlines are sampled finely enough to cut teeth from, and every step of the
        // run tries every edge. Two thousand points to a loop took the frame seconds to check.
        static Vector2[] Thin(IReadOnlyList<Vector2> loop) => Sections.Thinned(loop.ToArray(), 0.02f);

        var turning = new List<PlanarLoop> { new(0, Thin(plan.Gear)) };
        var sliding = new List<PlanarLoop> { new(0, Thin(plan.Cavity)) };
        if (plan.Lock is { } disc && plan.LockCavity is { } rails)
        {
            turning.Add(new(1, Thin(disc)));
            sliding.Add(new(1, Thin(rails)));
        }

        var bodies = new[] { PlanarBody.Turning("the gear", Vector2.Zero, [.. turning]), PlanarBody.Sliding("the frame", Vector2.UnitX, [.. sliding]) };

        // In the frame's own coordinates the gear's centre is at minus the slide; here the gear
        // stays put and the frame moves, so the frame stands at plus the slide.
        foreach (int way in new[] { +1, -1 })
        {
            var run = PlanarMotion.Drive(bodies, 0, way, [plan.Shown, plan.Slide(plan.Shown)], stepDegrees: 1.0, reach: 2.0);
            if (run.Jammed)
                return $"The frame jams {Math.Abs(run.JammedAt!.Value):0} degrees into a turn {(way > 0 ? "anticlockwise" : "clockwise")}. Try another number of kept teeth.";
        }

        return null;
    }

    /// <summary>
    /// Whether a part of the set is a whole wheel, the same all the way round: not a rack, a frame, a
    /// pawl, or a gear with teeth on part of its rim.
    /// </summary>
    private static bool Turns(GearOptions gear, int part) => part switch
    {
        0 => gear.Kind is GearKind.Gear && gear.KeptTeeth <= 0 || gear.Kind is GearKind.Ring or GearKind.Ratchet or GearKind.Bevel,
        1 => gear.KeptTeeth <= 0 && gear.Kind is GearKind.Gear or GearKind.Ring or GearKind.Rack,
        _ => false
    };

    /// <summary>
    /// A gear turns about its shaft, not about the middle of its outline - a cut-away gear is a
    /// disc with teeth over a quarter of its rim, and the middle of its box is well off its axis.
    /// At the plate, so a thicker gear grows up from where it stands. A rack or a frame, which has no
    /// axis, about the middle of its footprint.
    ///
    /// A whole gear with no hole in it turns about the middle of its corners, not of its box: with an
    /// odd number of teeth there is a tip on one side and a gap on the other, and turned about the
    /// middle of that it wobbled, and was said to jam.
    /// </summary>
    private static Vector3 PivotOf(GearPart part, bool turns)
    {
        var bounds = part.Mesh.ComputeBounds();
        var axis = part.Anchors?.FirstOrDefault(a => a.Kind == AnchorKind.Bore) ?? default;

        if (axis.Size <= 0 && turns)
        {
            // Every tooth has the same corners, so their average is the axis whatever the count.
            var corners = part.Mesh.Positions;
            return new Vector3((float)corners.Average(p => (double)p.X), (float)corners.Average(p => (double)p.Y), bounds.Min.Z);
        }

        return axis.Size > 0
            ? new Vector3(axis.At.X, axis.At.Y, bounds.Min.Z)
            : new Vector3(bounds.Center.X, bounds.Center.Y, bounds.Min.Z);
    }

    /// <summary>The options these settings ask for, before they are held to what can be made.</summary>
    public static GearOptions Options(Settings s)
    {
        bool framed = s.Kind == GearKind.Gear && s.Partial && s.Frame;
        bool partnered = s.HasPartner && s.Kind != GearKind.Ratchet && !framed;

        // Every side of the bore, so a flat moves out by it as well: twice over on each size, as each
        // is measured from one side to the other.
        float room = 2 * s.ShaftFit;

        return new GearOptions
        {
            Kind = s.Kind,
            Form = s.Form,
            Module = s.Module,
            Teeth = s.Teeth,
            Thickness = s.Thickness,
            PressureAngle = s.PressureAngle,
            HelixAngle = s.HelixAngle,
            Backlash = s.Backlash,
            Rim = s.Rim,
            Bore = s.Bore,
            BoreSize = s.BoreSize + room,
            BoreFlat = s.BoreFlat + room,
            HubDiameter = s.HubDiameter,
            HubHeight = s.HubHeight,
            SetScrew = s.SetScrew,
            Chamfer = s.Chamfer,
            PartnerTeeth = partnered ? s.PartnerTeeth : 0,
            KeptTeeth = s.Kind == GearKind.Gear && s.Partial ? s.KeptTeeth : 0,
            Frame = s.Frame,
            FrameEnds = s.FrameEnds,
            FrameClearance = s.FrameClearance,
            LockHeight = s.LockHeight,
            ConeAngle = s.ConeAngle,
            WormDiameter = s.WormDiameter,
            Undercut = s.Undercut,
            WithPawl = s.WithPawl,
            MateThickness = s.MateThickness > 0 ? s.MateThickness : null,
            MateBore = s.MateBore,
            MateBoreSize = s.MateBoreSize + room,
            MateBoreFlat = s.MateBoreFlat + room,
            MateHubDiameter = s.MateHubDiameter,
            MateHubHeight = s.MateHubHeight,
            MateSetScrew = s.MateSetScrew
        };
    }
}
