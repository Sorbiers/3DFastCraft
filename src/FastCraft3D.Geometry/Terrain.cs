using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>Which of a LiDAR survey's points the terrain is made from.</summary>
public enum TerrainSurface
{
    /// <summary>Every point but noise: roofs and treetops as well as the ground.</summary>
    Everything,
    /// <summary>Ground, water, buildings and bridges: the trees taken away.</summary>
    GroundAndBuildings,
    /// <summary>The bare ground and water alone.</summary>
    GroundOnly
}

/// <summary>One point of a survey, in the survey's own units, with its ASPRS class.</summary>
public readonly record struct TerrainPoint(double X, double Y, double Z, byte Class);

/// <summary>
/// The ground a survey covers, and how many metres each of its units is across. A survey in
/// degrees of longitude and latitude has heights in metres; read as metres throughout, a few
/// hundred metres of ground came out a fraction of a millimetre wide under a hill kilometres high.
/// </summary>
public sealed record TerrainBounds(double MinX, double MinY, double MaxX, double MaxY, double MetresPerX = 1, double MetresPerY = 1)
{
    public double Across => (MaxX - MinX) * MetresPerX;
    public double Along => (MaxY - MinY) * MetresPerY;
}

public sealed record TerrainOptions
{
    public const float MinWidth = 10f, MaxWidth = 1000f;
    public const int MinDetail = 20, MaxDetail = 800;
    public const float MinBase = 0.4f, MaxBase = 50f;
    public const float MinExaggeration = 0.1f, MaxExaggeration = 20f;

    /// <summary>The longer side, in mm.</summary>
    public float Width { get; init; } = 150f;

    /// <summary>Samples along the longer side.</summary>
    public int Detail { get; init; } = 250;

    /// <summary>Solid under the lowest point, in mm.</summary>
    public float Base { get; init; } = 3f;

    /// <summary>Heights scaled this much more than the ground across, which at model sizes is usually flat.</summary>
    public float Exaggeration { get; init; } = 1f;

    public TerrainSurface Surface { get; init; } = TerrainSurface.Everything;

    public static TerrainOptions Default => new();

    public TerrainOptions Sane() => this with
    {
        Width = float.IsFinite(Width) ? Math.Clamp(Width, MinWidth, MaxWidth) : 150f,
        Detail = Math.Clamp(Detail, MinDetail, MaxDetail),
        Base = float.IsFinite(Base) ? Math.Clamp(Base, MinBase, MaxBase) : 3f,
        Exaggeration = float.IsFinite(Exaggeration) ? Math.Clamp(Exaggeration, MinExaggeration, MaxExaggeration) : 1f
    };
}

/// <summary>
/// Heights on a square grid, in metres, row 0 the southern edge. Every cell has one: the cells no
/// point fell in are filled from their neighbours.
/// </summary>
public sealed record HeightGrid(int Columns, int Rows, double Cell, float[] Heights)
{
    public float At(int i, int j) => Heights[j * Columns + i];
}

/// <summary>
/// Ground from a LiDAR survey, made a solid to print: the heights on a grid, a flat bottom and
/// walls down to it.
///
/// A grid rather than the points themselves, because a survey seen from above has one height at
/// each place, and a grid is closed by construction however ragged the points are. A hull of the
/// points was the first thought and loses every valley; meshing the points directly is a surface
/// reconstruction, for a scan taken from all round, not from the air.
/// </summary>
public static class Terrain
{
    /// <summary>Low and high noise: birds, haze and multipath, never wanted.</summary>
    public static bool IsNoise(byte c) => c is 7 or 18;

    public static bool IsGround(byte c) => c is 2 or 9;

    public static bool IsBuilding(byte c) => c is 6 or 17;

    public static bool Keeps(byte c, TerrainSurface surface) => !IsNoise(c) && surface switch
    {
        TerrainSurface.GroundOnly => IsGround(c),
        TerrainSurface.GroundAndBuildings => IsGround(c) || IsBuilding(c),
        _ => true
    };

    /// <summary>Columns and rows a survey this shape comes to.</summary>
    public static (int Columns, int Rows, double Cell) Shape(TerrainBounds bounds, TerrainOptions options)
    {
        var o = options.Sane();
        double longer = Math.Max(Math.Max(bounds.Across, bounds.Along), 1e-6);
        double cell = longer / (o.Detail - 1);
        int columns = Math.Max(2, (int)Math.Round(bounds.Across / cell) + 1);
        int rows = Math.Max(2, (int)Math.Round(bounds.Along / cell) + 1);
        return (columns, rows, cell);
    }

    /// <summary>Triangles a grid this size makes: the top, the walls and the bottom.</summary>
    public static long Triangles(int columns, int rows) =>
        2L * (columns - 1) * (rows - 1) + 2L * 2 * ((columns - 1) + (rows - 1)) + 2L * ((columns - 1) + (rows - 1));

