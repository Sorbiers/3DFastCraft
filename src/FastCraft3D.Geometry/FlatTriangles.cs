using System.Numerics;

namespace FastCraft3D.Geometry;

/// <summary>
/// Takes the triangles with no area out of a closed solid, and leaves its surface where it is.
///
/// A boolean leaves two kinds. Two corners a hair apart, with a triangle between them as thin as the
/// hair: joined, it is gone. And a corner lying on the long side of the triangle beside it: that side
/// is turned to run from the corner to the far one instead, which leaves the same two flat pieces cut
/// up another way. Dropping such a triangle would leave an open edge, which is why
/// <see cref="MeshHealer"/> keeps all but the emptiest.
///
/// An offer, as every mending here is: what comes back is the mesh as it was unless the result is
/// closed, holds the same volume, and has fewer of them.
/// </summary>
public static class FlatTriangles
{
    /// <summary>
    /// Twice the area over the longest side, in millimetres. Where a part stands 100 mm from the middle
    /// of the plate a single-precision coordinate is good to about a hundredth of this.
    /// </summary>
    private const float Least = 2e-5f;

    private const int Passes = 64;

    /// <summary>How many triangles have no height to speak of.</summary>
    public static int Count(Mesh mesh)
    {
        int flat = 0;
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            if (Height(mesh, mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2]) < Least) flat++;
        return flat;
    }

    public static Mesh Removed(Mesh mesh, CancellationToken token = default)
    {
        int before = Count(mesh);
        if (before == 0) return mesh;
        var was = mesh.CheckHealth();
        if (!was.IsPrintable) return mesh;

        var best = mesh;
        // Joined within a hair and then within less: joining takes the first corner it meets, and what
        // tears a mesh at one distance leaves it whole at the other.
        foreach (float near in new[] { 1e-4f, 1e-5f, 1e-6f })
        {
            token.ThrowIfCancellationRequested();
            var worked = mesh.Welded(near);
            if (!Sound(worked)) continue;

            for (int pass = 0; pass < Passes && Turned(worked) is { } next; pass++) worked = next;
            if (Sound(worked) && Count(worked) is var left && left < before) (best, before) = (worked, left);
            if (before == 0) break;
        }
        return best;

        bool Sound(Mesh candidate)
        {
            var now = candidate.CheckHealth();
            return now.IsPrintable && Math.Abs(now.SignedVolume - was.SignedVolume) <= 1e-3 + 1e-6 * Math.Abs(was.SignedVolume);
        }
    }

    /// <summary>One round of turning long sides, or null when there is none left to turn.</summary>
    private static Mesh? Turned(Mesh mesh)
    {
        var indices = new List<int>(mesh.Indices);
        var owner = new Dictionary<(int, int), int>(indices.Count);
        for (int t = 0; t + 2 < indices.Count; t += 3)
            for (int k = 0; k < 3; k++) owner[(indices[t + k], indices[t + (k + 1) % 3])] = t;

        var touched = new HashSet<int>();
        bool any = false;
        for (int t = 0; t + 2 < indices.Count; t += 3)
        {
            if (touched.Contains(t)) continue;
            float height = Height(mesh, indices[t], indices[t + 1], indices[t + 2]);
            if (height >= Least) continue;

            int side = Enumerable.Range(0, 3).MaxBy(k => Vector3.DistanceSquared(mesh.Positions[indices[t + k]], mesh.Positions[indices[t + (k + 1) % 3]]));
            int u = indices[t + side], v = indices[t + (side + 1) % 3], w = indices[t + (side + 2) % 3];
            if (!owner.TryGetValue((v, u), out int beside) || beside == t || touched.Contains(beside)) continue;
            int x = indices[beside] + indices[beside + 1] + indices[beside + 2] - u - v;

            // An edge there already would then belong to four triangles.
            if (x == w || owner.ContainsKey((w, x)) || owner.ContainsKey((x, w))) continue;

            if (Height(mesh, v, u, x) < Least)
            {
                // Two of them on one line, back to back. Neither faces anywhere, so all there is to go by
                // is the side between them: made shorter each time, it comes to one with a surface beside it.
                if (Vector3.Distance(mesh.Positions[w], mesh.Positions[x]) > Vector3.Distance(mesh.Positions[u], mesh.Positions[v]) * 0.999f) continue;
            }
            else
            {
                // Better than it was, and still facing the way the neighbour does.
                var facing = Cross(mesh, v, u, x);
                if (MathF.Min(Height(mesh, u, x, w), Height(mesh, x, v, w)) <= height) continue;
                if (Vector3.Dot(Cross(mesh, u, x, w), facing) < 0 || Vector3.Dot(Cross(mesh, x, v, w), facing) < 0) continue;
            }

            (indices[t], indices[t + 1], indices[t + 2]) = (u, x, w);
            (indices[beside], indices[beside + 1], indices[beside + 2]) = (x, v, w);
            touched.Add(t);
            touched.Add(beside);
            owner[(w, x)] = beside;
            owner[(x, w)] = t;
            any = true;
        }
        return any ? new Mesh([.. mesh.Positions], indices) : null;
    }

    private static Vector3 Cross(Mesh mesh, int a, int b, int c) =>
        Vector3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]);

    private static float Height(Mesh mesh, int a, int b, int c)
    {
        Vector3 p = mesh.Positions[a], q = mesh.Positions[b], r = mesh.Positions[c];
        float longest = MathF.Max((q - p).Length(), MathF.Max((r - q).Length(), (p - r).Length()));
        return longest > 0f ? Vector3.Cross(q - p, r - p).Length() / longest : 0f;
    }
}
