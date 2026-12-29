using System.Numerics;

namespace FastCraft3D.Geometry.Engraving;

/// <summary>What a break in a wall is. Wall is one drawn shut.</summary>
public enum OpeningKind { Door, Window, Open, Wall }

/// <summary>
/// A break in a wall of a floor plan, in the samples of its picture: the stretch between one end of the wall and
/// the other, as thick as the wall.
/// </summary>
/// <param name="Along">Which way the wall runs, of length one.</param>
/// <param name="OutSide">Which side that is: one for the way <see cref="Across"/> points, minus one for the other, nought for a wall inside.</param>
/// <param name="Lined">Thin lines run through it from end to end, or it is filled with a tone of its own, as glass is drawn.</param>
/// <param name="Swings">The swing of a door is drawn beside it.</param>
/// <param name="Ended">It lies between two ends of walls, and not between an end and the side of another wall.</param>
public sealed record PlanOpening(Vector2 Middle, Vector2 Along, float Long, float Thick, int OutSide, bool Lined, bool Swings, bool Ended)
{
    /// <summary>One side of it is out of the house.</summary>
    public bool Outside => OutSide != 0;

    public Vector2 Across => new(-Along.Y, Along.X);

    /// <summary>Its four corners, let into the walls at either end by so much.</summary>
    public List<Vector2> Corners(float into = 0f)
    {
        var a = Along * (Long / 2 + into);
        var b = Across * (Thick / 2);
        return [Middle - a - b, Middle + a - b, Middle + a + b, Middle - a + b];
    }
}

/// <summary>
/// The doors and windows of a floor plan: what lies between two ends of a wall that face each other.
///
/// A window is told by the lines of its glass, and only in a wall with the outdoors on one side of it: the leaf of
/// a sliding door is a line along the wall as well, and inside a house it is far the likelier. What has no lines is
/// a door, unless it is wider than doors are.
/// </summary>
public static class PlanOpenings
{
    private const int Beyond = 4;

    /// <param name="walls">The walls, as <see cref="WallTrace"/> found them.</param>
    /// <param name="thinnest">How thick is a wall, in samples.</param>
    public static List<PlanOpening> Find(Greyscale ink, IReadOnlyList<List<Vector2>> walls, float thinnest, CancellationToken token = default)
    {
        var sides = Sides(walls, thinnest * 7f);
        var ends = sides.Where(s => s.IsEnd).ToList();
        var found = new List<PlanOpening>();
        foreach (var end in ends)
        {
            token.ThrowIfCancellationRequested();
            if (Across(end, sides, MathF.Max(ink.Width, ink.Height) * 0.5f) is not { } gap) continue;
            if (found.Any(f => Vector2.Distance(f.Middle, gap.Middle) < MathF.Max(f.Thick, gap.Thick) * 0.6f)) continue;
            found.Add(gap);
        }

        // Out of doors is what can be reached from the edge of the picture with every opening shut.
        var outdoors = Outdoors(walls, found, ink.Width, ink.Height);
        bool IsOut(Vector2 p) => (int)MathF.Floor(p.X) is var x && (int)MathF.Floor(p.Y) is var y
                                 && (x < 0 || y < 0 || x >= ink.Width || y >= ink.Height || outdoors[y * ink.Width + x]);
        return found.ConvertAll(f =>
        {
            var off = f.Across * (f.Thick / 2 + Beyond);
            return f with { OutSide = IsOut(f.Middle + off) ? 1 : IsOut(f.Middle - off) ? -1 : 0, Lined = IsLined(ink, f) || IsToned(ink, f), Swings = HasSwing(ink, f) };
        });
    }

    /// <summary>What an opening is taken for until somebody says otherwise.</summary>
    /// <param name="widest">How wide a door may be, in samples.</param>
    public static OpeningKind KindOf(PlanOpening o, float widest) =>
        o.Swings ? OpeningKind.Door
        : o.Outside && (o.Lined || o.Long > widest && o.Ended) ? OpeningKind.Window
        : o.Long <= widest ? OpeningKind.Door
        : OpeningKind.Open;

