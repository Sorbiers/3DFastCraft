using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;

namespace FastCraft3D.Geometry;

/// <summary>
/// How far something can slide along one axis before its actual surface meets another's.
///
/// The same job as <see cref="CollisionSweep"/> and the same answer for boxes, but measured
/// against the triangles rather than the bounding box. A box stops a sphere short of a cone by
/// the width of the gap between the cone's base and its side - which is exactly the gap you were
/// trying to close. Anything rotated is worse, because a rotated box is a great deal bigger than
/// the shape inside it.
///
/// Sliding along one axis is the easy case of this, and worth taking advantage of. Looked at
/// down the axis of travel, the question is only: where do the two shapes cover the same ground,
/// and how far apart are they there? So both are flattened onto the plane across the axis, and
/// wherever a triangle of one covers the same ground as a triangle of the other, the distance
/// between them over that shared ground is a limit on the travel. The smallest such limit wins.
///
/// Over any one pair of triangles that distance is a plane function, so its smallest value sits
/// at a corner of the shared ground: a corner of one triangle inside the other, or a crossing of
/// their edges. That makes it a handful of exact point evaluations per pair rather than a search,
/// and no tolerance to tune.
/// </summary>
public static class MeshSweep
{
    /// <summary>
    /// A hair of clearance at the contact, so two parts meet rather than share a face. The same
    /// figure the box sweep uses, and for the same reason: coplanar faces are a nuisance for
    /// every boolean that might follow.
    /// </summary>
    public const float ClearanceMm = CollisionSweep.ClearanceMm;

    /// <summary>
    /// Past this many triangles that could meet, the boxes are used instead: a stall at the start of every
    /// drag is worse than stopping early. Only for what no part made here comes near.
    ///
    /// It was 40,000, and one part with a bark or a stone texture is more than that. To a box a slot is
    /// solid, so a textured bar stopped in front of the slot it was made for, with nothing to say why.
    /// </summary>
    public const int TriangleBudget = 4_000_000;

    /// <summary>Below this a triangle is edge-on to the sweep and has no area to stand on.</summary>
    private const float FlatEpsilon = 1e-9f;

    /// <summary>Corners are counted as inside, so shapes that already touch are seen to touch.</summary>
    private const float InsideEpsilon = 1e-6f;

    /// <summary>
    /// The largest part of <paramref name="travel"/> that can be made along
    /// <paramref name="axis"/> without <paramref name="moving"/> running into
    /// <paramref name="obstacles"/>. All meshes are in the same space.
    ///
    /// Returns the full travel when nothing is in the way, and never more than was asked for or
    /// a value of the opposite sign - a blocked drag stops, it does not reverse.
    /// </summary>
    public static float Limit(
        IReadOnlyList<Mesh> moving, IReadOnlyList<Mesh> obstacles, Axis axis, float travel)
    {
        if (travel == 0) return 0;

        int direction = travel > 0 ? 1 : -1;
        float allowed = Distance(moving, obstacles, axis, direction);

        return Math.Min(Math.Abs(travel), allowed) * direction;
    }

    /// <summary>
    /// How far it may go in the given direction along an axis before contact, or infinity when nothing is
    /// in the way. Never negative.
    /// </summary>
    public static float Distance(IReadOnlyList<Mesh> moving, IReadOnlyList<Mesh> obstacles, Axis axis, int direction) =>
        Distance(moving, obstacles, (direction >= 0 ? 1f : -1f) * (axis switch { Axis.X => Vector3.UnitX, Axis.Y => Vector3.UnitY, _ => Vector3.UnitZ }));

    /// <summary>
    /// The same in any direction rather than along an axis. Looking down the line of travel turns the
    /// question into a flat one, and which way the world's axes happen to point has nothing to do with it.
    /// </summary>
    public static float Distance(IReadOnlyList<Mesh> moving, IReadOnlyList<Mesh> obstacles, Vector3 direction) =>
        Distance(moving, obstacles, direction, TriangleBudget);

