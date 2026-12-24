using System.Numerics;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Geometry;

/// <summary>
/// What a LiDAR survey says stands at a place, from the standard classes of its points. In the order
/// that settles whose a cell is when two claim it.
/// </summary>
public enum TerrainMatter { Ground, Water, Road, Rail, Plants, Bridge, Building }

/// <param name="Column">Which tile it is of, counted from the west.</param>
/// <param name="Row">And from the south.</param>
/// <param name="Mesh">Where it goes in the whole, which stands on z = 0 round the origin.</param>
public sealed record TerrainPart(TerrainMatter Matter, int Column, int Row, Mesh Mesh);

/// <param name="Keys">The bow-ties that go in underneath, side by side and ready to print. Empty where there are none.</param>
public sealed record TerrainSet(IReadOnlyList<TerrainPart> Parts, IReadOnlyList<Mesh> Keys, int Columns, int Rows);

/// <summary>
/// Ground from a survey in more than one part: cut into tiles for a printer smaller than it, and with
/// water, roads, plants and buildings as parts of their own, to print each in its color.
///
/// All of it is taken from the grid of heights and none of it by cutting a solid. Two tiles have the
/// same points along their seam, and a road the same underside as the bed it lies in, so nothing has to
/// be closed afterwards; subtracting a town from its ground is thousands of faces lying in one another,
/// which is what tears a boolean. Only the pockets for the keys are cut, in the flat bottom.
/// </summary>
public static class TerrainParts
{
    /// <summary>How deep water, roads and the feet of buildings go into the ground: a few layers, for the color to cover.</summary>
    public const float Skin = 1.2f;

    /// <summary>The least base with parts let into it, with keys under it, and with both.</summary>
    public const float BaseToSeparate = 1.2f, BaseForKeys = 2f, BaseForBoth = 3f;

    /// <summary>A key's half length, and its half width at the ends and at the waist.</summary>
    private const float Reach = 9f, End = 5f, Waist = 2.5f;

    /// <summary>The least a tile may be to take keys from both sides.</summary>
    public const float LeastKeyedTile = 40f;

    public const int MostTiles = 60;

    public static TerrainMatter Of(byte c) => c switch
    {
        3 or 4 or 5 => TerrainMatter.Plants,
        6 => TerrainMatter.Building,
        9 => TerrainMatter.Water,
        10 => TerrainMatter.Rail,
        11 => TerrainMatter.Road,
        17 => TerrainMatter.Bridge,
        _ => TerrainMatter.Ground
    };

    /// <summary>Why these options cannot be made, or null when they can.</summary>
    public static string? Problem(int columns, int rows, TerrainOptions options)
    {
        var o = options.Sane();
        float least = o.Separate && o.Keys && o.Tile is not null ? BaseForBoth
            : o.Keys && o.Tile is not null ? BaseForKeys : o.Separate ? BaseToSeparate : 0;
        if (o.Base < least)
            return $"A base of at least {least:0.#} mm is needed for {(least == BaseForKeys ? "the keys" : least == BaseForBoth ? "keys and separate parts" : "separate parts")}.";
        if (o.Tile is not { } tile) return null;

        var (x, y) = Pitch(columns, rows, o);
        if (tile.Across < 5 * x || tile.Along < 5 * y || tile.Across < 10 || tile.Along < 10) return "The tiles are too small.";
        var (across, along) = (Cuts(columns, x, tile.Across), Cuts(rows, y, tile.Along));
        int tiles = (across.Length - 1) * (along.Length - 1);
        if (tiles > MostTiles) return $"That comes to {tiles} tiles, and {MostTiles} is the most.";

        float Least(int[] cuts, float pitch) => cuts.Zip(cuts.Skip(1), (a, b) => (b - a) * pitch).Min();
        if (o.Keys && tiles > 1 && MathF.Min(Least(across, x), Least(along, y)) < LeastKeyedTile)
            return $"Tiles joined by keys have to be {LeastKeyedTile:0} mm at least each way.";
        return null;
    }

