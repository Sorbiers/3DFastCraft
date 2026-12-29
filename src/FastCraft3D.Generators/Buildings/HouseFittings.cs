using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;

namespace FastCraft3D.Generators.Buildings;

/// <summary>What is done about the doors and windows of a house.</summary>
public enum HouseFilling
{
    /// <summary>The openings are left as they are.</summary>
    None,

    /// <summary>A door or a window in each, standing where it goes.</summary>
    InPlace,

    /// <summary>The same ones lying on their backs beside the house, as they print best.</summary>
    Flat
}

/// <summary>A door or a window made for one opening of a house, with the settings it was made to, so that it can be changed later like any other.</summary>
/// <param name="At">Where the middle of its back goes, on the bottom of its opening; in the house's millimetres.</param>
/// <param name="Turn">Degrees it is turned by about the upright, for its face to be on the outside.</param>
/// <param name="Outside">It is in an outside wall.</param>
/// <param name="Round">For one that is not square: the wall between it and its opening, as part of the house. Null for the others.</param>
public sealed record HouseFitting(OpeningKind Kind, Generator Generator, object Settings, Generated Made, Vector3 At, float Turn, bool Outside, Mesh? Round = null);

/// <summary>What the doors or the windows of a house are to be like: settings of the Library's own, and the scale they were chosen at.</summary>
public sealed record HouseStyle(object Settings, float Scale);

/// <summary>
/// The three kinds there are in a house, null for plain ones. The door to the street is one thing and the door of a
/// bedroom another, so those are told apart by whether they are in an outside wall.
/// </summary>
public sealed record HouseStyles(HouseStyle? Windows = null, HouseStyle? OutsideDoors = null, HouseStyle? InsideDoors = null)
{
    public static HouseStyles Plain { get; } = new();

    internal HouseStyle? For(OpeningKind kind, bool outside) => kind == OpeningKind.Window ? Windows : outside ? OutsideDoors : InsideDoors;
}

public sealed partial class HousePlan
{
    /// <summary>
    /// A door for every door and a window for every window, to the size of its opening less the gap a part needs to
    /// slide in by.
    ///
    /// What is thin in a real one is made as thick as it prints: a frame of six centimetres is half a millimetre at
    /// 1:120, and a glazing bar next to nothing. Where the panes or the panels would then be too small, there are
    /// fewer of them; an opening too small for even that is left open and counted.
    /// </summary>
    /// <param name="flat">Lying on their backs, to print.</param>
    /// <param name="styles">What the windows and the doors are to be like; null for plain ones made to suit.</param>
    public List<HouseFitting> Fit(float scale, HouseHeights heights, float floor, Printer printer, bool glass, bool flat, out int left,
        HouseStyles? styles = null, CancellationToken token = default)
    {
        left = 0;
        var made = new List<HouseFitting>();
        if (Now is not { Walls.Count: > 0 } found) return made;

        var (min, max) = Reach(found.Walls);
        var middle = (min + max) / 2;
        float per = PerSample / scale;
        var model = heights * (1f / scale);

        foreach (var (opening, kind) in Openings())
        {
            if (kind is not (OpeningKind.Door or OpeningKind.Window)) continue;
            token.ThrowIfCancellationRequested();

            var hole = HoleOf(opening, kind, per, model);
            Generator generator = kind == OpeningKind.Door ? new Door() : new Window();
            Generated? part = null;
            object? settings = null;
            foreach (var s in Tried(kind, opening.Outside, hole, scale, printer, glass, flat, styles?.For(kind, opening.Outside)))
            {
                var built = generator.Make(s, printer, token);
                if (built.IsRefused || built.Parts.Count == 0) continue;
                (part, settings) = (built, s);
                break;
            }
            if (part is null || settings is null)
            {
                left++;
                continue;
            }

            // Out of doors is where its face goes; inside a house either way will do.
            var across = opening.Across * (opening.OutSide == 0 ? 1 : opening.OutSide);
            var outward = new Vector2(across.X, -across.Y);
            var along = new Vector2(-outward.Y, outward.X);
            var (back, up) = Stands(settings, hole, opening.OutSide != 0, printer.XyClearance);
            var centre = new Vector2(opening.Middle.X - middle.X, middle.Y - opening.Middle.Y) * per;
            var at = new Vector3(centre + outward * back, floor + hole.Low + up);
            made.Add(new HouseFitting(kind, generator, settings, part, at, MathF.Atan2(outward.X, -outward.Y) * 180f / MathF.PI, opening.Outside,
                RoundOf(settings, hole, printer.XyClearance, floor, up, opening.Ended ? 0.3f : 0.15f, centre, along, outward)));
        }
        return made;
    }

