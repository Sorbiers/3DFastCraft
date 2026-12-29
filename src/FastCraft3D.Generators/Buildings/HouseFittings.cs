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
public sealed record HouseFitting(OpeningKind Kind, Generator Generator, object Settings, Generated Made, Vector3 At, float Turn);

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
    public List<HouseFitting> Fit(float scale, HouseHeights heights, float floor, Printer printer, bool glass, bool flat, out int left, CancellationToken token = default)
    {
        left = 0;
        var made = new List<HouseFitting>();
        if (Now is not { Walls.Count: > 0 } found) return made;

        var (min, max) = Reach(found.Walls);
        var middle = (min + max) / 2;
        float per = PerSample / scale;
        var model = heights * (1f / scale);
        float gap = printer.XyClearance;

        foreach (var (opening, kind) in Openings())
        {
            if (kind is not (OpeningKind.Door or OpeningKind.Window)) continue;
            token.ThrowIfCancellationRequested();

            bool door = kind == OpeningKind.Door;
            float thick = opening.Thick * per, wide = opening.Long * per - 2 * gap;
            float low = door ? 0f : model.Sill;
            float room = MathF.Min(door ? model.Door : model.Window, model.Wall - low);
            // A door stands on its floor; a window has the gap all round.
            float tall = room - (door ? gap : 2 * gap);
            float depth = MathF.Min(thick, Math.Clamp(thick * 0.5f, 1.2f, 20f));

            Generator generator = door ? new Door() : new Window();
            IEnumerable<object> tried = door ? Doors(wide, tall, depth, scale, printer, glass, flat) : Windows(wide, tall, depth, scale, printer, glass, flat);
            Generated? part = null;
            object? settings = null;
            if (wide is >= 3f and <= 200f && tall >= (door ? 5f : 3f) && tall <= 200f && depth >= 0.8f)
                foreach (var s in tried)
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

            // Out of doors is where its face goes, a little back from the face of the wall; inside, in the middle of it.
            var across = opening.Across * (opening.OutSide == 0 ? 1 : opening.OutSide);
            var outward = new Vector2(across.X, -across.Y);
            float back = opening.OutSide == 0 ? -depth / 2 : thick / 2 - (thick - depth) * 0.3f - depth;
            var at = new Vector2(opening.Middle.X - middle.X, middle.Y - opening.Middle.Y) * per + outward * back;
            made.Add(new HouseFitting(kind, generator, settings, part, new Vector3(at, floor + low + (door ? 0f : gap)),
                MathF.Atan2(outward.X, -outward.Y) * 180f / MathF.PI));
        }
        return made;
    }

    /// <summary>Thick enough to print two lines side by side, whatever it is in a real house.</summary>
    private static float FrameOf(float wide, float scale, Printer printer) =>
        MathF.Max(MathF.Max(60f / scale, 2f * printer.Nozzle), 0.4f) is var f && f * 5 > wide ? MathF.Max(0.4f, wide / 5) : f;

    private static IEnumerable<Door.Settings> Doors(float wide, float tall, float depth, float scale, Printer printer, bool glass, bool flat)
    {
        float setBack = MathF.Min(0.4f, depth * 0.3f);
        var plain = new Door().Defaults() as Door.Settings ?? throw new InvalidOperationException();
        plain = plain with
        {
            Width = wide, Height = tall, Depth = depth, Frame = FrameOf(wide, scale, printer), SetBack = setBack, Leaves = wide * scale > 1400f ? 2 : 1,
            Type = wide * scale > 1400f ? DoorType.Double : DoorType.Single, Recess = Math.Clamp((depth - setBack) * 0.3f, 0.1f, 0.3f), Flat = flat, Glass = glass
        };
        foreach (int panels in new[] { 4, 3, 2 }) yield return plain with { Leaf = DoorLeaf.Panelled, Panels = panels };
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
