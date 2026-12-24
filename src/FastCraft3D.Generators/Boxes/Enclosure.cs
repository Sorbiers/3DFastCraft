using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Boxes;

public enum EnclosureLid
{
    [ShownAs("Lift-off")] LiftOff,
    [ShownAs("Screwed down")] Screwed
}

public enum Board
{
    // "4 or 5" until there were openings: their holes are the same and their sockets are not. The
    // name stays, for it is what a saved enclosure has.
    [ShownAs("Raspberry Pi 4")] RaspberryPi,
    [ShownAs("Raspberry Pi 5")] RaspberryPi5,
    [ShownAs("Raspberry Pi Zero")] RaspberryPiZero,
    [ShownAs("Arduino Uno")] ArduinoUno,
    Custom
}

/// <summary>
/// A box for a circuit board: standoffs where the board's mounting holes are, room round it, a lid,
/// openings for the plugs and vents. The boards' outlines and holes are from their makers' drawings;
/// their sockets are in <see cref="EnclosureOpenings"/>.
/// </summary>
public sealed class Enclosure : Generator<Enclosure.Settings>
{
    public override string Id => "box.enclosure";
    public override int Version => 1;
    public override string Category => "Boxes";
    public override string Title => "Electronics enclosure";
    public override string Summary => "A box for a board: standoffs at its mounting holes, a lid, openings for its sockets and up to six of your own, and vents.";

    /// <param name="Holes">From the board's lower left corner.</param>
    /// <param name="Screw">The screw's size: 2.5 for M2.5.</param>
    public sealed record BoardSpec(float Width, float Depth, Vector2[] Holes, float Screw);

    public static BoardSpec Spec(Board board, Settings s) => board switch
    {
        Board.RaspberryPi or Board.RaspberryPi5 => new(85f, 56f, [new(3.5f, 3.5f), new(61.5f, 3.5f), new(3.5f, 52.5f), new(61.5f, 52.5f)], 2.5f),
        Board.RaspberryPiZero => new(65f, 30f, [new(3.5f, 3.5f), new(61.5f, 3.5f), new(3.5f, 26.5f), new(61.5f, 26.5f)], 2.5f),
        Board.ArduinoUno => new(68.6f, 53.3f, [new(13.97f, 2.54f), new(15.24f, 50.8f), new(66.04f, 7.62f), new(66.04f, 35.56f)], 3f),
        _ => new(s.BoardWidth, s.BoardDepth,
            [new(s.HoleInset, s.HoleInset), new(s.BoardWidth - s.HoleInset, s.HoleInset),
             new(s.HoleInset, s.BoardDepth - s.HoleInset), new(s.BoardWidth - s.HoleInset, s.BoardDepth - s.HoleInset)], 3f)
    };