    /// <summary>
    /// Settings for a door or a window of the size most of them are here, to choose what they are like by. Null when
    /// there is none, or none that anything fits in.
    /// </summary>
    /// <param name="outside">For a door, whether of those in the outside walls or of the others.</param>
    public object? Typical(OpeningKind kind, bool outside, float scale, HouseHeights heights, Printer printer, bool glass, HouseStyle? style)
    {
        var those = Openings().Where(o => o.Kind == kind && (kind == OpeningKind.Window || o.Opening.Outside == outside)).Select(o => o.Opening).OrderBy(o => o.Long).ToList();
        if (those.Count == 0) return null;
        var hole = HoleOf(those[those.Count / 2], kind, PerSample / scale, heights * (1f / scale));
        Generator generator = kind == OpeningKind.Door ? new Door() : new Window();
        return Tried(kind, outside, hole, scale, printer, glass, flat: false, style).FirstOrDefault(s => generator.Problems(generator.Shape.Sane(s), printer).Count == 0);
    }

    /// <summary>An opening on the model, in millimetres.</summary>
    /// <param name="Low">Its bottom, over the floor.</param>
    /// <param name="Roofed">There is wall over it.</param>
    private readonly record struct Hole(float Wide, float Tall, float Thick, float Low, bool Roofed);

    private static Hole HoleOf(PlanOpening opening, OpeningKind kind, float per, HouseHeights model)
    {
        bool door = kind == OpeningKind.Door;
        float low = door ? 0f : model.Sill, tall = MathF.Min(door ? model.Door : model.Window, model.Wall - low);
        return new Hole(opening.Long * per, tall, opening.Thick * per, low, low + tall < model.Wall - 0.1f);
    }

    /// <summary>What to make for an opening, the best first: as was asked, then plain, then plainer.</summary>
    private static IEnumerable<object> Tried(OpeningKind kind, bool outside, Hole hole, float scale, Printer printer, bool glass, bool flat, HouseStyle? style)
    {
        bool door = kind == OpeningKind.Door;
        float gap = printer.XyClearance;
        // A door stands on its floor; a window has the gap all round.
        float wide = hole.Wide - 2 * gap, tall = hole.Tall - (door ? gap : 2 * gap);
        float depth = MathF.Min(hole.Thick, Math.Clamp(hole.Thick * 0.5f, 1.2f, 20f));
        if (wide is < 3f or > 200f || tall < (door ? 5f : 3f) || tall > 200f || depth < 0.8f) yield break;

        if (door)
        {
            if (style?.Settings is Door.Settings) yield return new Door().Settled(Like((Door.Settings)Resized(new Door(), style, scale), wide, tall, hole.Thick, scale, glass, flat));
            foreach (var s in Doors(outside, wide, tall, depth, scale, printer, glass, flat)) yield return s;
        }
        else
        {
            if (style?.Settings is Window.Settings) yield return new Window().Settled(Like((Window.Settings)Resized(new Window(), style, scale), wide, tall, hole.Thick, glass, flat));
            foreach (var s in Windows(wide, tall, depth, scale, printer, glass, flat)) yield return s;
        }
    }

    /// <summary>Every length of a style brought to another scale than it was chosen at.</summary>
    private static object Resized(Generator generator, HouseStyle style, float scale)
    {
        float by = style.Scale / scale;
        if (MathF.Abs(by - 1f) < 1e-3f) return style.Settings;
        var values = generator.Shape.Values(style.Settings);
        for (int i = 0; i < values.Length; i++)
            if (generator.Parameters[i].IsLength) values[i] = (float)values[i] * by;
        return generator.Shape.Sane(generator.Shape.From(values));
    }