    /// <summary>How many tiles it comes to, and how large the largest is.</summary>
    public static (int Columns, int Rows, float Across, float Along) Tiles(int columns, int rows, TerrainOptions options)
    {
        var o = options.Sane();
        var (x, y) = Pitch(columns, rows, o);
        var (across, along) = (Cuts(columns, x, o.Tile?.Across), Cuts(rows, y, o.Tile?.Along));
        float Most(int[] cuts, float pitch) => cuts.Zip(cuts.Skip(1), (a, b) => (b - a) * pitch).Max();
        return (across.Length - 1, along.Length - 1, Most(across, x), Most(along, y));
    }

    /// <summary>From one sample to the next, in mm. A crop is met exactly, though it is seldom a whole number of samples.</summary>
    private static (float X, float Y) Pitch(int columns, int rows, TerrainOptions o)
    {
        if (o.Crop is { } crop) return (crop.Across / (columns - 1), crop.Along / (rows - 1));
        float pitch = o.Width / (Math.Max(columns, rows) - 1);
        return (pitch, pitch);
    }

    /// <summary>The samples the tiles begin and end at: as few tiles as fit, and as even as they can be.</summary>
    private static int[] Cuts(int samples, float pitch, float? most)
    {
        int cells = samples - 1, tiles = 1;
        if (most is { } m)
            while (tiles < cells && MathF.Ceiling(cells / (float)tiles) * pitch > m + 1e-3f) tiles++;
        return Enumerable.Range(0, tiles + 1).Select(k => (int)Math.Round(k * (double)cells / tiles)).ToArray();
    }

    public static TerrainSet Build(HeightGrid grid, TerrainOptions options, CancellationToken token = default)
    {
        var o = options.Sane();
        if (Problem(grid.Columns, grid.Rows, o) is { } problem) throw new ArgumentException(problem);

        var land = new Land(grid, o);
        var (x, y) = Pitch(grid.Columns, grid.Rows, o);
        var (across, along) = (Cuts(grid.Columns, x, o.Tile?.Across), Cuts(grid.Rows, y, o.Tile?.Along));
        int wide = across.Length - 1, deep = along.Length - 1;

        // Under every part let into the ground there is ground left, over the pocket.
        bool keyed = o.Keys && wide * deep > 1;
        float pocket = MathF.Min(3f, o.Base - (land.Separate ? land.Depth + 0.6f : 0.8f));
        var parts = new List<TerrainPart>();
        var keys = new List<Mesh>();

        for (int r = 0; r < deep; r++)
            for (int c = 0; c < wide; c++)
            {
                token.ThrowIfCancellationRequested();
                var (i0, i1, j0, j1) = (across[c], across[c + 1], along[r], along[r + 1]);
                var ground = land.Ground(i0, i1, j0, j1);

                if (keyed)
                {
                    var cutters = new List<Mesh>();
                    void Seam(bool upright, int at, int from, int to, bool makes)
                    {
                        Vector2 a = upright ? land.At(at, from) : land.At(from, at), b = upright ? land.At(at, to) : land.At(to, at);
                        int count = Math.Max(1, (int)MathF.Round(Vector2.Distance(a, b) / 70f));
                        for (int k = 0; k < count; k++)
                        {
                            var middle = Vector2.Lerp(a, b, (k + 0.5f) / count);
                            cutters.Add(BowTie(middle, along: !upright, o.KeyClearance, -1f, pocket));
                            // Each seam is met from both its sides, and has one lot of keys.
                            if (makes) keys.Add(BowTie(new Vector2(keys.Count % 8 * 14f, keys.Count / 8 * 22f), along: true, 0, 0, pocket - 0.2f));
                        }
                    }

                    if (c > 0) Seam(true, i0, j0, j1, false);
                    if (c < wide - 1) Seam(true, i1, j0, j1, true);
                    if (r > 0) Seam(false, j0, i0, i1, false);
                    if (r < deep - 1) Seam(false, j1, i0, i1, true);

                    ground = ManifoldCsg.SubtractAll(ground, cutters, token) is { TriangleCount: > 0 } cut && cut.CheckHealth().IsWatertight
                        ? cut : throw new InvalidOperationException("The places for the keys could not be cut into a tile. Try it without keys.");
                }

                parts.Add(new(TerrainMatter.Ground, c, r, ground));
                if (land.Separate)
                    foreach (var matter in Enum.GetValues<TerrainMatter>().Skip(1))
                        if (land.Inlay(matter, i0, i1, j0, j1) is { TriangleCount: > 0 } inlay) parts.Add(new(matter, c, r, inlay));
            }

        return new(parts, keys, wide, deep);
    }

