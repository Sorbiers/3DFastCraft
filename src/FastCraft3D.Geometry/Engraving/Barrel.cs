using System.Numerics;

namespace FastCraft3D.Geometry.Engraving;

/// <summary>
/// A round upright part found where it was clicked: its axis, radius, and how high its round wall
/// runs - a tower of a castle, say, that was joined to the walls before it was textured.
///
/// Wrapping took its axis from the middle of the whole object, which is the axis of a barrel on
/// its own and nowhere near the axis of a tower standing at one corner of a castle: the texture
/// was wound round the castle. The tower's own axis is read off the outline of the part at the
/// height clicked - the run of short, gently turning steps either side of the click is an arc,
/// and the circle through it is the tower.
/// </summary>
public sealed record Barrel(Vector2 Axis, float Radius, float Low, float High)
{
    /// <summary>Above this a turn in the outline is a corner, not a step round a curve.</summary>
    private const float MostTurnDegrees = 30f;

    /// <summary>The least of the circle the arc must take in to be trusted as one.</summary>
    private const float LeastArcDegrees = 90f;

    private const int LeastPoints = 5;

    /// <summary>
    /// The round part under <paramref name="pick"/>, or null when the outline there is not an arc -
    /// a flat wall, a corner, an oval, or no closed outline at any height near the click.
    /// </summary>
    public static Barrel? Find(Mesh world, Vector3 pick)
    {
        var bounds = world.ComputeBounds();
        var plan = new Vector2(pick.X, pick.Y);

        // A slit or a window at the height clicked leaves the outline open there, so a little above
        // and below are tried too.
        foreach (float dz in (float[])[0f, 1f, -1f, 3f, -3f, 6f, -6f])
        {
            float z = pick.Z + dz;
            if (z <= bounds.Min.Z || z >= bounds.Max.Z) continue;

            if (WallLoop.Cross(world, WallLoop.ClearOfVertices(world, z), plan) is not { Count: >= LeastPoints } outline)
                continue;
            if (Arc(outline, plan) is not { } circle) continue;

            var (low, high) = Height(world, circle.Centre, circle.Radius, pick.Z);
            if (high - low < 0.5f) return null;

            return new Barrel(circle.Centre, circle.Radius, low, high);
        }

        return null;
    }

    /// <summary>
    /// The part of <paramref name="world"/> that is this barrel's: what lies within a little of
    /// its wall and between its bottom and top, so a surface measured round its axis is not
    /// reached across to the far side of the castle.
    /// </summary>
    public Mesh Around(Mesh world)
    {
        float reach = Radius + MathF.Max(2f, Radius * 0.25f);
        float low = Low - 0.01f, high = High + 0.01f;

        var positions = new List<Vector3>();
        var indices = new List<int>();
        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            bool inside = true;
            for (int k = 0; k < 3 && inside; k++)
            {
                var p = world.Positions[world.Indices[t + k]];
                inside = p.Z >= low && p.Z <= high && Vector2.Distance(new Vector2(p.X, p.Y), Axis) <= reach;
            }

            if (!inside) continue;
            for (int k = 0; k < 3; k++)
            {
                indices.Add(positions.Count);
                positions.Add(world.Positions[world.Indices[t + k]]);
            }
        }

