using System.Numerics;

namespace FastCraft3D.Geometry.Engraving;

/// <summary>
/// A texture with a shape to it, rather than one cut from flat outlines.
///
/// Everything in <see cref="SurfaceTexture"/> comes out at one height: a pad is proud or it is
/// sunk, and the bevel slopes its walls, never its face. That is the whole of what a lap, a slope
/// or a grain is, so siding, roof tiles and sawn boards cannot be said in outlines at all.
///
/// Said as a height over the face they are all one line of arithmetic. What this asks of a profile
/// is that height, and where the profile changes direction - because the samples are put on those
/// lines rather than on a grid. A course of siding is a straight ramp, so it needs two rows and no
/// more however tall the wall is; a grain needs a sample every quarter millimetre because that is
/// how fine it is. Laid on a blind grid instead, siding cost as many triangles as grain did and
/// came out with its laps in steps.
/// </summary>
public interface IRelief
{
    /// <summary>Where the profile changes across the face, the two edges included, in millimetres.</summary>
    float[] Across(float acrossMm);

    /// <summary>The same up the face.</summary>
    float[] Up(float upMm);

    /// <summary>How far the surface stands proud at this point. Never negative.</summary>
    float Height(Vector2 at);
}

/// <summary>
/// A profile with its pattern slid along under a field that stays where it is - a ring round a
/// barrel, which fills the barrel and cannot move, but whose stones can be slid round it.
///
/// The sample lines stay where they were. The fields that go round a barrel are sampled evenly,
/// so their lines owe nothing to where the pattern is.
/// </summary>
public sealed class SlidRelief(IRelief relief, Vector2 offsetMm) : IRelief
{
    public float[] Across(float acrossMm) => relief.Across(acrossMm);

    public float[] Up(float upMm) => relief.Up(upMm);

    public float Height(Vector2 at) => relief.Height(at - offsetMm);
}

/// <summary>
/// A profile with sample lines added across it where the surface folds - the corners of the walls
/// a field is laid round. Between two corners the wall is flat and the field's own lines do for
/// it; at a corner there has to be a line, or the field is cut across the corner on a chord and
/// the wall's edge is rounded off by as much as a step.
/// </summary>
public sealed class LinedRelief(IRelief relief, IPlacementSurface surface) : IRelief
{
    public float[] Across(float acrossMm) =>
        [.. relief.Across(acrossMm), .. surface.FoldsAcross(-acrossMm / 2f, acrossMm / 2f)];

    public float[] Up(float upMm) => relief.Up(upMm);

    public float Height(Vector2 at) => relief.Height(at);
}

/// <summary>
/// Builds the solid a profile describes: a sheet at its own height over the face, a flat sheet
/// sunk into it, and walls joining the two round the edge.
///
/// Closed by construction, the way <see cref="Lithophane"/> closes its plate - the face, the back
/// and the four walls all share the same edge vertices by index, so there is nothing to weld and
/// nothing to check. It is laid on an <see cref="IPlacementSurface"/> rather than on a plane, so a
/// roof and a round tower cost the same.
/// </summary>
public static class ReliefField
{
    /// <summary>Past this the profile is finer than the face is worth and the boolean crawls.</summary>
    public const int MostSamples = 1_200;

    /// <summary>
    /// How far the back sheet sits inside the object. Enough that the two solids genuinely overlap
    /// rather than meeting face to face, which is the one thing the boolean cannot be asked to do.
    /// </summary>
    public const float SinkMm = 0.3f;

    /// <summary>
    /// The most a field is lifted clear of an object that strays from the smooth surface it is
    /// laid on. A barrel of a few dozen sides strays by a few hundredths of a millimetre, a tenth on
    /// a big one; a figure much past this is a handle or a box, and clearing it would float the
    /// whole field.
    /// </summary>
    public const float MostStrayMm = 0.4f;

    /// <summary>Past this the result is more triangles than the rest of the model put together.</summary>
    public const long HeavyTriangles = 400_000;

    /// <summary>
    /// What a profile comes to over this face: the samples, the triangles, and whether it can be
    /// built at all.
    ///
    /// <paramref name="Refusal"/> is the part that matters. The builder used to hand back an empty
    /// mesh when a profile asked for more samples than it would give, and the panel went on quoting
    /// a triangle count for a thing that was never going to appear - which from the outside is a
    /// tool that does nothing and says nothing.
    /// </summary>
    public readonly record struct ReliefCost(int Across, int Up, long Triangles, string? Refusal)
    {
        public bool CanBuild => Refusal is null;

        /// <summary>Whether it will build, but at a price worth mentioning first.</summary>
        public bool IsHeavy => CanBuild && Triangles > HeavyTriangles;
    }