    internal static float Distance(IReadOnlyList<Mesh> moving, IReadOnlyList<Mesh> obstacles, Vector3 direction, int budget)
    {
        float length = direction.Length();
        if (length < 1e-6f || moving.Count == 0 || obstacles.Count == 0) return float.PositiveInfinity;

        // Two directions across the travel, right-handed with it, so that a face seen from ahead keeps its turn.
        var ahead = direction / length;
        var across = MathF.Abs(ahead.X) > 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(Vector3.Cross(ahead, across), ahead));
        var v = Vector3.Cross(ahead, u);

        var movers = moving.Select(m => new Flat(m, u, v, ahead)).Where(m => !m.Box.IsEmpty).ToList();
        var reach = movers.Aggregate(Bounds.Empty, (all, m) => all.Union(m.Box));
        if (reach.IsEmpty) return float.PositiveInfinity;

        // Most of a scene is not in the way at all, and its boxes say so for nothing: what covers none of the
        // same ground, or is entirely behind.
        var standing = obstacles.Select(m => new Flat(m, u, v, ahead)).Where(o => !o.Box.IsEmpty
            && o.Box.Max.X >= reach.Min.X && o.Box.Min.X <= reach.Max.X && o.Box.Max.Y >= reach.Min.Y && o.Box.Min.Y <= reach.Max.Y
            && o.Box.Max.Z >= reach.Min.Z).ToList();
        if (standing.Count == 0) return float.PositiveInfinity;

        // The ground both of them cover. A long bar going into a slot end on meets it with its end, and what
        // of the block is not in front of that end is never looked at again.
        var there = standing.Aggregate(Bounds.Empty, (all, o) => all.Union(o.Box));
        var low = new Vector2(MathF.Max(reach.Min.X, there.Min.X), MathF.Max(reach.Min.Y, there.Min.Y));
        var high = new Vector2(MathF.Min(reach.Max.X, there.Max.X), MathF.Min(reach.Max.Y, there.Max.Y));

        // Only the surfaces that can see each other take part: the front of the mover, and the
        // back of whatever it is heading for. Without that, the mover's own back face reports a
        // gap to the far side of an obstacle it has already passed through, and two parts left
        // deliberately overlapping would lock together instead of staying free.
        var leading = Faces(movers, 1, low, high, float.NegativeInfinity);
        var facing = Faces(standing, -1, low, high, reach.Min.Z);
        if (leading.Length == 0 || facing.Length == 0) return float.PositiveInfinity;

        if ((long)leading.Length + facing.Length > budget)
            return MathF.Abs(CollisionSweep.Limit(movers.Select(m => m.Box).ToList(), standing.Select(o => o.Box).ToList(), Axis.Z, float.MaxValue));

        var grid = new FaceGrid(facing);
        float nearest = float.PositiveInfinity;
        var gate = new object();
        Parallel.ForEach(Partitioner.Create(0, leading.Length, Math.Max(256, leading.Length / (4 * Environment.ProcessorCount))), range =>
        {
            for (int i = range.Item1; i < range.Item2; i++)
            {
                // What another thread has found by now is a bound here as well; read a moment late, it only
                // costs a little work.
                float found = grid.Nearest(leading[i], Volatile.Read(ref nearest));
                if (found >= Volatile.Read(ref nearest)) continue;
                lock (gate)
                    if (found < nearest) Volatile.Write(ref nearest, found);
            }
        });

