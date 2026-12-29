using System.Numerics;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Geometry;

/// <param name="Mesh">The part with its face moved, or null when it was refused.</param>
/// <param name="Refusal">Why nothing was done.</param>
/// <param name="On">A point well inside the face where it is now.</param>
public readonly record struct FaceMoved(Mesh? Mesh, string? Refusal, Vector3 On = default);

/// <summary>
/// Pull and Push: a flat face moved out of its part, or into it, and the part following.
///
/// Where every surface that meets the face runs straight along the way it goes - the walls of a box or a boss -
/// its corners are moved and the walls are longer or shorter for it, with no triangle more than there was. Anywhere
/// else, moving the corners would lean the neighbours over, so the room between the face and where it is wanted is
/// added to the part, or cut out of it, and the neighbours stay as they are.
///
/// With its outline grown or shrunk it is always that: a block standing on the face, or a pocket sunk in it, with
/// upright sides, wider or narrower than the face by as much all round. Leaning the walls over to the new outline
/// was the other way, and a face pushed in with a smaller outline then left a rim that came to an edge, where what
/// is wanted is a tray with walls.
/// </summary>
public static class FaceMove
{
    /// <param name="solid">The part, in the world.</param>
    /// <param name="face">A face found on that same mesh.</param>
    /// <param name="by">How far along the face's normal, in millimetres; into the part, below zero.</param>
    /// <param name="grow">How far its outline goes out on the way, and its holes in; the other way, below zero.</param>
    public static FaceMoved Move(Mesh solid, FacePatch face, float by, float grow = 0f, CancellationToken token = default)
    {
        if (!float.IsFinite(by) || MathF.Abs(by) < 1e-3f) return new(null, "the distance is nought");
        if (!solid.CheckHealth().IsWatertight) return new(null, "the part is not closed - Repair it first");
        if (!float.IsFinite(grow)) grow = 0f;
        bool grown = MathF.Abs(grow) >= 1e-3f;
        if ((grown ? Between(face, by, grow) : Between(face, by)) is not { } room)
            return new(null, grown ? "its outline would vanish or cross itself" : "the outline of the face does not close round it");
        var on = Middle(room, face, by);
        if (grown) return Joined(solid, room, by, on, token);

        // Whether anything is in the way: a pull that meets another side of the part, a push that comes out into a
        // hollow or through the far side. Then only a boolean gives what is meant.
        double volume = room.ComputeSignedVolume();
        var probe = by > 0 ? MeshTransform.Transformed(room, Matrix4x4.CreateTranslation(face.Normal * MathF.Min(0.002f, by / 4f))) : room;
        double shared = ManifoldCsg.Intersect(solid, probe, token) is { } common ? common.ComputeSignedVolume() : double.NaN;
        bool clear = by > 0 ? shared < 0.001 * volume : shared > 0.999 * volume;

        if (clear && Slid(solid, face, by) is { } slid) return new(slid, null, on);
        if (clear && by > 0 && Raised(solid, face, by) is { } raised) return new(raised, null, on);
        return Joined(solid, room, by, on, token);
    }

    /// <summary>The room between added to the part, or cut out of it.</summary>
    private static FaceMoved Joined(Mesh solid, Mesh room, float by, Vector3 on, CancellationToken token)
    {
        var made = by > 0 ? Joining.Merge([solid, room], token).Mesh : Joining.Cut(solid, room, token);
        made = MeshHealer.Heal(made, token: token).Mesh;
        var health = made.CheckHealth();
        if (!health.HasMaterial) return new(null, "nothing would be left of the part");
        return health.IsWatertight && !health.IsInsideOut ? new(made, null, on) : new(null, "it did not come out closed");
    }

    /// <summary>The same with upright sides under a grown outline: the clone the Surface panel makes, on this side of the face or that.</summary>
    private static Mesh? Between(FacePatch face, float by, float grow) =>
        SurfaceClone.Extrude(face, MathF.Abs(by), grow) is not { } room ? null
        : by > 0 ? room : MeshTransform.Transformed(room, Matrix4x4.CreateTranslation(face.Normal * by));

    /// <summary>
    /// The middle of the largest triangle at the far end. The point the face was picked at will not do once the
    /// outline has shrunk: near the edge it is on what was left behind.
    /// </summary>
    private static Vector3 Middle(Mesh room, FacePatch face, float by)
    {
        float far = Vector3.Dot(face.Origin, face.Normal) + by;
        float most = 0f;
        var middle = face.Origin + face.Normal * by;
        for (int t = 0; t + 2 < room.Indices.Count; t += 3)
        {
            Vector3 a = room.Positions[room.Indices[t]], b = room.Positions[room.Indices[t + 1]], c = room.Positions[room.Indices[t + 2]];
            var centre = (a + b + c) / 3f;
            float size = MathF.Abs(Vector3.Dot(Vector3.Cross(b - a, c - a), face.Normal));
            if (size <= most || MathF.Abs(Vector3.Dot(centre, face.Normal) - far) > MathF.Abs(by) / 2f) continue;
            (most, middle) = (size, centre);
        }
        return middle;
    }

