using System.Numerics;

namespace FastCraft3D.Geometry;

public enum ThreadKind
{
    /// <summary>A threaded rod: the outside thread of a bolt without its head.</summary>
    Rod,

    /// <summary>A threaded rod with a head on one end, made standing on its head.</summary>
    Bolt,

    /// <summary>A nut: a hexagon or a round body with the inside thread through it.</summary>
    Nut,

    /// <summary>The inside thread's hole as a solid, to Subtract from a part.</summary>
    HoleCutter
}

/// <summary>The shape of the thread's teeth.</summary>
public enum ThreadForm
{
    /// <summary>The 60 degree V of ISO metric and of the inch sizes: what is bought.</summary>
    Standard,

    /// <summary>ISO 2904's, steep and flat-topped: lead screws, vices and presses.</summary>
    Trapezoidal,

    /// <summary>Shallow enough to print standing with nothing under it. It fits only its own kind.</summary>
    Printable
}

public enum NutBody
{
    Hexagon,
    Round
}

/// <param name="Name">M3, 1/4-20, Tr8 x 1.5 and so on.</param>
/// <param name="Pitch">The ISO coarse pitch, for a metric size.</param>
/// <param name="AcrossFlats">The spanner size of its nut: ISO 4032's, for a metric size.</param>
/// <param name="NutHeight">The height of that nut.</param>
/// <param name="HeadHeight">The height of a hexagon bolt's head, ISO 4017's for a metric size, which is made as wide as the nut.</param>
public readonly record struct MetricSize(string Name, float Diameter, float Pitch, float AcrossFlats, float NutHeight, float HeadHeight)
{
    public ThreadForm Form { get; init; }
}