    /// <summary>
    /// The points binned to a grid, the highest in each cell - the roof rather than the wall under
    /// its eaves - and the empty cells filled. Null when no point is of the kind asked for.
    /// </summary>
    public static HeightGrid? Grid(IEnumerable<TerrainPoint> points, TerrainBounds bounds, TerrainOptions options, CancellationToken token = default)
    {
        var o = options.Sane();
        var (columns, rows, cell) = Shape(bounds, o);

        var heights = new float[columns * rows];
        Array.Fill(heights, float.NaN);
        int seen = 0;

        foreach (var p in points)
        {
            if (!Keeps(p.Class, o.Surface)) continue;
            if ((++seen & 0xFFFFF) == 0) token.ThrowIfCancellationRequested();

            int i = Math.Clamp((int)Math.Round((p.X - bounds.MinX) * bounds.MetresPerX / cell), 0, columns - 1);
            int j = Math.Clamp((int)Math.Round((p.Y - bounds.MinY) * bounds.MetresPerY / cell), 0, rows - 1);
            int k = j * columns + i;
            float z = (float)p.Z;
            if (float.IsNaN(heights[k]) || z > heights[k]) heights[k] = z;
        }

        if (seen == 0) return null;

        Fill(heights, columns, rows);
        return new HeightGrid(columns, rows, cell, heights);
    }

    /// <summary>
    /// Fills the empty cells ring by ring from the edge of what is known, each from the average of
    /// its known neighbours. A gap under a ground-only survey's houses or over a lake with no
    /// returns becomes a smooth patch level with its shore, in one pass over the grid.
    /// </summary>
    private static void Fill(float[] heights, int columns, int rows)
    {
        var queued = new bool[heights.Length];
        var ring = new List<int>();

        for (int k = 0; k < heights.Length; k++)
            if (float.IsNaN(heights[k]) && Touches(k, known: true)) { ring.Add(k); queued[k] = true; }

        var values = new List<float>();
        while (ring.Count > 0)
        {
            values.Clear();
            foreach (int k in ring)
            {
                float sum = 0f;
                int n = 0;
                Around(k, m =>
                {
                    if (!float.IsNaN(heights[m])) { sum += heights[m]; n++; }
                });
                values.Add(n > 0 ? sum / n : 0f);
            }

            for (int r = 0; r < ring.Count; r++) heights[ring[r]] = values[r];

            var next = new List<int>();
            foreach (int k in ring)
                Around(k, m =>
                {
                    if (!queued[m] && float.IsNaN(heights[m])) { queued[m] = true; next.Add(m); }
                });
            ring = next;
        }

        bool Touches(int k, bool known)
        {
            bool found = false;
            Around(k, m => found |= float.IsNaN(heights[m]) != known);
            return found;
        }

        void Around(int k, Action<int> visit)
        {
            int i = k % columns, j = k / columns;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int a = i + di, b = j + dj;
                    if (a >= 0 && a < columns && b >= 0 && b < rows) visit(b * columns + a);
                }
        }
    }

    /// <summary>
    /// The solid: the grid scaled so its longer side is <see cref="TerrainOptions.Width"/>, its
    /// lowest point <see cref="TerrainOptions.Base"/> above a flat bottom at z = 0, centred on
    /// the origin, north along +Y. Closed by construction: the walls and the bottom share the top's
    /// edge vertices by index.
    /// </summary>
    public static Mesh Build(HeightGrid grid, TerrainOptions options)
    {
        var o = options.Sane();
        int w = grid.Columns, h = grid.Rows;
        double longer = Math.Max(w, h) - 1;
        float scale = (float)(o.Width / (longer * grid.Cell));   // mm for each metre
        float pitch = (float)(grid.Cell * scale);
        float lowest = grid.Heights.Min();

        float x0 = -(w - 1) * pitch / 2f, y0 = -(h - 1) * pitch / 2f;
        var positions = new List<Vector3>(w * h + 2 * (w + h) + 1);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
                positions.Add(new Vector3(x0 + i * pitch, y0 + j * pitch, o.Base + (grid.At(i, j) - lowest) * scale * o.Exaggeration));

        var indices = new List<int>(3 * (int)Math.Min(Triangles(w, h), int.MaxValue / 3));
        int Top(int i, int j) => j * w + i;

        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        for (int j = 0; j + 1 < h; j++)
            for (int i = 0; i + 1 < w; i++)
            {
                // Split along the diagonal that is the shorter climb, so a ridge running corner to
                // corner of a cell stays a ridge rather than a row of notches.
                int a = Top(i, j), b = Top(i + 1, j), c = Top(i + 1, j + 1), d = Top(i, j + 1);
                if (MathF.Abs(positions[a].Z - positions[c].Z) <= MathF.Abs(positions[b].Z - positions[d].Z))
                {
                    Triangle(a, b, c);
                    Triangle(a, c, d);
                }
                else
                {
                    Triangle(a, b, d);
                    Triangle(b, c, d);
                }
            }

        // The edge of the top, anticlockwise from above, each with a vertex on the bottom under it.
        var edge = new List<int>(2 * (w + h));
        for (int i = 0; i < w - 1; i++) edge.Add(Top(i, 0));
        for (int j = 0; j < h - 1; j++) edge.Add(Top(w - 1, j));
        for (int i = w - 1; i > 0; i--) edge.Add(Top(i, h - 1));
        for (int j = h - 1; j > 0; j--) edge.Add(Top(0, j));

        int bottom = positions.Count;
        foreach (int k in edge) positions.Add(positions[k] with { Z = 0f });
        int centre = positions.Count;
        positions.Add(Vector3.Zero);

        // A fan from the middle: the bottom is flat and convex, and a grid of it would double the
        // triangles for nothing.
        for (int e = 0; e < edge.Count; e++)
        {
            int f = (e + 1) % edge.Count;
            Triangle(edge[e], bottom + e, bottom + f);
            Triangle(edge[e], bottom + f, edge[f]);
            Triangle(centre, bottom + f, bottom + e);
        }

        return new Mesh(positions, indices);
    }
}