        return float.IsPositiveInfinity(nearest) ? float.PositiveInfinity : Math.Max(nearest - ClearanceMm, 0f);
    }

    /// <summary>A mesh seen down the line of travel: x and y across it, z along it.</summary>
    private sealed class Flat
    {
        public readonly Mesh Mesh;
        public readonly Vector3[] At;
        public readonly Bounds Box;

        public Flat(Mesh mesh, Vector3 u, Vector3 v, Vector3 ahead)
        {
            Mesh = mesh;
            var at = At = new Vector3[mesh.Positions.Count];
            Each(at.Length, (from, to) =>
            {
                var points = CollectionsMarshal.AsSpan(mesh.Positions);
                for (int i = from; i < to; i++) at[i] = new(Vector3.Dot(points[i], u), Vector3.Dot(points[i], v), Vector3.Dot(points[i], ahead));
            });
            Box = Bounds.FromPoints(at);
        }
    }

    /// <summary>A range in pieces on every core, or as it is when it is short.</summary>
    private static void Each(int count, Action<int, int> work)
    {
        if (count < 20_000) work(0, count);
        else Parallel.ForEach(Partitioner.Create(0, count, Math.Max(10_000, count / (2 * Environment.ProcessorCount))), r => work(r.Item1, r.Item2));
    }

    // --- One pair of triangles ---------------------------------------------------------

    /// <summary>
    /// How far the mover may travel before meeting this one triangle, or infinity when the two
    /// never cover the same ground, or when the obstacle is behind.
    /// </summary>
    private static float PairGap(in Face mover, in Face blocker)
    {
        if (mover.MinU > blocker.MaxU || blocker.MinU > mover.MaxU) return float.PositiveInfinity;
        if (mover.MinV > blocker.MaxV || blocker.MinV > mover.MaxV) return float.PositiveInfinity;

        // Behind us: it cannot be run into by going this way. Strictly behind - two faces that
        // meet exactly are touching, and touching is a gap of nothing rather than no gap at all.
        if (blocker.MaxH < mover.MinH) return float.PositiveInfinity;

        float worst = float.PositiveInfinity;
        bool met = false;

        // The corners of the ground the two share: a corner of one inside the other, or a
        // crossing of their edges. The distance between them is a plane function over that
        // ground, so its smallest value is at one of these and nowhere else.
        for (int i = 0; i < 3; i++)
        {
            var corner = mover.Corner(i);
            if (blocker.Covers(corner))
            {
                met = true;
                worst = MathF.Min(worst, GapAt(mover, blocker, corner));
            }

            corner = blocker.Corner(i);
            if (mover.Covers(corner))
            {
                met = true;
                worst = MathF.Min(worst, GapAt(mover, blocker, corner));
            }
        }

        for (int i = 0; i < 3; i++)
        {
            var from = mover.Corner(i);
            var to = mover.Corner(i == 2 ? 0 : i + 1);

            for (int j = 0; j < 3; j++)
                if (Crossing(from, to, blocker.Corner(j), blocker.Corner(j == 2 ? 0 : j + 1))
                    is { } point)
                {
                    met = true;
                    worst = MathF.Min(worst, GapAt(mover, blocker, point));
                }
        }

        if (!met) return float.PositiveInfinity;

        // Already through each other here. Parts get overlapped deliberately on the way to a
        // boolean, and holding them fast until the toggle goes off again would be obstruction
        // rather than help, so this pair imposes no limit - as the box sweep does for the same
        // situation, only now decided on the shapes themselves rather than their boxes.
        return worst < 0 ? float.PositiveInfinity : worst;
    }

    /// <summary>How far apart the two are over one point of shared ground.</summary>
    private static float GapAt(in Face mover, in Face blocker, Vector2 at) => blocker.HeightAt(at) - mover.HeightAt(at);

    /// <summary>Where two flat segments cross, or nothing when they are parallel or miss.</summary>
    private static Vector2? Crossing(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
    {
        var da = a1 - a0;
        var db = b1 - b0;

        float denominator = da.X * db.Y - da.Y * db.X;
        if (MathF.Abs(denominator) < 1e-12f) return null;

        var between = b0 - a0;
        float t = (between.X * db.Y - between.Y * db.X) / denominator;
        float s = (between.X * da.Y - between.Y * da.X) / denominator;

        if (t < 0 || t > 1 || s < 0 || s > 1) return null;

        return a0 + da * t;
    }

    // --- Flattening --------------------------------------------------------------------

    /// <summary>
    /// The triangles of these meshes that are turned <paramref name="towards"/> the travel or against it,
    /// over the ground given and not wholly behind.
    ///
    /// Which way a triangle faces falls straight out of flattening it: the area it covers comes
    /// out signed, and the sign is which side of it you are looking at. So the filter is free,
    /// and it halves the work into the bargain.
    /// </summary>
    private static Face[] Faces(IReadOnlyList<Flat> meshes, int towards, Vector2 low, Vector2 high, float behind)
    {
        var pieces = new ConcurrentBag<List<Face>>();
        foreach (var mesh in meshes)
            Each(mesh.Mesh.Indices.Count / 3, (from, to) =>
            {
                var kept = new List<Face>();
                var corners = CollectionsMarshal.AsSpan(mesh.Mesh.Indices);
                for (int t = from; t < to; t++)
                {
                    var face = new Face(mesh.At[corners[3 * t]], mesh.At[corners[3 * t + 1]], mesh.At[corners[3 * t + 2]]);
                    if (face.FacesAlong(towards) && face.MaxU >= low.X && face.MinU <= high.X && face.MaxV >= low.Y && face.MinV <= high.Y && face.MaxH >= behind)
                        kept.Add(face);
                }

                if (kept.Count > 0) pieces.Add(kept);
            });

        var all = new Face[pieces.Sum(p => p.Count)];
        int at = 0;
        foreach (var piece in pieces)
        {
            piece.CopyTo(all, at);
            at += piece.Count;
        }

        return all;
    }

    /// <summary>One triangle, seen down the axis of travel.</summary>
    private readonly struct Face
    {
        private readonly Vector3 a, b, c;

        /// <summary>Twice the flattened area. Zero when the triangle is edge-on to the sweep.</summary>
        private readonly float spread;

        public readonly float MinU, MaxU, MinV, MaxV, MinH, MaxH;

        public Face(Vector3 a, Vector3 b, Vector3 c)
        {
            this.a = a;
            this.b = b;
            this.c = c;

            spread = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);

            MinU = MathF.Min(a.X, MathF.Min(b.X, c.X));
            MaxU = MathF.Max(a.X, MathF.Max(b.X, c.X));
            MinV = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
            MaxV = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
            MinH = MathF.Min(a.Z, MathF.Min(b.Z, c.Z));
            MaxH = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
        }

        /// <summary>
        /// Whether this triangle is turned towards the given direction along the axis. Edge-on
        /// triangles face neither way and take no part: on a closed shape the leading point is
        /// always on a triangle that is turned to meet you.
        /// </summary>
        public bool FacesAlong(int towards) =>
            towards > 0 ? spread > FlatEpsilon : spread < -FlatEpsilon;

        public Vector2 Corner(int i) => i switch
        {
            0 => new Vector2(a.X, a.Y),
            1 => new Vector2(b.X, b.Y),
            _ => new Vector2(c.X, c.Y)
        };

        /// <summary>Whether this triangle covers the given ground.</summary>
        public bool Covers(Vector2 at)
        {
            var (first, second) = Weights(at);
            float third = 1f - first - second;

            return first >= -InsideEpsilon && second >= -InsideEpsilon && third >= -InsideEpsilon;
        }

        /// <summary>
        /// How far along the axis the triangle sits over a point of ground. Only ever asked of
        /// triangles that face the sweep, so there is always exactly one answer.
        ///
        /// Held to the triangle's own span along the axis. Over ground the triangle covers this
        /// is a convex combination of its corners and so cannot leave that span anyway - but a
        /// wall triangle that is a hair off edge-on has a projected area of next to nothing, and
        /// dividing by it turns a rounding error in the point into tens of millimetres of
        /// height. That was a can reported as resting on a bowl it was still a centimetre above:
        /// one sliver down the side of the can, forty millimetres tall and a millionth of a
        /// millimetre wide flattened, answered with a height near the bowl's own.
        ///
        /// The clamp costs nothing when the triangle has any area to speak of, and where it bites
        /// it gives back the nearest corner of the sliver - a real point of the real surface -
        /// rather than a number off the end of its plane.
        /// </summary>
        public float HeightAt(Vector2 at)
        {
            var (first, second) = Weights(at);
            float height = first * a.Z + second * b.Z + (1f - first - second) * c.Z;

            return Math.Clamp(height, MinH, MaxH);
        }

        private (float First, float Second) Weights(Vector2 at) => (
            ((b.Y - c.Y) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Y)) / spread,
            ((c.Y - a.Y) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Y)) / spread);
    }

    // --- Narrowing it down -------------------------------------------------------------

    /// <summary>
    /// The obstacle triangles by where they sit on the flattened plane, so a mover triangle only ever meets
    /// the few that could possibly be under it. Without this the work is every triangle against every
    /// triangle, which two ordinary imports would never finish.
    ///
    /// Each cell knows its nearest point too: once something has been met, a mover that could not meet
    /// anything in a cell sooner than that passes the whole cell over. On two dense parts that is nearly all of it.
    /// </summary>
    private sealed class FaceGrid
    {
        private readonly Face[] faces;
        private readonly int[] start, inside;
        private readonly float[] closest;
        private readonly int side;
        private readonly float originU, originV, cell;

        public FaceGrid(Face[] faces)
        {
            this.faces = faces;
            float minU = float.MaxValue, minV = float.MaxValue;
            float maxU = float.MinValue, maxV = float.MinValue;
            foreach (ref readonly var face in faces.AsSpan())
            {
                minU = MathF.Min(minU, face.MinU);
                minV = MathF.Min(minV, face.MinV);
                maxU = MathF.Max(maxU, face.MaxU);
                maxV = MathF.Max(maxV, face.MaxV);
            }

            // About one triangle a cell, which keeps both the bucketing and the queries cheap.
            side = Math.Clamp((int)MathF.Sqrt(faces.Length), 1, 512);
            originU = minU;
            originV = minV;
            cell = MathF.Max(MathF.Max(maxU - minU, maxV - minV) / side, 1e-6f);

            // Counted first and then filled in, one list for all the cells.
            start = new int[side * side + 1];
            closest = new float[side * side];
            Array.Fill(closest, float.PositiveInfinity);
            foreach (ref readonly var face in faces.AsSpan())
                for (int row = Row(face.MinV); row <= Row(face.MaxV); row++)
                    for (int column = Column(face.MinU); column <= Column(face.MaxU); column++)
                    {
                        int k = row * side + column;
                        start[k + 1]++;
                        closest[k] = MathF.Min(closest[k], face.MinH);
                    }

            for (int k = 0; k < side * side; k++) start[k + 1] += start[k];
            inside = new int[start[^1]];
            var next = start[..^1];
            for (int i = 0; i < faces.Length; i++)
                for (int row = Row(faces[i].MinV); row <= Row(faces[i].MaxV); row++)
                    for (int column = Column(faces[i].MinU); column <= Column(faces[i].MaxU); column++)
                        inside[next[row * side + column]++] = i;
        }

        /// <summary>How far this one may go before it meets any of them, where that is less than <paramref name="known"/>.</summary>
        public float Nearest(in Face mover, float known)
        {
            int left = Column(mover.MinU), right = Column(mover.MaxU), bottom = Row(mover.MinV), top = Row(mover.MaxV);
            for (int row = bottom; row <= top; row++)
                for (int column = left; column <= right; column++)
                {
                    int k = row * side + column;
                    if (closest[k] - mover.MaxH >= known) continue;

                    for (int n = start[k]; n < start[k + 1]; n++)
                    {
                        ref readonly var blocker = ref faces[inside[n]];
                        if (blocker.MinH - mover.MaxH >= known) continue;

                        // A pair that shares several cells is looked at in the first of them only.
                        if (Math.Max(left, Column(blocker.MinU)) != column || Math.Max(bottom, Row(blocker.MinV)) != row) continue;
                        known = MathF.Min(known, PairGap(mover, blocker));
                    }
                }

            return known;
        }

        private int Column(float u) => Math.Clamp((int)((u - originU) / cell), 0, side - 1);
        private int Row(float v) => Math.Clamp((int)((v - originV) / cell), 0, side - 1);
    }
}
