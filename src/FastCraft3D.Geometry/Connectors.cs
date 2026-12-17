using System.Numerics;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Geometry;

/// <summary>Which way a connector runs through the cut.</summary>
public enum ConnectorDirection
{
    /// <summary>Square to the cut face, whichever way the plane is turned.</summary>
    Perpendicular,

    /// <summary>Straight up and down, so a half on a tilted cut still lifts off vertically.</summary>
    Vertical,

    /// <summary>Level, towards the cut, so a half on a leaning cut slides off sideways.</summary>
    Horizontal
}

public enum ConnectorStyle
{
    /// <summary>Holes in both halves, and pins made as parts of their own.</summary>
    Pins,

    /// <summary>Pegs standing out of one half, sockets in the other.</summary>
    Pegs,

    /// <summary>
    /// Brick studs on the lower half and a shallow brick underside in the upper, so the halves hold
    /// by grip as bricks do - and each takes real bricks along the cut.
    /// </summary>
    Bricks,

    /// <summary>
    /// One threaded stud on the lower half, in the middle of the cut face - or none, when the middle is not solid -
    /// and the threaded hole for it in the other. The halves screw together and hold without glue;
    /// screwed home they stand as they were cut, since the hole is made from the stud in place.
    /// </summary>
    Screw
}

/// <summary>The cross-section of a peg and its socket.</summary>
public enum PegShape
{
    Round,

    /// <summary>
    /// Square, as wide as a round one is across. It cannot turn in its socket, so one peg holds the
    /// halves square to each other where a round one needs a second.
    /// </summary>
    Square
}

/// <param name="Count">How many to place, at most. Fewer go in when the cut face has no room.</param>
/// <param name="Diameter">Of the pin or peg itself; the hole is bigger by the clearance on every side.</param>
/// <param name="Depth">How far a connector reaches into each half.</param>
/// <param name="Clearance">Per side, the same meaning Subtract gives it.</param>
/// <param name="EdgeDistance">
/// Material to leave between a hole and the outside of the face. Pins go out towards the edges
/// until this much is left, since registration is better the further apart they are.
/// </param>
/// <param name="Direction">Which way the connectors run through the cut.</param>
/// <param name="BrickFit">
/// For brick studs: how much fatter than standard the studs and what grips them, in millimetres
/// across, on each half. Both halves are printed, so each carries its own share of the error.
/// </param>
/// <param name="Shape">Of pegs and their sockets; pins are always round.</param>
public readonly record struct ConnectorOptions(
    ConnectorStyle Style, int Count, float Diameter, float Depth, float Clearance, float EdgeDistance,
    ConnectorDirection Direction, float BrickFit = Engraving.BrickStuds.FdmFit, PegShape Shape = PegShape.Round)
{
    /// <summary>
    /// Written out, because a record struct's new() skips the defaults and hands back zeros - a
    /// pin with no diameter going nowhere.
    ///
    /// The clearance is a sliding fit on a well set up filament printer, 0.2 mm a side, for pins
    /// that should come apart again; PETG and entry-level printers want 0.25 to 0.3.
    /// </summary>
    public static ConnectorOptions Default =>
        new(ConnectorStyle.Pins, 2, 5f, 6f, 0.2f, 3f, ConnectorDirection.Perpendicular, Engraving.BrickStuds.FdmFit, PegShape.Round);

    public float Radius => Diameter / 2f;

    /// <summary>Whether what is cut in is square: pegs asked for square. Pins are round whatever the shape says.</summary>
    public bool IsSquare => Style == ConnectorStyle.Pegs && Shape == PegShape.Square;

    /// <summary>
    /// How far from its middle a connector reaches on the face, at most, as a share of its half
    /// width: a square's corners are half as far again and a bit. Room is measured round the
    /// middle in every direction, and the corners can point at any edge.
    /// </summary>
    public float Footprint => IsSquare ? MathF.Sqrt(2f) : 1f;
}

/// <summary>
/// Joining the two halves of a split so they go back together one way only: where the pins go
/// on the cut face, and cutting them in.
///
/// Where: only where a pin has solid round it. The cut face is found from the same rings the cap
/// is filled from, and a place counts only if it is inside the section, outside any hole in it,
/// and a margin clear of every edge - a pin broken through the side of a thin wall is worse than
/// no pin. Then spread evenly over the face, and out towards its edges.
///
/// How: every cut is a round rod crossing the face square on, so the booleans meet the halves in a
/// clean circle rather than along a face. Nothing lies in the cut plane - that is the contact this
/// engine tears on - and holes are cut locally, so a pin through a scan costs what the pin costs.
/// </summary>
public static class Connectors
{
    /// <summary>
    /// The thinnest wall worth leaving beside a hole, whatever is asked for: about one printed line.
    ///
    /// It was 1.5 mm, and it quietly beat the From edge typed into the panel - ask for 0.8 and get
    /// 1.5 - so a thin-walled part got no connectors and no reason why. The number asked for is the
    /// margin now; this is only the floor under it.
    /// </summary>
    public const float MinimumWall = 0.4f;

    /// <summary>
    /// The wall left round a screw's hole: five lines of a 0.4 mm nozzle. A thread pushes outwards
    /// as it is screwed home, which a pin in its hole does not.
    /// </summary>
    public const float ScrewWall = 2f;

    /// <summary>
    /// The wall to leave beside a hole. A screw takes no From edge: it goes in the thickest place
    /// there is, so the only question is whether a threaded hole fits there with a wall that holds.
    /// </summary>
    private static float Wall(ConnectorOptions options) =>
        options.Style == ConnectorStyle.Screw ? ScrewWall : MathF.Max(options.EdgeDistance, MinimumWall);

    /// <summary>
    /// How steeply a connector has to cross the cut, as the cosine of its angle from square on.
    /// Shallower than about seventy degrees a pin slices along the face rather than through it,
    /// and its hole opens into a long slot.
    /// </summary>
    public const float SteepestSlant = 0.35f;

    /// <summary>
    /// The way a connector runs for a cut with this normal, pointing into the front half; or null
    /// when that way does not cross the cut steeply enough to join anything - vertical pins through
    /// a vertical cut, level ones through a level cut.
    /// </summary>
    public static Vector3? Axis(Vector3 normal, ConnectorDirection direction)
    {
        normal = Vector3.Normalize(normal);

        Vector3 along = direction switch
        {
            ConnectorDirection.Vertical => new Vector3(0f, 0f, normal.Z < 0f ? -1f : 1f),
            ConnectorDirection.Horizontal => new Vector3(normal.X, normal.Y, 0f),
            _ => normal
        };

        if (along.LengthSquared() < 1e-8f) return null;
        along = Vector3.Normalize(along);

        return Vector3.Dot(along, normal) >= SteepestSlant ? along : null;
    }

    /// <param name="Points">Where connectors go, on the cut plane.</param>
    /// <param name="Crosses">False when the direction asked for runs along the cut instead of through it.</param>
    /// <param name="ThickestWall">The thickest the solid gets anywhere on the face, near enough.</param>
    /// <param name="WallNeeded">How thick solid has to be to take one connector with the wall asked for.</param>
    /// <param name="BreaksOut">
    /// Whether a connector goes right through a part it enters, so its hole or its end will show on
    /// the far side. Asked about, not refused: sometimes that is exactly what is wanted.
    /// </param>
    public sealed record Layout(List<Vector3> Points, bool Crosses, float ThickestWall, float WallNeeded, bool BreaksOut = false);