/// <param name="Diameter">The nominal major diameter - 8 for M8. The clearance is taken off it, not added to it.</param>
/// <param name="Length">Along Z, for a rod or a hole cutter; under the head, for a bolt.</param>
/// <param name="Clearance">
/// The gap on the diameter between a rod and a nut of the same size. Half of it comes off the rod
/// and half goes on the nut, so either part also screws onto a bought one of the same size.
/// </param>
/// <param name="AcrossFlats">For a hexagon nut or bolt head the spanner size; for a round one its outside diameter.</param>
/// <param name="NutHeight">Along Z, for a nut.</param>
public readonly record struct ThreadOptions(
    ThreadKind Kind, float Diameter, float Pitch, float Length, float Clearance,
    NutBody Body, float AcrossFlats, float NutHeight)
{
    public const float MinimumDiameter = 1.5f;
    public const float MaximumDiameter = 150f;
    public const float MinimumPitch = 0.2f;
    public const float MinimumLength = 1f;
    public const float MaximumLength = 300f;
    public const float MaximumClearance = 1f;

    /// <summary>The thinnest a nut is left at its flats: two lines from a 0.4 mm nozzle.</summary>
    public const float MinimumWall = 0.8f;

    /// <summary>
    /// Written out, because a record struct's new() skips these and hands back a thread with no
    /// diameter and no pitch. M8, since it is about the smallest size that prints well on filament.
    /// </summary>
    public static ThreadOptions Default =>
        new(ThreadKind.Rod, 8f, 1.25f, 20f, 0.2f, NutBody.Hexagon, 13f, 6.8f) { HeadHeight = 5.3f };

    /// <summary>
    /// How tall a bolt's head is. Not one of the positional numbers, so a thread written out before
    /// bolts were has none, and <see cref="Sane"/> gives it the usual two thirds of the diameter.
    /// </summary>
    public float HeadHeight { get; init; }

    public ThreadForm Form { get; init; }

    /// <summary>Tightened by turning it to the left: a bicycle's left pedal, one end of a turnbuckle.</summary>
    public bool LeftHand { get; init; }

    /// <summary>
    /// The coarsest pitch a diameter takes. Much coarser and the teeth are cut so deep that the
    /// core left inside them is thinner than they are tall.
    /// </summary>
    public float MaximumPitch => Diameter / 3f;

    /// <summary>How deep the thread is cut: for a standard one five eighths of the fundamental triangle, as ISO 68-1 has it.</summary>
    public float Depth => (float)Threads.Profile.Of(Form).Depth * Pitch;

    /// <summary>How long the threaded part is along Z.</summary>
    public float ThreadLength => Kind == ThreadKind.Nut ? NutHeight : Length;

    /// <summary>The whole part along Z, head and all.</summary>
    public float Height => Kind switch
    {
        ThreadKind.Nut => NutHeight,
        ThreadKind.Bolt => Length + HeadHeight,
        _ => Length
    };

    public float MinimumAcrossFlats => Diameter + Clearance / 2f + 2f * MinimumWall;

    /// <summary>The rod's outside diameter, over the crests.</summary>
    public float RodOutside => Diameter - Clearance / 2f;

    /// <summary>The rod's core, at the roots.</summary>
    public float RodCore => Diameter - 2f * Depth - Clearance / 2f;

    /// <summary>The narrowest the nut's hole is, over the crests of its thread.</summary>
    public float NutBore => Diameter - 2f * Depth + Clearance / 2f;

    /// <summary>
    /// Whether a rod and a nut of this size catch on each other at all. With a clearance of twice
    /// the depth, the rod's crests pass inside the nut's and it slides straight through.
    /// </summary>
    public bool Engages => RodOutside > NutBore;

    public string SizeName =>
        (Threads.Find(Diameter, Pitch, Form) is { } known ? known.Name : $"{(Form == ThreadForm.Trapezoidal ? "Tr" : "")}{Diameter:0.##} x {Pitch:0.##}")
        + (Form == ThreadForm.Printable ? " 45-degree" : "") + (LeftHand ? " LH" : "");

    public string Name => Kind switch
    {
        ThreadKind.Rod => $"{SizeName} rod",
        ThreadKind.Bolt => $"{SizeName} x {Length:0.##} bolt",
        ThreadKind.Nut => $"{SizeName} nut",
        _ => $"{SizeName} thread cutter"
    };

    /// <summary>The same thread with every number brought inside what it can be built from.</summary>
    public ThreadOptions Sane()
    {
        float diameter = Math.Clamp(Finite(Diameter, 8f), MinimumDiameter, MaximumDiameter);

        var sane = this with
        {
            Diameter = diameter,
            Pitch = Math.Clamp(Finite(Pitch, 1f), MinimumPitch, diameter / 3f),
            Length = Math.Clamp(Finite(Length, 20f), MinimumLength, MaximumLength),
            NutHeight = Math.Clamp(Finite(NutHeight, 5f), MinimumLength, MaximumLength),
            HeadHeight = Math.Clamp(HeadHeight > 0f ? Finite(HeadHeight, 0.65f * diameter) : 0.65f * diameter, MinimumLength, MaximumLength),
            Clearance = Math.Clamp(Finite(Clearance, 0.2f), 0f, MaximumClearance)
        };

        float flats = Finite(AcrossFlats, 0f);
        return sane with { AcrossFlats = Math.Clamp(flats, sane.MinimumAcrossFlats, sane.MinimumAcrossFlats + 300f) };

        static float Finite(float value, float otherwise) => float.IsFinite(value) ? value : otherwise;
    }
}

/// <summary>
/// Screw threads: a threaded rod, a nut, and the solid of a threaded hole to cut into a part.
///
/// The thread is built as its own surface rather than cut. Subtracting a helix from a cylinder is
/// exactly the fine detail against a curved surface that the boolean tears on, and it would have
/// to be run again for every number typed into the panel. Built directly it is closed by
/// construction and quick enough to preview as it is typed.
///
/// The surface is a radius over angle and height. Unrolled, the corners of the profile - the ends
/// of the crest and root flats - are straight parallel lines, and the ends of the part and the
/// lead-in steps are level lines across them. Every cell is cut exactly along those lines, so the
/// profile's corners are real edges rather than being smoothed over by whichever triangles happen
/// to straddle them; a root corner smoothed over stands proud of the profile and fouls the nut.
/// Each vertex is named by the lines it sits on, and two cells that name the same one share it -
/// no welding by distance, which is what lets near-coincident points merge wrongly.
///
/// The usual profile is ISO 68-1's basic one: 60 degree flanks, a flat crest an eighth of the pitch wide
/// and a flat root a quarter wide. Another <see cref="ThreadForm"/> only moves its four corners. All are
/// made right-handed, and a left-handed one is that mirrored. Both ends are led in: the thread's depth
/// fades to nothing over the last pitch, so it starts cleanly rather than on a knife-edge.
/// </summary>
public static class Threads
{
    /// <summary>The depth of the basic profile per unit of pitch: 5/8 of a fundamental triangle √3/2 tall.</summary>
    public const float DepthPerPitch = 0.54126588f;