    /// <summary>
    /// How many millimetres of the house a sample is, by its doors: near enough everywhere, they are 85 cm wide.
    /// Doors whose swing is drawn are sure to be doors; without any, the breaks in the walls inside are.
    /// </summary>
    public static float? MillimetresPerSample(IReadOnlyList<PlanOpening> openings)
    {
        var doors = openings.Where(o => o.Swings).ToList();
        if (doors.Count == 0) doors = openings.Where(o => !o.Outside && o.Ended).ToList();
        if (doors.Count == 0) doors = openings.Where(o => !o.Lined).ToList();
        if (doors.Count == 0) return null;
        var wide = doors.Select(d => d.Long).Order().ToList();
        return 850f / wide[wide.Count / 2];
    }

    /// <summary>
    /// The rooms, with the walls and the openings round them: outlines that reach a little way under the walls, to
    /// lay a floor by. Nothing where the walls do not close.
    /// </summary>
    public static List<List<Vector2>> Rooms(IReadOnlyList<List<Vector2>> walls, IReadOnlyList<PlanOpening> openings, int w, int h)
    {
        var shut = Shut(walls, openings, w, h);
        var outdoors = Outdoors(shut, w, h);
        var room = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (shut[y * w + x] || outdoors[y * w + x]) continue;
                for (int v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
                    for (int u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++) room[v * w + u] = 1f;
            }
        return PictureTrace.Loops(new Greyscale(w, h, room), 0.5f).ConvertAll(l => PictureTrace.Straightened(l, 0.6f));
    }

    // --- Ends of walls -----------------------------------------------------------------------------

    /// <summary>One side of an outline. Out is away from the wall.</summary>
    private sealed record Side(Vector2 From, Vector2 To, Vector2 Along, Vector2 Out, float Long, bool IsEnd)
    {
        public Vector2 Middle => (From + To) / 2;
    }

    /// <summary>
    /// The sides of the walls, with the end of each as one side square across it. In a small picture an end comes out
    /// with its corners cut or a notch in it, and is two or three sides; asked for as one, half the doors were missed.
    /// </summary>
    private static List<Side> Sides(IReadOnlyList<List<Vector2>> walls, float thickest)
    {
        var sides = new List<Side>();
        foreach (var loop in walls)
        {
            // Inside the wall is to one side all the way round: the inside of the loop, or for a room the outside of it.
            bool hole = walls.Count(o => !ReferenceEquals(o, loop) && Polygon2.Contains(o, loop[0])) % 2 == 1;
            float way = MathF.Sign(Polygon2.SignedArea(loop)) * (hole ? -1 : 1);
            int n = loop.Count;
            Vector2 At(int i) => loop[i % n];
            Vector2 Way(int i) => Vector2.Normalize(At(i + 1) - At(i));
            float Long(int i) => Vector2.Distance(At(i), At(i + 1));
            Vector2 Out(Vector2 along) => new Vector2(along.Y, -along.X) * way;

            var taken = new bool[n];
            for (int across = 1; across <= 5; across++)
                for (int i = 0; i < n && across + 2 <= n; i++)
                {
                    // The wall goes along to its end, round it, and back beside itself, turning outward all told.
                    var (there, back) = (Way(i), Way(i + across + 1));
                    if (Vector2.Dot(there, back) > -0.9f || Enumerable.Range(i + 1, across).Any(j => taken[j % n])) continue;
                    var along = Out(there) * -1f;
                    float thick = Vector2.Dot(At(i + across + 1) - At(i + 1), along);
                    if (thick < 1f || thick > thickest) continue;

                    var between = Enumerable.Range(i + 1, across).ToList();
                    if (across == 1 ? MathF.Abs(Vector2.Dot(Way(i + 1), there)) > 0.3f
                        : MathF.Min(Long(i), Long(i + across + 1)) < thick * 0.7f || between.Sum(Long) > thick * 2.2f) continue;

                    float reach = between.Append(i + across + 1).Max(j => Vector2.Dot(At(j) - At(i + 1), there));
                    var from = At(i + 1) + there * reach;
                    sides.Add(new Side(from, from + along * thick, along, there, thick, true));
                    foreach (int j in between) taken[j % n] = true;
                }

            for (int i = 0; i < n; i++)
                if (!taken[i]) sides.Add(new Side(At(i), At(i + 1), Way(i), Out(Way(i)), Long(i), false));
        }
        return sides;
    }