    /// <param name="At">The middle of a connector where it crosses the cut.</param>
    /// <param name="Radius">How wide it is there: the radius, or half the side of a square.</param>
    /// <param name="Side">Along one side of a square connector, on the cut; zero for a round one.</param>
    public readonly record struct Mark(Vector3 At, float Radius, Vector3 Side = default);

    /// <summary>
    /// Where the connectors would land, for the viewport to mark while the numbers are being set.
    /// Read off the section alone - nothing is cut and no boolean is run - so it can be redone as
    /// the plane slides, and it says what the tool will do before it does it.
    /// </summary>
    public static List<Mark> Preview(Mesh world, Vector3 normal, float offset, ConnectorOptions options)
    {
        normal = Vector3.Normalize(normal);
        var up = normal.Z >= 0f ? normal : -normal;

        return options.Style == ConnectorStyle.Bricks
            ? BrickMarks([(world, offset)], world, normal, offset, up, options)
            : Round(Survey(world, normal, offset, options), normal, options);
    }

    /// <summary>The same for two parts that rest against each other.</summary>
    public static List<Mark> Preview(Mesh front, Mesh back, Contact contact, ConnectorOptions options,
                                     IReadOnlyList<Vector3>? chosen = null)
    {
        var normal = Vector3.Normalize(contact.Normal);
        var up = normal.Z >= 0f ? normal : -normal;
        var upper = normal.Z >= 0f ? front : back;

        // Each part read a little inside its own face rather than on the plane between them: a
        // section taken exactly on a face is a coin-toss between the whole face and nothing at all.
        float inset = contact.Gap / 2f + SectionInset;

        return options.Style == ConnectorStyle.Bricks
            ? BrickMarks([(front, contact.Offset + inset), (back, contact.Offset - inset)],
                         upper, normal, contact.Offset, up, options)
            : Round(Survey(front, back, contact, options, chosen), normal, options);
    }

    private static List<Mark> Round(Layout layout, Vector3 normal, ConnectorOptions options)
    {
        var side = options.IsSquare ? Perpendicular(normal) : Vector3.Zero;
        return layout.Points
            .Select(at => new Mark(at, options.Radius + MathF.Max(0f, options.Clearance), side))
            .ToList();
    }