    private static Door.Settings Like(Door.Settings style, float wide, float tall, float thick, float scale, bool glass, bool flat) => style with
    {
        Width = wide, Height = tall, Depth = MathF.Min(style.Depth, thick), Flat = flat, Glass = glass && style.Glass,
        // Nobody walks through a leaf of a metre and a half.
        Leaves = wide * scale > 1400f ? 2 : style.Leaves
    };

    private static Window.Settings Like(Window.Settings style, float wide, float tall, float thick, bool glass, bool flat)
    {
        // As many panes to a metre as in the one it was chosen by.
        int As(int many) => Math.Clamp((int)MathF.Round(many * wide / MathF.Max(style.Width, 1f)), 1, 8);
        bool round = style.Type == WindowType.Fixed && style.Shape != WindowShape.Rectangular;
        bool bow = style.Type == WindowType.Fixed && style.Shape == WindowShape.Bow;

        // The sill is wider than the frame by its thickness and hangs under it by as much, and all of it has to go in.
        bool sill = style.Sill && !bow && !(round && style.Shape == WindowShape.Round);
        float width = wide - (sill ? style.Frame : 0f), height = tall - (sill ? style.Frame : 0f);
        if (round && style.Shape == WindowShape.Round) width = MathF.Min(width, height);
        // Its arch is half as high as it is wide, and there is a little frame under that.
        if (round && style.Shape == WindowShape.Arched) width = MathF.Min(width, 2 * (height - style.Frame - 1.1f));
        if (round && style.Shape == WindowShape.HalfRound) width = MathF.Min(width, 2 * height);
        return style with
        {
            // One that stands out from the wall goes over the opening and not in it.
            Width = bow ? wide + 2 * style.Depth : width, Height = bow ? tall + 2 * style.Frame : height,
            Depth = MathF.Min(style.Depth, thick), Flat = flat, Glass = glass && style.Glass, Sill = sill,
            Columns = round ? style.Columns : As(style.Columns), Casements = Math.Clamp(As(style.Casements), 1, 4)
        };
    }

    /// <summary>How far out from the middle of the wall the back of it is, and how far over the bottom of the opening its own bottom.</summary>
    private static (float Back, float Up) Stands(object settings, Hole hole, bool outside, float gap)
    {
        const float hair = 0.02f;
        float face = hole.Thick / 2;
        if (settings is Door.Settings door) return (outside ? face - (hole.Thick - door.Depth) * 0.3f - door.Depth : -door.Depth / 2, 0f);

        var s = (Window.Settings)settings;
        if (s.Type == WindowType.Fixed && s.Shape == WindowShape.Bow) return (face + hair, gap - s.Frame);
        // What goes on the wall round it - a sill, trim, shutters - goes by the face of its frame.
        bool square = s.Type != WindowType.Fixed || s.Shape == WindowShape.Rectangular;
        bool onWall = s.Sill || square && (s.Trim != WindowTrim.None || s.Shutters != WindowShutters.None);
        float back = !outside ? -s.Depth / 2 : onWall ? face + hair - s.Depth : face - (hole.Thick - s.Depth) * 0.3f - s.Depth;
        bool round = s.Type == WindowType.Fixed && s.Shape == WindowShape.Round;
        return (back, round ? (hole.Tall - s.Width) / 2 : gap);
    }