    /// <summary>What an end of a wall looks at: the nearest side across from it, and the opening between them.</summary>
    private static PlanOpening? Across(Side end, List<Side> sides, float furthest)
    {
        Side? nearest = null;
        float gap = furthest, low = 0, high = 0;
        foreach (var other in sides)
        {
            if (ReferenceEquals(other, end) || Vector2.Dot(other.Out, end.Out) > -0.9f) continue;
            float away = Vector2.Dot(other.Middle - end.Middle, end.Out);
            if (away < 1f || away >= gap) continue;

            // How much of the end it stands across from.
            float a = Vector2.Dot(other.From - end.Middle, end.Along), b = Vector2.Dot(other.To - end.Middle, end.Along);
            float from = MathF.Max(MathF.Min(a, b), -end.Long / 2), to = MathF.Min(MathF.Max(a, b), end.Long / 2);
            if (to - from < end.Long * 0.5f) continue;
            (nearest, gap, low, high) = (other, away, from, to);
        }
        if (nearest is null) return null;

        // Across a corridor is no opening in a wall, so without an end on the other side it has to be near.
        bool ended = nearest.IsEnd && nearest.Long < end.Long * 3f;
        if (gap > end.Long * (ended ? 20f : 10f) || gap < end.Long * 0.3f) return null;
        return new PlanOpening(end.Middle + end.Along * ((low + high) / 2) + end.Out * (gap / 2), end.Out, gap, high - low, 0, false, false, ended);
    }

    // --- What is drawn in them -----------------------------------------------------------------------

    private static float Ink(Greyscale ink, Vector2 p) =>
        (int)MathF.Floor(p.X) is var x && (int)MathF.Floor(p.Y) is var y && x >= 0 && y >= 0 && x < ink.Width && y < ink.Height ? ink.Samples[y * ink.Width + x] : 0f;

    /// <summary>How dark is a line in or beside an opening: darker than the floor there, which may be colored.</summary>
    private static float LineLevel(Greyscale ink, PlanOpening o)
    {
        var seen = new List<float>();
        for (float a = -0.35f; a <= 0.35f; a += 0.05f)
            for (float b = -0.5f; b <= 0.5f; b += 0.1f) seen.Add(Ink(ink, o.Middle + o.Along * (o.Long * a) + o.Across * (o.Thick * b)));
        seen.Sort();
        return seen[seen.Count / 4] + 0.13f;
    }

    private static bool IsLined(Greyscale ink, PlanOpening o)
    {
        float level = LineLevel(ink, o);
        int steps = Math.Max(8, (int)(o.Long * 0.7f));
        for (float b = -o.Thick / 2 - 1; b <= o.Thick / 2 + 1; b += 0.5f)
        {
            int drawn = 0;
            for (int i = 0; i < steps; i++)
            {
                var p = o.Middle + o.Along * (o.Long * 0.7f * ((i + 0.5f) / steps - 0.5f)) + o.Across * b;
                if (Ink(ink, p) > level) drawn++;
            }
            if (drawn > steps * 0.85f) return true;
        }
        return false;
    }

    /// <summary>Filled with gray or a color, darker than what is on either side of it: a door in a colored floor is as dark as the floor.</summary>
    private static bool IsToned(Greyscale ink, PlanOpening o)
    {
        float Tone(float from, float to)
        {
            var seen = new List<float>();
            for (float a = -0.35f; a <= 0.351f; a += 0.05f)
                for (int b = 0; b <= 8; b++) seen.Add(Ink(ink, o.Middle + o.Along * (o.Long * a) + o.Across * (from + (to - from) * b / 8)));
            seen.Sort();
            return seen[seen.Count / 2];
        }

        float half = o.Thick / 2, beside = MathF.Max(3, o.Thick * 0.4f);
        return Tone(-half * 0.7f, half * 0.7f) > MathF.Max(Tone(half + 2, half + 2 + beside), Tone(-half - 2 - beside, -half - 2)) + 0.08f;
    }