    /// <summary>The samples a profile comes to over this face, and what it costs in triangles.</summary>
    /// <param name="round">Whether it is built as a ring - see <see cref="Build"/>.</param>
    public static ReliefCost Cost(IRelief relief, float acrossMm, float upMm, bool round = false)
    {
        var us = Columns(relief, acrossMm, round);
        var vs = Trimmed(relief.Up(upMm), upMm);

        // A ring has a quad more in every row, joining the last column to the first, and no ends.
        long spans = round ? us.Length : us.Length - 1;
        long quads = spans * (vs.Length - 1);
        long triangles = 2 * (2 * quads + 2 * spans + (round ? 0 : 2 * (vs.Length - 1)));

        string? refusal =
            us.Length < Fewest(round) || vs.Length < 2
                ? "The face is smaller than one course of this - try a finer pitch."
            : us.Length > MostSamples || vs.Length > MostSamples
                ? $"This is too fine for a face of that size: it wants "
                  + $"{Math.Max(us.Length, vs.Length):N0} sample lines where {MostSamples:N0} is "
                  + "the most it will take. A coarser pitch, or a smaller face."
                : null;

        return new ReliefCost(us.Length, vs.Length, triangles, refusal);
    }

    /// <summary>
    /// How far a cut bites in where the profile lies flush with the face - the joints between the
    /// tiles, the head of each course. Without it those parts of the cutter share a plane with the
    /// very face they are being taken out of, which is the one thing the boolean handles worst.
    /// The same hair, and for the same reason, as <see cref="GrooveSolid.Sink"/>.
    /// </summary>
    public const float BiteMm = 0.02f;

