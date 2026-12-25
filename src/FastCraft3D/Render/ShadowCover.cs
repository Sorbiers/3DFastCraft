using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Render;

/// <summary>
/// How much of the scene the shadows are worked out for.
///
/// The toolkit's own is a hundred millimetres round the middle of the plate, and nothing beyond is in
/// the light's picture at all: a tall part's shadow was cut off short, and a part standing further out
/// cast none. Its automatic cover is worked out once and round what casts alone, and cut them off as well.
/// </summary>
/// <param name="Width">Across the light's picture, which is centred on the middle of the plate.</param>
/// <param name="Bias">How far something has to be behind to be in shadow, as a share of the depth. Too little speckles lit faces; too much parts a shadow from its foot.</param>
public readonly record struct ShadowCover(double Width, double Distance, double Far, double Bias)
{
    public const int Resolution = 2048;

    /// <summary>Kept in steps, so a drag does not change it, and with it the shadow's edge, on every frame.</summary>
    private const float Step = 50f;

    public static ShadowCover For(IEnumerable<Bounds> parts)
    {
        float farthest = 0;
        foreach (var part in parts)
        {
            if (part.IsEmpty) continue;
            farthest = MathF.Max(farthest, Vector3.Max(Vector3.Abs(part.Min), Vector3.Abs(part.Max)).Length());
        }

        double reach = Math.Max(1, Math.Ceiling(farthest / Step)) * Step;

        // A shadow stands where its part does in the light's picture, only further off: by a good way
        // when the light is low. Behind the last of it everything is lit.
        double distance = 2 * reach, far = distance + 5 * reach;
        double pixel = 2 * reach / Resolution;
        return new(2 * reach, distance, far, Math.Max(0.75, 4 * pixel) / far);
    }
}