    /// <summary>A bow-tie standing up from one height to another, lying across a seam that runs along X, or along Y.</summary>
    private static Mesh BowTie(Vector2 middle, bool along, float grown, float low, float high)
    {
        float l = Reach + grown, e = End + 1.1f * grown, w = Waist + 1.1f * grown;
        Vector2[] outline = [new(-l, -e), new(0, -w), new(l, -e), new(l, e), new(0, w), new(-l, e)];
        // A quarter turn, not a mirror, so that it stays the right way round.
        if (along) outline = outline.Select(p => new Vector2(-p.Y, p.X)).ToArray();

        var positions = outline.Select(p => new Vector3(p + middle, low)).Concat(outline.Select(p => new Vector3(p + middle, high))).ToList();
        int[] top = [0, 1, 4, 0, 4, 5, 1, 2, 3, 1, 3, 4];
        var indices = new List<int>();
        for (int k = 0; k < top.Length; k += 3)
        {
            indices.AddRange([top[k] + 6, top[k + 1] + 6, top[k + 2] + 6]);
            indices.AddRange([top[k], top[k + 2], top[k + 1]]);
        }

        for (int k = 0; k < 6; k++)
        {
            int n = (k + 1) % 6;
            indices.AddRange([k, n, n + 6, k, n + 6, k + 6]);
        }

        return new Mesh(positions, indices);
    }

    /// <summary>The grid in millimetres, with whose each of its cells is.</summary>
    private sealed class Land
    {
        private readonly int w, h;
        private readonly float pitchX, pitchY;

        /// <summary>Each sample's surface, and the bed under whatever is let into the ground there.</summary>
        private readonly float[] top, bed;
        private readonly TerrainMatter[] cells;

        public bool Separate { get; }
        public float Depth { get; }

        public Land(HeightGrid grid, TerrainOptions o)
        {
            (w, h) = (grid.Columns, grid.Rows);
            (pitchX, pitchY) = Pitch(w, h, o);
            float scale = (float)(MathF.Max(pitchX, pitchY) / grid.Cell) * o.Exaggeration;
            Separate = o.Separate && grid.Matter is not null && grid.Under is not null;
            Depth = MathF.Min(Skin, 0.4f * o.Base);

            float lowest = grid.Heights.Min();
            if (Separate) lowest = MathF.Min(lowest, grid.Under!.Min());
            top = grid.Heights.Select(z => o.Base + (z - lowest) * scale).ToArray();
            bed = Separate ? top.Select((z, k) => MathF.Min(z, o.Base + (grid.Under![k] - lowest) * scale) - Depth).ToArray() : top;
            cells = new TerrainMatter[(w - 1) * (h - 1)];
            if (Separate) Settle(grid.Matter!);
        }

        public Vector2 At(int i, int j) => new((i - (w - 1) / 2f) * pitchX, (j - (h - 1) / 2f) * pitchY);

        private TerrainMatter Cell(int i, int j) => cells[j * (w - 1) + i];

        /// <summary>
        /// Whose each cell is. One corner on a roof makes it the building's, so that the wall below the
        /// eaves is too; what lies flat has to have half of it, or a road would grow by its verges.
        ///
        /// Then no two cells of a kind may touch at a corner alone, nor two of the ground: the four walls
        /// that meet there would share one edge, which is no solid. One of the four gives way to a kind
        /// further down the list, never back, so it comes to an end.
        /// </summary>
        private void Settle(TerrainMatter[] matter)
        {
            int W = w - 1, H = h - 1;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    TerrainMatter[] corners = [matter[j * w + i], matter[j * w + i + 1], matter[(j + 1) * w + i], matter[(j + 1) * w + i + 1]];
                    var most = corners.Max();
                    cells[j * W + i] = most >= TerrainMatter.Plants ? most
                        : corners.Where(m => m != TerrainMatter.Ground).GroupBy(m => m).Where(g => g.Count() >= 2)
                            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                }