    /// <summary>
    /// The solid, ready to be unioned onto the object. Empty when the profile asks for more samples
    /// than the field is worth.
    /// </summary>
    /// <param name="sunk">
    /// For a cut rather than a raised texture: the field mirrored about the face, so subtracting it
    /// sinks the relief into the object instead of standing it off.
    ///
    /// It used to build the same outward field either way and subtract that, which removes the
    /// <see cref="SinkMm"/> slab under the field and nothing else - a flat rectangular recess a
    /// third of a millimetre deep with no pattern in it whatsoever. From the outside: a Cut that
    /// left the object looking untouched.
    /// </param>
    /// <param name="round">
    /// Whether the field goes the whole way round a barrel and meets itself. The last column is
    /// then joined to the first instead of being closed off with a wall, so there is no seam at
    /// all: no join to line up, no pair of end walls standing face to face where the two ends
    /// meet. The profile has to repeat exactly every <paramref name="acrossMm"/> for that to be a
    /// smooth join, which the stone, bark and grain fields do when they are told the way round.
    ///
    /// A wrapped field used to be a flat one laid over the way round less the strip a face keeps
    /// clear at its edges, so it stopped short of itself by that strip and ended in two walls
    /// facing each other across it: a slot down the barrel, with a field either side of it that
    /// did not match.
    /// </param>
    public static Mesh Build(
        IPlacementSurface surface, IRelief relief, float acrossMm, float upMm, bool sunk = false,
        bool round = false)
    {
        var us = Columns(relief, acrossMm, round);
        var vs = Trimmed(relief.Up(upMm), upMm);

        // Refused rather than quietly empty. The caller asks Cost first and shows the reason; this
        // is only the backstop for anything that did not.
        if (us.Length < Fewest(round) || vs.Length < 2) return new Mesh();
        if (us.Length > MostSamples || vs.Length > MostSamples) return new Mesh();

        int w = us.Length, h = vs.Length;
        int spans = round ? w : w - 1;
        var positions = new List<Vector3>(2 * w * h);
        var indices = new List<int>();

        // Clear of the object's own surface either side, wherever it strays from the smooth one
        // the field is laid on - see IPlacementSurface.ProudMm. Held to a sensible figure: past
        // it the object is not a barrel, and nothing laid round it will clear it anyway.
        float proud = Math.Clamp(surface.ProudMm, 0f, MostStrayMm);
        float short_ = Math.Clamp(surface.ShortMm, 0f, MostStrayMm);
        float face = sunk ? -BiteMm - short_ : BiteMm + proud;
        float back = sunk ? SinkMm + proud : -SinkMm - short_;

        var stands = new float[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
                stands[j * w + i] = MathF.Max(relief.Height(new Vector2(us[i], vs[j])), 0f);

        // The face first and the back second, so the two are a fixed distance apart in the list and
        // an index into one is an index into the other.
        for (int pass = 0; pass < 2; pass++)
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    // Raised, lifted the same hair a cut is sunk. A profile comes down to nothing
                    // at every joint of a wall and every groove of a grain, and laid there flush
                    // with the face, coursed stone walling and bark on a 60 mm cube fell off Manifold onto
                    // the slow engine - ten and seventeen seconds, half a million triangles, and
                    // not closed at the end of it.
                    float out_ = pass == 0
                        ? face + (sunk ? -stands[j * w + i] : stands[j * w + i])
                        : back;

                    positions.Add(surface.At(new Vector2(us[i], vs[j]), out_));
                }

        int Face(int i, int j) => j * w + i;
        int Back(int i, int j) => w * h + j * w + i;

        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        void Quad(int a, int b, int c, int d)
        {
            Triangle(a, b, c);
            Triangle(a, c, d);
        }

        // A quad of the face is split along whichever diagonal runs with the relief - the one whose
        // two ends are nearer the same height. Split the same way every time, a joint or a groove
        // running across the grid the other way was cut into a saw edge, every quad it crossed
        // folded against it: a wall of rubble came back with half its joints serrated.
        void Facet(int a, int b, int c, int d)
        {
            if (MathF.Abs(stands[a] - stands[c]) <= MathF.Abs(stands[b] - stands[d]))
                Quad(a, b, c, d);
            else
                Quad(b, c, d, a);
        }

        // The column after the last is the first, round a barrel.
        int Next(int i) => (i + 1) % w;

        for (int j = 0; j + 1 < h; j++)
            for (int i = 0; i < spans; i++)
            {
                // The back wound the other way round from the face, so the two look outwards.
                Facet(Face(i, j), Face(Next(i), j), Face(Next(i), j + 1), Face(i, j + 1));
                Quad(Back(i, j), Back(i, j + 1), Back(Next(i), j + 1), Back(Next(i), j));
            }

        for (int i = 0; i < spans; i++)
        {
            Quad(Face(i, 0), Back(i, 0), Back(Next(i), 0), Face(Next(i), 0));
            Quad(Face(i, h - 1), Face(Next(i), h - 1), Back(Next(i), h - 1), Back(i, h - 1));
        }

        if (!round)
            for (int j = 0; j + 1 < h; j++)
            {
                Quad(Face(0, j), Face(0, j + 1), Back(0, j + 1), Back(0, j));
                Quad(Face(w - 1, j), Back(w - 1, j), Back(w - 1, j + 1), Face(w - 1, j + 1));
            }

        // Sunk, the field is the mirror of the raised one about the face, and a mirrored solid is
        // inside out - which a boolean reads as the whole of space except the cutter. Turning every
        // triangle round puts the normals back outward.
        if (sunk)
            for (int t = 0; t + 2 < indices.Count; t += 3)
                (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);

        return new Mesh(positions, indices);
    }

    /// <summary>A ring of two columns is the same two columns twice, back to back.</summary>
    private static int Fewest(bool round) => round ? 3 : 2;

    /// <summary>
    /// The lines across. Round a barrel the far edge is the near edge come round again, so it is
    /// dropped and the ring closes on the first column instead.
    /// </summary>
    private static float[] Columns(IRelief relief, float acrossMm, bool round)
    {
        var us = Trimmed(relief.Across(acrossMm), acrossMm);
        return round && us.Length > 1 ? us[..^1] : us;
    }

    /// <summary>
    /// The profile's own sample lines, sorted, inside the face, and with the two edges on the ends.
    ///
    /// Samples a hair apart are what a sharp step is made of - two rows at the same height with
    /// different profiles either side - so they are kept, and only exact repeats are dropped.
    /// </summary>
    private static float[] Trimmed(float[] wanted, float extentMm)
    {
        float half = extentMm / 2f;
        var kept = new List<float> { -half };

        foreach (float at in wanted.OrderBy(v => v))
        {
            if (at <= -half + 1e-5f || at >= half - 1e-5f) continue;
            if (at - kept[^1] < 1e-5f) continue;

            kept.Add(at);
        }

        if (half - kept[^1] < 1e-5f) kept[^1] = half;
        else kept.Add(half);

        return [.. kept];
    }