    /// <summary>ISO 261 coarse pitches, with ISO 4032 nut sizes.</summary>
    public static readonly MetricSize[] Metric =
    [
        new("M3", 3f, 0.5f, 5.5f, 2.4f, 2f),
        new("M4", 4f, 0.7f, 7f, 3.2f, 2.8f),
        new("M5", 5f, 0.8f, 8f, 4.7f, 3.5f),
        new("M6", 6f, 1f, 10f, 5.2f, 4f),
        new("M8", 8f, 1.25f, 13f, 6.8f, 5.3f),
        new("M10", 10f, 1.5f, 16f, 8.4f, 6.4f),
        new("M12", 12f, 1.75f, 18f, 10.8f, 7.5f),
        new("M16", 16f, 2f, 24f, 14.8f, 10f),
        new("M20", 20f, 2.5f, 30f, 18f, 12.5f)
    ];

    /// <summary>
    /// The coarse inch threads, UNC, of ASME B1.1, with the common hexagon nuts: machine screw nuts up to
    /// #10 and finished ones from a quarter. A small screw's own head is narrower than its nut.
    /// </summary>
    public static readonly MetricSize[] Inch =
    [
        new("#4-40", 2.845f, 0.635f, 6.35f, 2.4f, 1.5f),
        new("#6-32", 3.505f, 0.794f, 7.94f, 2.8f, 2.4f),
        new("#8-32", 4.166f, 0.794f, 8.73f, 3.2f, 2.8f),
        new("#10-24", 4.826f, 1.058f, 9.53f, 3.2f, 3f),
        new("1/4-20", 6.35f, 1.27f, 11.11f, 5.6f, 4f),
        new("5/16-18", 7.938f, 1.411f, 12.7f, 6.8f, 5.2f),
        new("3/8-16", 9.525f, 1.588f, 14.29f, 8.3f, 6f),
        new("1/2-13", 12.7f, 1.954f, 19.05f, 11.1f, 7.9f),
        new("5/8-11", 15.875f, 2.309f, 23.81f, 13.9f, 9.9f),
        new("3/4-10", 19.05f, 2.54f, 28.58f, 16.3f, 11.9f)
    ];

    /// <summary>
    /// ISO 2904 trapezoidal sizes. There is no standard nut for them, so these are half as tall again as
    /// the screw is thick, which is about what a plastic one wants to carry a load.
    /// </summary>
    public static readonly MetricSize[] Trapezoidal =
    [
        new("Tr8 x 1.5", 8f, 1.5f, 14f, 12f, 5.3f) { Form = ThreadForm.Trapezoidal },
        new("Tr10 x 2", 10f, 2f, 17f, 15f, 6.4f) { Form = ThreadForm.Trapezoidal },
        new("Tr12 x 3", 12f, 3f, 20f, 18f, 7.5f) { Form = ThreadForm.Trapezoidal },
        new("Tr16 x 4", 16f, 4f, 27f, 24f, 10f) { Form = ThreadForm.Trapezoidal },
        new("Tr20 x 4", 20f, 4f, 32f, 30f, 12.5f) { Form = ThreadForm.Trapezoidal },
        new("Tr24 x 5", 24f, 5f, 38f, 36f, 15f) { Form = ThreadForm.Trapezoidal },
        new("Tr30 x 6", 30f, 6f, 46f, 45f, 19f) { Form = ThreadForm.Trapezoidal }
    ];

    /// <summary>
    /// The size with this diameter and pitch, if there is one. A printable thread is made at the metric and
    /// inch sizes too, and is called after them.
    /// </summary>
    public static MetricSize? Find(float diameter, float pitch, ThreadForm form = ThreadForm.Standard)
    {
        foreach (var m in form == ThreadForm.Trapezoidal ? Trapezoidal : [.. Metric, .. Inch])
            if (MathF.Abs(m.Diameter - diameter) < 1e-3f && MathF.Abs(m.Pitch - pitch) < 1e-3f)
                return m;

        return null;
    }

