using System.Numerics;

namespace FastCraft3D.Geometry.Csg;

/// <param name="Mesh">The parts as one.</param>
/// <param name="Pieces">How many it is still in, being parts that do not touch.</param>
/// <param name="Apart">How far those are apart at the nearest, in millimetres; nought when it is one piece.</param>
public readonly record struct Joined(Mesh Mesh, int Pieces, float Apart);

/// <summary>
/// Merge and Subtract as they are asked for by somebody putting parts together by eye.
///
/// A boolean takes positions at their word. Two parts set side by side a fiftieth of a millimetre apart stayed
/// two, though nothing on the screen or on the print would ever show the gap; and a cutter ending as far short of a
/// face left a skin there that no printer can lay, over what was meant for a hole. What is thinner than any layer
/// is taken here for what was meant: touching, and through.
///
/// Only for those two buttons. A tool that works out its own positions means them.
/// </summary>
public static class Joining
{
    /// <summary>Thinner than this is not there, as far as a print goes: the finest layers are about twice it.</summary>
    public const float Unprintable = 0.05f;

    /// <summary>How far past touching a part is moved, so that they share some material and not a rounding error.</summary>
    private const float Bite = 0.002f;

    /// <summary>How far past the face a cutter is taken.</summary>
    private const float Past = 0.01f;

    /// <summary>
    /// The mesh closed, when it is open and the damage is small enough to patch; otherwise the mesh itself. A model
    /// off the internet with one triangle missing made every cut and merge fall back on the slow engine and tear.
    /// </summary>
    public static Mesh Mended(Mesh mesh, CancellationToken token = default)
    {
        if (mesh.CheckHealth().IsWatertight) return mesh;

        var healed = MeshHealer.Heal(mesh, token: token);
        return healed.After.IsPrintable ? healed.Mesh : mesh;
    }

    // --- Merge -----------------------------------------------------------------------------------

    public static Joined Merge(IReadOnlyList<Mesh> parts, CancellationToken token = default)
    {
        var made = InTurn(parts, token);
        int pieces = Pieces(made);
        if (pieces <= 1) return new Joined(made, pieces, 0f);

        // Only now is it worth measuring: finding how near two scans come takes longer than merging them.
        var (closer, islands) = Closed(parts, token);
        if (closer is not null)
        {
            var again = InTurn(closer, token);
            int left = Pieces(again);
            if (left < pieces && again.CheckHealth().IsWatertight) (made, pieces) = (again, left);
        }

        return new Joined(made, pieces, pieces > 1 ? Apart(islands, token) : 0f);
    }

    private static Mesh InTurn(IReadOnlyList<Mesh> parts, CancellationToken token)
    {
        var whole = parts[0];
        for (int i = 1; i < parts.Count; i++) whole = LocalCsg.Apply(whole, parts[i], BooleanOp.Union, token);
        return whole;
    }

    /// <summary>The solids in it. The inside of a hollow one is a surface of its own and not another piece.</summary>
    private static int Pieces(Mesh mesh) => MeshComponents.Split(mesh).Count(p => p.ComputeSignedVolume() > 0);