    /// <summary>
    /// Sample lines every <paramref name="stepMm"/> across an extent, for a profile with no lines
    /// of its own - a grain, which changes everywhere and nowhere in particular.
    /// </summary>
    /// <summary>
    /// Sample lines left for the corners of walls a field goes round, which add a line each to
    /// those the profile asks for - see <see cref="LinedRelief"/>.
    /// </summary>
    public const int CornerRoom = 100;

    /// <summary>
    /// Evenly, at <paramref name="stepMm"/> or as much coarser as keeps the face inside
    /// <see cref="MostSamples"/> with room for its corners.
    ///
    /// Stone, bark and grain sample at a step set by the joint and the nozzle, not by the size of
    /// the stones, so a longer face only ever asked for more lines. Rubble round the walls of a
    /// cottage 110 by 70 came to exactly the limit, the eight corners took it over, and the field
    /// came back empty - while the panel, counting without the corners, quoted half a million
    /// triangles and Apply blamed a face too small. A pitch did not help: the step ignores it.
    /// A coarser step on a long face rounds the stones' shoulders a little more; refusing a whole
    /// house was worse.
    /// </summary>
    public static float[] Within(float extentMm, float stepMm) =>
        Evenly(extentMm, MathF.Max(stepMm, extentMm / (MostSamples - CornerRoom)));

    public static float[] Evenly(float extentMm, float stepMm)
    {
        int count = Math.Max(1, (int)MathF.Ceiling(extentMm / MathF.Max(stepMm, 1e-3f)));
        var at = new float[count + 1];

        for (int i = 0; i <= count; i++) at[i] = -extentMm / 2f + extentMm * i / count;

        return at;
    }

    /// <summary>
    /// Every <c>origin + k * step</c> over a span: the lines a repeating profile actually changes
    /// on, which is where its sample lines have to go.
    ///
    /// Walking them from the edge of the face instead is what all three profiles did first, and it
    /// is not a near miss - it is the worst case there is. The lines then repeat with the profile's
    /// own period at a different phase, so every course is sampled at the same point of its ramp
    /// and the ramp vanishes: roof tiles came out as flat columns with no courses in them, siding
    /// as a dead flat wall, and not one sample row of a board landed in a joint. A face is not
    /// obliged to be a whole number of courses tall, so there is no edge to anchor to; the profile
    /// is the only thing that knows where its own repeat begins.
    /// </summary>
    public static float[] Lattice(float originMm, float stepMm, float fromMm, float toMm)
    {
        if (stepMm <= 1e-4f || toMm < fromMm) return [];

        int first = (int)MathF.Floor((fromMm - originMm) / stepMm);
        int last = (int)MathF.Ceiling((toMm - originMm) / stepMm);

        // Past this the field is refused for being too fine anyway, and the cap is what stops a
        // silly step from asking for the array before anyone gets to say so.
        int count = Math.Min(last - first + 1, 4 * MostSamples);
        if (count < 1) return [];

        var at = new float[count];
        for (int k = 0; k < count; k++) at[k] = originMm + (first + k) * stepMm;

        return at;
    }

    /// <summary>
    /// Value noise, in one pass, deterministic and with no state.
    ///
    /// Grain wants something that looks unplanned and comes out the same every time the preview is
    /// drawn; a random number generator gives the first and not the second, and the preview crawled
    /// with a different grain every keystroke.
    /// </summary>
    public static float Noise(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;

        // Smoothstep, so the value has no corners where one cell meets the next.
        float sx = fx * fx * (3f - 2f * fx);
        float sy = fy * fy * (3f - 2f * fy);

        float a = At(ix, iy), b = At(ix + 1, iy), c = At(ix, iy + 1), d = At(ix + 1, iy + 1);

        return (a + (b - a) * sx) + ((c + (d - c) * sx) - (a + (b - a) * sx)) * sy;

        static float At(int x, int y)
        {
            uint n = (uint)(x * 374761393 + y * 668265263);
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
