using System.Numerics;
using g3;
using Vector3 = System.Numerics.Vector3;

namespace FastCraft3D.Geometry;

/// <summary>
/// The seam of a melted joint, once the parts and the clay are one, down to the points it needs.
///
/// The clay comes off a grid, so its edge on a part had a point at every step of it: a couple of thousand round a
/// cylinder. Every one of them had to be joined to something on the part's side, and a wall that had two triangles to
/// a facet came out as slivers as long as the wall and too thin to tell apart. The shape was right and the mesh was
/// not one anybody would want to go on with.
///
/// So points the boolean made are taken out one at a time, each run together with a neighbour, as long as nothing
/// moves: a part's own faces not at all, and the clay by no more than would be seen. The parts' own points stay.
/// </summary>
public static partial class Melt
{
    /// <summary>How far a point may be off a part's face and be on it. Rounding, on parts of the sizes there are.</summary>
    private const float OnFace = 1e-4f;

    /// <summary>Points nearer than this are one, wherever they came from. Twice what everything else here takes for one.</summary>
    private const float Same = 2e-4f;

    /// <summary>Whether every edge has a triangle on either side and no more, going by the corners' numbers alone.</summary>
    private static bool Sealed(Mesh mesh)
    {
        var edges = new HashSet<(int, int)>(mesh.Indices.Count);
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            for (int k = 0; k < 3; k++) if (!edges.Add((mesh.Indices[t + k], mesh.Indices[t + (k + 1) % 3]))) return false;
        return edges.All(e => edges.Contains((e.Item2, e.Item1)));
    }

    /// <param name="made">Parts and clay as one closed mesh.</param>
    /// <param name="parts">The parts, whose faces and points are to be kept.</param>
    /// <param name="level">The planes the clay was cut off level with, which is as good as a face of a part.</param>
    /// <param name="give">How far the clay's surface may move, in millimetres.</param>
    /// <param name="voxel">The grid it came off.</param>
    /// <returns>Null when it is not a closed solid, before or after.</returns>
    private static Mesh? Seamed(Mesh made, List<Mesh> parts, List<Plane> level, float give, float voxel, CancellationToken token)
    {
        // By its corners' numbers, as the boolean gave it. Welded first, what lay a hair apart was one point too many for the
        // surface there, and all that could be done was to start again.
        var mesh = Sealed(made) ? made : made.Welded();
        if (!Sealed(mesh)) return null;
        var points = mesh.Positions.ToArray();
        int[] corners = [.. mesh.Indices];
        int count = corners.Length / 3;

        var soup = WindingMerge.ToG3(parts);
        var tree = new DMeshAABBTree3(soup, autoBuild: true);

        // Which triangles lie on a part, and on what plane of it; the others are the clay's, and go by their own.
        var planes = new Plane[count];
        var onPart = new bool[count];
        // Where a boolean cut close past a point it left a triangle too thin to say which way it faces: ten degrees out
        // in one of those kept every point near it.
        var thin = new bool[count];
        Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, t =>
        {
            Vector3 a = points[corners[3 * t]], b = points[corners[3 * t + 1]], c = points[corners[3 * t + 2]];
            var n = Vector3.Cross(b - a, c - a);
            thin[t] = n.Length() < 0.15f * voxel * MathF.Sqrt(MathF.Max((b - a).LengthSquared(), MathF.Max((c - b).LengthSquared(), (a - c).LengthSquared())));
            planes[t] = n.LengthSquared() > 1e-20f ? new Plane(Vector3.Normalize(n), -Vector3.Dot(Vector3.Normalize(n), a)) : default;

            foreach (var side in level)
            {
                // Something tiny lies on any plane that passes by; it has to face the same way too.
                if (thin[t] || Vector3.Dot(planes[t].Normal, side.Normal) < 0.9999f) continue;
                float From(Vector3 p) => MathF.Abs(Plane.DotCoordinate(side, p));
                if (From(a) > OnFace || From(b) > OnFace || From(c) > OnFace) continue;
                (planes[t], onPart[t]) = (side, true);
                return;
            }

            var middle = (a + b + c) / 3f;
            int near = tree.FindNearestTriangle(new Vector3d(middle.X, middle.Y, middle.Z), 0.01);
            if (near == DMesh3.InvalidID) return;
            var corner = soup.GetTriangle(near);
            Vector3 At(int v) { var p = soup.GetVertex(v); return new((float)p.x, (float)p.y, (float)p.z); }
            Vector3 q = At(corner.a), face = Vector3.Cross(At(corner.b) - q, At(corner.c) - q);
            if (face.LengthSquared() < 1e-20f) return;
            face = Vector3.Normalize(face);
            var plane = new Plane(face, -Vector3.Dot(face, q));
            float Off(Vector3 p) => MathF.Abs(Plane.DotCoordinate(plane, p));
            if (Off(a) > 5f * OnFace || Off(b) > 5f * OnFace || Off(c) > 5f * OnFace) return;
            if (planes[t].Normal != default && Vector3.Dot(planes[t].Normal, face) < 0f) plane = new Plane(-plane.Normal, -plane.D);
            (planes[t], onPart[t]) = (plane, true);
        });