        return new Mesh(positions, indices);
    }

    /// <summary>
    /// The circle through the run of the outline either side of the click that turns gently and
    /// the same way, or null when that run is not a circle.
    /// </summary>
    private static (Vector2 Centre, float Radius)? Arc(List<Vector2> outline, Vector2 pick)
    {
        int n = outline.Count;

        int nearest = 0;
        float closest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            float d = Vector2.DistanceSquared(outline[i], pick);
            if (d < closest) (closest, nearest) = (d, i);
        }

        // The material is on the left of the way round, so round the outside every turn is to the left.
        float most = MostTurnDegrees * MathF.PI / 180f;
        float Turn(int i)
        {
            var before = outline[i] - outline[(i + n - 1) % n];
            var after = outline[(i + 1) % n] - outline[i];
            return MathF.Atan2(before.X * after.Y - before.Y * after.X, Vector2.Dot(before, after));
        }
        bool Gentle(int i) => Turn(i) is > 0f and var a && a <= most;

        if (!Gentle(nearest)) return null;

        int ahead = 0, behind = 0;
        while (ahead + behind + 1 < n && Gentle((nearest + ahead + 1) % n)) ahead++;
        while (ahead + behind + 1 < n && Gentle((nearest - behind - 1 + 2 * n) % n)) behind++;

        // The ends of the run are where it leaves the arc, and are on it too.
        var points = new List<Vector2>();
        float turned = 0f;
        for (int k = -behind - 1; k <= ahead + 1; k++)
        {
            int i = ((nearest + k) % n + n) % n;
            if (points.Count == n) break;
            points.Add(outline[i]);
            if (k > -behind - 1 && k < ahead + 1) turned += Turn(i);
        }

        if (points.Count < LeastPoints || turned < LeastArcDegrees * MathF.PI / 180f) return null;

        var (centre, radius) = Fit(points);
        if (!float.IsFinite(radius) || radius < 0.5f) return null;

        float slack = MathF.Max(0.05f, radius * 0.02f);
        foreach (var p in points)
            if (MathF.Abs(Vector2.Distance(p, centre) - radius) > slack) return null;

        return (centre, radius);
    }

    /// <summary>The circle nearest the points, by least squares on x² + y² + Dx + Ey + F = 0.</summary>
    private static (Vector2 Centre, float Radius) Fit(List<Vector2> points)
    {
        // Measured from their mean, so the sums stay small enough for single precision not to matter.
        var mean = Vector2.Zero;
        foreach (var p in points) mean += p;
        mean /= points.Count;

        double sxx = 0, sxy = 0, syy = 0, sxz = 0, syz = 0, sx = 0, sy = 0, sz = 0;
        foreach (var q in points)
        {
            double x = q.X - mean.X, y = q.Y - mean.Y, z = x * x + y * y;
            sxx += x * x; sxy += x * y; syy += y * y;
            sxz += x * z; syz += y * z;
            sx += x; sy += y; sz += z;
        }

        int count = points.Count;
        // Normal equations for D, E, F.
        double[,] a =
        {
            { sxx, sxy, sx },
            { sxy, syy, sy },
            { sx, sy, count },
        };
        double[] b = [-sxz, -syz, -sz];
        if (Solve(a, b) is not { } s) return (Vector2.Zero, float.NaN);

        double cx = -s[0] / 2, cy = -s[1] / 2;
        double r2 = cx * cx + cy * cy - s[2];
        return (new Vector2((float)cx + mean.X, (float)cy + mean.Y), r2 > 0 ? (float)Math.Sqrt(r2) : float.NaN);
    }

    private static double[]? Solve(double[,] a, double[] b)
    {
        for (int c = 0; c < 3; c++)
        {
            int pivot = c;
            for (int r = c + 1; r < 3; r++)
                if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c])) pivot = r;
            if (Math.Abs(a[pivot, c]) < 1e-12) return null;

            if (pivot != c)
            {
                for (int k = 0; k < 3; k++) (a[c, k], a[pivot, k]) = (a[pivot, k], a[c, k]);
                (b[c], b[pivot]) = (b[pivot], b[c]);
            }

            for (int r = c + 1; r < 3; r++)
            {
                double f = a[r, c] / a[c, c];
                for (int k = c; k < 3; k++) a[r, k] -= f * a[c, k];
                b[r] -= f * b[c];
            }
        }

        var x = new double[3];
        for (int r = 2; r >= 0; r--)
        {
            double sum = b[r];
            for (int k = r + 1; k < 3; k++) sum -= a[r, k] * x[k];
            x[r] = sum / a[r, r];
        }

        return x;
    }

    /// <summary>
    /// How high the round wall runs: the facets standing on the circle and facing out from it,
    /// their heights joined where they touch, and the stretch that takes in the click kept. The
    /// roof, the walls joined to it and any other tower are off the circle and left out.
    /// </summary>
    private static (float Low, float High) Height(Mesh world, Vector2 axis, float radius, float pickZ)
    {
        float slack = MathF.Max(0.5f, radius * 0.05f);
        var spans = new List<(float Low, float High)>();

        for (int t = 0; t + 2 < world.Indices.Count; t += 3)
        {
            Vector3 a = world.Positions[world.Indices[t]], b = world.Positions[world.Indices[t + 1]], c = world.Positions[world.Indices[t + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            float length = normal.Length();
            if (length < 1e-9f) continue;
            normal /= length;
            if (MathF.Abs(normal.Z) > 0.3f) continue;

            var middle = (a + b + c) / 3f;
            var radial = new Vector2(middle.X, middle.Y) - axis;
            if (radial.LengthSquared() < 1e-9f
                || Vector2.Dot(Vector2.Normalize(radial), new Vector2(normal.X, normal.Y)) < 0.7f) continue;

            bool on = true;
            foreach (var p in (Vector3[])[a, b, c])
                on &= MathF.Abs(Vector2.Distance(new Vector2(p.X, p.Y), axis) - radius) <= slack;
            if (!on) continue;

            spans.Add((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)), MathF.Max(a.Z, MathF.Max(b.Z, c.Z))));
        }

        if (spans.Count == 0) return (pickZ, pickZ);

        spans.Sort((x, y) => x.Low.CompareTo(y.Low));
        var (low, high) = spans[0];
        (float Low, float High)? found = null;
        foreach (var (l, h) in spans.Skip(1))
        {
            if (l <= high + 0.5f) { high = MathF.Max(high, h); continue; }
            if (pickZ >= low - 0.5f && pickZ <= high + 0.5f) found = (low, high);
            (low, high) = (l, h);
        }
        if (found is null && pickZ >= low - 0.5f && pickZ <= high + 0.5f) found = (low, high);

        return found ?? (pickZ, pickZ);
    }
}