            // A cell of road by itself is a stray point.
            var was = (TerrainMatter[])cells.Clone();
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    var m = was[j * W + i];
                    if (m is TerrainMatter.Ground or >= TerrainMatter.Plants) continue;
                    bool Same(int a, int b) => a >= 0 && b >= 0 && a < W && b < H && was[b * W + a] == m;
                    if (!Same(i - 1, j) && !Same(i + 1, j) && !Same(i, j - 1) && !Same(i, j + 1)) cells[j * W + i] = TerrainMatter.Ground;
                }

            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int j = 0; j + 1 < H; j++)
                    for (int i = 0; i + 1 < W; i++)
                    {
                        int a = j * W + i, b = a + 1, c = a + W, d = c + 1;
                        changed |= Part(a, d, b, c) || Part(b, c, a, d);
                    }
            }

            bool Part(int one, int other, int beside, int across)
            {
                if (cells[one] != cells[other] || cells[beside] == cells[one] || cells[across] == cells[one]) return false;
                if (cells[one] > cells[beside]) cells[beside] = cells[one];
                else cells[one] = cells[beside];
                return true;
            }
        }

        /// <summary>One tile's ground, down to the plate, with a bed for everything that is let into it.</summary>
        public Mesh Ground(int i0, int i1, int j0, int j1)
        {
            var build = new Builder(this);
            bool Let(int i, int j) => Cell(i, j) != TerrainMatter.Ground;

            for (int j = j0; j < j1; j++)
                for (int i = i0; i < i1; i++)
                {
                    bool let = Let(i, j);
                    build.Quad(i, j, let ? Level.Bed : Level.Top, up: true);

                    // The bank between the ground and a bed, seen from the bed.
                    if (i + 1 < i1 && Let(i + 1, j) != let) build.Wall((i + 1, j), (i + 1, j + 1), Level.Bed, Level.Top, flip: let);
                    if (j + 1 < j1 && Let(i, j + 1) != let) build.Wall((i + 1, j + 1), (i, j + 1), Level.Bed, Level.Top, flip: let);
                }

            // The sides, anticlockwise from above. Where a bed begins at the edge, the ground beside it has
            // a corner at the bed's height too, for the bank to be joined to.
            var rim = new List<((int, int) Node, bool Let)>();
            for (int i = i0; i < i1; i++) rim.Add(((i, j0), Let(i, j0)));
            for (int j = j0; j < j1; j++) rim.Add(((i1, j), Let(i1 - 1, j)));
            for (int i = i1; i > i0; i--) rim.Add(((i, j1), Let(i - 1, j1 - 1)));
            for (int j = j1; j > j0; j--) rim.Add(((i0, j), Let(i0, j - 1)));

            for (int e = 0; e < rim.Count; e++)
            {
                var (from, let) = rim[e];
                var (to, next) = rim[(e + 1) % rim.Count];
                bool before = rim[(e + rim.Count - 1) % rim.Count].Let;
                if (let) build.Wall(from, to, Level.Plate, Level.Bed);
                else build.Side(from, to, before, next);
                build.Under(from, to, (i0 + i1) / 2f, (j0 + j1) / 2f);
            }

            return build.Made();
        }

        /// <summary>All there is of one kind in a tile, lying in its bed.</summary>
        public Mesh Inlay(TerrainMatter matter, int i0, int i1, int j0, int j1)
        {
            var build = new Builder(this);
            bool Its(int i, int j) => i >= i0 && j >= j0 && i < i1 && j < j1 && Cell(i, j) == matter;

            for (int j = j0; j < j1; j++)
                for (int i = i0; i < i1; i++)
                {
                    if (!Its(i, j)) continue;
                    build.Quad(i, j, Level.Top, up: true);
                    build.Quad(i, j, Level.Bed, up: false);
                    if (!Its(i, j - 1)) build.Wall((i, j), (i + 1, j), Level.Bed, Level.Top);
                    if (!Its(i + 1, j)) build.Wall((i + 1, j), (i + 1, j + 1), Level.Bed, Level.Top);
                    if (!Its(i, j + 1)) build.Wall((i + 1, j + 1), (i, j + 1), Level.Bed, Level.Top);
                    if (!Its(i - 1, j)) build.Wall((i, j + 1), (i, j), Level.Bed, Level.Top);
                }

            return build.Made();
        }

        private enum Level { Plate, Bed, Top }

        /// <summary>Triangles between samples at one of three heights, each point made once.</summary>
        private sealed class Builder(Land land)
        {
            private readonly Dictionary<(int, Level), int> made = [];
            private readonly List<Vector3> positions = [];
            private readonly List<int> indices = [];
            private int middle = -1;

            private float Height(int k, Level level) => level switch { Level.Plate => 0f, Level.Bed => land.bed[k], _ => land.top[k] };

            private int Point((int I, int J) node, Level level)
            {
                int k = node.J * land.w + node.I;
                if (made.TryGetValue((k, level), out int known)) return known;
                positions.Add(new Vector3(land.At(node.I, node.J), Height(k, level)));
                return made[(k, level)] = positions.Count - 1;
            }

            private void Triangle(int a, int b, int c) => indices.AddRange([a, b, c]);

            public void Quad(int i, int j, Level level, bool up)
            {
                int a = Point((i, j), level), b = Point((i + 1, j), level), c = Point((i + 1, j + 1), level), d = Point((i, j + 1), level);
                // Along the shorter climb, as the whole tile is, and the same for a bed and what lies in it.
                (int, int, int) one = (a, b, c), two = (a, c, d);
                if (MathF.Abs(positions[a].Z - positions[c].Z) > MathF.Abs(positions[b].Z - positions[d].Z)) (one, two) = ((a, b, d), (b, c, d));
                foreach (var (p, q, r) in new[] { one, two })
                    if (up) Triangle(p, q, r);
                    else Triangle(p, r, q);
            }

            /// <summary>Seen from the right of the way from one to the other.</summary>
            public void Wall((int, int) from, (int, int) to, Level low, Level high, bool flip = false)
            {
                if (flip) (from, to) = (to, from);
                int a = Point(from, low), b = Point(to, low), c = Point(to, high), d = Point(from, high);
                Triangle(a, b, c);
                Triangle(a, c, d);
            }

            public void Side((int, int) from, (int, int) to, bool stepBefore, bool stepAfter)
            {
                if (!stepBefore && !stepAfter)
                {
                    Wall(from, to, Level.Plate, Level.Top);
                    return;
                }

                if (stepBefore && stepAfter)
                {
                    Wall(from, to, Level.Plate, Level.Bed);
                    Wall(from, to, Level.Bed, Level.Top);
                    return;
                }

                int a = Point(from, Level.Plate), b = Point(to, Level.Plate), c = Point(to, Level.Top), d = Point(from, Level.Top);
                if (stepAfter)
                {
                    int step = Point(to, Level.Bed);
                    Triangle(a, b, step);
                    Triangle(a, step, d);
                    Triangle(step, c, d);
                }
                else
                {
                    int step = Point(from, Level.Bed);
                    Triangle(a, b, step);
                    Triangle(b, c, step);
                    Triangle(step, c, d);
                }
            }

            public void Under((int, int) from, (int, int) to, float i, float j)
            {
                if (middle < 0)
                {
                    middle = positions.Count;
                    positions.Add(new Vector3((i - (land.w - 1) / 2f) * land.pitchX, (j - (land.h - 1) / 2f) * land.pitchY, 0));
                }

                Triangle(middle, Point(to, Level.Plate), Point(from, Level.Plate));
            }

            public Mesh Made() => new(positions, indices);
        }
    }
}
