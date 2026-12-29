using System.Numerics;
using FastCraft3D.Generators.Lithophanes;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;

namespace FastCraft3D.Generators.Buildings;

/// <summary>
/// The house from a plan, listed in the Library beside the doors and windows that go in it. The plan is a picture
/// to be looked at and clicked on, which a panel of numbers cannot do, so the entry opens a window of the app's
/// own; what it makes here is the small house on its tile.
/// </summary>
public sealed class HouseFromPlan : Generator<HouseFromPlan.Settings>, IOpensTool
{
    public override string Id => "building.plan";
    public override int Version => 1;
    public override string Category => "Buildings";
    public override string Title => "House from a plan";
    public override string Summary => "The walls of a home, from a picture of its floor plan: doors and windows are found and cut to the heights you give.";

    public string Tool => "house-plan";

    public sealed record Settings();

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        static List<Vector2> Box(float x0, float y0, float x1, float y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

        // A room and a half, with the door in front, a window beside it and one at the side.
        List<List<Vector2>> walls =
        [
            [new(0, 0), new(8, 0), new(8, 3), new(3, 3), new(3, 41), new(57, 41), new(57, 29), new(60, 29), new(60, 44), new(0, 44)],
            [new(18, 0), new(32, 0), new(32, 3), new(18, 3)],
            [new(46, 0), new(60, 0), new(60, 15), new(57, 15), new(57, 3), new(46, 3)],
            Box(34, 24, 36, 41.5f)
        ];
        PlanOpening Gap(float x, float y, float dx, float dy, float wide) => new(new(x, y), new(dx, dy), wide, 3, 1, false, false, true);
        var house = HousePlan.Raise(walls,
            [(Gap(13, 1.5f, 1, 0, 10), OpeningKind.Door), (Gap(39, 1.5f, 1, 0, 14), OpeningKind.Window), (Gap(58.5f, 22, 0, 1, 14), OpeningKind.Window)],
            [Box(2, 2, 58, 42)], 1f, new HouseHeights(25, 20, 9, 11), 2f, token);
        return new Generated([new GeneratedPart("House", house, Role: "walls")],
            ["Opens a window of its own: choose a picture of a floor plan."]);
    }
}

/// <summary>How high things are in a house, in millimetres and from its floor.</summary>
/// <param name="Sill">The bottom of a window.</param>
/// <param name="Window">How tall a window is, from its sill.</param>
public readonly record struct HouseHeights(float Wall, float Door, float Sill, float Window)
{
    public static HouseHeights Default { get; } = new(2500f, 2050f, 900f, 1200f);

    public static HouseHeights operator *(HouseHeights h, float by) => new(h.Wall * by, h.Door * by, h.Sill * by, h.Window * by);
}

/// <summary>
/// A floor plan being made into a house: the picture's ink, the walls and openings found in it, what somebody has
/// said of an opening, and how large it all is. Everything the window shows, without the window.
/// </summary>
public sealed partial class HousePlan(Greyscale ink)
{
    /// <summary>What was found in the picture. In its samples, Y down.</summary>
    public sealed record Found(float Dark, float Thinnest, List<List<Vector2>> Walls, List<PlanOpening> Openings);

    private readonly Dictionary<PlanOpening, OpeningKind> told = [];
    private float? measured;

    public Greyscale Ink { get; } = ink;
    public Found? Now { get; private set; }

    /// <summary>The widest a door is, in millimetres of the house. A double door is some 1.6 m.</summary>
    public float WidestDoor { get; set; } = 1300f;

    /// <summary>What an open passage is no wider than: past that, two ends of walls only happen to face each other.</summary>
    private const float WidestPassage = 6000f;

    /// <summary>Millimetres of the house to a sample of the picture: as measured, or guessed from its doors, or from a house of ten metres.</summary>
    public float PerSample => measured ?? guessed ?? 10000f / MathF.Max(Ink.Width, Ink.Height);
    private float? guessed;

    public bool IsMeasured => measured is not null;
    public bool IsGuessed => measured is null && guessed is not null;

