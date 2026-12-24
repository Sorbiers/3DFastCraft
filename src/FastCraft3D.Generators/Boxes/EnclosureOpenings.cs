using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Boxes;

/// <summary>What an opening is for, and so how large it is.</summary>
public enum OpeningFor
{
    None,
    [ShownAs("USB-C")] UsbC,
    [ShownAs("Micro-USB")] MicroUsb,
    [ShownAs("USB-A")] UsbA,
    [ShownAs("HDMI")] Hdmi,
    Ethernet,
    [ShownAs("Power jack")] Power,
    [ShownAs("Headphone jack")] Headphone,
    [ShownAs("Round hole")] Round,
    Rectangle
}

/// <summary>A side of the box, standing as it prints.</summary>
public enum BoxSide { Front, Back, Left, Right }

public enum VentsIn
{
    None,
    Lid,
    Sides,
    [ShownAs("Lid and sides")] LidAndSides
}

public enum VentPattern { Slots, Honeycomb }

/// <summary>
/// The openings and vents of the electronics enclosure: where they are, whether they can be, and the
/// solids that cut them.
///
/// An opening is the size of the plug and not of the socket. The socket is behind the wall, three
/// millimetres back and six with a screwed lid, so a cable's plastic body has to go into the wall with
/// it; an opening that only showed the socket would stop the plug short. The sockets that stand out
/// past the board - USB-A, Ethernet, the Uno's USB - come to the wall themselves, and theirs is the
/// size of the socket.
/// </summary>
internal static class EnclosureOpenings
{
    /// <param name="Along">Of its middle, from the middle of the side: to the right as one faces it from outside.</param>
    /// <param name="Up">Of its middle, from the plate.</param>
    /// <param name="Radius">Of its corners; half its width for a round one.</param>
    /// <param name="Slot">Which of the six it is, from nought, or -1 for one of the board's own.</param>
    internal sealed record Opening(string Name, BoxSide Side, float Along, float Up, float Width, float Tall, float Radius, int Slot)
    {
        public bool IsRound => Radius >= MathF.Min(Width, Tall) / 2f - 1e-3f && MathF.Abs(Width - Tall) < 1e-3f;
        public float Left => Along - Width / 2f;
        public float Right => Along + Width / 2f;
        public float Bottom => Up - Tall / 2f;
        public float Top => Up + Tall / 2f;
    }

    /// <summary>
    /// What goes through the wall. The plugs' bodies are the largest their standards allow, where one says
    /// - USB-C and micro-USB - and otherwise what is commonly sold.
    /// </summary>
    private static (float Width, float Tall, float Radius) SizeOf(OpeningFor what) => what switch
    {
        OpeningFor.UsbC => (12.4f, 6.6f, 2.5f),
        OpeningFor.MicroUsb => (10.6f, 8.5f, 1.5f),
        OpeningFor.UsbA => (15f, 8f, 0.5f),
        OpeningFor.Hdmi => (21.5f, 12f, 1.5f),
        OpeningFor.Ethernet => (16.5f, 14f, 0.5f),
        OpeningFor.Power => (12f, 12f, 6f),
        OpeningFor.Headphone => (10f, 10f, 5f),
        _ => default
    };

    private static readonly (float, float, float) MicroHdmi = (11.4f, 7.5f, 1.5f), MiniHdmi = (14f, 8f, 1.5f), UsbPair = (15f, 16.6f, 0.5f), UsbB = (12.6f, 11.6f, 0.5f);

    /// <summary>A board is this thick, near enough: 1.4 mm for the older Raspberry Pis, 1.6 for the rest.</summary>
    private const float BoardThick = 1.6f;

    /// <param name="At">Of its middle along the board's edge, from the board's lower left corner.</param>
    /// <param name="Up">Of its middle, over the board's upper face.</param>
    /// <param name="Out">How far it stands past the edge.</param>
    private sealed record Socket(string Name, BoxSide Side, float At, float Up, (float Width, float Tall, float Radius) Size, float Out = 0f);

    /// <summary>The slot for a memory card, which is under the board on the Pi 4 and 5: tall enough to get hold of the card.</summary>
    private const string CardUnder = "memory card";

