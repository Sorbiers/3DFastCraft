using System.Numerics;
using FastCraft3D.Geometry.Drawings;

namespace FastCraft3D.Geometry.Sketches;

/// <summary>
/// A face of a part laid flat under a sketch, to draw on: its outline, its middle on the origin to begin with, and
/// moved and turned from there so that whatever on it matters - a corner, an edge - is where the drawing is easiest.
///
/// Drawn on the plate as any sketch is, and what is made of it then goes to the face as if the face were the
/// plate: extruded it stands on it, revolved about Y it stands on it round the sketch's origin.
/// </summary>
/// <param name="face">The face, in the world.</param>
public sealed class SketchFace(FacePatch face)
{
    private readonly Vector2 middle = (face.Min + face.Max) / 2f;

    /// <summary>The face's edges about its middle.</summary>
    private readonly List<Line2> edges = face.Boundary
        .Select(e => new Line2(face.ToUv(face.Mesh.Positions[e.A]) - (face.Min + face.Max) / 2f, face.ToUv(face.Mesh.Positions[e.B]) - (face.Min + face.Max) / 2f))
        .ToList();

    /// <summary>Where the face's middle is on the sketch, in millimetres.</summary>
    public Vector2 At { get; set; }

    /// <summary>How far it is turned about its middle, in degrees, anticlockwise.</summary>
    public float Turn { get; set; }

    /// <summary>The outline as it lies under the sketch.</summary>
    public IReadOnlyList<Line2> Lines()
    {
        var lie = Lie;
        return edges.Select(e => new Line2(Vector2.Transform(e.A, lie), Vector2.Transform(e.B, lie))).ToList();
    }

    /// <summary>The face itself as it lies there, three corners to a triangle, facing up.</summary>
    public IReadOnlyList<Vector2> Surface()
    {
        var lie = Lie;
        return face.Triangles.SelectMany(t => Enumerable.Range(t, 3))
            .Select(i => Vector2.Transform(face.ToUv(face.Mesh.Positions[face.Mesh.Indices[i]]) - middle, lie)).ToList();
    }

    private Matrix3x2 Lie => Matrix3x2.CreateRotation(Turn * MathF.PI / 180f) * Matrix3x2.CreateTranslation(At);

    /// <summary>
    /// The face as a thin closed sheet about its middle, before it is moved or turned: something for the handles to
    /// be put on. As large as the face where its outline will not close into one.
    /// </summary>
    public Mesh Sheet()
    {
        const float thin = 0.1f;
        var flat = new SketchFace(face).ToWorld();
        return Matrix4x4.Invert(flat, out var back) && SurfaceClone.Extrude(face, thin) is { } sheet
            ? MeshTransform.Transformed(sheet, back)
            : MeshTransform.Transformed(Primitives.Box(MathF.Max(face.Size.X, 1f), MathF.Max(face.Size.Y, 1f), thin), Matrix4x4.CreateTranslation(0, 0, thin / 2f));
    }

    /// <summary>From the sketch's plane, its Z up off the plate, to the face, its Z out of the part.</summary>
    public Matrix4x4 ToWorld()
    {
        float a = Turn * MathF.PI / 180f, cos = MathF.Cos(a), sin = MathF.Sin(a);
        Vector3 x = cos * face.U - sin * face.V, y = sin * face.U + cos * face.V, n = face.Normal;
        Vector3 origin = face.ToLocal(middle) - At.X * x - At.Y * y;
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, n.X, n.Y, n.Z, 0, origin.X, origin.Y, origin.Z, 1);
    }
}