    /// <summary>
    /// A thread's shape along one pitch, all of it in pitches: how wide the crest, a flank and the root
    /// are, and how deep the root is.
    /// </summary>
    internal readonly record struct Profile(double Crest, double Flank, double Root, double Depth)
    {
        /// <summary>
        /// The printable one's flanks lean a little less than 45 degrees, to leave room for the lead-in,
        /// which leans the crest as well: at 45 already, the first turn came to over 50.
        /// </summary>
        public static Profile Of(ThreadForm form) => form switch
        {
            ThreadForm.Trapezoidal => new(0.36602540, 0.13397460, 0.36602540, 0.5),
            ThreadForm.Printable => new(0.16, 0.33, 0.18, 0.28),
            _ => new(1.0 / 8.0, 5.0 / 16.0, 1.0 / 4.0, DepthPerPitch)
        };

        /// <summary>
        /// Where along each pitch it turns a corner: into a flank, the root, a flank, the crest. With the
        /// crest made narrower at both ends by <paramref name="play"/>, or wider if that is less than nothing.
        /// </summary>
        public double[] Corners(double play) => [play, Crest - play, Crest + Flank - play, 1.0 - Flank + play];

        /// <summary>
        /// How far down it is at this point along the thread, from 0 on the crest to 1 in the root.
        /// <paramref name="t"/> is in pitches, with the crest starting on the whole numbers.
        /// </summary>
        public double Share(double t, double play)
        {
            t -= play;
            t -= Math.Floor(t);
            double crest = Crest - 2 * play, root = Root + 2 * play;
            if (t <= crest) return 0.0;
            if (t <= crest + Flank) return (t - crest) / Flank;
            if (t <= crest + Flank + root) return 1.0;
            return (1.0 - t) / Flank;
        }
    }

    /// <summary>The part, centred on its own origin with its axis along Z. A bolt has its head down.</summary>
    public static Mesh Build(ThreadOptions options)
    {
        var made = RightHanded(options);
        if (!options.LeftHand) return made;

        // Seen in a mirror, and so with every triangle the other way round.
        var turned = new List<int>(made.Indices.Count);
        for (int i = 0; i + 2 < made.Indices.Count; i += 3) turned.AddRange([made.Indices[i], made.Indices[i + 2], made.Indices[i + 1]]);
        return new Mesh(made.Positions.Select(p => p with { Y = -p.Y }), turned);
    }

    private static Mesh RightHanded(ThreadOptions options)
    {
        var o = options.Sane();
        var form = Profile.Of(o.Form);

        double radius = o.Diameter / 2.0;
        double pitch = o.Pitch;
        double depth = form.Depth * pitch;
        double gap = o.Clearance / 4.0;
        double height = o.ThreadLength;
        int segments = Segments(radius);

        // Moving a surface in by the gap opens a gently sloping flank with it, and hardly opens a
        // trapezoid's, which is nearly level: a screw with all its clearance over the crests bound on its
        // sides. So its teeth are made thinner too, by as much as would open a standard thread's.
        double play = o.Form == ThreadForm.Trapezoidal ? Math.Min(0.5 * gap / pitch, 0.1) : 0.0;

        // Lead in over a pitch, or less on a part too short to spare it at both ends. Over two for one to
        // be printed without support, since the lead-in is a slope as well.
        double lead = Math.Min(o.Form == ThreadForm.Printable ? 2 * pitch : pitch, height / 3.0);
        double Fade(double z) => Math.Clamp(Math.Min(z, height - z) / lead, 0.0, 1.0);

        if (o.Kind is ThreadKind.Rod or ThreadKind.Bolt)
        {
            var rod = new HelicalSurface(pitch, height, lead, segments,
                (t, z) => radius - gap - depth + depth * (1.0 - form.Share(t, play)) * Fade(z), form.Corners(play));
            rod.Build(outward: true);
            rod.Disc(top: false);

            if (o.Kind == ThreadKind.Rod)
            {
                rod.Disc(top: true);
                return rod.ToMesh();
            }

            // The head is built on the thread's top end, whose lead-in has already brought it to the
            // core, so the head's underside meets it as a nut's face meets its hole. Then the bolt is
            // turned over, head down, as it prints: half a turn about X rather than a mirror, which
            // would make the thread left-handed. Written out, since a rotation matrix's sine of pi
            // leaves every vertex a hair off where it was.
            rod.Head(o.Body, o.AcrossFlats / 2.0, o.HeadHeight);
            var upright = rod.ToMesh();
            float middle = o.HeadHeight / 2f;
            return new Mesh(upright.Positions.Select(p => new Vector3(p.X, -p.Y, middle - p.Z)), upright.Indices);
        }

        // A faceted hole is smaller than the round one it stands for: its flats cut inside the circle
        // through its corners. Pushing the corners out by the sag puts the flats on the circle, so a
        // nut is never tighter than its numbers, whatever the segment count.
        double outwards = 1.0 / Math.Cos(Math.PI / segments);
        var hole = new HelicalSurface(pitch, height, lead, segments,
            (t, z) => (radius + gap - depth * form.Share(t, -play) * Fade(z)) * outwards, form.Corners(-play));

        if (o.Kind == ThreadKind.HoleCutter)
        {
            hole.Build(outward: true);
            hole.Disc(top: false);
            hole.Disc(top: true);
            return hole.ToMesh();
        }

        hole.Build(outward: false);
        hole.Body(o.Body, o.AcrossFlats / 2.0);
        return hole.ToMesh();
    }