    /// <summary>
    /// The parts with every gap too thin to print closed, or null when there is none; and which of them go together.
    ///
    /// Each is put down in turn, the nearest to what is already there first, and moved up to it, with whatever its
    /// neighbour was itself moved by. The gaps are measured as the parts were given: in a row of them measured as
    /// they moved, each step made the next gap wider, and the third was already too wide to close.
    /// </summary>
    private static (List<Mesh>? Parts, List<List<Mesh>> Islands) Closed(IReadOnlyList<Mesh> parts, CancellationToken token)
    {
        var now = parts.ToList();
        var waiting = Enumerable.Range(0, parts.Count).ToList();
        var islands = new List<List<Mesh>>();
        bool moved = false;

        // The nearest thing already down to each of those waiting, kept so that only what was last put down is measured.
        var nearest = new Dictionary<int, (MeshDistance.Nearest Gap, int To)>();
        var by = new Vector3[parts.Count];
        List<Mesh>? island = null;
        while (waiting.Count > 0)
        {
            token.ThrowIfCancellationRequested();

            int next = -1;
            foreach (int i in waiting)
                if (nearest.TryGetValue(i, out var n) && (next < 0 || n.Gap.Distance < nearest[next].Gap.Distance)) next = i;

            if (next < 0)
            {
                next = waiting[0];
                islands.Add(island = []);
            }
            else
            {
                var (gap, to) = nearest[next];
                by[next] = by[to];
                if (gap.Distance > 0f) by[next] += (gap.OnA - gap.OnB) * ((gap.Distance + Bite) / gap.Distance);
                if (by[next] != Vector3.Zero)
                {
                    now[next] = MeshTransform.Transformed(parts[next], Matrix4x4.CreateTranslation(by[next]));
                    moved = true;
                }
            }

            waiting.Remove(next);
            island!.Add(now[next]);

            var down = new MeshDistance.Surface(parts[next]);
            var box = parts[next].ComputeBounds();
            foreach (int i in waiting)
            {
                if (Between(box, parts[i].ComputeBounds()) > Unprintable) continue;
                if (MeshDistance.Between(down, new MeshDistance.Surface(parts[i])) is not { } gap || gap.Distance > Unprintable) continue;
                if (!nearest.TryGetValue(i, out var before) || gap.Distance < before.Gap.Distance) nearest[i] = (gap, next);
            }
        }

        return (moved ? now : null, islands);
    }

    private static float Apart(List<List<Mesh>> islands, CancellationToken token)
    {
        float least = float.PositiveInfinity;
        for (int a = 0; a < islands.Count; a++)
            for (int b = a + 1; b < islands.Count; b++)
                foreach (var one in islands[a])
                    foreach (var other in islands[b])
                    {
                        token.ThrowIfCancellationRequested();
                        if (Between(one.ComputeBounds(), other.ComputeBounds()) >= least) continue;
                        if (MeshDistance.Between(one, other) is { } gap) least = MathF.Min(least, gap.Distance);
                    }

        // One island and still in pieces: a part that was in several to begin with.
        return float.IsFinite(least) ? least : 0f;
    }

    private static float Between(Bounds a, Bounds b) =>
        Vector3.Max(Vector3.Zero, Vector3.Max(a.Min - b.Max, b.Min - a.Max)).Length();

    // --- Subtract --------------------------------------------------------------------------------

    public static Mesh Cut(Mesh solid, Mesh tool, CancellationToken token = default) =>
        LocalCsg.Apply(solid, Through(solid, tool), BooleanOp.Subtract, token);

    /// <summary>The same, or null when the tool takes nothing out of the solid.</summary>
    public static Mesh? CutIfReached(Mesh solid, Mesh tool, CancellationToken token = default)
    {
        if (Between(solid.ComputeBounds(), tool.ComputeBounds()) > Unprintable) return null;

        var through = Through(solid, tool);
        var cut = LocalCsg.Apply(solid, through, BooleanOp.Subtract, token);
        return Missed(solid, through, cut, token) ? null : cut;
    }

    /// <summary>
    /// Whether a cut took nothing away. The boolean does not say: it hands back the whole solid, closed and sound, and
    /// a cutter a millimetre off its part was used up for nothing with "all watertight" said of it.
    ///
    /// Mostly told by the volume. Too small a change is as likely the rounding of a large solid as a small hole in it,
    /// so then what the two share is measured.
    /// </summary>
    public static bool Missed(Mesh solid, Mesh tool, Mesh cut, CancellationToken token = default)
    {
        if (Between(solid.ComputeBounds(), tool.ComputeBounds()) > 0f) return true;

        double whole = Math.Abs(solid.ComputeSignedVolume()), taken = whole - Math.Abs(cut.ComputeSignedVolume());
        if (taken > Math.Max(0.01, whole * 1e-4)) return false;
        if (ManifoldCsg.Intersect(solid, tool, token) is { } shared) return !shared.CheckHealth().HasMaterial;

        // One of them is open, and has no inside to share: missed only if the surfaces do not meet and nothing went.
        return Math.Abs(taken) <= Math.Max(1e-4, whole * 1e-6) && MeshDistance.Between(solid, tool) is { Distance: > 0f };
    }