    /// <summary>A quarter of a circle about one of its corners, as wide as it is.</summary>
    private static bool HasSwing(Greyscale ink, PlanOpening o)
    {
        float level = LineLevel(ink, o);
        const int steps = 24;
        foreach (float hinge in new[] { -1f, 1f })
            foreach (float side in new[] { -1f, 1f })
                foreach (float depth in new[] { side, 0f, -side })
                    for (float wide = 0.86f; wide <= 1.08f; wide += 0.02f)
                    {
                        var about = o.Middle + o.Along * (o.Long / 2 * hinge) + o.Across * (o.Thick / 2 * depth);
                        int drawn = 0;
                        for (int i = 0; i < steps; i++)
                        {
                            float angle = MathF.PI / 2 * (0.12f + 0.8f * i / (steps - 1));
                            var way = o.Along * (-hinge * MathF.Cos(angle)) + o.Across * (side * MathF.Sin(angle));
                            float r = o.Long * wide;
                            // Dark on the arc and light either side of it, or anything black would do.
                            if (MathF.Max(Ink(ink, about + way * r), MathF.Max(Ink(ink, about + way * (r - 0.7f)), Ink(ink, about + way * (r + 0.7f)))) > level
                                && Ink(ink, about + way * (r + 5)) < level && Ink(ink, about + way * (r - 5)) < level) drawn++;
                        }
                        if (drawn >= steps * 0.75f) return true;
                    }
        return false;
    }

    // --- In and out ---------------------------------------------------------------------------------

    private static bool[] Shut(IReadOnlyList<List<Vector2>> walls, IReadOnlyList<PlanOpening> openings, int w, int h)
    {
        var shut = Filled(walls, w, h);
        foreach (var o in openings)
        {
            var filled = Filled([o.Corners(2f)], w, h);
            for (int i = 0; i < shut.Length; i++) shut[i] |= filled[i];
        }
        return shut;
    }

    private static bool[] Outdoors(IReadOnlyList<List<Vector2>> walls, IReadOnlyList<PlanOpening> openings, int w, int h) =>
        Outdoors(Shut(walls, openings, w, h), w, h);

    private static bool[] Outdoors(bool[] shut, int w, int h)
    {
        var outside = new bool[w * h];
        var next = new Stack<int>();
        void Go(int x, int y)
        {
            int i = y * w + x;
            if (outside[i] || shut[i]) return;
            outside[i] = true;
            next.Push(i);
        }

        for (int x = 0; x < w; x++) { Go(x, 0); Go(x, h - 1); }
        for (int y = 0; y < h; y++) { Go(0, y); Go(w - 1, y); }
        while (next.TryPop(out int i))
        {
            int x = i % w, y = i / w;
            if (x > 0) Go(x - 1, y);
            if (x < w - 1) Go(x + 1, y);
            if (y > 0) Go(x, y - 1);
            if (y < h - 1) Go(x, y + 1);
        }
        return outside;
    }

    /// <summary>The samples whose middles are inside the outlines, those inside two of them being out again.</summary>
    internal static bool[] Filled(IReadOnlyList<List<Vector2>> loops, int w, int h)
    {
        var filled = new bool[w * h];
        if (loops.Count == 0) return filled;
        int top = Math.Max(0, (int)loops.Min(l => l.Min(p => p.Y))), bottom = Math.Min(h - 1, (int)loops.Max(l => l.Max(p => p.Y)));
        var crossings = new List<float>();
        for (int y = top; y <= bottom; y++)
        {
            float at = y + 0.5f;
            crossings.Clear();
            foreach (var loop in loops)
                for (int i = 0; i < loop.Count; i++)
                {
                    var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
                    if (a.Y <= at != b.Y <= at) crossings.Add(a.X + (at - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                }
            crossings.Sort();
            for (int c = 0; c + 1 < crossings.Count; c += 2)
                for (int x = Math.Max(0, (int)MathF.Ceiling(crossings[c] - 0.5f)); x < w && x + 0.5f < crossings[c + 1]; x++) filled[y * w + x] = true;
        }
        return filled;
    }
}