    /// <summary>
    /// Where brick studs would stand: the 8 mm grid laid over the section exactly as the studs
    /// themselves lay it out, kept where the section is wide enough for a stud and the socket's
    /// wall, and where the upper part is still that wide a socket and a roof deeper in.
    /// </summary>
    private static List<Mark> BrickMarks(IReadOnlyList<(Mesh Mesh, float Section)> parts, Mesh upper,
                                         Vector3 normal, float offset, Vector3 up, ConnectorOptions options)
    {
        var (u, v) = FacePatch.PlaneAxes(up);
        var origin = normal * offset;

        // One section per part, nested on its own. Thrown in together, two parts that meet face to
        // face give two outlines one inside the other, and the second reads as a hole in the first.
        var sections = new List<(List<List<Vector2>> Loops, List<(List<Vector2> Outline, List<List<Vector2>> Holes)> Shapes)>();

        // The box the marks are laid out over is where every part reaches, so it starts as
        // everything and is narrowed by each: started the other way round it narrowed to nothing.
        var low = new Vector2(float.MinValue);
        var high = new Vector2(float.MaxValue);

        foreach (var (mesh, section) in parts)
        {
            var (_, rings) = PlaneClip.KeepOpen(mesh, Matrix4x4.Identity, normal, section);
            if (rings.Count == 0) return [];

            var loops = rings.Select(ring => ring.Select(Flat).ToList()).ToList();
            sections.Add((loops, Polygon2.Nest(loops)));

            // The marks go where every part has material, so the box is the overlap of the two.
            var own = (Low: new Vector2(float.MaxValue), High: new Vector2(float.MinValue));
            foreach (var loop in loops)
                foreach (var p in loop)
                {
                    own.Low = Vector2.Min(own.Low, p);
                    own.High = Vector2.Max(own.High, p);
                }

            low = Vector2.Max(low, own.Low);
            high = Vector2.Min(high, own.High);
        }

        if (sections.Count == 0 || high.X <= low.X || high.Y <= low.Y) return [];
        float pitch = Engraving.BrickStuds.Pitch;
        float radius = Engraving.BrickStuds.StudRadius(options.BrickFit);
        float reach = radius + Engraving.BrickStuds.Wall(options.BrickFit);
        float through = Engraving.BrickStuds.StudHeight + Engraving.BrickStuds.SocketClearance
                      + Engraving.BrickStuds.RoofThickness;
        var deep = Section(upper, up, Vector3.Dot(origin, up) + through);

        // Centred on the section's box, studs on whole steps from the middle when it takes an odd
        // number of them and on half steps when it takes an even one - a brick's own grid.
        var middle = (low + high) * 0.5f;
        var size = high - low;
        float phaseU = ((Math.Max(Engraving.BrickStuds.StudsAlong(size.X), 1) - 1) / 2f) % 1f;
        float phaseV = ((Math.Max(Engraving.BrickStuds.StudsAlong(size.Y), 1) - 1) / 2f) % 1f;
        int stepsU = (int)MathF.Ceiling(size.X / (2f * pitch)) + 1;
        int stepsV = (int)MathF.Ceiling(size.Y / (2f * pitch)) + 1;

        var marks = new List<Mark>();
        for (int i = -stepsU; i <= stepsU; i++)
            for (int j = -stepsV; j <= stepsV; j++)
            {
                var at = middle + new Vector2((i - phaseU) * pitch, (j - phaseV) * pitch);
                if (sections.Any(s => !Inside(s.Shapes, at) || NearestEdge(s.Loops, at) < reach)) continue;

                var world = origin + u * at.X + v * at.Y;
                if (deep(world) < reach) continue;

                marks.Add(new Mark(world, radius));
            }

        return marks;

        Vector2 Flat(Vector3 p) => new(Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
    }

    /// <summary>How far a peg is sunk into its own half, so the join is inside material rather than on the face.</summary>
    private const float Embed = 1.5f;

    private const int Sides = 32;

    /// <summary>
    /// Points on the cut a plane makes through a solid where connectors fit, as many as asked for
    /// or as will go.
    /// </summary>
    public static List<Vector3> Place(Mesh world, Vector3 normal, float offset, ConnectorOptions options) =>
        Survey(world, normal, offset, options).Points;

    /// <summary>
    /// Where connectors go on a cut face, and - when none do - the two numbers that say why: how
    /// thick the solid is, and how thick it would have to be.
    /// </summary>
    public static Layout Survey(Mesh world, Vector3 normal, float offset, ConnectorOptions options)
    {
        float reach = Reach(normal, options);
        return Survey([(world, offset)], [(world, offset + reach), (world, offset - reach)], normal, offset, options);
    }

    /// <summary>
    /// How far a connector goes into a part, measured square to the face.
    ///
    /// Read as well as the face itself, because a pin has to have solid round it all the way in, not
    /// only where it enters. Checking the face alone put 6 mm holes into the 2 mm floor of a 1:87
    /// house, where they broke out into the room above and the boolean tore on what was left.
    /// </summary>
    private static float Reach(Vector3 normal, ConnectorOptions options)
    {
        var axis = Axis(normal, options.Direction);
        float cosine = axis is { } way ? Vector3.Dot(way, Vector3.Normalize(normal)) : 1f;
        return (MathF.Max(0f, options.Depth) + MathF.Max(0f, options.Clearance)) * cosine;
    }

    /// <summary>
    /// How near two parts may be and still count as resting on each other. Parts laid against each
    /// other by eye, or by typing sizes that were rounded, are rarely exactly touching.
    /// </summary>
    public const float ContactGap = 0.5f;

    /// <summary>How far into each part its face is read, clear of the face itself.</summary>
    private const float SectionInset = 0.1f;

    /// <param name="Normal">Square to the shared face, pointing into the front part.</param>
    /// <param name="Offset">Where the shared face lies along the normal: halfway across any gap.</param>
    /// <param name="Gap">How far apart the two faces actually are.</param>
    /// <param name="SecondIsFront">Whether the second part is the one the normal points into.</param>
    /// <param name="Overlap">The area the two boxes share on the face, for choosing between faces.</param>
    public sealed record Contact(Vector3 Normal, float Offset, float Gap, bool SecondIsFront, float Overlap);

    /// <summary>
    /// The face two parts rest against each other on, found on the shapes themselves when their
    /// boxes cannot see it.
    ///
    /// A box only knows how far a part reaches, so it can only find a face at the outside of one.
    /// Sit a can down in a dish and the can's base is six millimetres inside the dish's box - the
    /// two boxes lap over each other and report no contact at all, though the parts are resting
    /// on fifty square centimetres of flat floor. Anything that goes into a recess is the same: a
    /// lid in the mouth of a pot, a spigot in its counterbore.
    ///
    /// So where the boxes find nothing, the flat faces square to each axis are read off both
    /// shapes and matched up. Only faces that look at each other count, and the pair sharing the
    /// most ground wins - the same rule the boxes use, put to real faces.
    /// </summary>
    public static Contact? SharedFace(Mesh first, Mesh second, float gap = ContactGap) =>
        SharedFace(first.ComputeBounds(), second.ComputeBounds(), gap) ?? Resting(first, second, gap);

    /// <summary>
    /// The face two parts rest against each other on, if they do: the top of one against the
    /// bottom of the other, or side against side, square to X, Y or Z.
    ///
    /// Read off the two boxes, which is exact for parts built square to the plate - a basement and
    /// the floor that sits on it - and says nothing about parts turned at an angle, which get no
    /// contact rather than a wrong one. Where two faces qualify, the one they share most of wins.
    /// </summary>
    public static Contact? SharedFace(Bounds first, Bounds second, float gap = ContactGap)
    {
        Contact? best = null;

        for (int axis = 0; axis < 3; axis++)
        {
            float overlap = Overlap(first, second, axis);
            if (overlap <= 0f) continue;

            var normal = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

            // The second part beyond the first along the axis, or the first beyond the second.
            float secondAbove = Along(second.Min, axis) - Along(first.Max, axis);
            float firstAbove = Along(first.Min, axis) - Along(second.Max, axis);

            if (MathF.Abs(secondAbove) <= gap && (best is null || overlap > best.Overlap))
                best = new Contact(normal, (Along(second.Min, axis) + Along(first.Max, axis)) / 2f, MathF.Abs(secondAbove), true, overlap);

            if (MathF.Abs(firstAbove) <= gap && (best is null || overlap > best.Overlap))
                best = new Contact(normal, (Along(first.Min, axis) + Along(second.Max, axis)) / 2f, MathF.Abs(firstAbove), false, overlap);
        }

        return best;
    }

    /// <summary>Where connectors go through the face two parts share: inside both, with room in both.</summary>
    /// <param name="chosen">Points picked by hand, kept where they fit, instead of the layout's own.</param>
    public static Layout Survey(Mesh front, Mesh back, Contact contact, ConnectorOptions options,
                                IReadOnlyList<Vector3>? chosen = null)
    {
        float reach = contact.Gap / 2f + SectionInset;
        float deep = Reach(contact.Normal, options);

        return Survey(
            [(front, contact.Offset + reach), (back, contact.Offset - reach)],
            [(front, contact.Offset + reach + deep), (back, contact.Offset - reach - deep)],
            contact.Normal, contact.Offset, options, chosen);
    }

    // --- The same question asked of the faces ------------------------------------------

    /// <summary>How far out of a plane a triangle may sit and still be counted as lying in it.</summary>
    private const float Level = 1e-4f;

    /// <summary>
    /// One flat face square to an axis: where it sits along the axis, which way it looks, how
    /// much of it there is, and what ground it covers.
    /// </summary>
    private readonly record struct Flat(
        float At, int Facing, float Area, float MinU, float MaxU, float MinV, float MaxV);

    /// <summary>Where two parts' own flat faces meet, when their boxes could not tell.</summary>
    private static Contact? Resting(Mesh first, Mesh second, float gap)
    {
        Contact? best = null;

        for (int axis = 0; axis < 3; axis++)
        {
            var ours = Flats(first, axis);
            if (ours.Count == 0) continue;

            var theirs = Flats(second, axis);
            var normal = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

            foreach (var mine in ours)
                foreach (var yours in theirs)
                {
                    // Two faces looking the same way are one behind the other, not against each
                    // other: what rests on an upward face is a downward one.
                    if (mine.Facing == yours.Facing) continue;
                    if (MathF.Abs(mine.At - yours.At) > gap) continue;

                    float shared = MathF.Min(Shared(mine, yours), MathF.Min(mine.Area, yours.Area));
                    if (shared <= 0f || (best is not null && shared <= best.Overlap)) continue;

                    best = new Contact(normal, (mine.At + yours.At) / 2f, MathF.Abs(mine.At - yours.At),
                                       yours.Facing < 0, shared);
                }
        }

        return best;
    }

    /// <summary>
    /// The flat faces of a shape square to one axis, each gathered from its own triangles.
    ///
    /// Which way a face looks falls out of flattening it, as it does for the sweep: the area
    /// comes out signed, and the sign is the side being looked at. Triangles standing on edge
    /// have no area to flatten and are no part of any face.
    /// </summary>
    private static List<Flat> Flats(Mesh mesh, int axis)
    {
        int u = (axis + 1) % 3, v = (axis + 2) % 3;
        var pieces = new List<Flat>();

        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            var a = mesh.Positions[mesh.Indices[t]];
            var b = mesh.Positions[mesh.Indices[t + 1]];
            var c = mesh.Positions[mesh.Indices[t + 2]];

            float at = Along(a, axis);
            if (MathF.Abs(Along(b, axis) - at) > Level || MathF.Abs(Along(c, axis) - at) > Level) continue;

            float au = Along(a, u), av = Along(a, v);
            float bu = Along(b, u), bv = Along(b, v);
            float cu = Along(c, u), cv = Along(c, v);

            float spread = (bv - cv) * (au - cu) + (cu - bu) * (av - cv);
            if (MathF.Abs(spread) < Level) continue;

            pieces.Add(new Flat(at, MathF.Sign(spread), MathF.Abs(spread) / 2f,
                MathF.Min(au, MathF.Min(bu, cu)), MathF.Max(au, MathF.Max(bu, cu)),
                MathF.Min(av, MathF.Min(bv, cv)), MathF.Max(av, MathF.Max(bv, cv))));
        }

        // The triangles of one face all lie in its plane and look the same way, so sorting on
        // those two puts each face's own together and a single pass gathers them. The plane stays
        // the first triangle's, so a run of triangles each a hair above the last cannot walk a
        // face off its own plane.
        pieces.Sort((x, y) => x.Facing != y.Facing ? x.Facing.CompareTo(y.Facing) : x.At.CompareTo(y.At));

        var faces = new List<Flat>();

        foreach (var piece in pieces)
        {
            if (faces.Count > 0 && faces[^1].Facing == piece.Facing && piece.At - faces[^1].At <= Level)
            {
                var into = faces[^1];
                faces[^1] = into with
                {
                    Area = into.Area + piece.Area,
                    MinU = MathF.Min(into.MinU, piece.MinU),
                    MaxU = MathF.Max(into.MaxU, piece.MaxU),
                    MinV = MathF.Min(into.MinV, piece.MinV),
                    MaxV = MathF.Max(into.MaxV, piece.MaxV)
                };
            }
            else faces.Add(piece);
        }

        return faces;
    }