    /// <summary>Looks for the walls and the openings. Touches nothing here, so it can be done away from the window.</summary>
    /// <param name="dark">How dark is a wall; null to guess.</param>
    /// <param name="thinnest">How thick is a wall, in samples; null to guess.</param>
    public static Found Look(Greyscale ink, float? dark = null, float? thinnest = null, CancellationToken token = default)
    {
        float level = dark ?? PictureTrace.Threshold(ink);
        float thin = thinnest ?? WallTrace.Thinnest(ink, level, token);
        var walls = WallTrace.Find(ink, level, thin, token);
        return new Found(level, thin, walls, PlanOpenings.Find(ink, walls, thin, token));
    }

    /// <summary>Takes what was found. What somebody said of an opening is kept for the one now in its place.</summary>
    public void Take(Found found)
    {
        var before = told.ToList();
        told.Clear();
        foreach (var (was, kind) in before)
            if (found.Openings.FirstOrDefault(o => Vector2.Distance(o.Middle, was.Middle) < was.Thick * 0.5f) is { } same) told[same] = kind;
        Now = found;
        guessed = PlanOpenings.MillimetresPerSample(found.Openings);
    }

    /// <summary>Two points of the picture are so far apart in the house.</summary>
    public void Measure(Vector2 a, Vector2 b, float millimetres)
    {
        float apart = Vector2.Distance(a, b);
        if (apart > 1f && millimetres > 0f) measured = millimetres / apart;
    }

    /// <summary>
    /// The openings with what each is. Two walls across a room from each other are not among them, unless somebody
    /// has made something of the space between.
    /// </summary>
    public IEnumerable<(PlanOpening Opening, OpeningKind Kind)> Openings()
    {
        if (Now is null) yield break;
        foreach (var o in Now.Openings)
        {
            if (told.TryGetValue(o, out var said)) yield return (o, said);
            else if (PlanOpenings.KindOf(o, WidestDoor / PerSample) is var kind && (kind != OpeningKind.Open || o.Ended && o.Long * PerSample <= WidestPassage)) yield return (o, kind);
        }
    }

    /// <summary>The openings in the order they are read in on the picture, from the top and from the left, for each to have a number. What is told of one does not move the others.</summary>
    public IReadOnlyList<(PlanOpening Opening, OpeningKind Kind)> InOrder()
    {
        float row = MathF.Max(1f, Ink.Height / 24f);
        return Openings().OrderBy(o => MathF.Round(o.Opening.Middle.Y / row)).ThenBy(o => o.Opening.Middle.X).ToList();
    }

    /// <summary>Says what an opening is.</summary>
    public void Tell(PlanOpening opening, OpeningKind kind) => told[opening] = kind;

    /// <summary>How large the whole house is over its walls, across or down the picture; the first of the two that is known.</summary>
    public void MeasureWhole(float? wide, float? deep)
    {
        var samples = Size / PerSample;
        if (wide is { } w) Measure(Vector2.Zero, new(samples.X, 0), w);
        else if (deep is { } d) Measure(Vector2.Zero, new(0, samples.Y), d);
    }

    /// <summary>A click on an opening: a door becomes a window, a window an open passage, that a wall, and a wall a door.</summary>
    public OpeningKind Change(PlanOpening opening)
    {
        var now = Openings().First(o => o.Opening == opening).Kind;
        return told[opening] = (OpeningKind)(((int)now + 1) % 4);
    }

    /// <summary>How large the house is over its walls, in millimetres of the house.</summary>
    public Vector2 Size
    {
        get
        {
            if (Now is not { Walls.Count: > 0 } found) return default;
            var (min, max) = Reach(found.Walls);
            return (max - min) * PerSample;
        }
    }

    private static (Vector2 Min, Vector2 Max) Reach(IEnumerable<List<Vector2>> loops) =>
        loops.SelectMany(l => l).Aggregate((Min: new Vector2(float.MaxValue), Max: new Vector2(float.MinValue)),
            (r, p) => (Vector2.Min(r.Min, p), Vector2.Max(r.Max, p)));