    /// <summary>What lies between the face and where it is going, as a solid.</summary>
    private static Mesh? Between(FacePatch face, float by)
    {
        var points = new List<Vector3>();
        var near = new Dictionary<int, int>();
        var far = new Dictionary<int, int>();
        int At(Dictionary<int, int> level, int v, Vector3 shift)
        {
            if (level.TryGetValue(v, out int i)) return i;
            level[v] = i = points.Count;
            points.Add(face.Mesh.Positions[v] + shift);
            return i;
        }
        int Here(int v) => At(near, v, Vector3.Zero);
        int There(int v) => At(far, v, face.Normal * by);

        var indices = new List<int>();
        foreach (int t in face.Triangles)
        {
            int a = face.Mesh.Indices[t], b = face.Mesh.Indices[t + 1], c = face.Mesh.Indices[t + 2];
            indices.AddRange([There(a), There(b), There(c), Here(a), Here(c), Here(b)]);
        }
        foreach (var (a, b) in face.Boundary)
            indices.AddRange([Here(a), Here(b), There(b), Here(a), There(b), There(a)]);

        var room = new Mesh(points, indices).Welded();
        if (room.ComputeSignedVolume() < 0) room.FlipWinding();
        return room.CheckHealth().IsWatertight && room.ComputeSignedVolume() > 0 ? room : null;
    }

    /// <summary>The part with the face's corners moved, or null when something that meets them is not a straight wall or would be turned over.</summary>
    private static Mesh? Slid(Mesh solid, FacePatch face, float by)
    {
        // By place and not by number: a mesh may have a corner of its own for every triangle.
        var corners = new HashSet<Vector3>(face.Triangles.SelectMany(t => Enumerable.Range(t, 3)).Select(i => solid.Positions[solid.Indices[i]]));
        var ofFace = face.Triangles.ToHashSet();
        var shift = face.Normal * by;

        for (int t = 0; t + 2 < solid.Indices.Count; t += 3)
        {
            if (ofFace.Contains(t)) continue;
            Vector3 a = solid.Positions[solid.Indices[t]], b = solid.Positions[solid.Indices[t + 1]], c = solid.Positions[solid.Indices[t + 2]];
            bool ma = corners.Contains(a), mb = corners.Contains(b), mc = corners.Contains(c);
            if (!ma && !mb && !mc) continue;

            var before = Vector3.Cross(b - a, c - a);
            float size = before.Length();
            if (size < 1e-9f) continue;
            if (MathF.Abs(Vector3.Dot(before, face.Normal)) > 1e-3f * size) return null;

            var after = Vector3.Cross((mb ? b + shift : b) - (ma ? a + shift : a), (mc ? c + shift : c) - (ma ? a + shift : a));
            if (Vector3.Dot(before, after) <= 1e-4f * size * size) return null;
        }

        var moved = new Mesh(solid.Positions.Select(p => corners.Contains(p) ? p + shift : p), solid.Indices);
        return moved.CheckHealth().IsPrintable ? moved : null;
    }

    /// <summary>
    /// The part with the face taken out, set down where it is going, and a wall raised to it. No boolean, so
    /// nothing of the part is touched; right only where the way is clear.
    /// </summary>
    private static Mesh? Raised(Mesh solid, FacePatch face, float by)
    {
        var positions = solid.Positions.ToList();
        var ofFace = face.Triangles.ToHashSet();
        var indices = new List<int>();
        for (int t = 0; t + 2 < solid.Indices.Count; t += 3)
            if (!ofFace.Contains(t)) indices.AddRange([solid.Indices[t], solid.Indices[t + 1], solid.Indices[t + 2]]);

        var raised = new Dictionary<int, int>();
        int Up(int v)
        {
            if (raised.TryGetValue(v, out int i)) return i;
            raised[v] = i = positions.Count;
            positions.Add(solid.Positions[v] + face.Normal * by);
            return i;
        }
        foreach (int t in face.Triangles) indices.AddRange([Up(solid.Indices[t]), Up(solid.Indices[t + 1]), Up(solid.Indices[t + 2])]);
        foreach (var (a, b) in face.Boundary) indices.AddRange([a, b, Up(b), a, Up(b), Up(a)]);

        var made = new Mesh(positions, indices).Welded();
        return made.CheckHealth().IsPrintable ? made : null;
    }
}