    /// <summary>
    /// The boards' sockets, from their makers' drawings:
    /// Raspberry Pi 4 - RP-008343-DS, all but the card's slot, which it does not show and which is taken to be
    /// in the middle of the edge, as the 5's is. Pi 5 - RP-008347-DS; the card's place is measured off it.
    /// Pi Zero - RP-008367-DS (Zero W), and RP-008358-DS (Zero 2 W) has the same. Arduino Uno R3 - the A000066
    /// datasheet, 5.4, whose drawing is to scale and has the sockets with no figure to them: they are measured
    /// off it by the figures it does have. Heights are the drawings' for the Pi 4 and 5 and the parts' own
    /// for the others.
    /// </summary>
    private static Socket[] Sockets(Board board) => board switch
    {
        Board.RaspberryPi =>
        [
            new("USB-C", BoxSide.Front, 11.2f, 1.6f, SizeOf(OpeningFor.UsbC)), new("HDMI", BoxSide.Front, 26f, 1.5f, MicroHdmi), new("HDMI", BoxSide.Front, 39.5f, 1.5f, MicroHdmi),
            new("headphones", BoxSide.Front, 54f, 3f, SizeOf(OpeningFor.Headphone)),
            new("USB", BoxSide.Right, 9f, 8f, UsbPair, 3f), new("USB", BoxSide.Right, 27f, 8f, UsbPair, 3f), new("Ethernet", BoxSide.Right, 45.75f, 6.75f, SizeOf(OpeningFor.Ethernet), 3f),
            new(CardUnder, BoxSide.Left, 28f, 0f, (12f, 0f, 0.5f))
        ],
        Board.RaspberryPi5 =>
        [
            new("USB-C", BoxSide.Front, 11.2f, 1.6f, SizeOf(OpeningFor.UsbC)), new("HDMI", BoxSide.Front, 25.8f, 1.7f, MicroHdmi), new("HDMI", BoxSide.Front, 39.2f, 1.7f, MicroHdmi),
            new("Ethernet", BoxSide.Right, 10.2f, 6.75f, SizeOf(OpeningFor.Ethernet), 3f), new("USB", BoxSide.Right, 29.1f, 8f, UsbPair, 3f), new("USB", BoxSide.Right, 47f, 8f, UsbPair, 3f),
            new("power button", BoxSide.Left, 18.4f, 2f, (4f, 4f, 2f)), new(CardUnder, BoxSide.Left, 28.2f, 0f, (12f, 0f, 0.5f))
        ],
        Board.RaspberryPiZero =>
        [
            new("HDMI", BoxSide.Front, 12.4f, 1.6f, MiniHdmi), new("USB", BoxSide.Front, 41.4f, 1.4f, SizeOf(OpeningFor.MicroUsb)), new("power", BoxSide.Front, 54f, 1.4f, SizeOf(OpeningFor.MicroUsb)),
            new("card", BoxSide.Left, 16.9f, 0.8f, (12f, 4f, 0.5f))
        ],
        Board.ArduinoUno =>
        [
            new("power", BoxSide.Left, 7.4f, 6.5f, SizeOf(OpeningFor.Power), 1.6f), new("USB", BoxSide.Left, 38f, 5.5f, UsbB, 6.5f)
        ],
        _ => []
    };

    /// <summary>Every opening there is to be, the board's own first.</summary>
    internal static List<Opening> Of(Enclosure.Settings s)
    {
        var made = new List<Opening>();
        var board = Enclosure.Spec(s.Board, s);
        float under = s.Floor + s.Standoff, over = under + BoardThick;

        if (Enclosure.HasSockets(s))
            foreach (var socket in Sockets(s.Board))
            {
                // From the board's corner to the middle of the side, and to the right as one faces it.
                float along = socket.Side switch
                {
                    BoxSide.Front => socket.At - board.Width / 2f,
                    BoxSide.Back => board.Width / 2f - socket.At,
                    BoxSide.Right => socket.At - board.Depth / 2f,
                    _ => board.Depth / 2f - socket.At
                };
                var (width, tall, radius) = socket.Size;
                float up = over + socket.Up;
                if (socket.Name == CardUnder)
                {
                    float low = MathF.Max(s.Floor + s.Room, under - 4f), high = under + 1f;
                    (tall, up) = (high - low, (high + low) / 2f);
                }
                made.Add(Roomy(socket.Name, socket.Side, along, up, width, tall, radius, s.Room, -1));
            }

        // Two of the board's so near that only a sliver of wall would stand between them are one opening.
        for (int i = 0; i < made.Count; i++)
            for (int j = 0; j < made.Count; j++)
                if (i != j && made[i].Side == made[j].Side && !made[i].IsRound && !made[j].IsRound
                    && made[i].Bottom < made[j].Top && made[j].Bottom < made[i].Top
                    && made[i].Right < made[j].Left && made[j].Left - made[i].Right < 2 * BevelOf(s) + 0.3f)
                {
                    float right = made[j].Left + 0.5f;
                    made[i] = made[i] with { Along = (made[i].Left + right) / 2f, Width = right - made[i].Left };
                }

        var slots = Enclosure.Slots(s);
        for (int k = 0; k < slots.Length; k++)
        {
            var o = slots[k];
            if (o.For == OpeningFor.None) continue;
            var (width, tall, radius) = o.For switch
            {
                OpeningFor.Round => (o.Width, o.Width, o.Width / 2f),
                OpeningFor.Rectangle => (o.Width, o.Tall, MathF.Min(0.5f, MathF.Min(o.Width, o.Tall) / 4f)),
                _ => SizeOf(o.For)
            };
            made.Add(Roomy($"Opening {k + 1}", o.Side, o.Along, s.Floor + o.Up, width, tall, radius, s.Room, k));
        }

        return made;
    }