    /// <summary>
    /// The house as a solid in millimetres of the model, standing on the plate with its middle on the origin.
    /// </summary>
    /// <param name="scale">50 for 1:50.</param>
    /// <param name="floor">How thick its floor is on the model; nought for none.</param>
    /// <param name="open">The floor could not be laid, since the walls do not close round any room.</param>
    /// <param name="fittings">The doors and windows that go in it, for the wall round those that are not square.</param>
    public Mesh Build(float scale, HouseHeights heights, float floor, out bool open, IReadOnlyList<HouseFitting>? fittings = null, CancellationToken token = default)
    {
        open = false;
        if (Now is not { Walls.Count: > 0 } found) throw new Refusal("There are no walls to build.");
        var openings = Openings().ToList();
        List<List<Vector2>> rooms = floor > 0f ? PlanOpenings.Rooms(found.Walls, openings.ConvertAll(o => o.Opening), Ink.Width, Ink.Height) : [];
        open = floor > 0f && rooms.Count == 0;

        var (min, max) = Reach(found.Walls);
        var middle = (min + max) / 2;
        float per = PerSample / scale;
        List<Vector2> Up(List<Vector2> loop) => loop.ConvertAll(p => new Vector2(p.X - middle.X, middle.Y - p.Y));
        var stood = openings.ConvertAll(o => (o.Opening with
        {
            Middle = new(o.Opening.Middle.X - middle.X, middle.Y - o.Opening.Middle.Y), Along = o.Opening.Along with { Y = -o.Opening.Along.Y }
        }, o.Kind));
        return Raise(found.Walls.ConvertAll(Up), stood, rooms.ConvertAll(Up), per, heights * (1f / scale), rooms.Count > 0 ? floor : 0f, token,
            fittings?.Select(f => f.Round).OfType<Mesh>().ToList());
    }

    /// <summary>Whether the walls close round anything, for a floor to be laid in.</summary>
    public bool HasRooms => Now is { Walls.Count: > 0 } found
        && PlanOpenings.Rooms(found.Walls, Openings().Select(o => o.Opening).ToList(), Ink.Width, Ink.Height).Count > 0;

    /// <summary>
    /// Walls stood up, with what is over a door and over and under a window put between them, and the floor.
    ///
    /// Put in rather than cut out: a break in a wall is all there is on a plan, from floor to ceiling, and what
    /// belongs there is the wall over the door. Each piece is let into the walls beside it, so that they join
    /// through and not along a face.
    /// </summary>
    /// <param name="per">Millimetres to one of the units the plan is in.</param>
    /// <param name="heights">In millimetres of the model.</param>
    internal static Mesh Raise(IReadOnlyList<List<Vector2>> walls, IReadOnlyList<(PlanOpening Opening, OpeningKind Kind)> openings,
        IReadOnlyList<List<Vector2>> rooms, float per, HouseHeights heights, float floor, CancellationToken token = default, IReadOnlyList<Mesh>? more = null)
    {
        const float least = 0.05f;
        float top = floor + heights.Wall;
        List<Vector2> Sized(IEnumerable<Vector2> loop) => loop.Select(p => p * per).ToList();

        var pieces = new List<Mesh>(more ?? []);
        foreach (var (outline, holes) in Polygon2.Nest(walls.ToList())) pieces.Add(Shapes.Prism(Sized(outline), holes.ConvertAll(Sized), 0f, top));

        foreach (var (opening, kind) in openings)
        {
            var across = Sized(opening.Corners(opening.Thick * (opening.Ended ? 0.3f : 0.15f)));
            void Put(float low, float high)
            {
                if (high - low > least) pieces.Add(Shapes.Prism(across, low, high));
            }

            // Under everything there is floor, where the rooms either side have one.
            if (kind != OpeningKind.Wall && kind != OpeningKind.Window && floor > 0f) Put(0f, floor);
            switch (kind)
            {
                case OpeningKind.Door:
                    Put(floor + heights.Door, top);
                    break;
                case OpeningKind.Window:
                    Put(0f, floor + heights.Sill);
                    Put(MathF.Max(floor + heights.Sill, floor + heights.Sill + heights.Window), top);
                    break;
                case OpeningKind.Wall:
                    Put(0f, top);
                    break;
            }
        }

        if (floor > 0f)
            foreach (var (outline, holes) in Polygon2.Nest(rooms.ToList())) pieces.Add(Shapes.Prism(Sized(outline), holes.ConvertAll(Sized), 0f, floor));
        token.ThrowIfCancellationRequested();

        var house = Shapes.Union(pieces);
        if (!house.CheckHealth().IsPrintable) throw new Refusal("The walls did not come out closed. Try another thinnest wall.");
        return house;
    }
}
