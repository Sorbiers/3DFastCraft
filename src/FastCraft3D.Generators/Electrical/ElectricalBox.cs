using System.Numerics;
using FastCraft3D.Generators.Boxes;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Electrical;

public enum CableEntry
{
    [ShownAs("Open holes")] Open,
    [ShownAs("Knock-outs")] Knockout
}

public enum BoxMounting
{
    [ShownAs("Ears at the sides")] Ears,
    [ShownAs("Holes in the bottom")] Holes,
    [ShownAs("None")] None
}

/// <summary>
/// A box to join low-voltage wires in: cable entries in each side, a lid, and something to screw it to the wall by.
///
/// For low voltage and nothing else, which is said on its panel: a print has no fire rating, and what a code asks for
/// round house wiring is a box that has been approved.
/// </summary>
public sealed class ElectricalBox : Generator<ElectricalBox.Settings>
{
    public override string Id => "electrical.box";
    public override int Version => 1;
    public override string Category => "Electrical";
    public override string Title => "Junction box, low voltage";
    public override string Summary => "A box for joining low-voltage wires, with cable entries in its sides, a lid, and ears or holes to screw it to a wall.";

    public override string? Caution => "Low voltage only: LED strips, doorbells, sensors, speakers, garden lights. Never for house wiring. "
                                       + "A printed box has no fire rating, and electrical codes ask for approved boxes. Check the rules where you live.";

    public sealed record Settings(
        [Length("Width", 30, 200, Group = "Box", Hint = "Outside, left to right, without the ears")] float Width = 80f,
        [Length("Depth", 30, 200, Group = "Box", Hint = "Outside, front to back")] float Depth = 60f,
        [Length("Height", 15, 120, Group = "Box", Hint = "Outside, without the lid")] float Height = 35f,
        [Wall("Wall", 1.2, 5, Group = "Box")] float Wall = 2f,
        [Length("Floor", 1, 5, Group = "Box", Hint = "The lid is as thick")] float Floor = 2f,
        [Length("Corner radius", 0, 15, Group = "Box")] float Radius = 4f,
        [Choice("Lid", Group = "Box")] EnclosureLid Lid = EnclosureLid.Screwed,
        [Length("Lid screws", 2, 5, Group = "Box", Hint = "M3 for 3: through the lid into a post in each corner"), ShowWhen(nameof(Lid), EnclosureLid.Screwed)] float LidScrew = 3f,
        [Clearance("Lid fit", 0.05, 1, Group = "Box"), ShowWhen(nameof(Lid), EnclosureLid.LiftOff)] float Fit = 0.2f,
        [Choice("Entries", Group = "Cable entries", Hint = "Holes as they are, or thin rounds to push out where a cable goes in")] CableEntry Entry = CableEntry.Knockout,
        [Length("Entry diameter", 3, 60, Group = "Cable entries", Hint = "The cable, its gland or the conduit, and a little over")] float Diameter = 16f,
        [Count("Left side", 0, 6, Group = "Cable entries")] int Left = 1,
        [Count("Right side", 0, 6, Group = "Cable entries")] int Right = 1,
        [Count("Front side", 0, 6, Group = "Cable entries")] int Front = 0,
        [Count("Back side", 0, 6, Group = "Cable entries")] int Back = 2,
        [Choice("Mounting", Group = "Mounting")] BoxMounting Mounting = BoxMounting.Ears,
        [Length("Wall screws", 2, 8, Group = "Mounting", Hint = "The screw's diameter"), ShowWhen(nameof(Mounting), BoxMounting.Ears, BoxMounting.Holes)] float WallScrew = 4f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Small splice box", Default with { Width = 50, Depth = 40, Height = 24, Lid = EnclosureLid.LiftOff, Entry = CableEntry.Open, Diameter = 6, Back = 0, WallScrew = 3 }),
        ("Cable glands, M16", Default with { Diameter = 16.3f, Entry = CableEntry.Open }),
        ("Conduit, 20 mm", Default with { Width = 90, Depth = 70, Height = 40, Diameter = 20.4f }),
        ("Conduit, 25 mm", Default with { Width = 100, Depth = 90, Height = 48, Diameter = 25.4f }),
        ("Conduit, 1/2 inch", Default with { Width = 90, Depth = 70, Height = 40, Diameter = 22f }),
        ("Conduit, 3/4 inch", Default with { Width = 110, Depth = 90, Height = 50, Diameter = 27.4f }),
    ];