    private static Opening Roomy(string name, BoxSide side, float along, float up, float width, float tall, float radius, float room, int slot) =>
        new(name, side, along, up, width + 2 * room, tall + 2 * room, radius + room, slot);

    /// <summary>How far to either side of its middle a side is flat inside and out, with nothing behind it.</summary>
    private static float Reach(Enclosure.Settings s, BoxSide side)
    {
        var (width, depth, _) = Enclosure.Outside(s);
        float half = (side is BoxSide.Front or BoxSide.Back ? width : depth) / 2f;
        float corner = MathF.Max(s.Radius, s.Wall);
        if (s.Lid == EnclosureLid.Screwed) corner = MathF.Max(corner, s.Wall + 2 * Enclosure.PostRadius(s) - 0.5f);
        return half - corner - 0.3f;
    }

    /// <summary>The highest an opening may go: under the lid's lip, or a rim's width under a flat lid.</summary>
    private static float Ceiling(Enclosure.Settings s) =>
        s.Floor + s.InsideHeight - (s.Lid == EnclosureLid.LiftOff ? Enclosure.Lip + 0.2f : 1.2f);

    /// <summary>The bevel these walls can take: some of the wall is left square, or the edge would be a blade.</summary>
    private static float BevelOf(Enclosure.Settings s) => MathF.Min(s.Bevel, MathF.Min(s.Wall, s.Floor) - 0.5f);

    /// <summary>Why the openings cannot be made, or null when they can.</summary>
    internal static string? Problem(Enclosure.Settings s)
    {
        var all = Of(s);
        float ceiling = Ceiling(s), bevel = BevelOf(s);

        foreach (var o in all)
        {
            string name = o.Slot >= 0 ? o.Name : $"The {o.Name} opening";
            float reach = Reach(s, o.Side) - bevel;
            if (o.Width > 2 * reach) return $"{name} is wider than the {Side(o)} has room for, {MathF.Max(0, 2 * reach):0.#} mm.";
            if (MathF.Max(-o.Left, o.Right) > reach)
                return $"{name} runs into the corner{(s.Lid == EnclosureLid.Screwed ? " or its screw post" : "")}: on the {Side(o)} its middle can be up to {reach - o.Width / 2f:0.#} mm from the side's middle.";
            if (o.Bottom < s.Floor - 1e-3f)
                return o.Slot >= 0 ? $"{name} goes below the floor inside: its middle has to be {o.Tall / 2f:0.#} mm up or more."
                    : $"{name} goes below the floor inside. Raise the standoffs by {s.Floor - o.Bottom:0.#} mm.";
            if (o.Top > ceiling + 1e-3f)
                return o.Slot >= 0 && o.Tall <= ceiling - s.Floor ? $"{name} reaches the lid{(s.Lid == EnclosureLid.LiftOff ? "'s lip" : "")}: its middle can be up to {ceiling - o.Tall / 2f - s.Floor:0.#} mm above the floor."
                    : $"{name} reaches the lid{(s.Lid == EnclosureLid.LiftOff ? "'s lip" : "")}. Make the inside {o.Top - ceiling:0.#} mm higher.";
        }

        // The board's own are as near each other as its sockets are, and joined where too little is left
        // between them. One of the six is set by hand, and can be moved.
        float between = 1f + 2 * bevel;
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                if (all[j].Slot >= 0 && all[i].Side == all[j].Side
                    && all[i].Left < all[j].Right + between && all[j].Left < all[i].Right + between
                    && all[i].Bottom < all[j].Top + between && all[j].Bottom < all[i].Top + between)
                    return $"{all[j].Name} runs into {(all[i].Slot >= 0 ? $"opening {all[i].Slot + 1}" : $"the {all[i].Name} opening")} on the {Side(all[i])}.";

        return null;
    }