    /// <summary>
    /// Round the circumference: enough that a facet's flat sags no more than a hundredth of a
    /// millimetre inside the circle, a multiple of twelve so the corners of a hexagon and the four
    /// quarters each land on one, and never so few that a small thread looks polygonal.
    /// </summary>
    private static int Segments(double radius)
    {
        double needed = Math.PI * Math.Sqrt(radius / (2 * 0.01));
        return Math.Clamp((int)Math.Ceiling(needed / 12.0) * 12, 48, 144);
    }

    /// <summary>
    /// The thread's surface over angle and height, and the ends that close it.
    ///
    /// The helical lines are numbered upwards: line j is corner j % 4 of turn j / 4, and it reaches
    /// the height of line j + 4 by the time it has gone once round. So column N is column 0 with
    /// every line four further on, and the surface closes on itself without a seam.
    /// </summary>
    internal sealed class HelicalSurface
    {
        private const int NoLine = int.MinValue;
        private const int Steps = 8;

        private readonly double pitch;
        private readonly double height;
        private readonly int segments;
        private readonly double[] levels;
        private readonly double snap;
        private readonly Func<double, double, double> radius;

        /// <summary>Where along a pitch the profile turns its corners.</summary>
        private readonly double[] corners;

        private readonly Dictionary<(int, int, int), int> ids = new();
        private readonly List<Vector3> positions = new();
        private readonly List<int> indices = new();

        /// <summary>The vertices on each end, and the one on each column of it.</summary>
        private readonly List<(double Theta, int Id, int Sector)> bottom = new(), top = new();
        private readonly int[] bottomColumns, topColumns;

        /// <param name="lead">How far the lead-in runs from each end.</param>
        /// <param name="radius">The radius at a phase along the thread, in pitches, and a height.</param>
        public HelicalSurface(double pitch, double height, double lead, int segments,
                              Func<double, double, double> radius, double[] corners)
        {
            this.corners = corners;
            this.pitch = pitch;
            this.height = height;
            this.segments = segments;
            this.radius = radius;
            bottomColumns = new int[segments];
            topColumns = new int[segments];

            // The lead-in fades linearly, but the radius it scales changes along the flank too, so
            // the surface over a cell is curved. Cutting it into eighths of the lead keeps the
            // triangles within a few thousandths of it; cut once, a cell sagged a tenth of a
            // millimetre across a flank - half the clearance.
            var list = new List<double> { 0.0 };
            for (int k = 1; k <= Steps; k++) list.Add(lead * k / Steps);
            for (int k = Steps; k >= 1; k--) list.Add(height - lead * k / Steps);
            list.Add(height);
            levels = [.. list];

            // A corner this near a level is put on it. Left a hair apart, the two would be separate
            // vertices a thousandth of a millimetre from each other, which the health check
            // welds into triangles folded flat. Kept under half the rise of a line across one
            // column, so no line can be put on the same level at both of its ends.
            snap = Math.Min(1e-3, pitch / (4.0 * segments));
        }

        /// <param name="Column">Which column it lies on, counting the far side of the last strip as N; or -1.</param>
        /// <param name="Line">Which helical line it lies on, or <see cref="NoLine"/>.</param>
        /// <param name="Level">Which level it lies on, or -1.</param>
        private readonly record struct Node(int Column, int Line, int Level, double Z);

        private double Offset(int line)
        {
            int turn = (int)Math.Floor(line / 4.0);
            return pitch * (turn + corners[line - 4 * turn]);
        }

