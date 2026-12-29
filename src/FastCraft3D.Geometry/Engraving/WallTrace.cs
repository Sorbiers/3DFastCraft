using System.Numerics;
using FastCraft3D.Geometry.Sketches;

namespace FastCraft3D.Geometry.Engraving;

/// <summary>
/// The walls of a floor plan found in a picture of it, as outlines to draw on: thick strokes are walls, and
/// everything thinner - furniture, lettering, dimensions, the swing of a door - is not.
///
/// What tells them apart is thickness and nothing else. A square as wide as the thinnest wall is slid about inside
/// the ink, and what it can reach is wall; a second one, turned by 45 degrees, reaches into the corners and ends of
/// a slanting wall that an upright one leaves cut off. Darkness alone, as Emboss traces a picture, brings in every
/// line on the sheet.
///
/// The outlines are then drawn with a ruler: a straight line through each side, the sides turned true with one
/// another, and corners where two of them meet. Followed pixel by pixel instead, no wall was square and none was
/// the same thickness from one end to the other.
///
/// Everything here is in the picture's own samples, X to the right and Y down from its upper left corner.
/// </summary>
public static class WallTrace
{
    /// <summary>
    /// How thick a stroke has to be to be a wall, guessed. On a clean plan there is a stretch of thicknesses with
    /// nothing in them, above the lines and the lettering and below the thinnest walls, and it is the top of that.
    /// On a small or crowded picture there is none, and it is a good half of the thickness half of the ink has:
    /// most of the ink on a plan is wall.
    /// </summary>
    public static float Thinnest(Greyscale ink, float threshold, CancellationToken token = default)
    {
        var dark = Dark(ink, threshold);
        var sizes = new List<int>();
        for (float k = 2; k <= MathF.Max(4, Math.Min(ink.Width, ink.Height) / 6f); k = MathF.Max(k + 1, k * 1.2f)) sizes.Add((int)k);

        // How much of the ink is at least so thick. Down to half of it is as far as anything is asked.
        var left = new List<double>();
        foreach (int k in sizes)
        {
            token.ThrowIfCancellationRequested();
            left.Add(Opened(dark, ink.Width, ink.Height, k).Count(d => d));
            if (left[^1] < left[0] * 0.4) break;
        }

        int half = left.FindIndex(l => l < left[0] * 0.5);
        float guess = 0.6f * sizes[half < 0 ? left.Count - 1 : half];

        // What goes from one thickness to half as much again.
        int empty = -1;
        for (int i = 0; i < left.Count; i++)
        {
            if (sizes[i] < 3) continue;
            int thicker = i;
            while (thicker < left.Count - 1 && sizes[thicker] < sizes[i] * 1.5f) thicker++;
            if (left[thicker] > left[i] * 0.96) empty = i;
            else if (empty >= 0) break;
        }
        if (empty >= 0) guess = MathF.Min(guess, sizes[empty] * 1.1f);
        return MathF.Max(guess, 2f);
    }

    /// <summary>
    /// The same guess for any picture, which may have nothing thin in it to be rid of: the outline of a part filled
    /// in black is all of it wanted, down to its narrowest tab, and taken for a plan it lost every one of them.
    /// </summary>
    public static float ThinnestLine(Greyscale ink, float threshold, CancellationToken token = default)
    {
        var dark = Dark(ink, threshold);
        int all = dark.Count(d => d);
        int thin = Math.Max(3, Math.Max(ink.Width, ink.Height) / 150);
        return Opened(dark, ink.Width, ink.Height, thin).Count(d => d) >= all * 0.99 ? 1f : Thinnest(ink, threshold, token);
    }

    /// <summary>
    /// What is dark in a picture, by the edge it has and with no ruler: a logo, a letter, a part with round corners.
    /// Lines thinner than so much are left out as they are from walls.
    /// </summary>
    public static List<List<Vector2>> Curves(Greyscale ink, float threshold, float thinnest, CancellationToken token = default)
    {
        var kept = Thick(ink, threshold, thinnest);
        token.ThrowIfCancellationRequested();
        // The grain of a photo is specks of three samples and four.
        return PictureTrace.Loops(kept, threshold).Where(l => MathF.Abs(Polygon2.SignedArea(l)) >= 12f)
            .Select(l => PictureTrace.Straightened(l, 0.35f)).Where(l => l.Count >= 3).ToList();
    }