    /// <summary>
    /// The wall round a door or a window that is not square: its opening filled, but for the shape of it and the gap.
    /// An arched window stood in a square hole otherwise, with daylight in both corners.
    /// </summary>
    private static Mesh? RoundOf(object settings, Hole hole, float gap, float floor, float up, float into, Vector2 centre, Vector2 along, Vector2 outward)
    {
        List<Vector2>? outline = settings switch
        {
            Door.Settings { Shape: DoorShape.Arched } d => Door.Outside(d),
            Window.Settings { Type: WindowType.Fixed, Shape: WindowShape.Arched or WindowShape.HalfRound or WindowShape.Round } w => Window.Outlines(w).Outside,
            _ => null
        };
        if (outline is null) return null;

        bool door = settings is Door.Settings;
        float sill = settings is Window.Settings { Sill: true } s ? s.Frame : 0f;
        float left = outline.Min(p => p.X), right = outline.Max(p => p.X), low = outline.Min(p => p.Y), high = outline.Max(p => p.Y);
        var middle = new Vector2((left + right) / 2, (low + high) / 2);
        var grown = outline.ConvertAll(p => middle + (p - middle) * new Vector2((right - left + 2 * gap) / (right - left), (high - low + 2 * gap) / (high - low)) + new Vector2(0, up + sill));

        // Let into the wall beside it and over it; under a door is its floor, and nothing.
        float half = hole.Wide / 2 + hole.Thick * into, over = 0.2f;
        float bottom = door ? 0f : -over, top = hole.Tall + (hole.Roofed ? over : 0f);
        var cuts = new List<Mesh> { Shapes.Prism(grown, -1f, hole.Thick + 1f) };
        if (door) cuts.Add(Shapes.Box(left - gap, -1f, -1f, right + gap, up + gap, hole.Thick + 1f));
        // Its sill goes through under it, a little wider.
        if (sill > 0f) cuts.Add(Shapes.Box(left - sill / 2 - gap, up - gap, -1f, right + sill / 2 + gap, up + sill + gap, hole.Thick + 1f));
        var filled = Shapes.Subtract(Shapes.Box(-half, bottom, 0f, half, top, hole.Thick), cuts);

        // Drawn as it is seen from outside, and stood up in its place.
        var place = new Matrix4x4(along.X, along.Y, 0, 0, 0, 0, 1, 0, outward.X, outward.Y, 0, 0,
            centre.X - outward.X * hole.Thick / 2, centre.Y - outward.Y * hole.Thick / 2, floor + hole.Low, 1);
        return MeshTransform.Transformed(filled, place);
    }

    /// <summary>Thick enough to print two lines side by side, whatever it is in a real house.</summary>
    private static float FrameOf(float wide, float scale, Printer printer) =>
        MathF.Max(MathF.Max(60f / scale, 2f * printer.Nozzle), 0.4f) is var f && f * 5 > wide ? MathF.Max(0.4f, wide / 5) : f;

    private static IEnumerable<Door.Settings> Doors(bool outside, float wide, float tall, float depth, float scale, Printer printer, bool glass, bool flat)
    {
        float setBack = MathF.Min(0.4f, depth * 0.3f);
        var plain = new Door().Defaults() as Door.Settings ?? throw new InvalidOperationException();
        plain = plain with
        {
            Width = wide, Height = tall, Depth = depth, Frame = FrameOf(wide, scale, printer), SetBack = setBack, Leaves = wide * scale > 1400f ? 2 : 1,
            Type = wide * scale > 1400f ? DoorType.Double : DoorType.Single, Recess = Math.Clamp((depth - setBack) * 0.3f, 0.1f, 0.3f), Flat = flat, Glass = glass
        };
        foreach (int panels in outside ? new[] { 4, 3, 2 } : [2]) yield return plain with { Leaf = DoorLeaf.Panelled, Panels = panels };
        yield return plain with { Leaf = DoorLeaf.Plain };
        yield return plain with { Leaf = DoorLeaf.Plain, Leaves = 1, Type = DoorType.Single };
    }

    private static IEnumerable<Window.Settings> Windows(float wide, float tall, float depth, float scale, Printer printer, bool glass, bool flat)
    {
        var plain = new Window().Defaults() as Window.Settings ?? throw new InvalidOperationException();
        plain = plain with
        {
            Width = wide, Height = tall, Depth = depth, Frame = FrameOf(MathF.Min(wide, tall), scale, printer),
            Bar = MathF.Max(30f / scale, printer.Nozzle),
            // Its sill would stand out in front, wider than the opening: with one it goes in from neither side.
            Sill = false,
            Glass = glass, GlassThickness = Math.Clamp(2 * printer.Layer, 0.1f, depth * 0.5f), Flat = flat
        };
        int columns = Math.Clamp((int)MathF.Round(wide * scale / 700f), 1, 8), rows = tall * scale >= 1000f ? 2 : 1;
        yield return plain with { Columns = columns, Rows = rows };
        yield return plain with { Columns = columns, Rows = 1 };
        yield return plain with { Columns = 1, Rows = 1 };
    }
}