        private (int Column, int Line) Canonical(int column, int line) =>
            column == segments ? (0, line + 4) : (column, line);

        /// <summary>Where a helical line crosses a column.</summary>
        private Node Corner(int column, int line)
        {
            var (c, j) = Canonical(column, line);
            double z = Offset(j) + pitch * c / segments;

            for (int l = 0; l < levels.Length; l++)
                if (Math.Abs(z - levels[l]) < snap)
                    return new Node(column, line, l, levels[l]);

            return new Node(column, line, -1, z);
        }

        /// <summary>The surface, one strip between neighbouring columns at a time.</summary>
        /// <param name="outward">False for a hole, whose surface faces the axis.</param>
        public void Build(bool outward)
        {
            int lowest = -8;
            int highest = 4 * ((int)Math.Ceiling(height / pitch) + 2);

            for (int i = 0; i < segments; i++)
                for (int j = lowest; j < highest; j++)
                {
                    // A parallelogram between two lines, anticlockwise when unrolled with the angle
                    // to the right and height up - which faces out once it is rolled up.
                    var a = Corner(i, j);
                    var b = Corner(i + 1, j);
                    var c = Corner(i + 1, j + 1);
                    var d = Corner(i, j + 1);
                    if (c.Z <= 0 || a.Z >= height) continue;

                    for (int band = 0; band + 1 < levels.Length; band++)
                    {
                        if (c.Z <= levels[band] || a.Z >= levels[band + 1]) continue;

                        var piece = Clip(Clip([a, b, c, d], band, above: true), band + 1, above: false);
                        if (piece.Count >= 3) Fan(piece, i, outward);
                    }
                }
        }

        /// <summary>
        /// The part of a convex piece on one side of a level. A corner on the level is kept and makes
        /// no crossing, so the neighbour that shares it makes none either.
        /// </summary>
        private List<Node> Clip(List<Node> piece, int level, bool above)
        {
            var kept = new List<Node>(piece.Count + 1);
            double at = levels[level];

            for (int k = 0; k < piece.Count; k++)
            {
                var u = piece[k];
                var v = piece[(k + 1) % piece.Count];
                double du = above ? u.Z - at : at - u.Z;
                double dv = above ? v.Z - at : at - v.Z;

                if (du >= 0) kept.Add(u);
                if ((du < 0 && dv > 0) || (du > 0 && dv < 0)) kept.Add(Crossing(u, v, level));
            }

            return kept;
        }

        private Node Crossing(Node u, Node v, int level)
        {
            if (u.Column >= 0 && u.Column == v.Column) return new Node(u.Column, NoLine, level, levels[level]);
            if (u.Line != NoLine && u.Line == v.Line) return new Node(-1, u.Line, level, levels[level]);
            throw new InvalidOperationException("A level crossed an edge that is neither a column nor a line.");
        }

        private void Fan(List<Node> piece, int strip, bool outward)
        {
            int first = Id(piece[0], strip);
            int previous = Id(piece[1], strip);

            for (int k = 2; k < piece.Count; k++)
            {
                int next = Id(piece[k], strip);
                if (outward) Triangle(first, previous, next);
                else Triangle(first, next, previous);
                previous = next;
            }
        }

        /// <summary>
        /// The vertex a node names, made the first time it is asked for. The position comes from the
        /// name alone, so a vertex reached from two strips is the same vertex, not two close together.
        /// </summary>
        private int Id(Node node, int strip)
        {
            (int, int, int) key;
            double theta, z;
            int sector;

            if (node.Line != NoLine && node.Column >= 0)
            {
                var (c, j) = Canonical(node.Column, node.Line);
                key = (0, c, j);
                theta = Math.Tau * c / segments;
                z = node.Z;
                sector = c;
            }
            else if (node.Column >= 0)
            {
                int c = node.Column % segments;
                key = (1, c, node.Level);
                theta = Math.Tau * c / segments;
                z = levels[node.Level];
                sector = c;
            }
            else
            {
                key = (2, node.Level, node.Line);
                z = levels[node.Level];
                theta = Math.Tau * (z - Offset(node.Line)) / pitch;
                sector = strip;
            }

            if (ids.TryGetValue(key, out int id)) return id;

            id = positions.Count;
            ids[key] = id;

            double r = radius(z / pitch - theta / Math.Tau, z);
            positions.Add(new Vector3((float)(r * Math.Cos(theta)), (float)(r * Math.Sin(theta)), (float)(z - height / 2)));

            if (node.Level == 0 || node.Level == levels.Length - 1)
            {
                bool isTop = node.Level != 0;
                (isTop ? top : bottom).Add((theta, id, sector));
                if (key.Item1 != 2) (isTop ? topColumns : bottomColumns)[sector] = id;
            }

            return id;
        }