        // The parts' own points, found again where the boolean left them.
        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X * 1000f), (int)MathF.Floor(p.Y * 1000f), (int)MathF.Floor(p.Z * 1000f));
        var own = new Dictionary<(int, int, int), List<Vector3>>();
        foreach (var p in parts.SelectMany(p => p.Positions))
        {
            if (!own.TryGetValue(Cell(p), out var there)) own[Cell(p)] = there = [];
            if (!there.Contains(p)) there.Add(p);
        }
        bool IsOwn(Vector3 p)
        {
            var (x, y, z) = Cell(p);
            for (int i = x - 1; i <= x + 1; i++)
                for (int j = y - 1; j <= y + 1; j++)
                    for (int k = z - 1; k <= z + 1; k++)
                        if (own.TryGetValue((i, j, k), out var there) && there.Exists(o => Vector3.DistanceSquared(o, p) < OnFace * OnFace)) return true;
            return false;
        }

        var kept = new bool[points.Length];
        Parallel.For(0, points.Length, v => kept[v] = IsOwn(points[v]));

        var around = new List<int>[points.Length];
        for (int v = 0; v < around.Length; v++) around[v] = new List<int>(6);
        for (int i = 0; i < corners.Length; i++) around[corners[i]].Add(i / 3);

        // How far a point is from every clay plane it has stood for so far, squared and added up: never less than the farthest.
        var strayed = new Quadric[points.Length];
        for (int t = 0; t < count; t++)
            if (!onPart[t] && !thin[t])
                for (int k = 0; k < 3; k++) strayed[corners[3 * t + k]].Add(planes[t]);

        float most = give * give;
        var turn = new int[points.Length];
        // Who is beside whom is asked millions of times over: marked in a list as long as the points, and not looked up.
        int[] mark = new int[points.Length], other = new int[points.Length];
        int marking = 0, othering = 0;
        List<int> beside = [], changed = [];
        var ranked = new List<(float Rank, int Point)>();

        var queue = new PriorityQueue<(int From, int To, int Turn), float>();
        for (int v = 0; v < points.Length; v++) Offer(v);

        int steps = 0;
        while (queue.TryDequeue(out var next, out _))
        {
            if ((++steps & 0xFFF) == 0) token.ThrowIfCancellationRequested();
            var (from, to, at) = next;
            if (turn[from] != at || around[from].Count == 0) continue;

            // What is done beside a point offers it again, but not what is done beside the one it was to go to, and that
            // may have given the two a third neighbour in common.
            Beside(from);
            if (!Fits(from, to))
            {
                Offer(from);
                continue;
            }
            changed.Clear();
            changed.AddRange(beside);
            foreach (int t in around[from])
            {
                if (Has(t, to))
                {
                    for (int k = 0; k < 3; k++) if (corners[3 * t + k] != from) around[corners[3 * t + k]].Remove(t);
                    corners[3 * t] = corners[3 * t + 1] = corners[3 * t + 2] = -1;
                    continue;
                }
                for (int k = 0; k < 3; k++) if (corners[3 * t + k] == from) corners[3 * t + k] = to;
                around[to].Add(t);
            }
            around[from].Clear();
            strayed[to].Add(strayed[from]);
            foreach (int v in changed) Offer(v);
        }

        var left = new Mesh(points, corners.Where(c => c >= 0).ToList()).Welded();
        if (!left.CheckHealth().IsWatertight) left = MeshHealer.Heal(left, token: token).Mesh;
        return left.CheckHealth().IsPrintable && Math.Abs(left.ComputeSignedVolume() / made.ComputeSignedVolume() - 1) < 0.01 ? left : null;

        bool Has(int t, int v) => corners[3 * t] == v || corners[3 * t + 1] == v || corners[3 * t + 2] == v;

        void Beside(int v)
        {
            beside.Clear();
            marking++;
            foreach (int t in around[v])
                for (int k = 0; k < 3; k++)
                {
                    int w = corners[3 * t + k];
                    if (w == v || mark[w] == marking) continue;
                    mark[w] = marking;
                    beside.Add(w);
                }
        }

        // The neighbour a point is best run together with, if there is one it can be.
        void Offer(int v)
        {
            turn[v]++;
            if (around[v].Count == 0) return;

            Beside(v);
            ranked.Clear();
            foreach (int u in beside)
            {
                float cost = strayed[v].At(points[u]);
                // Of those as good, the nearest, so that what is left is even.
                float apart = Vector3.DistanceSquared(points[v], points[u]);
                // As good as the same point: that before all else, and without asking what it does to anything.
                if (apart < Same * Same) ranked.Add((apart - 1f, u));
                else if (cost <= most) ranked.Add((MathF.Max(cost, 0f) + apart * 1e-6f, u));
            }
            ranked.Sort();
            foreach (var (rank, u) in ranked)
            {
                if (kept[v] && (rank >= 0f || kept[u]) || !Fits(v, u)) continue;
                queue.Enqueue((v, u, turn[v]), rank);
                return;
            }
        }

        // Asked right after Beside(v), whose marks it goes by.
        bool Fits(int v, int u)
        {
            // Two in common and no more, and no triangle between those two, or the surface would be pinched together there.
            int common = 0, one = -1, two = -1;
            othering++;
            foreach (int t in around[u])
                for (int k = 0; k < 3; k++)
                {
                    int w = corners[3 * t + k];
                    if (w == u || other[w] == othering) continue;
                    other[w] = othering;
                    if (mark[w] != marking) continue;
                    if (++common > 2) return false;
                    (one, two) = (w, one);
                }
            if (common != 2 || around[v].Exists(t => Has(t, one) && Has(t, two))) return false;

            // A point of the seam goes along the seam, or into the clay: run together with the far end of the wall, where
            // there may be another seam, it drew the clay with it down all of the wall.
            if (Vector3.DistanceSquared(points[v], points[u]) < Same * Same) return true;

            var facing = Vector3.Zero;
            bool clay = false;
            foreach (int t in around[v])
            {
                if (onPart[t]) continue;
                facing += Turned(t);
                clay = true;
            }
            if (clay && !around[v].Exists(t => !onPart[t] && Has(t, u))) return false;

            foreach (int t in around[v])
            {
                if (Has(t, u)) continue;
                var plane = planes[t];
                if (onPart[t] && MathF.Abs(Plane.DotCoordinate(plane, points[u])) > MathF.Max(OnFace, MathF.Abs(Plane.DotCoordinate(plane, points[v])))) return false;

                Vector3 At(int k) => points[corners[3 * t + k] == v ? u : corners[3 * t + k]];
                Vector3 a = At(0), b = At(1), c = At(2), n = Vector3.Cross(b - a, c - a);
                float twice = n.Length();
                if (twice < 1e-7f) return false;
                // Still facing its way; and the clay not folded, which a sum of distances does not see.
                if (onPart[t]) { if (Vector3.Dot(n, plane.Normal) < 0.5f * twice) return false; }
                else if (thin[t]) { if (Vector3.Dot(n, facing) < 0f) return false; }
                else
                {
                    var was = Turned(t);
                    if (Vector3.Dot(n, was) < 0.7f * twice * was.Length()) return false;
                }
            }
            return true;
        }

        // Its normal as it is now, as long as twice its area.
        Vector3 Turned(int t)
        {
            var a = points[corners[3 * t]];
            return Vector3.Cross(points[corners[3 * t + 1]] - a, points[corners[3 * t + 2]] - a);
        }
    }

    /// <summary>The squares of the distances to a number of planes, added up, for any point (Garland and Heckbert).</summary>
    private struct Quadric
    {
        private double xx, xy, xz, xd, yy, yz, yd, zz, zd, dd;

        public void Add(Plane p)
        {
            double x = p.Normal.X, y = p.Normal.Y, z = p.Normal.Z, d = p.D;
            xx += x * x; xy += x * y; xz += x * z; xd += x * d;
            yy += y * y; yz += y * z; yd += y * d;
            zz += z * z; zd += z * d; dd += d * d;
        }

        public void Add(in Quadric q)
        {
            xx += q.xx; xy += q.xy; xz += q.xz; xd += q.xd; yy += q.yy; yz += q.yz; yd += q.yd; zz += q.zz; zd += q.zd; dd += q.dd;
        }

        public readonly float At(Vector3 p)
        {
            double x = p.X, y = p.Y, z = p.Z;
            return (float)(x * x * xx + y * y * yy + z * z * zz + dd + 2 * (x * y * xy + x * z * xz + y * z * yz + x * xd + y * yd + z * zd));
        }
    }
}