    private static string Side(Opening o) => o.Side.ToString().ToLowerInvariant();

    // --- What cuts them ------------------------------------------------------------------------

    /// <summary>
    /// A cutter drawn facing the front - across along X, up along Y, out of the box along Z, nought at the
    /// outside of the wall - turned to its side of the box.
    /// </summary>
    private static Matrix4x4 On(BoxSide side, Enclosure.Settings s)
    {
        var (width, depth, _) = Enclosure.Outside(s);
        float out_ = (side is BoxSide.Front or BoxSide.Back ? depth : width) / 2f;
        float turn = side switch { BoxSide.Right => 1, BoxSide.Back => 2, BoxSide.Left => 3, _ => 0 } * MathF.PI / 2f;
        return Matrix4x4.CreateRotationX(MathF.PI / 2f) * Matrix4x4.CreateTranslation(0, -out_, 0) * Matrix4x4.CreateRotationZ(turn);
    }

    /// <summary>Straight through the wall, and opening out over the bevel's depth at the outside.</summary>
    internal static Mesh Cutter(Opening o, Enclosure.Settings s)
    {
        float bevel = BevelOf(s);
        List<Vector2> Outline(float larger)
        {
            var middle = new Vector2(o.Along, o.Up);
            return o.IsRound ? Shapes.Circle(o.Width / 2f + larger, middle, Shapes.Sides(o.Width / 2f))
                : Shapes.RoundedRect(o.Width + 2 * larger, o.Tall + 2 * larger, MathF.Min(o.Radius, MathF.Min(o.Width, o.Tall) / 2f - 0.05f) + larger, middle, steps: 6);
        }

        const float beyond = 0.5f;
        var layers = new List<(float, List<Vector2>)> { (-s.Wall - beyond, Outline(0)) };
        if (bevel > 0.05f) layers.Add((-bevel, Outline(0)));
        layers.Add((beyond, Outline(bevel > 0.05f ? bevel + beyond : 0)));
        return MeshTransform.Transformed(Shapes.Loft(layers), On(o.Side, s));
    }

    // --- Vents ---------------------------------------------------------------------------------

    private const float SlotWide = 2f, SlotBar = 2f, SlotLong = 28f, SlotRib = 3f, HexWide = 5f, HexBar = 1.6f;

    /// <summary>A pattern is held to so many holes, larger ones on a larger face, or the preview waits on it.</summary>
    private const int MostHoles = 220;

    /// <summary>Slots or cells over a face, leaving out any that would come near what is there already.</summary>
    /// <param name="free">Whether a hole of this middle and half size may be made.</param>
    private static Mesh? Pattern(VentPattern pattern, float x0, float y0, float x1, float y1, float low, float high, Func<Vector2, Vector2, bool> free)
    {
        float wide = x1 - x0, tall = y1 - y0;
        if (wide < 6f || tall < 6f) return null;
        var middle = new Vector2((x0 + x1) / 2f, (y0 + y1) / 2f);
        var holes = new List<Mesh>();

        if (pattern == VentPattern.Slots)
        {
            int across = (int)((wide + SlotBar) / (SlotWide + SlotBar)), rows = Math.Max(1, (int)MathF.Ceiling((tall + SlotRib) / (SlotLong + SlotRib)));
            float length = (tall - (rows - 1) * SlotRib) / rows;
            for (int i = 0; i < across; i++)
                for (int j = 0; j < rows; j++)
                {
                    var at = new Vector2(middle.X + (i - (across - 1) / 2f) * (SlotWide + SlotBar), y0 + length / 2f + j * (length + SlotRib));
                    Upright(at, length);
                }

            // What an opening is in the way of is tried again above and below it: half a slot is still a vent.
            void Upright(Vector2 at, float length)
            {
                if (length < 6f) return;
                var half = new Vector2(SlotWide / 2f, length / 2f);
                if (free(at, half)) holes.Add(Shapes.Prism(Shapes.Rect(at.X - half.X, at.Y - half.Y, at.X + half.X, at.Y + half.Y), low, high));
                else
                {
                    Upright(at with { Y = at.Y - length / 4f }, length / 2f - 0.5f);
                    Upright(at with { Y = at.Y + length / 4f }, length / 2f - 0.5f);
                }
            }
        }
        else
        {
            float cell = MathF.Max(HexWide, MathF.Sqrt(wide * tall / (MostHoles * 0.866f)) - HexBar), pitch = cell + HexBar, rise = pitch * 0.866f, radius = cell / 1.7320508f;
            int across = (int)((wide - cell) / pitch) + 1, rows = (int)((tall - 2 * radius) / rise) + 1;
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < across - j % 2; i++)
                {
                    var at = new Vector2(middle.X + (i - (across - 1) / 2f + (j % 2) / 2f) * pitch, middle.Y + (j - (rows - 1) / 2f) * rise);
                    // A corner uppermost: in a wall each cell then closes over itself, with nothing to bridge.
                    if (free(at, new Vector2(cell / 2f, radius)))
                        holes.Add(Shapes.Prism(Enumerable.Range(0, 6).Select(k => at + radius * new Vector2(MathF.Cos(MathF.PI * (k / 3f + 0.5f)), MathF.Sin(MathF.PI * (k / 3f + 0.5f)))).ToList(), low, high));
                }
        }

