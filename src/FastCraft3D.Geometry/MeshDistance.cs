using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>
/// The shortest way from one surface to another.
///
/// Between the surfaces and not the boxes round them: two round parts side by side on the diagonal
/// have boxes that overlap while the parts are millimetres apart, and a pin in its hole has its box
/// wholly inside the other's.
/// </summary>
public static class MeshDistance
{
    /// <param name="Distance">Nought where the surfaces touch or cross.</param>
    /// <param name="OnA">The point of the first surface nearest the second.</param>
    /// <param name="OnB">The point of the second surface nearest the first.</param>
    public readonly record struct Nearest(float Distance, Vector3 OnA, Vector3 OnB);

    /// <summary>
    /// The nearest points of two surfaces, or null when either has no triangles. It knows nothing of
    /// insides: a ball loose in a hollow one is as far away as the gap between them.
    /// </summary>
    public static Nearest? Between(Mesh a, Mesh b) => Between(new Surface(a), new Surface(b));

    /// <summary>
    /// A mesh got ready to be measured from, for one measured against many: sorting a wall of a
    /// hundred thousand triangles takes far longer than asking how near each of its windows is.
    /// </summary>
    public sealed class Surface(Mesh mesh)
    {
        private readonly Lazy<Tree> tree = new(() => new Tree(mesh));

        internal bool IsEmpty => mesh.TriangleCount == 0;
        internal object Sorted => tree.Value;
    }

    /// <inheritdoc cref="Between(Mesh, Mesh)"/>
    public static Nearest? Between(Surface a, Surface b)
    {
        if (a.IsEmpty || b.IsEmpty) return null;

        var treeA = (Tree)a.Sorted;
        var treeB = (Tree)b.Sorted;

        float best = float.MaxValue;
        Vector3 onA = default, onB = default;

        var open = new Stack<(int A, int B, float Apart)>();
        open.Push((0, 0, 0f));

        while (open.Count > 0 && best > 0f)
        {
            var (i, j, apart) = open.Pop();
            if (apart >= best) continue;

            var nodeA = treeA.Nodes[i];
            var nodeB = treeB.Nodes[j];

            if (nodeA.IsLeaf && nodeB.IsLeaf)
            {
                for (int s = nodeA.Start; s < nodeA.Start + nodeA.Count; s++)
                    for (int t = nodeB.Start; t < nodeB.Start + nodeB.Count; t++)
                    {
                        float d = Triangles(treeA.Corners(s), treeB.Corners(t), out var p, out var q);
                        if (d >= best) continue;
                        (best, onA, onB) = (d, p, q);
                    }
                continue;
            }

            // The larger of the two is opened, so that both come down to small boxes together.
            bool openA = !nodeA.IsLeaf && (nodeB.IsLeaf || nodeA.Extent >= nodeB.Extent);
            var (first, second) = openA
                ? ((A: nodeA.Left, B: j), (A: nodeA.Right, B: j))
                : ((A: i, B: nodeB.Left), (A: i, B: nodeB.Right));

            float toFirst = Apart(treeA.Nodes[first.A], treeB.Nodes[first.B]);
            float toSecond = Apart(treeA.Nodes[second.A], treeB.Nodes[second.B]);

            // The nearer is looked at first: a short distance found early rules out most of the rest.
            if (toFirst < toSecond) (first, second, toFirst, toSecond) = (second, first, toSecond, toFirst);
            if (toFirst < best) open.Push((first.A, first.B, toFirst));
            if (toSecond < best) open.Push((second.A, second.B, toSecond));
        }

        return new Nearest(MathF.Sqrt(best), onA, onB);
    }

    /// <summary>Squared, as all the distances in here are until the last.</summary>
    private static float Apart(in Node a, in Node b) =>
        Vector3.Max(Vector3.Max(a.Min - b.Max, b.Min - a.Max), Vector3.Zero).LengthSquared();