    /// <param name="ink">Where the picture is dark, from nothing to one.</param>
    /// <param name="threshold">How dark is a wall.</param>
    /// <param name="thinnest">How thick is a wall, in samples.</param>
    /// <returns>The outlines of the walls and of the rooms they close round, which are holes in them.</returns>
    public static List<List<Vector2>> Find(Greyscale ink, float threshold, float thinnest, CancellationToken token = default)
    {
        int k = Math.Max(2, (int)MathF.Round(thinnest));
        var kept = Thick(ink, threshold, thinnest);
        token.ThrowIfCancellationRequested();

        // A wall is longer than it is thick. What is not - a thick letter, a spot - goes with the holes in it, and
        // so does a white speck in a wall.
        float small = 3f * k * k;
        var loops = new List<List<Vector2>>();
        foreach (var (outline, holes) in Polygon2.Nest(PictureTrace.Loops(kept, threshold)))
        {
            if (MathF.Abs(Polygon2.SignedArea(outline)) < small || outline.Max(p => Vector2.Distance(p, outline[0])) < 3f * k) continue;
            loops.Add(outline);
            loops.AddRange(holes.Where(l => MathF.Abs(Polygon2.SignedArea(l)) >= k * k));
        }
        token.ThrowIfCancellationRequested();
        return Ruled(loops, k);
    }