        return holes.Count == 0 ? null : Mesh.Combine(holes);
    }

    /// <summary>For each side with room, one solid that cuts its vents.</summary>
    internal static List<Mesh> SideVents(Enclosure.Settings s, IReadOnlyList<Opening> openings)
    {
        var made = new List<Mesh>();
        if (s.Vents is not (VentsIn.Sides or VentsIn.LidAndSides)) return made;

        float clear = 2f + BevelOf(s);
        foreach (var side in Enum.GetValues<BoxSide>())
        {
            var there = openings.Where(o => o.Side == side).ToList();
            float reach = Reach(s, side) - 1f;
            if (Pattern(s.Pattern, -reach, s.Floor + 3f, reach, Ceiling(s) - 1f, -s.Wall - 0.5f, 0.5f,
                    (at, half) => there.All(o => at.X + half.X + clear < o.Left || at.X - half.X - clear > o.Right || at.Y + half.Y + clear < o.Bottom || at.Y - half.Y - clear > o.Top))
                is { } cutter) made.Add(MeshTransform.Transformed(cutter, On(side, s)));
        }

        return made;
    }

    /// <summary>What cuts the vents in the lid, as it prints: its plate on the plate. Inside its lip, and clear of the screws.</summary>
    internal static List<Mesh> LidVents(Enclosure.Settings s)
    {
        if (s.Vents is not (VentsIn.Lid or VentsIn.LidAndSides)) return [];

        var (width, depth, _) = Enclosure.Outside(s);
        float rim = s.Lid == EnclosureLid.LiftOff ? 2 * s.Wall + s.Fit + 2f : s.Wall + 2 * Enclosure.PostRadius(s) + 1f;
        float x = width / 2f - rim, y = depth / 2f - rim;
        return Pattern(s.Pattern, -x, -y, x, y, -0.5f, s.Floor + 0.5f, (_, _) => true) is { } cutter ? [cutter] : [];
    }

    /// <summary>What is worth saying of them.</summary>
    internal static List<string> Notes(Enclosure.Settings s, IReadOnlyList<Opening> openings)
    {
        var notes = new List<string>();
        if (Enclosure.HasSockets(s))
        {
            notes.Add($"Openings for {string.Join(", ", openings.Where(o => o.Slot < 0).GroupBy(o => o.Name).Select(g => g.Count() > 1 ? $"{g.Count()} x {g.Key}" : g.Key))}, from the maker's drawing. Try your own cables: their plugs vary.");
            float free = s.Gap + (s.Lid == EnclosureLid.Screwed ? Enclosure.PostRadius(s) : 0f);
            if (Sockets(s.Board).MaxBy(k => k.Out) is { } far && far.Out > free + 0.01f)
                notes.Add($"The {far.Name} socket stands out {far.Out:0.#} mm past the board, into its opening: put the board in at a slant, that side first.");
        }
        if (s.Vents is VentsIn.Sides or VentsIn.LidAndSides && SideVents(s, openings).Count == 0) notes.Add("There is no room for vents in the sides.");
        if (s.Vents is VentsIn.Lid or VentsIn.LidAndSides && LidVents(s).Count == 0) notes.Add("There is no room for vents in the lid.");
        return notes;
    }
}