    /// <summary>What is left of the wall behind a knock-out's groove, and how wide the groove is.</summary>
    private const float Skin = 0.5f, Groove = 1.2f;

    private static float Post(Settings s) => s.Lid == EnclosureLid.Screwed ? s.LidScrew / 2f + 1.6f : 0f;
    private static float Ear(Settings s) => s.WallScrew + 8f;
    private static float Lip(Settings s) => s.Lid == EnclosureLid.LiftOff ? 4f : 0f;

    /// <summary>How much of the inside of a side is clear for entries, of one so long.</summary>
    private static float Clear(Settings s, float side) => side - 2f * MathF.Max(s.Wall + 2f * Post(s), MathF.Max(s.Radius, s.Wall) + 0.5f);

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        float tall = s.Height - s.Floor - Lip(s), post = Post(s);
        if (s.Mounting == BoxMounting.Ears && s.Width + 2f * Ear(s) > 256f) yield return "That box is bigger than the plate.";
        else if (4f * post + 2f * s.Wall > MathF.Min(s.Width, s.Depth) - 4f) yield return "The posts for the lid's screws run into each other. A larger box, or thinner screws.";
        else if (s.Radius > MathF.Min(s.Width, s.Depth) / 2f - s.Wall - 2f) yield return "The corners are too round for the box.";
        else if (s.Left + s.Right + s.Front + s.Back > 0 && s.Diameter > tall - 3f) yield return $"The entries are too large for the height: at most {MathF.Max(0, tall - 3f):0.#} mm, or a higher box.";
        else if (s.Entry == CableEntry.Knockout && s.Diameter < 3f * Groove + 1f) yield return $"Too small for a knock-out: at least {3f * Groove + 1f:0.#} mm, or open holes.";
        else
            foreach (var (count, side, name) in new[] { (Math.Max(s.Left, s.Right), s.Depth, "left and right"), (Math.Max(s.Front, s.Back), s.Width, "front and back") })
                if (count > 0 && count * (s.Diameter + 2f) > Clear(s, side) + 2f)
                {
                    yield return name == "left and right" ? $"Not enough room for {count} entries at the left and right. Fewer or smaller ones, or a deeper box."
                        : $"Not enough room for {count} entries at the front and back. Fewer or smaller ones, or a wider box.";
                    break;
                }
    }

    /// <summary>A new entry size makes the box as high as it needs: choosing one and being refused for the height helps nobody.</summary>
    protected override Settings Adjust(Settings before, Settings after, string changed)
    {
        float least = after.Diameter + after.Floor + Lip(after) + 3f;
        return changed is nameof(Settings.Diameter) or nameof(Settings.Lid) && after.Height < least ? after with { Height = MathF.Min(120f, MathF.Ceiling(least)) } : after;
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        float hw = s.Width / 2f, hd = s.Depth / 2f, post = Post(s);
        var pieces = new List<Mesh> { OpenBox.Tray(s.Width, s.Depth, s.Height, s.Wall, s.Floor, s.Radius) };
        var cuts = new List<Mesh>();

        var corners = new List<Vector2>();
        if (post > 0)
        {
            float cx = hw - s.Wall - post + 0.5f, cy = hd - s.Wall - post + 0.5f;
            corners.AddRange([new(-cx, -cy), new(cx, -cy), new(-cx, cy), new(cx, cy)]);
            // Not outside the box where its corner is rounder than the post.
            var within = Shapes.Prism(Shapes.RoundedRect(s.Width - 0.2f, s.Depth - 0.2f, MathF.Max(0, s.Radius - 0.1f)), s.Floor - 0.5f, s.Height);
            foreach (var c in corners)
            {
                pieces.Add(Shapes.Intersect(Shapes.Cylinder(post, s.Floor - 0.5f, s.Height, c), within));
                cuts.Add(Shapes.Cylinder(s.LidScrew * 0.85f / 2f, s.Floor, s.Height + 1f, c));
            }
        }

        if (s.Mounting == BoxMounting.Ears)
        {
            float ear = Ear(s), thick = s.Floor + 1f;
            foreach (int side in new[] { -1, 1 })
            {
                float x = side * (hw + ear / 2f);
                pieces.Add(Shapes.Cylinder(ear / 2f, 0, thick, new Vector2(x, 0)));
                pieces.Add(Shapes.Box(side * (hw - s.Wall / 2f), -ear / 2f, 0, x, ear / 2f, thick));
                cuts.Add(Shapes.Cylinder(s.WallScrew / 2f + 0.25f, -1, thick + 1, new Vector2(x, 0)));
            }
        }
        else if (s.Mounting == BoxMounting.Holes)
        {
            float apart = (s.Width - 2f * s.Wall) / 4f;
            foreach (int side in new[] { -1, 1 }) cuts.Add(Shapes.Cylinder(s.WallScrew / 2f + 0.25f, -1, s.Floor + 0.5f, new Vector2(side * apart, 0)));
        }

        // Midway between the floor and what hangs down from the lid.
        float up = s.Floor + (s.Height - s.Floor - Lip(s)) / 2f;
        void Entries(int count, float side, Func<Mesh, float, Mesh> put)
        {
            float pitch = Clear(s, side) / Math.Max(1, count);
            for (int i = 0; i < count; i++) cuts.Add(put(Cutter(s), (i - (count - 1) / 2f) * pitch));
        }

        // Each drawn along Z from the outside of the wall in, and turned to its side.
        Entries(s.Left, s.Depth, (m, along) => To(m, -MathF.PI / 2f, new Vector3(-hw, along, up)));
        Entries(s.Right, s.Depth, (m, along) => To(m, MathF.PI / 2f, new Vector3(hw, along, up)));
        Entries(s.Front, s.Width, (m, along) => To(m, 0f, new Vector3(along, -hd, up)));
        Entries(s.Back, s.Width, (m, along) => To(m, MathF.PI, new Vector3(along, hd, up)));

        token.ThrowIfCancellationRequested();
        var box = Shapes.Subtract(Shapes.Union(pieces), cuts);

        Mesh lid;
        Matrix4x4 together;
        if (post > 0)
        {
            lid = Shapes.Subtract(Shapes.Prism(Shapes.RoundedRect(s.Width, s.Depth, s.Radius), 0, s.Floor), corners.Select(c => Shapes.Cylinder(s.LidScrew / 2f + 0.2f, -1, s.Floor + 1, c)).ToList());
            together = Matrix4x4.CreateTranslation(0, 0, s.Height);
        }
        else
        {
            lid = LiddedBox.LiftOffLid(s.Width, s.Depth, s.Radius, s.Wall, s.Fit, s.Floor, Lip(s));
            together = Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, s.Height + s.Floor);
        }

        var notes = new List<string>();
        if (post > 0) notes.Add($"M{s.LidScrew:0.#} screws through the lid cut their own thread in the corner posts.");
        if (s.Entry == CableEntry.Knockout && s.Left + s.Right + s.Front + s.Back > 0) notes.Add("Push a knock-out from outside with a screwdriver, and trim what is left with a knife.");
        return new Generated(Shapes.InARow([("Junction box", "box", box, Matrix4x4.Identity), ("Lid", "lid", lid, together)]), notes);
    }

    /// <summary>What an entry takes out of a wall: all of it, or a groove that leaves a skin to break. From the outside, to be seen where it is.</summary>
    private static Mesh Cutter(Settings s)
    {
        float r = s.Diameter / 2f;
        return s.Entry == CableEntry.Open ? Shapes.Cylinder(r, -1f, s.Wall + 1f)
            : Shapes.Tube(r, r - Groove, -1f, s.Wall - MathF.Min(Skin, 0.4f * s.Wall));
    }

    /// <summary>From up out of the plate to in through a wall: the front one, turned round to the others.</summary>
    private static Mesh To(Mesh cutter, float round, Vector3 at) =>
        MeshTransform.Transformed(cutter, Matrix4x4.CreateRotationX(-MathF.PI / 2f) * Matrix4x4.CreateRotationZ(round) * Matrix4x4.CreateTranslation(at));
}
