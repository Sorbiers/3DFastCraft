using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>A small picture of parts standing on a build plate, drawn without the view.</summary>
public static class PlatePicture
{
    /// <summary>Over the front right corner, and from higher than a file's icon is: how the parts lie beside each other is what is looked for.</summary>
    private static readonly Vector3 From = new(0.50f, -0.75f, 0.85f);


    /// <returns>A PNG, clear round the plate.</returns>
    public static byte[]? Png(IReadOnlyList<(Mesh Mesh, Matrix4x4 Transform, Vector3 Colour)> parts, float width, float depth, int size, bool dark = false)
    {
        var (bed, edge) = dark ? (new Vector3(0.36f, 0.39f, 0.44f), new Vector3(0.55f, 0.61f, 0.69f)) : (new Vector3(0.90f, 0.92f, 0.95f), new Vector3(0.60f, 0.66f, 0.74f));
        // The bed is in it as a part, so that plates are to one scale and a small part looks small.
        const float thick = 2f;
        float rim = MathF.Max(width, depth) * 0.008f;
        List<(Mesh, Vector3)> all =
        [
            (Slab(width, depth, thick, 0, 0, -thick / 2), bed),
            (Slab(width + 2 * rim, rim, thick, 0, (depth + rim) / 2, -thick / 2), edge),
            (Slab(width + 2 * rim, rim, thick, 0, -(depth + rim) / 2, -thick / 2), edge),
            (Slab(rim, depth, thick, (width + rim) / 2, 0, -thick / 2), edge),
            (Slab(rim, depth, thick, -(width + rim) / 2, 0, -thick / 2), edge),
        ];
        all.AddRange(parts.Select(p => (MeshTransform.Transformed(p.Mesh, p.Transform), p.Colour)));
        return MeshThumbnail.Render(all, size, From, null);
    }

    private static Mesh Slab(float x, float y, float z, float atX, float atY, float atZ) =>
        MeshTransform.Transformed(Primitives.Box(x, y, z), Matrix4x4.CreateTranslation(atX, atY, atZ));
}