    /// <summary>How far apart the nearest two of them are, one from each lot; null when there is nothing to measure.</summary>
    public static float? Gap(IReadOnlyList<Mesh> ones, IReadOnlyList<Mesh> others, CancellationToken token = default)
    {
        float least = float.PositiveInfinity;
        foreach (var one in ones)
            foreach (var other in others)
            {
                token.ThrowIfCancellationRequested();
                if (one.TriangleCount == 0 || other.TriangleCount == 0 || Between(one.ComputeBounds(), other.ComputeBounds()) >= least) continue;
                if (MeshDistance.Between(one, other) is { } gap) least = MathF.Min(least, gap.Distance);
            }

        return float.IsFinite(least) ? least : null;
    }

    /// <summary>
    /// The cutter with each flat end that stops just short of a face of the solid, or level with it, taken a little
    /// past it.
    ///
    /// A flat of the cutter and a flat of the solid facing the same way, the solid's the further out by less than can
    /// be printed, is a floor or a wall nobody meant. The end is moved and not the cutter, so its other end - the
    /// bottom of a pocket - stays where it was put.
    /// </summary>
    internal static Mesh Through(Mesh solid, Mesh tool)
    {
        var ends = Flats(tool);
        if (ends.Count == 0) return tool;

        var past = new float[ends.Count];
        for (int t = 0; t + 2 < solid.Indices.Count; t += 3)
        {
            Vector3 a = solid.Positions[solid.Indices[t]], b = solid.Positions[solid.Indices[t + 1]], c = solid.Positions[solid.Indices[t + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            float twice = normal.Length();
            if (twice < 1e-6f) continue;
            normal /= twice;

            for (int e = 0; e < ends.Count; e++)
            {
                var end = ends[e];
                if (Vector3.Dot(normal, end.Normal) < 0.99999f) continue;

                float beyond = Vector3.Dot(a, end.Normal) - end.At;
                if (beyond < -Bite || beyond > Unprintable || beyond + Past <= past[e]) continue;

                // The face has to be over this end, not merely level with it at the other side of the part.
                var face = Bounds.FromPoints([a, b, c]);
                if (Between(face, end.Box) <= 2f * Unprintable) past[e] = beyond + Past;
            }
        }

        if (past.All(p => p == 0f)) return tool;

        var positions = tool.Positions.ToList();
        for (int i = 0; i < positions.Count; i++)
        {
            var from = positions[i];
            for (int e = 0; e < ends.Count; e++)
                if (past[e] > 0f && MathF.Abs(Vector3.Dot(from, ends[e].Normal) - ends[e].At) < 1e-3f)
                    positions[i] += ends[e].Normal * past[e];
        }

        var longer = new Mesh(positions, tool.Indices);
        return longer.CheckHealth().IsWatertight || !tool.CheckHealth().IsWatertight ? longer : tool;
    }

    private readonly record struct Flat(Vector3 Normal, float At, Bounds Box, float Area);

    /// <summary>The cutter's flat faces, the largest first and no more than are worth trying: a sphere has thousands and none that count.</summary>
    private static List<Flat> Flats(Mesh tool)
    {
        const int most = 64;
        const float least = 0.2f;

        var found = new Dictionary<(int, int, int, int), Flat>();
        for (int t = 0; t + 2 < tool.Indices.Count; t += 3)
        {
            Vector3 a = tool.Positions[tool.Indices[t]], b = tool.Positions[tool.Indices[t + 1]], c = tool.Positions[tool.Indices[t + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            float twice = normal.Length();
            if (twice < 1e-6f) continue;
            normal /= twice;

            float at = Vector3.Dot(a, normal);
            var key = ((int)MathF.Round(normal.X * 1000f), (int)MathF.Round(normal.Y * 1000f), (int)MathF.Round(normal.Z * 1000f), (int)MathF.Round(at * 200f));
            var box = Bounds.FromPoints([a, b, c]);
            found[key] = found.TryGetValue(key, out var flat)
                ? flat with { Box = flat.Box.Union(box), Area = flat.Area + twice / 2f }
                : new Flat(normal, at, box, twice / 2f);
        }

        return found.Values.Where(f => f.Area >= least).OrderByDescending(f => f.Area).Take(most).ToList();
    }
}