    public sealed record Settings(
        [Choice("Board")] Board Board = Board.RaspberryPi,
        [Length("Board width", 10, 180), ShowWhen(nameof(Board), Board.Custom)] float BoardWidth = 60f,
        [Length("Board depth", 10, 180), ShowWhen(nameof(Board), Board.Custom)] float BoardDepth = 40f,
        [Length("Hole inset", 2, 20, Hint = "From each edge to the middle of the corner holes"), ShowWhen(nameof(Board), Board.Custom)] float HoleInset = 3.5f,
        [Length("Clearance around it", 1, 30, Group = "Box")] float Gap = 3f,
        [Length("Inside height", 10, 100, Group = "Box", Hint = "From the floor to the underside of the lid")] float InsideHeight = 30f,
        [Wall("Wall", 1.2, 5, Group = "Box")] float Wall = 2f,
        [Length("Floor", 1, 5, Group = "Box")] float Floor = 2f,
        [Length("Standoffs", 2, 20, Group = "Box", Hint = "How high the board stands off the floor")] float Standoff = 5f,
        [Length("Corner radius", 0, 15, Group = "Box")] float Radius = 3f,
        [Clearance("Lid fit", 0.05, 1, Group = "Box")] float Fit = 0.2f,
        [Choice("Lid", Group = "Lid")] EnclosureLid Lid = EnclosureLid.LiftOff,
        [Length("Lid screws", 2, 5, Group = "Lid", Hint = "M3 for 3: through the lid into a post in each corner"), ShowWhen(nameof(Lid), EnclosureLid.Screwed)] float LidScrew = 3f,
        [Toggle("Openings for its sockets", Group = "Openings", Hint = "Every socket of the board, where its maker's drawing has it"),
         ShowWhen(nameof(Board), Board.RaspberryPi, Board.RaspberryPi5, Board.RaspberryPiZero, Board.ArduinoUno)] bool Sockets = false,
        [Clearance("Room round openings", 0, 2, Group = "Openings", Hint = "Added on every side of each opening")] float Room = 0.3f,
        [Length("Bevel", 0, 2, Group = "Openings", Hint = "Round the outside edge of each opening, to lead the plug in")] float Bevel = 0.5f,
        [Choice("Vents", Group = "Vents")] VentsIn Vents = VentsIn.None,
        [Choice("Vent pattern", Group = "Vents"), ShowWhen(nameof(Vents), VentsIn.Lid, VentsIn.Sides, VentsIn.LidAndSides)] VentPattern Pattern = VentPattern.Slots,
        [Choice("Opening 1", Group = "Opening 1", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening1 = OpeningFor.None,
        [Choice("Opening 1 side", Group = "Opening 1"), ShowWhen(nameof(Opening1), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side1 = BoxSide.Back,
        [Length("Opening 1 along", -95, 95, Group = "Opening 1", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening1), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along1 = 0f,
        [Length("Opening 1 height", 1, 99, Group = "Opening 1", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening1), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up1 = 12f,
        [Length("Opening 1 width", 1, 120, Group = "Opening 1", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening1), OpeningFor.Round, OpeningFor.Rectangle)] float Width1 = 10f,
        [Length("Opening 1 tall", 1, 90, Group = "Opening 1"), ShowWhen(nameof(Opening1), OpeningFor.Rectangle)] float Tall1 = 6f,
        [Choice("Opening 2", Group = "Opening 2", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening2 = OpeningFor.None,
        [Choice("Opening 2 side", Group = "Opening 2"), ShowWhen(nameof(Opening2), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side2 = BoxSide.Back,
        [Length("Opening 2 along", -95, 95, Group = "Opening 2", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening2), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along2 = 0f,
        [Length("Opening 2 height", 1, 99, Group = "Opening 2", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening2), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up2 = 12f,
        [Length("Opening 2 width", 1, 120, Group = "Opening 2", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening2), OpeningFor.Round, OpeningFor.Rectangle)] float Width2 = 10f,
        [Length("Opening 2 tall", 1, 90, Group = "Opening 2"), ShowWhen(nameof(Opening2), OpeningFor.Rectangle)] float Tall2 = 6f,
        [Choice("Opening 3", Group = "Opening 3", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening3 = OpeningFor.None,
        [Choice("Opening 3 side", Group = "Opening 3"), ShowWhen(nameof(Opening3), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side3 = BoxSide.Back,
        [Length("Opening 3 along", -95, 95, Group = "Opening 3", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening3), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along3 = 0f,
        [Length("Opening 3 height", 1, 99, Group = "Opening 3", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening3), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up3 = 12f,
        [Length("Opening 3 width", 1, 120, Group = "Opening 3", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening3), OpeningFor.Round, OpeningFor.Rectangle)] float Width3 = 10f,
        [Length("Opening 3 tall", 1, 90, Group = "Opening 3"), ShowWhen(nameof(Opening3), OpeningFor.Rectangle)] float Tall3 = 6f,
        [Choice("Opening 4", Group = "Opening 4", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening4 = OpeningFor.None,
        [Choice("Opening 4 side", Group = "Opening 4"), ShowWhen(nameof(Opening4), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side4 = BoxSide.Back,
        [Length("Opening 4 along", -95, 95, Group = "Opening 4", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening4), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along4 = 0f,
        [Length("Opening 4 height", 1, 99, Group = "Opening 4", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening4), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up4 = 12f,
        [Length("Opening 4 width", 1, 120, Group = "Opening 4", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening4), OpeningFor.Round, OpeningFor.Rectangle)] float Width4 = 10f,
        [Length("Opening 4 tall", 1, 90, Group = "Opening 4"), ShowWhen(nameof(Opening4), OpeningFor.Rectangle)] float Tall4 = 6f,
        [Choice("Opening 5", Group = "Opening 5", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening5 = OpeningFor.None,
        [Choice("Opening 5 side", Group = "Opening 5"), ShowWhen(nameof(Opening5), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side5 = BoxSide.Back,
        [Length("Opening 5 along", -95, 95, Group = "Opening 5", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening5), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along5 = 0f,
        [Length("Opening 5 height", 1, 99, Group = "Opening 5", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening5), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up5 = 12f,
        [Length("Opening 5 width", 1, 120, Group = "Opening 5", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening5), OpeningFor.Round, OpeningFor.Rectangle)] float Width5 = 10f,
        [Length("Opening 5 tall", 1, 90, Group = "Opening 5"), ShowWhen(nameof(Opening5), OpeningFor.Rectangle)] float Tall5 = 6f,
        [Choice("Opening 6", Group = "Opening 6", Hint = "For the plug that goes in it, or a round or rectangular hole of your own")] OpeningFor Opening6 = OpeningFor.None,
        [Choice("Opening 6 side", Group = "Opening 6"), ShowWhen(nameof(Opening6), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] BoxSide Side6 = BoxSide.Back,
        [Length("Opening 6 along", -95, 95, Group = "Opening 6", Hint = "From the middle of that side to the middle of the opening: to the right as you face it, less than nought to the left"), ShowWhen(nameof(Opening6), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Along6 = 0f,
        [Length("Opening 6 height", 1, 99, Group = "Opening 6", Hint = "Of its middle, above the floor inside"), ShowWhen(nameof(Opening6), OpeningFor.UsbC, OpeningFor.MicroUsb, OpeningFor.UsbA, OpeningFor.Hdmi, OpeningFor.Ethernet, OpeningFor.Power, OpeningFor.Headphone, OpeningFor.Round, OpeningFor.Rectangle)] float Up6 = 12f,
        [Length("Opening 6 width", 1, 120, Group = "Opening 6", Hint = "Across; for a round hole its diameter"), ShowWhen(nameof(Opening6), OpeningFor.Round, OpeningFor.Rectangle)] float Width6 = 10f,
        [Length("Opening 6 tall", 1, 90, Group = "Opening 6"), ShowWhen(nameof(Opening6), OpeningFor.Rectangle)] float Tall6 = 6f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Raspberry Pi 4, sockets and vents", new Settings(Board.RaspberryPi, Sockets: true, Vents: VentsIn.Lid)),
        ("Raspberry Pi 5, sockets and vents", new Settings(Board.RaspberryPi5, Sockets: true, Vents: VentsIn.Lid)),
        ("Raspberry Pi Zero, sockets", new Settings(Board.RaspberryPiZero, Sockets: true, InsideHeight: 20f)),
        ("Arduino Uno, sockets and vents", new Settings(Board.ArduinoUno, Sockets: true, Vents: VentsIn.Lid))
    ];

    /// <summary>One of the six openings as it is set.</summary>
    internal readonly record struct Slot(OpeningFor For, BoxSide Side, float Along, float Up, float Width, float Tall);

    internal static Slot[] Slots(Settings s) =>
    [
        new(s.Opening1, s.Side1, s.Along1, s.Up1, s.Width1, s.Tall1),
        new(s.Opening2, s.Side2, s.Along2, s.Up2, s.Width2, s.Tall2),
        new(s.Opening3, s.Side3, s.Along3, s.Up3, s.Width3, s.Tall3),
        new(s.Opening4, s.Side4, s.Along4, s.Up4, s.Width4, s.Tall4),
        new(s.Opening5, s.Side5, s.Along5, s.Up5, s.Width5, s.Tall5),
        new(s.Opening6, s.Side6, s.Along6, s.Up6, s.Width6, s.Tall6)
    ];

    private static Settings Placed(Settings s, int slot, BoxSide side, float along) => slot switch
    {
        0 => s with { Side1 = side, Along1 = along },
        1 => s with { Side2 = side, Along2 = along },
        2 => s with { Side3 = side, Along3 = along },
        3 => s with { Side4 = side, Along4 = along },
        4 => s with { Side5 = side, Along5 = along },
        _ => s with { Side6 = side, Along6 = along }
    };

    /// <summary>An opening is offered once the one before it is used, so a box with none has one row and not six.</summary>
    protected override bool Shows(Settings s, string parameter)
    {
        if (parameter == nameof(Settings.Fit)) return s.Lid == EnclosureLid.LiftOff;

        var slots = Slots(s);
        if (parameter is nameof(Settings.Room) or nameof(Settings.Bevel)) return HasSockets(s) || slots.Any(o => o.For != OpeningFor.None);
        for (int k = 1; k < slots.Length; k++)
            if (parameter == $"Opening{k + 1}") return slots[k].For != OpeningFor.None || slots[k - 1].For != OpeningFor.None;
        return true;
    }

    internal static bool HasSockets(Settings s) => s.Sockets && s.Board != Board.Custom;

    /// <summary>
    /// A new opening goes where there is room for it. They all start in the middle of the back, and the
    /// second one chosen was refused for running into the first before anybody could move it.
    /// </summary>
    protected override Settings Adjust(Settings before, Settings after, string changed)
    {
        var slots = Slots(after);
        for (int k = 0; k < slots.Length; k++)
        {
            if (changed != $"Opening{k + 1}" || slots[k].For == OpeningFor.None) continue;
            if (EnclosureOpenings.Problem(after) is null) return after;

            foreach (var side in new[] { slots[k].Side, BoxSide.Back, BoxSide.Right, BoxSide.Left, BoxSide.Front }.Distinct())
                for (int step = 0; step <= 95; step++)
                    foreach (float along in step == 0 ? [0f] : new[] { (float)step, -step })
                        if (Placed(after, k, side, along) is var moved && EnclosureOpenings.Problem(moved) is null) return moved;
        }

        return after;
    }

    /// <summary>A corner post's radius: round the screw's pilot, with a wall a screw can bite into.</summary>
    internal static float PostRadius(Settings s) => s.LidScrew / 2f + 1.6f;

    /// <summary>How far the lift-off lid's lip hangs down inside.</summary>
    internal const float Lip = 4f;

    /// <summary>The box outside. Screwed down, it is a post wider each way, so the corner posts stand clear of the board.</summary>
    internal static (float Width, float Depth, float Height) Outside(Settings s)
    {
        var board = Spec(s.Board, s);
        float posts = s.Lid == EnclosureLid.Screwed ? 2 * PostRadius(s) : 0f;
        return (board.Width + 2 * (s.Gap + s.Wall) + posts, board.Depth + 2 * (s.Gap + s.Wall) + posts, s.Floor + s.InsideHeight);
    }

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        if (s.InsideHeight < s.Standoff + 1.6f + 4 + 2)
            yield return "Not enough height inside for the standoffs, the board and the lid's lip.";

        var spec = Spec(s.Board, s);
        if (s.Board == Board.Custom && 2 * s.HoleInset > MathF.Min(s.BoardWidth, s.BoardDepth) - 4)
            yield return "The corner holes run into each other.";
        if (spec.Width + 2 * s.Gap + 2 * s.Wall > 200 || spec.Depth + 2 * s.Gap + 2 * s.Wall > 200)
            yield return "That box is bigger than the plate.";
        if (EnclosureOpenings.Problem(s) is { } problem)
            yield return problem;
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        var board = Spec(s.Board, s);
        var (width, depth, height) = Outside(s);
        var openings = EnclosureOpenings.Of(s);

        var pieces = new List<Mesh> { OpenBox.Tray(width, depth, height, s.Wall, s.Floor, s.Radius) };

        // A pilot hole a screw cuts its own thread into.
        float pilot = board.Screw * 0.85f;
        float post = board.Screw + 3f;
        var corner = new Vector2(-board.Width / 2f, -board.Depth / 2f);
        foreach (var hole in board.Holes)
            pieces.Add(Shapes.Tube(post / 2f, pilot / 2f, s.Floor - 0.5f, s.Floor + s.Standoff, corner + hole));

        var corners = new List<Vector2>();
        if (s.Lid == EnclosureLid.Screwed)
        {
            // In each inside corner, running into both walls, up to the rim the lid sits on.
            float r = PostRadius(s), cx = width / 2f - s.Wall - r + 0.5f, cy = depth / 2f - s.Wall - r + 0.5f;
            corners.AddRange([new(-cx, -cy), new(cx, -cy), new(-cx, cy), new(cx, cy)]);
            foreach (var c in corners)
                pieces.Add(Shapes.Tube(r, s.LidScrew * 0.85f / 2f, s.Floor - 0.5f, height, c));
        }

        token.ThrowIfCancellationRequested();
        var box = Shapes.Union(pieces);
        box = Shapes.Subtract(box, [.. openings.Select(o => EnclosureOpenings.Cutter(o, s)), .. EnclosureOpenings.SideVents(s, openings)]);
        token.ThrowIfCancellationRequested();
        var lidVents = EnclosureOpenings.LidVents(s);
        var notes = EnclosureOpenings.Notes(s, openings);

        if (s.Lid == EnclosureLid.Screwed)
        {
            // A flat lid the box's own outline, a clearance hole over each post.
            var plate = Shapes.Prism(Shapes.RoundedRect(width, depth, s.Radius), 0, s.Floor);
            var flat = Shapes.Subtract(plate, [.. corners.Select(c => Shapes.Cylinder(s.LidScrew / 2f + 0.2f, -1, s.Floor + 1, c)), .. lidVents]);
            var screwed = Shapes.InARow([("Enclosure", "box", box, Matrix4x4.Identity), ("Lid", "lid", flat, Matrix4x4.CreateTranslation(0, 0, height))]);
            return new Generated(screwed,
            [
                $"M{board.Screw:0.#} screws into {pilot:0.#} mm pilot holes for the board; M{s.LidScrew:0.#} screws through the lid into the corner posts.",
                .. notes
            ]);
        }

        var lid = Shapes.Subtract(LiddedBox.LiftOffLid(width, depth, s.Radius, s.Wall, s.Fit, s.Floor, Lip), lidVents);
        var together = Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, height + s.Floor);

        var parts = Shapes.InARow([("Enclosure", "box", box, Matrix4x4.Identity), ("Lid", "lid", lid, together)]);
        return new Generated(parts, [$"M{board.Screw:0.#} screws into {pilot:0.#} mm pilot holes.", .. notes]);
    }
}