    /// <summary>
    /// A point in double precision, for everything between two triangles. A part cut out of round ones
    /// has triangles some thousandths of a millimetre across, and in single precision what is left of
    /// such a one's area after the rounding is mostly the rounding: an edge a millimetre off was found to
    /// go through it, and the two leaves of every hinge were said to touch.
    /// </summary>
    private readonly record struct Point(double X, double Y, double Z)
    {
        public static implicit operator Point(Vector3 v) => new(v.X, v.Y, v.Z);
        public static explicit operator Vector3(Point p) => new((float)p.X, (float)p.Y, (float)p.Z);
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point operator *(Point a, double by) => new(a.X * by, a.Y * by, a.Z * by);
        public static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Point Cross(Point a, Point b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double LengthSquared() => Dot(this, this);
    }

    private readonly record struct Corner3(Point A, Point B, Point C)
    {
        public Point this[int i] => i switch { 0 => A, 1 => B, _ => C };
    }

    /// <summary>
    /// Two triangles that do not cross are nearest either edge to edge or corner to face, so those
    /// fifteen are all there is to try; crossing ones have an edge of one through the other.
    /// </summary>
    private static float Triangles(in Corner3 s, in Corner3 t, out Vector3 onS, out Vector3 onT)
    {
        double best = double.MaxValue;
        Point nearS = default, nearT = default;

        for (int i = 0; i < 3; i++)
        {
            if (Crossing(s[i], s[(i + 1) % 3], t) is { } through) { onS = onT = (Vector3)through; return 0f; }
            if (Crossing(t[i], t[(i + 1) % 3], s) is { } back) { onS = onT = (Vector3)back; return 0f; }
        }

        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                Segments(s[i], s[(i + 1) % 3], t[j], t[(j + 1) % 3], out var p, out var q);
                double d = (p - q).LengthSquared();
                if (d < best) (best, nearS, nearT) = (d, p, q);
            }

            var onFace = OnTriangle(s[i], t);
            double down = (s[i] - onFace).LengthSquared();
            if (down < best) (best, nearS, nearT) = (down, s[i], onFace);

            onFace = OnTriangle(t[i], s);
            down = (t[i] - onFace).LengthSquared();
            if (down < best) (best, nearS, nearT) = (down, onFace, t[i]);
        }