        private void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        private int Vertex(double x, double y, double z)
        {
            positions.Add(new Vector3((float)x, (float)y, (float)(z - height / 2)));
            return positions.Count - 1;
        }

        /// <summary>The end's vertices in order round the axis, anticlockwise from above.</summary>
        private List<(double Theta, int Id, int Sector)> Ring(bool isTop)
        {
            var ring = isTop ? top : bottom;
            ring.Sort((p, q) => p.Theta.CompareTo(q.Theta));
            return ring;
        }

        /// <summary>
        /// A flat end filled from the axis. The lead-in has brought every vertex on it to the same
        /// radius, so a fan from the middle is always a proper disc.
        /// </summary>
        public void Disc(bool top)
        {
            var ring = Ring(top);
            int middle = Vertex(0, 0, top ? height : 0);

            for (int k = 0; k < ring.Count; k++)
            {
                int a = ring[k].Id, b = ring[(k + 1) % ring.Count].Id;
                if (top) Triangle(middle, a, b);
                else Triangle(middle, b, a);
            }
        }

        /// <summary>
        /// A nut's body round the hole: its outside wall and two flat faces. The outside has a
        /// corner on every column, so each wedge of a face runs from one outside corner across to
        /// the hole's vertices in the same wedge and is filled from that corner.
        /// </summary>
        /// <param name="halfWidth">Half the width across the flats, or the radius of a round body.</param>
        public void Body(NutBody body, double halfWidth)
        {
            var below = Outline(body, halfWidth, 0);
            var above = Outline(body, halfWidth, height);

            Walls(below, above);
            Face(Ring(false), below, bottomColumns, top: false);
            Face(Ring(true), above, topColumns, top: true);
        }

        /// <summary>
        /// A bolt's head on the top end of a rod: its underside from the thread out to the outside,
        /// the same face a nut has round its hole, then its walls and a flat top.
        /// </summary>
        public void Head(NutBody body, double halfWidth, double headHeight)
        {
            var below = Outline(body, halfWidth, height);
            var above = Outline(body, halfWidth, height + headHeight);

            Walls(below, above);
            Face(Ring(true), below, topColumns, top: false);

            int middle = Vertex(0, 0, height + headHeight);
            for (int i = 0; i < segments; i++) Triangle(middle, above[i], above[(i + 1) % segments]);
        }

        /// <summary>
        /// A hexagon or a circle with a corner on every column. Corners at every sixth of a turn, so
        /// the flats face the quarters and the width along Y is the width across the flats.
        /// </summary>
        private int[] Outline(NutBody body, double halfWidth, double z)
        {
            var ring = new int[segments];
            int perSide = segments / 6;

            for (int i = 0; i < segments; i++)
            {
                double theta = Math.Tau * i / segments;
                double r = body == NutBody.Round
                    ? halfWidth
                    : halfWidth / Math.Cos(Math.Tau * (i % perSide) / segments - Math.PI / 6);

                ring[i] = Vertex(r * Math.Cos(theta), r * Math.Sin(theta), z);
            }

            return ring;
        }

        private void Walls(int[] below, int[] above)
        {
            for (int i = 0; i < segments; i++)
            {
                int n = (i + 1) % segments;
                Triangle(below[i], below[n], above[n]);
                Triangle(below[i], above[n], above[i]);
            }
        }

        private void Face(List<(double Theta, int Id, int Sector)> ring, int[] outside, int[] columns, bool top)
        {
            for (int k = 0; k < ring.Count; k++)
            {
                var a = ring[k];
                int b = ring[(k + 1) % ring.Count].Id;
                int corner = outside[a.Sector];

                if (top) Triangle(corner, b, a.Id);
                else Triangle(corner, a.Id, b);
            }

            for (int s = 0; s < segments; s++)
            {
                int n = (s + 1) % segments;
                if (top) Triangle(outside[s], outside[n], columns[n]);
                else Triangle(outside[s], columns[n], outside[n]);
            }
        }

        public Mesh ToMesh() => new(positions, indices);
    }
}