    /// <summary>The ground two faces both cover, taken as rectangles.</summary>
    private static float Shared(in Flat a, in Flat b) =>
        MathF.Max(0f, MathF.Min(a.MaxU, b.MaxU) - MathF.Max(a.MinU, b.MinU))
      * MathF.Max(0f, MathF.Min(a.MaxV, b.MaxV) - MathF.Max(a.MinV, b.MinV));

    /// <summary>
    /// A part's section near the shared face, read a little further into the part when the first
    /// reading comes back wrong.
    ///
    /// A plane through a row of vertices can lose a loop: on a brick-clad wall, read 0.1 mm above
    /// the join, the outer outline went missing and only the inner one came back, so the wall read
    /// as empty and the room inside it as solid - no connector fitted anywhere, on a 5 mm wall
    /// with room for one. Outlines run anticlockwise about the normal and holes clockwise, so what
    /// is left adding up to less than nothing is a section that lost its outline.
    /// </summary>
    private static List<List<Vector3>> Rings(Mesh mesh, Vector3 normal, float section, float offset)
    {
        float into = section >= offset ? 1f : -1f;
        List<List<Vector3>>? first = null;

        foreach (float nudge in (ReadOnlySpan<float>)[0f, 0.07f, 0.19f, 0.31f, 0.43f])
        {
            var (_, rings) = PlaneClip.KeepOpen(mesh, Matrix4x4.Identity, normal, section + into * nudge);
            first ??= rings;
            if (rings.Count > 0 && Enclosed(rings, normal) > 0f) return rings;
        }

        return first!;
    }

    private static float Enclosed(List<List<Vector3>> rings, Vector3 normal)
    {
        float total = 0f;
        foreach (var ring in rings)
            for (int i = 0; i < ring.Count; i++)
                total += Vector3.Dot(Vector3.Cross(ring[i], ring[(i + 1) % ring.Count]), normal);
        return total / 2f;
    }
    private static float Overlap(Bounds a, Bounds b, int axis)
    {
        float Span(int k) => MathF.Max(0f, MathF.Min(Along(a.Max, k), Along(b.Max, k)) - MathF.Max(Along(a.Min, k), Along(b.Min, k)));

        return axis switch { 0 => Span(1) * Span(2), 1 => Span(0) * Span(2), _ => Span(0) * Span(1) };
    }

    private static float Along(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    /// <summary>
    /// The survey itself, over one solid or several read on the same plane. A point counts only if
    /// it is inside every one of them, and its room is the least any of them gives it - so on a
    /// floor resting on a basement, pins go where both have material, which is the walls.
    /// </summary>
    private static Layout Survey(
        IReadOnlyList<(Mesh Mesh, float Section)> solids, IReadOnlyList<(Mesh Mesh, float Section)> deep,
        Vector3 normal, float offset, ConnectorOptions options, IReadOnlyList<Vector3>? chosen = null)
    {
        normal = Vector3.Normalize(normal);
        var axis = Axis(normal, options.Direction);

        // The hole's footprint on the face: a circle square on, an ellipse at a slant, longer by
        // the cosine. Taken as a circle of the longer reach, which is the safe side of it.
        float cosine = axis is { } way ? Vector3.Dot(way, normal) : 1f;
        float hole = (options.Radius + MathF.Max(0f, options.Clearance)) * options.Footprint / cosine;
        float wall = Wall(options);
        float needed = hole + wall;

        if (axis is null) return new([], false, 0f, 2f * needed);
        if (options.Count <= 0 || !(options.Radius > 0f)) return new([], true, 0f, 2f * needed);

        Vector3 u = Perpendicular(normal);
        Vector3 v = Vector3.Cross(normal, u);
        Vector3 origin = normal * offset;

        var low = new Vector2(float.MinValue);
        var high = new Vector2(float.MaxValue);
        var sections = new List<(List<List<Vector2>> Loops, List<(List<Vector2> Outline, List<List<Vector2>> Holes)> Shapes)>();

        foreach (var (mesh, section) in solids)
        {
            var rings = Rings(mesh, normal, section, offset);
            if (rings.Count == 0) return new([], true, 0f, 2f * needed);

            // Flattened into the one frame on the shared plane: reading a part a little way in
            // moves its section along the normal only, which the frame does not see.
            var loops = rings
                .Select(r => r.Select(p => new Vector2(Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v))).ToList())
                .ToList();

            var own = (Low: new Vector2(float.MaxValue), High: new Vector2(float.MinValue));
            foreach (var loop in loops)
                foreach (var p in loop)
                {
                    own.Low = Vector2.Min(own.Low, p);
                    own.High = Vector2.Max(own.High, p);
                }

            low = Vector2.Max(low, own.Low);
            high = Vector2.Min(high, own.High);
            sections.Add((loops, Polygon2.Nest(loops)));
        }

        if (high.X <= low.X || high.Y <= low.Y) return new([], true, 0f, 2f * needed);

        // A grid fine enough to find the middle of a thin wall on a big part. It was capped at eighty
        // steps across, which on a 1:87 house 110 mm long put a point every 1.4 mm - and walls there
        // are under 3 mm thick, so the middle of one fell between points, the room in it was
        // misread by a third, and a pin that fitted was never offered. A fifth of a millimetre at
        // the finest, and never more than about two hundred and forty steps across.
        float extent = MathF.Max(high.X - low.X, high.Y - low.Y);
        float step = MathF.Max(MathF.Min(hole * 0.5f, 0.5f), MathF.Max(extent / 240f, 0.2f));

        // Centred on the face's box, so a face that is the same on both sides gets a grid that is
        // too. Stepping in from one corner instead left the last row short by whatever the step did
        // not divide into, and four pins on a square came out half a millimetre lopsided.
        int columns = Math.Max(1, (int)MathF.Ceiling((high.X - low.X) / step));
        int rows = Math.Max(1, (int)MathF.Ceiling((high.Y - low.Y) / step));
        float firstX = (low.X + high.X) / 2f - (columns - 1) * step / 2f;
        float firstY = (low.Y + high.Y) / 2f - (rows - 1) * step / 2f;

        var area = new List<Vector2>();
        var room = new List<Vector2>();
        float deepest = 0f;

        for (int column = 0; column < columns; column++)
        {
            for (int row = 0; row < rows; row++)
            {
                var p = new Vector2(firstX + column * step, firstY + row * step);
                float clear = Clear(p);
                if (clear < 0f) continue;

                area.Add(p);
                deepest = MathF.Max(deepest, clear);
                if (clear >= needed) room.Add(p);
            }
        }

        if (room.Count == 0) return new([], true, 2f * deepest, 2f * needed);

        var middle = Vector2.Zero;
        foreach (var p in area) middle += p;
        middle /= area.Count;

        // Out towards the edge, each along the line from the middle of the face through the middle of
        // its own share, until the wall left beside the hole is what was asked for. Evenly spread
        // alone put four pins on a square a quarter of the way in from every side - square and tidy,
        // and much nearer each other than registration wants.
        //
        // Along the line through the share's true middle, not through the nearest grid point to it.
        // A grid point sits a step to one side, the line through it is skewed by that much, and four
        // pins on a square came out 12.6 by 14.3 instead of on the diagonal.
        float apart = 2f * hole + wall;
        var placed = new List<Vector2>();

        // Picked by hand: each where it was put, if there is room for it there and it is clear of
        // the ones before it. Not pushed out towards the edge - where it was put is the point.
        // A screw is never placed by hand: see below.
        if (chosen is not null && options.Style != ConnectorStyle.Screw)
        {
            foreach (var w in chosen)
            {
                var p = new Vector2(Vector3.Dot(w - origin, u), Vector3.Dot(w - origin, v));
                if (Clear(p) >= needed && placed.All(q => Vector2.Distance(q, p) >= apart)) placed.Add(p);
            }
        }
        // One screw, where the face is thickest: the middle of its box or its centroid can fall in a
        // hole or near a thin edge on a shape that is not round.
        // A screw in the middle of the face or not at all: the half turns about it as it is screwed
        // home, and about anywhere else it swings out wide - round the rim of a frame it was a
        // stud in one corner and a lid that had to be walked round the whole part. Put where the
        // face was thickest it also wandered: the thickest place of a long block is a whole line,
        // and the grid took one end of it.
        else if (options.Style == ConnectorStyle.Screw)
        {
            if (Clear(middle) >= needed) placed.Add(middle);
        }
        else foreach (var centre in Spread(area, room, middle, options.Count))
        {
            var start = Clear(centre) >= needed ? centre : room.MinBy(r => Vector2.DistanceSquared(r, centre));
            var at = TowardsEdge(start, centre - middle, p => Clear(p) >= needed, step);

            // A face with room for fewer than asked: two connectors in the same place are one.
            if (placed.All(q => Vector2.Distance(q, at) >= apart)) placed.Add(at);
        }

        // How far down the solid goes is checked, not required. Requiring it refused a 12 mm pin
        // through a 10 mm half - which was what was asked for - and, reading no part at all that far
        // down, reported the thickest wall as 0 mm. A pin placed by the room at the face, that then
        // runs out of material on the way in, is said to break out, and the caller asks.
        bool breaksOut = false;
        foreach (var (mesh, section) in deep)
        {
            if (breaksOut || placed.Count == 0) break;

            var rings = Rings(mesh, normal, section, offset);
            var loops = rings
                .Select(r => r.Select(q => new Vector2(Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v))).ToList())
                .ToList();
            var shapes = Polygon2.Nest(loops);

            breaksOut = placed.Any(p => rings.Count == 0 || !Inside(shapes, p) || NearestEdge(loops, p) < hole);
        }