        (onS, onT) = ((Vector3)nearS, (Vector3)nearT);
        return (float)best;
    }

    /// <summary>Where a segment goes through a triangle; one lying in its plane is left to the edges.</summary>
    private static Point? Crossing(Point from, Point to, in Corner3 t)
    {
        var way = to - from;
        var ab = t.B - t.A;
        var ac = t.C - t.A;
        var p = Point.Cross(way, ac);
        double det = Point.Dot(ab, p);

        // Against what it could be at most, and not as a number by itself: a sliver's is small however it
        // is crossed.
        double most = way.LengthSquared() * Point.Cross(ab, ac).LengthSquared();
        if (det * det <= 1e-18 * most) return null;

        double inv = 1 / det;
        var s = from - t.A;
        double u = Point.Dot(s, p) * inv;
        if (u < 0 || u > 1) return null;

        var q = Point.Cross(s, ab);
        double v = Point.Dot(way, q) * inv;
        if (v < 0 || u + v > 1) return null;

        double along = Point.Dot(ac, q) * inv;
        return along is >= 0 and <= 1 ? from + way * along : null;
    }

    /// <summary>The nearest points of two segments; either may be of no length.</summary>
    private static void Segments(Point p1, Point q1, Point p2, Point q2, out Point on1, out Point on2)
    {
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        var r = p1 - p2;
        double a = d1.LengthSquared(), e = d2.LengthSquared(), f = Point.Dot(d2, r);
        double s, t;

        if (a < 1e-12)
        {
            s = 0;
            t = e < 1e-12 ? 0 : Math.Clamp(f / e, 0, 1);
        }
        else
        {
            double c = Point.Dot(d1, r);
            if (e < 1e-12)
            {
                t = 0;
                s = Math.Clamp(-c / a, 0, 1);
            }
            else
            {
                double b = Point.Dot(d1, d2);
                double denominator = a * e - b * b;
                s = denominator > 1e-12 ? Math.Clamp((b * f - c * e) / denominator, 0, 1) : 0;
                t = (b * s + f) / e;

                if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
                else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
            }
        }

        on1 = p1 + d1 * s;
        on2 = p2 + d2 * t;
    }

    private static Point OnTriangle(Point p, in Corner3 t)
    {
        var ab = t.B - t.A;
        var ac = t.C - t.A;
        var ap = p - t.A;
        double d1 = Point.Dot(ab, ap), d2 = Point.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return t.A;

        var bp = p - t.B;
        double d3 = Point.Dot(ab, bp), d4 = Point.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return t.B;

        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0 && d1 - d3 > 0) return t.A + ab * (d1 / (d1 - d3));

        var cp = p - t.C;
        double d5 = Point.Dot(ab, cp), d6 = Point.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return t.C;

        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0 && d2 - d6 > 0) return t.A + ac * (d2 / (d2 - d6));

        double va = d3 * d6 - d5 * d4;
        double bc = d4 - d3, cb = d5 - d6;
        if (va <= 0 && bc >= 0 && cb >= 0 && bc + cb > 0) return t.B + (t.C - t.B) * (bc / (bc + cb));

        // A sliver has no inside to be over; its edges are measured by the caller in any case.
        double sum = va + vb + vc;
        return sum > 0 ? t.A + ab * (vb / sum) + ac * (vc / sum) : t.A;
    }

    private readonly record struct Node(Vector3 Min, Vector3 Max, int Left, int Right, int Start, int Count)
    {
        public bool IsLeaf => Count > 0;
        public float Extent => (Max - Min).LengthSquared();
    }

    /// <summary>The triangles sorted into boxes within boxes, halved at the middle one each time.</summary>
    private sealed class Tree
    {
        private const int LeafSize = 4;

        private readonly Mesh mesh;
        private readonly int[] order;
        private readonly Vector3[] middles;

        public List<Node> Nodes { get; } = [];

        public Tree(Mesh mesh)
        {
            this.mesh = mesh;
            order = Enumerable.Range(0, mesh.TriangleCount).ToArray();
            middles = new Vector3[mesh.TriangleCount];
            for (int i = 0; i < middles.Length; i++)
            {
                var c = Of(i);
                middles[i] = (Vector3)((c.A + c.B + c.C) * (1 / 3.0));
            }
            Build(0, order.Length);
        }

        public Corner3 Corners(int place) => Of(order[place]);

        private Corner3 Of(int triangle) => new(
            mesh.Positions[mesh.Indices[triangle * 3]],
            mesh.Positions[mesh.Indices[triangle * 3 + 1]],
            mesh.Positions[mesh.Indices[triangle * 3 + 2]]);

        private int Build(int start, int count)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var low = min;
            var high = max;
            for (int i = start; i < start + count; i++)
            {
                var c = Corners(i);
                foreach (var corner in (ReadOnlySpan<Vector3>)[(Vector3)c.A, (Vector3)c.B, (Vector3)c.C])
                {
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
                low = Vector3.Min(low, middles[order[i]]);
                high = Vector3.Max(high, middles[order[i]]);
            }

            int at = Nodes.Count;
            Nodes.Add(new Node(min, max, -1, -1, start, count));
            if (count <= LeafSize) return at;

            var spread = high - low;
            int axis = spread.X >= spread.Y && spread.X >= spread.Z ? 0 : spread.Y >= spread.Z ? 1 : 2;
            var keys = new float[count];
            for (int i = 0; i < count; i++) keys[i] = middles[order[start + i]][axis];
            keys.AsSpan().Sort(order.AsSpan(start, count));

            int half = count / 2;
            int left = Build(start, half);
            int right = Build(start + half, count - half);
            Nodes[at] = new Node(min, max, left, right, 0, 0);
            return at;
        }
    }
}