    /// <summary>The ink that is so thick, and none of the rest. All of it, for under two samples.</summary>
    private static Greyscale Thick(Greyscale ink, float threshold, float thinnest)
    {
        if (thinnest < 1.5f) return ink;
        int w = ink.Width, h = ink.Height;
        var walls = Opened(Dark(ink, threshold), w, h, Math.Max(2, (int)MathF.Round(thinnest)));

        // The ink itself again, a sample further out than the walls: its edge then lies between two samples, where
        // the picture has it, and not on the one or the other.
        var kept = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!walls[y * w + x]) continue;
                for (int v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
                    for (int u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++)
                        kept[v * w + u] = ink.Samples[v * w + u];
            }
        return new Greyscale(w, h, kept);
    }

    private static bool[] Dark(Greyscale ink, float threshold)
    {
        var dark = new bool[ink.Samples.Length];
        for (int i = 0; i < dark.Length; i++) dark[i] = ink.Samples[i] >= threshold;
        return dark;
    }

    /// <summary>What a square of <paramref name="k"/> samples reaches without leaving the ink, upright or on its corner.</summary>
    private static bool[] Opened(bool[] dark, int w, int h, int k)
    {
        var upright = Reached(dark, w, h, [(1, 0, k), (0, 1, k)]);

        // On its corner it is two runs of diagonal steps, with a block of two by two to fill the chequerboard they leave.
        int steps = Math.Max(1, (int)MathF.Round(k / MathF.Sqrt(2)));

        // Only where the upright one does not reach the middle of it: inside a thick wall its corner poked into every
        // thinner one that meets it there, and left a tooth.
        var turned = Reached(dark, w, h, [(1, 1, steps), (-1, 1, steps), (1, 0, 2), (0, 1, 2)], upright);
        for (int i = 0; i < upright.Length; i++) upright[i] |= turned[i];
        return upright;
    }

    /// <summary>What a shape made of runs one along another - so many samples each, in steps of X and Y - reaches inside the ink.</summary>
    private static bool[] Reached(bool[] dark, int w, int h, (int X, int Y, int Long)[] runs, bool[]? notAbout = null)
    {
        var now = (bool[])dark.Clone();
        var count = new int[w * h];

        // Where the far end of each run may stand...
        foreach (var (dx, dy, n) in runs)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, px = x - dx, py = y - dy;
                    int before = px >= 0 && px < w && py >= 0 ? count[py * w + px] : 0;
                    count[i] = now[i] ? before + 1 : 0;
                }
            for (int i = 0; i < now.Length; i++) now[i] = count[i] >= n;
        }

        if (notAbout is not null)
        {
            int back = runs.Sum(r => r.Y * (r.Long - 1)) / 2 * w + runs.Sum(r => r.X * (r.Long - 1)) / 2;
            for (int i = back; i < now.Length; i++) now[i] &= !notAbout[i - back];
        }

        // ...and everything it covers from there.
        foreach (var (dx, dy, n) in runs)
        {
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = y * w + x, px = x + dx, py = y + dy;
                    int before = px >= 0 && px < w && py < h ? count[py * w + px] : 0;
                    count[i] = now[i] ? n : Math.Max(0, before - 1);
                }
            for (int i = 0; i < now.Length; i++) now[i] = count[i] > 0;
        }
        return now;
    }

    // --- With a ruler ------------------------------------------------------------------------------

    /// <summary>One side of an outline: a line through <see cref="On"/>, and how much of it there is.</summary>
    private sealed class Side
    {
        public Vector2 On, Along, From, To;
        public float Long;
        public Vector2 Across => new(-Along.Y, Along.X);
    }

    private static List<List<Vector2>> Ruled(List<List<Vector2>> loops, float thick)
    {
        float slack = Math.Clamp(thick * 0.12f, 1f, 2f);
        var outlines = loops.ConvertAll(l => SidesOf(l, slack));
        if (outlines.All(o => o.Count == 0)) return [];

        TurnTrue(outlines, thick);
        foreach (var outline in outlines) Tidy(outline, thick, slack);
        LineUp(outlines.SelectMany(o => o).ToList());
        // Put on one line they are one side.
        foreach (var outline in outlines) Tidy(outline, thick, slack);

        var ruled = new List<List<Vector2>>();
        for (int i = 0; i < loops.Count; i++)
        {
            var corners = Corners(outlines[i], thick);
            // The ruler can go wrong on something small and crooked; as it was traced it is still an outline.
            if (!Sketch.IsSimple(corners)) corners = PictureTrace.Straightened(loops[i], slack);
            if (Sketch.IsSimple(corners)) ruled.Add(corners);
        }
        return ruled;
    }

    private static List<Side> SidesOf(List<Vector2> loop, float slack)
    {
        var kept = PictureTrace.Kept(loop, slack);
        var at = Enumerable.Range(0, loop.Count).Where(i => kept[i]).ToList();
        var sides = new List<Side>();
        for (int s = 0; s < at.Count; s++)
        {
            int from = at[s], to = at[(s + 1) % at.Count];
            if (to <= from) to += loop.Count;
            var a = loop[from];
            var b = loop[to % loop.Count];
            float length = Vector2.Distance(a, b);
            if (length < 1e-3f) continue;

            var side = new Side { From = a, To = b, On = (a + b) / 2, Along = (b - a) / length, Long = length };
            sides.Add(side);

            // Through all the points between, leaving out the ends, where the corner is rounded.
            int off = Math.Max(1, Math.Min(4, (to - from) / 5));
            var points = new List<Vector2>();
            for (int i = from + off; i <= to - off; i++) points.Add(loop[i % loop.Count]);
            if (points.Count < 4) continue;

            var middle = points.Aggregate(Vector2.Zero, (sum, p) => sum + p) / points.Count;
            side.On = middle;
            if (length < 12) continue; // too short for its direction to be read off its points any better

            double xx = 0, xy = 0, yy = 0;
            foreach (var p in points)
            {
                var d = p - middle;
                xx += d.X * d.X;
                xy += d.X * d.Y;
                yy += d.Y * d.Y;
            }
            double angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
            var along = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
            side.Along = Vector2.Dot(along, side.Along) < 0 ? -along : along;
        }
        return sides;
    }

    /// <summary>
    /// Sides nearly square to the plan, or at 45 degrees to it, turned until they are. The plan's own direction is
    /// what most of its walls run along, so one scanned a degree askew keeps that degree and stays on its picture.
    /// </summary>
    private static void TurnTrue(List<List<Side>> outlines, float thick)
    {
        const float quarter = 90f;
        var all = outlines.SelectMany(o => o).ToList();
        static float Angle(Side s) => MathF.Atan2(s.Along.Y, s.Along.X) * 180f / MathF.PI;
        static float Off(float angle, float step) => angle - MathF.Round(angle / step) * step;

        float plan = 0, most = 0;
        for (float tried = -45f; tried < 45f; tried += 0.5f)
        {
            float along = all.Where(s => MathF.Abs(Off(Angle(s) - tried, quarter)) <= 1f).Sum(s => s.Long);
            // Straight is what a plan nearly always is, so between equals it wins.
            if (along > most * 1.02f || along >= most * 0.98f && MathF.Abs(tried) < MathF.Abs(plan)) (plan, most) = (tried, MathF.Max(along, most));
        }
        var near = all.Where(s => MathF.Abs(Off(Angle(s) - plan, quarter)) <= 1.5f).ToList();
        if (near.Count > 0) plan += near.Sum(s => Off(Angle(s) - plan, quarter) * s.Long) / near.Sum(s => s.Long);
        if (MathF.Abs(plan) < 0.3f) plan = 0;

        foreach (var side in all)
        {
            float angle = Angle(side) - plan;
            float step = side.Long > thick * 1.5f ? 45f : quarter;
            float off = Off(angle, step);
            if (MathF.Abs(off) > (step == quarter ? 12f : 3f)) continue;
            float to = (angle - off + plan) * MathF.PI / 180f;
            side.Along = new Vector2(MathF.Cos(to), MathF.Sin(to));
        }

        // The end of a wall that slants is square to that wall and to nothing else.
        foreach (var outline in outlines)
            for (int i = 0; i < outline.Count && outline.Count > 3; i++)
            {
                var side = outline[i];
                var before = outline[(i + outline.Count - 1) % outline.Count];
                var after = outline[(i + 1) % outline.Count];
                var wall = before.Long > after.Long ? before : after;
                if (wall.Long < side.Long * 1.5f || MathF.Abs(Vector2.Dot(side.Along, wall.Along)) > 0.25f) continue;
                side.Along = Vector2.Dot(side.Along, wall.Across) < 0 ? -wall.Across : wall.Across;
            }
    }

    /// <summary>Sides in one line made one, and the slivers across a corner taken out so that the corner is a corner again.</summary>
    private static void Tidy(List<Side> outline, float thick, float slack)
    {
        for (int i = 0; i < outline.Count && outline.Count > 3;)
        {
            int last = (i + outline.Count - 1) % outline.Count, next = (i + 1) % outline.Count;
            var side = outline[i];
            var before = outline[last];
            var after = outline[next];

            if (Vector2.Dot(side.Along, after.Along) > 0.9994f && MathF.Abs(Vector2.Dot(after.On - side.On, side.Across)) < slack * 1.5f)
            {
                float both = side.Long + after.Long;
                side.On = (side.On * side.Long + after.On * after.Long) / both;
                if (after.Long > side.Long) side.Along = after.Along;
                side.Long = both;
                side.To = after.To;
                outline.RemoveAt(next);
                i = 0;
                continue;
            }

            if (side.Long < thick * 0.6f && Meet(before, after) is { } corner && MathF.Abs(Cross(before.Along, after.Along)) > 0.4f
                && Vector2.Distance(corner, side.From) < thick * 0.8f && Vector2.Distance(corner, side.To) < thick * 0.8f)
            {
                before.To = after.From = corner;
                outline.RemoveAt(i);
                i = 0;
                continue;
            }
            // Where a thin line runs into a wall it leaves a step or a bump, of up to three sides, hardly there.
            int bump = 0;
            for (int n = 1; n <= 3 && n <= outline.Count - 4 && bump == 0; n++)
            {
                var between = Enumerable.Range(i, n).Select(j => outline[j % outline.Count]).ToList();
                var beyond = outline[(i + n) % outline.Count];
                if (between.Any(s => s.Long >= thick)) break;
                if (Vector2.Dot(before.Along, beyond.Along) > 0.98f
                    && between.Select(s => s.To).Append(beyond.On).All(p => MathF.Abs(Vector2.Dot(p - before.On, before.Across)) < slack * 2f)) bump = n;
            }
            if (bump > 0)
            {
                foreach (var s in Enumerable.Range(i, bump).Select(j => outline[j % outline.Count]).ToList()) outline.Remove(s);
                i = 0;
                continue;
            }
            i++;
        }
    }

    /// <summary>Walls that run along one line, either side of a door, put on it exactly.</summary>
    private static void LineUp(List<Side> all)
    {
        foreach (var way in all.GroupBy(s => ((int)MathF.Round(s.Across.X * 2000f), (int)MathF.Round(s.Across.Y * 2000f))
                     is var (x, y) && (x < 0 || x == 0 && y < 0) ? (-x, -y) : (x, y)))
        {
            var across = Vector2.Normalize(new Vector2(way.Key.Item1, way.Key.Item2));
            var row = way.OrderBy(s => Vector2.Dot(s.On, across)).ToList();
            for (int i = 0; i < row.Count;)
            {
                float first = Vector2.Dot(row[i].On, across);
                int end = i;
                while (end < row.Count && Vector2.Dot(row[end].On, across) - first <= 1.2f) end++;
                var together = row.GetRange(i, end - i);
                float at = together.Sum(s => Vector2.Dot(s.On, across) * s.Long) / together.Sum(s => s.Long);
                foreach (var s in together) s.On += across * (at - Vector2.Dot(s.On, across));
                i = end;
            }
        }
    }

    private static List<Vector2> Corners(List<Side> outline, float thick)
    {
        var corners = new List<Vector2>();
        for (int i = 0; i < outline.Count; i++)
        {
            var side = outline[i];
            var after = outline[(i + 1) % outline.Count];
            var joint = (side.To + after.From) / 2;
            if (Meet(side, after) is { } corner && Vector2.Distance(corner, joint) < thick)
            {
                corners.Add(corner);
                continue;
            }

            // They run alongside each other: a step from the one to the other.
            corners.Add(side.On + side.Along * Vector2.Dot(joint - side.On, side.Along));
            corners.Add(after.On + after.Along * Vector2.Dot(joint - after.On, after.Along));
        }
        // What bends by less than anyone can see is no corner.
        for (int i = 0; i < corners.Count && corners.Count > 3;)
        {
            var before = corners[(i + corners.Count - 1) % corners.Count];
            var way = corners[(i + 1) % corners.Count] - before;
            float bend = way.Length() < 0.05f ? 0f : MathF.Abs(Cross(corners[i] - before, way)) / way.Length();
            if (bend < 0.35f) corners.RemoveAt(i);
            else i++;
        }
        return corners;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private static Vector2? Meet(Side a, Side b)
    {
        float cross = Cross(a.Along, b.Along);
        if (MathF.Abs(cross) < 0.05f) return null;
        return a.On + a.Along * (Cross(b.On - a.On, b.Along) / cross);
    }
}