        return new(placed.Select(p => origin + u * p.X + v * p.Y).ToList(), true, 2f * deepest, 2f * needed, breaksOut);

        // How far a point is from the nearest edge of every section it has to be inside, or -1 when
        // it is outside any of them.
        float Clear(Vector2 p)
        {
            float least = float.MaxValue;
            foreach (var (loops, shapes) in sections)
            {
                if (!Inside(shapes, p)) return -1f;
                least = MathF.Min(least, NearestEdge(loops, p));
            }

            return least;
        }
    }

    /// <summary>
    /// A pin moved along the line from the middle of the face until it just fits: outward if it
    /// has more room than it needs, inward if it has less.
    ///
    /// Both ways, because the wall is a number asked for. Outward only, a wall wider than the even
    /// spread happened to leave was simply ignored. Inward it goes no further than the middle, and a
    /// pin that finds no such place on the way stays where it was.
    /// </summary>
    private static Vector2 TowardsEdge(Vector2 pin, Vector2 away, Func<Vector2, bool> fits, float step)
    {
        if (away.LengthSquared() < 1e-4f) return pin;

        float reach = away.Length();
        away /= reach;
        float stride = MathF.Max(step * 0.25f, 0.05f);

        if (fits(pin))
        {
            Vector2 at = pin;
            while (fits(at + away * stride)) at += away * stride;

            // The last stride halved down, so the wall comes out the number asked for rather than
            // whatever a whole stride happened to leave.
            return at + away * Bisect(at, away, stride, fits);
        }

        // Too near the edge for what was asked: back towards the middle until it is not.
        for (float travelled = stride; travelled <= reach; travelled += stride)
        {
            Vector2 next = pin - away * travelled;
            if (fits(next)) return next + away * Bisect(next, away, stride, fits);
        }

        return pin;
    }

    /// <summary>How far past a point that fits, along a direction, the last point that still fits lies.</summary>
    private static float Bisect(Vector2 fits, Vector2 along, float stride, Func<Vector2, bool> test)
    {
        float low = 0f, high = stride;
        for (int i = 0; i < 12; i++)
        {
            float mid = (low + high) / 2f;
            if (test(fits + along * mid)) low = mid; else high = mid;
        }

        return low;
    }

    /// <summary>
    /// Pins spread evenly over a face: each in the middle of the part of the face nearest to it.
    ///
    /// Spreading them as far apart as possible was tried first, starting from the roomiest spot.
    /// That spot is the middle of the face, so one pin always stood dead centre and the rest were
    /// pushed out to the corners - four on a square came out as a centre and three corners, which
    /// holds the part no better than it looks. Sharing the face out instead puts four on a square
    /// in its four quarters, three on a disc a third of the way round each, two either side of the
    /// middle: the layout anyone would draw.
    ///
    /// It is Lloyd's relaxation over the face - start spread out, move each pin to the middle of its
    /// share, share again, until nothing moves. What comes back are those middles; the caller puts
    /// each pin on a spot with room.
    /// </summary>
    private static List<Vector2> Spread(List<Vector2> area, List<Vector2> room, Vector2 middle, int count)
    {
        // Started as far apart as they will go, from the spot farthest from the middle - which is
        // what keeps the result the same shape every time, rather than depending on the grid.
        var pins = new List<Vector2> { room.MaxBy(p => Vector2.DistanceSquared(p, middle)) };
        while (pins.Count < count && pins.Count < room.Count)
            pins.Add(room.MaxBy(r => pins.Min(p => Vector2.DistanceSquared(p, r))));

        var sums = new Vector2[pins.Count];
        var shares = new int[pins.Count];

        for (int pass = 0; pass < 50; pass++)
        {
            Array.Clear(sums);
            Array.Clear(shares);

            foreach (var p in area)
            {
                int nearest = 0;
                for (int k = 1; k < pins.Count; k++)
                    if (Vector2.DistanceSquared(p, pins[k]) < Vector2.DistanceSquared(p, pins[nearest]))
                        nearest = k;

                sums[nearest] += p;
                shares[nearest]++;
            }

            bool moved = false;
            for (int k = 0; k < pins.Count; k++)
            {
                if (shares[k] == 0) continue;

                // The share's true middle, not the nearest grid point to it: snapping on every pass
                // let a symmetric face settle lopsided by a grid step.
                var centre = sums[k] / shares[k];
                if (Vector2.DistanceSquared(centre, pins[k]) > 1e-8f)
                {
                    pins[k] = centre;
                    moved = true;
                }
            }

            if (!moved) break;
        }

        return pins;
    }

    /// <summary>
    /// The two halves with connectors cut in at these points, and the pins to print separately if
    /// the style has any; or null when a half would not come back watertight.
    ///
    /// Refused rather than returned torn, so the split can go ahead plain: two good halves without
    /// pins can still be drilled, and a torn half cannot be printed at all.
    /// </summary>
    public static (Mesh Front, Mesh Back, List<Mesh> Pins)? Join(
        Mesh front, Mesh back, IReadOnlyList<Vector3> points, Vector3 normal, ConnectorOptions options,
        CancellationToken token = default)
    {
        normal = Vector3.Normalize(normal);
        if (Axis(normal, options.Direction) is not { } axis) return null;

        float r = options.Radius;
        float c = MathF.Max(0f, options.Clearance);
        float depth = options.Depth;

        // Measured along the connector, so at a slant a peg is sunk as far into its half, square
        // on, as it is when it crosses straight.
        float embed = Embed / Vector3.Dot(axis, normal);

        // Pegs on whichever part is lower, standing up. They went on the part the normal points
        // into, which for a level cut is the top one - so they hung down off its underside and
        // could not be printed without supports. A cut with nothing above or below, side by side,
        // puts them on the back part, as good as either.
        bool pegsBelow = normal.Z >= 0f;

        // A square peg's sides run with the frame the connectors were laid out in, so on a level
        // cut they line up with X and Y.
        var across = Perpendicular(normal);
        Mesh Peg(Vector3 at, float half, float from, float to) => options.IsSquare
            ? Bar(at, axis, across, half, from, to)
            : Rod(at, axis, half, from, to);

        var pins = new List<Mesh>();

        foreach (var at in points)
        {
            token.ThrowIfCancellationRequested();

            if (options.Style == ConnectorStyle.Screw)
            {
                var (stud, holes) = Screw(at, pegsBelow ? axis : -axis, options);
                if (pegsBelow)
                {
                    back = LocalCsg.Union(back, stud, token);
                    foreach (var hole in holes) front = LocalCsg.Subtract(front, hole, token);
                }
                else
                {
                    front = LocalCsg.Union(front, stud, token);
                    foreach (var hole in holes) back = LocalCsg.Subtract(back, hole, token);
                }
            }
            else if (options.Style == ConnectorStyle.Pins)
            {
                // One rod through both halves, a pin's depth into each and the clearance beyond.
                var hole = Rod(at, axis, r + c, -(depth + c), depth + c);
                front = LocalCsg.Subtract(front, hole, token);
                back = LocalCsg.Subtract(back, hole, token);

                pins.Add(Primitives.Prism(r, 2f * depth, Sides));
            }
            else if (pegsBelow)
            {
                // The peg stands up out of the lower part into the upper, sunk a little way into its
                // own part so the union meets solid material and not the cut face. The socket
                // reaches past the upper part's face for the same reason.
                var peg = Peg(at, r, -embed, depth);
                var socket = Peg(at, r + c, -embed, depth + c);
                back = LocalCsg.Union(back, peg, token);
                front = LocalCsg.Subtract(front, socket, token);
            }
            else
            {
                var peg = Peg(at, r, -depth, embed);
                var socket = Peg(at, r + c, -(depth + c), embed);
                front = LocalCsg.Union(front, peg, token);
                back = LocalCsg.Subtract(back, socket, token);
            }
        }

        front = Closed(front, token);
        back = Closed(back, token);

        if (!front.CheckHealth().IsWatertight || !back.CheckHealth().IsWatertight) return null;
        return (front, back, pins);
    }

    /// <summary>
    /// Brick studs on the lower of two parts and a shallow brick underside in the upper, on the
    /// faces where they meet; or null when either part would not come back watertight.
    ///
    /// Both faces are laid out on one grid, taken from the lower part's largest face, so the studs
    /// and the tubes between them line up across the cut. Studs keep a wall's thickness in from the
    /// edge, since the upper part's wall stands there. The underside is only as deep as a stud is
    /// tall and a little more, so the upper part stays nearly solid.
    /// </summary>
    /// <param name="normal">Square to the faces, pointing from <paramref name="back"/> into <paramref name="front"/>.</param>
    /// <returns>The two parts and how many studs were placed.</returns>
    public static (Mesh Front, Mesh Back, int Studs)? JoinBricks(
        Mesh front, Mesh back, Vector3 normal, ConnectorOptions options, CancellationToken token = default)
    {
        normal = Vector3.Normalize(normal);

        // Studs on whichever part is lower, standing up, for the same reason as pegs.
        bool backIsLower = normal.Z >= 0f;
        var lower = backIsLower ? back : front;
        var upper = backIsLower ? front : back;
        var up = backIsLower ? normal : -normal;

        var lowerFaces = FacesAt(lower, up);
        var upperFaces = FacesAt(upper, -up);
        if (lowerFaces.Count == 0 || upperFaces.Count == 0) return null;

        var studs = Engraving.EngraveOptions.Default with { Kind = Engraving.PatternKind.Studs, StudFit = options.BrickFit };
        var sockets = studs with { Kind = Engraving.PatternKind.StudUnderside, Depth = Engraving.BrickStuds.StudHeight + Engraving.BrickStuds.SocketClearance };

        var reference = FacePatch.Find(lower, lowerFaces[0], up)!;
        var grid = Engraving.BrickGrid.Of(reference, studs, Engraving.BrickStuds.Wall(options.BrickFit));

        // What the upper half has room to take. The two cut faces are not always the same shape -
        // a thin wall above a wide ledge is the everyday case - and a stud placed where the upper
        // half is solid wall has no socket to go into, since the pocket is cut a wall in from that
        // half's own outline. Placed on the lower face alone, they simply held the halves apart.
        var room = upperFaces
            .Select(point => FacePatch.Find(upper, point, -up))
            .OfType<FacePatch>()
            .Select(face => (Face: face, Outline: Engraving.FaceOutline.Of(face)))
            .ToList();
        if (room.Count == 0) return null;

        float socket = Engraving.BrickStuds.StudRadius(options.BrickFit)
                     + Engraving.BrickStuds.Wall(options.BrickFit);

        // And what it has room to take a socket deep. A part that thins out above the cut - a roof
        // over a wall, a chamfer - has material on the cut face but none a socket and a roof further
        // in, so the pocket came out through the slope and the studs showed through with it. Read at
        // that depth, a stud is only offered where the material is still there.
        float through = sockets.Depth + Engraving.BrickStuds.RoofThickness;
        float cut = upper.Positions.Min(p => Vector3.Dot(p, up));
        var deep = Section(upper, up, cut + through);

        bool Takes(Vector3 at) =>
            room.Any(r => r.Outline.Holds(r.Face.ToUv(at), socket)) && deep(at) >= socket;

        int placed = 0;
        foreach (var point in lowerFaces)
        {
            token.ThrowIfCancellationRequested();
            if (FacePatch.Find(lower, point, up) is not { } face) continue;

            var result = Engraving.BrickStuds.Apply(lower, face, studs, grid, Takes, token);
            if (result.Grooves == 0) continue;
            if (!result.IsPrintable) return null;

            lower = result.Mesh;
            placed += result.Grooves;
        }

        if (placed == 0) return (front, back, 0);

        foreach (var (face, _) in room)
        {
            token.ThrowIfCancellationRequested();

            var result = Engraving.BrickStuds.Apply(upper, face, sockets, grid, Takes, token);
            if (result.Mesh == upper) continue;
            if (!result.IsPrintable) return null;

            upper = result.Mesh;
        }

        return backIsLower ? (upper, lower, placed) : (lower, upper, placed);
    }

    /// <summary>
    /// A point on each flat face of the mesh that looks along <paramref name="outward"/> from the
    /// furthest the mesh reaches that way - the faces of a cut, or of a part resting on another -
    /// largest first. A cut through two legs makes two faces, and each gets its own.
    /// </summary>
    private static List<Vector3> FacesAt(Mesh mesh, Vector3 outward)
    {
        if (mesh.Positions.Count == 0) return [];

        float reach = mesh.Positions.Max(p => Vector3.Dot(p, outward));
        var covered = new HashSet<int>();
        var faces = new List<(Vector3 Point, float Area)>();

        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            if (covered.Contains(t)) continue;

            Vector3 a = mesh.Positions[mesh.Indices[t]], b = mesh.Positions[mesh.Indices[t + 1]], c = mesh.Positions[mesh.Indices[t + 2]];
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.LengthSquared() < 1e-12f) continue;
            if (Vector3.Dot(Vector3.Normalize(cross), outward) < 0.999f) continue;
            if (MathF.Abs(Vector3.Dot(a, outward) - reach) > 0.01f) continue;

            var centroid = (a + b + c) / 3f;
            if (FacePatch.Find(mesh, centroid, outward) is not { } face) continue;

            foreach (int covers in face.Triangles) covered.Add(covers);
            faces.Add((centroid, face.Area));
        }

        return faces.OrderByDescending(f => f.Area).Select(f => f.Point).ToList();
    }

    /// <summary>
    /// A threaded stud running along <paramref name="up"/> from the cut at <paramref name="at"/>,
    /// and the solid of its hole in the other half.
    ///
    /// Both are the one helix, built the same length and put in the same place, so the hole's thread
    /// is the stud's own and the halves come home in the orientation they were cut in. Made apart,
    /// as a separate rod and a hole cut to its own length, the two helices start at different
    /// heights and the halves would stop turned by whatever angle that difference came to.
    ///
    /// The stud starts a pitch and a little more inside its own half, so its lead-in - where the
    /// thread fades to nothing - is buried, and the thread is full where it crosses the cut.
    /// </summary>
    private static (Mesh Stud, Mesh[] Holes) Screw(Vector3 at, Vector3 up, ConnectorOptions options)
    {
        float c = MathF.Max(0f, options.Clearance);
        // The coarse pitch of the nearest metric size: a printed M10 with an M10's pitch can be
        // swapped for a bought bolt and nut when one half is a hole right through.
        float pitch = Threads.Metric.MinBy(m => MathF.Abs(m.Diameter - options.Diameter)).Pitch;
        float sunk = pitch + Embed;
        float length = sunk + options.Depth;

        var thread = ThreadOptions.Default with
        {
            Kind = ThreadKind.Rod, Diameter = options.Diameter, Pitch = pitch, Length = length,
            Clearance = MathF.Min(2f * c, ThreadOptions.MaximumClearance)
        };
        var place = MeshTransform.RotationBetween(Vector3.UnitZ, up)
                    * Matrix4x4.CreateTranslation(at + up * (length / 2f - sunk));
        var stud = MeshTransform.Transformed(Threads.Build(thread), place);
        var hole = MeshTransform.Transformed(Threads.Build(thread with { Kind = ThreadKind.HoleCutter }), place);

        // Room past the stud's tip, so it seats on the faces and not on the bottom of its hole.
        var beyond = Rod(at, up, options.Radius + c, options.Depth - pitch, options.Depth + c + 0.5f);
        return (stud, [hole, beyond]);
    }

    private static Mesh Closed(Mesh mesh, CancellationToken token) =>
        mesh.CheckHealth().IsWatertight ? mesh : MeshHealer.Heal(mesh, token: token).Mesh;

    /// <summary>A round rod along the normal through a point, from one distance along it to another.</summary>
    /// <summary>
    /// A square rod along <paramref name="axis"/>, <paramref name="half"/> from its middle to each
    /// side, with two sides running along <paramref name="across"/>.
    /// </summary>
    private static Mesh Bar(Vector3 through, Vector3 axis, Vector3 across, float half, float from, float to)
    {
        float length = to - from;
        float middle = (from + to) / 2f;

        var side = across - axis * Vector3.Dot(across, axis);
        side = side.LengthSquared() < 1e-8f ? Perpendicular(axis) : Vector3.Normalize(side);
        var other = Vector3.Cross(axis, side);

        // A four-sided prism has its corners on the axes; an eighth of a turn puts its sides there.
        var square = MeshTransform.Transformed(
            Primitives.Prism(half * MathF.Sqrt(2f), length, 4), Matrix4x4.CreateRotationZ(MathF.PI / 4f));

        var frame = new Matrix4x4(
            side.X, side.Y, side.Z, 0f,
            other.X, other.Y, other.Z, 0f,
            axis.X, axis.Y, axis.Z, 0f,
            0f, 0f, 0f, 1f);

        return MeshTransform.Transformed(square, frame * Matrix4x4.CreateTranslation(through + axis * middle));
    }

    private static Mesh Rod(Vector3 through, Vector3 normal, float radius, float from, float to)
    {
        float length = to - from;
        float middle = (from + to) / 2f;

        return MeshTransform.Transformed(
            Primitives.Prism(radius, length, Sides),
            MeshTransform.RotationBetween(Vector3.UnitZ, normal)
            * Matrix4x4.CreateTranslation(through + normal * middle));
    }

    /// <summary>
    /// How much room a point has inside the mesh's cross-section at a height along
    /// <paramref name="up"/>: how far it is from the nearest edge of the material there, or less
    /// than nothing when it is outside it altogether.
    /// </summary>
    private static Func<Vector3, float> Section(Mesh mesh, Vector3 up, float at)
    {
        var (_, rings) = PlaneClip.KeepOpen(mesh, Matrix4x4.Identity, up, at);
        if (rings.Count == 0) return _ => -1f;

        var u = Perpendicular(up);
        var v = Vector3.Cross(up, u);
        var loops = rings.Select(ring => ring.Select(Flat).ToList()).ToList();
        var shapes = Polygon2.Nest(loops);

        // The frame is the one the section is read in; sliding it along the normal changes
        // neither coordinate, so a point on the cut face can be asked about as it stands.
        return point => Inside(shapes, Flat(point)) ? NearestEdge(loops, Flat(point)) : -1f;

        Vector2 Flat(Vector3 p) => new(Vector3.Dot(p, u), Vector3.Dot(p, v));
    }

    private static bool Inside(List<(List<Vector2> Outline, List<List<Vector2>> Holes)> shapes, Vector2 p)
    {
        foreach (var (outline, holes) in shapes)
            if (Polygon2.Contains(outline, p) && !holes.Any(h => Polygon2.Contains(h, p)))
                return true;

        return false;
    }

    private static float NearestEdge(List<List<Vector2>> loops, Vector2 p)
    {
        float nearest = float.MaxValue;

        foreach (var loop in loops)
        {
            for (int i = 0; i < loop.Count; i++)
            {
                Vector2 a = loop[i], b = loop[(i + 1) % loop.Count];
                Vector2 ab = b - a;
                float t = ab.LengthSquared() < 1e-12f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
                nearest = MathF.Min(nearest, Vector2.Distance(p, a + ab * t));
            }
        }

        return nearest;
    }

    private static Vector3 Perpendicular(Vector3 n)
    {
        var other = MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        return Vector3.Normalize(Vector3.Cross(other, n));
    }

    /// <summary>
    /// The face two parts share, read once, for placing connectors by hand: whether one fits under
    /// the pointer, and the shape of the face to draw.
    ///
    /// The survey reads both sections and walks a grid over the whole face, which is fine on a
    /// click and far too slow to follow the pointer; this keeps the sections and asks about one
    /// point at a time.
    /// </summary>
    public sealed class Joint
    {
        private readonly List<(List<List<Vector2>> Loops, List<(List<Vector2> Outline, List<List<Vector2>> Holes)> Shapes)> sections = [];
        private readonly Vector3 u, v, origin, normal;
        private readonly float needed, apart;

        public Joint(Mesh front, Mesh back, Contact contact, ConnectorOptions options)
        {
            normal = Vector3.Normalize(contact.Normal);
            u = Perpendicular(normal);
            v = Vector3.Cross(normal, u);
            origin = normal * contact.Offset;

            var axis = Axis(normal, options.Direction);
            float cosine = axis is { } way ? Vector3.Dot(way, normal) : 1f;
            float hole = (options.Radius + MathF.Max(0f, options.Clearance)) * options.Footprint / cosine;
            float wall = Wall(options);
            needed = axis is null ? float.MaxValue : hole + wall;
            apart = 2f * hole + wall;
            WallNeeded = 2f * (hole + wall);

            float reach = contact.Gap / 2f + SectionInset;
            foreach (var (mesh, at) in new[] { (front, contact.Offset + reach), (back, contact.Offset - reach) })
            {
                var loops = Rings(mesh, normal, at, contact.Offset).Select(r => r.Select(Flat).ToList()).ToList();
                sections.Add((loops, Polygon2.Nest(loops)));
            }
        }

        /// <summary>How thick both parts have to be where a connector goes.</summary>
        public float WallNeeded { get; }

        /// <summary>The point on the shared face the line from the eye meets, or null.</summary>
        public Vector3? OnFace(Vector3 eye, Vector3 direction)
        {
            float across = Vector3.Dot(direction, normal);
            if (MathF.Abs(across) < 1e-6f) return null;
            float t = Vector3.Dot(origin - eye, normal) / across;
            return t < 0f ? null : eye + direction * t;
        }

        /// <summary>Whether a connector fits here: solid enough round it in both parts, clear of the others.</summary>
        public bool Fits(Vector3 at, IEnumerable<Vector3> others)
        {
            var p = Flat(at);
            foreach (var (loops, shapes) in sections)
                if (!Inside(shapes, p) || NearestEdge(loops, p) < needed) return false;

            return others.All(o => Vector2.Distance(Flat(o), p) >= apart);
        }

        /// <summary>
        /// The nearest place to the pointer a connector fits, no further off than a wall's width.
        ///
        /// On a wall a few millimetres thick the room is a line down its middle, a pointer is
        /// never quite on it, and the cursor sat red over a wall that plainly had room - so it is
        /// pulled onto the line rather than asking for a steadier hand.
        /// </summary>
        public Vector3? NearestFit(Vector3 at, IReadOnlyList<Vector3> others)
        {
            if (Fits(at, others)) return at;

            float within = WallNeeded, step = MathF.Max(0.1f, within / 30f);
            for (float r = step; r <= within; r += step)
            {
                int around = Math.Max(8, (int)(2f * MathF.PI * r / step));
                for (int k = 0; k < around; k++)
                {
                    float angle = 2f * MathF.PI * k / around;
                    var p = at + u * (r * MathF.Cos(angle)) + v * (r * MathF.Sin(angle));
                    if (Fits(p, others)) return p;
                }
            }

            return null;
        }

        /// <summary>The thickest the two parts both are anywhere within a wall's width of here.</summary>
        public float ThickestNear(Vector3 at)
        {
            float best = WallAt(at), within = WallNeeded, step = MathF.Max(0.1f, within / 30f);
            for (float x = -within; x <= within; x += step)
                for (float y = -within; y <= within; y += step)
                    best = MathF.Max(best, WallAt(at + u * x + v * y));
            return best;
        }

        /// <summary>How thick the thinner of the two parts is here, or 0 where they do not both reach.</summary>
        private float WallAt(Vector3 at)
        {
            var p = Flat(at);
            float least = float.MaxValue;
            foreach (var (loops, shapes) in sections)
            {
                if (!Inside(shapes, p)) return 0f;
                least = MathF.Min(least, NearestEdge(loops, p));
            }

            return sections.Count == 0 ? 0f : 2f * least;
        }

        /// <summary>Where the two parts meet, as a flat patch on the face - both windings, so it shows from either side.</summary>
        public Mesh Patch()
        {
            if (sections.Count != 2 || sections.Any(s => s.Loops.Count == 0)) return new Mesh();

            Clipper2Lib.PathsD Paths(List<List<Vector2>> loops) =>
                new(loops.Select(l => new Clipper2Lib.PathD(l.Select(p => new Clipper2Lib.PointD(p.X, p.Y)))));

            var shared = Clipper2Lib.Clipper.Intersect(Paths(sections[0].Loops), Paths(sections[1].Loops), Clipper2Lib.FillRule.EvenOdd, 4);
            var loops = shared.Select(path => path.Select(p => new Vector2((float)p.x, (float)p.y)).ToList()).ToList();

            var positions = new List<Vector3>();
            var indices = new List<int>();
            foreach (var (outline, holes) in Polygon2.Nest(loops))
            {
                var (points, triangles) = Polygon2.Triangulate(outline, holes.Cast<IReadOnlyList<Vector2>>().ToList());
                int first = positions.Count;
                positions.AddRange(points.Select(p => origin + u * p.X + v * p.Y));
                for (int i = 0; i + 2 < triangles.Count; i += 3)
                {
                    indices.AddRange([first + triangles[i], first + triangles[i + 1], first + triangles[i + 2]]);
                    indices.AddRange([first + triangles[i], first + triangles[i + 2], first + triangles[i + 1]]);
                }
            }

            return new Mesh(positions, indices);
        }

        private Vector2 Flat(Vector3 p) => new(Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
    }
}