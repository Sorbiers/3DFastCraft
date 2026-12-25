using System.Numerics;

namespace FastCraft3D.Geometry.Engraving;

/// <summary>How lettering is laid onto a shape.</summary>
public enum TextProjection
{
    /// <summary>Flat on a face, which is what most lettering wants.</summary>
    Planar,

    /// <summary>Wrapped around the object, for a ring, a barrel or a cup.</summary>
    Cylindrical,

    /// <summary>Wrapped over the object as if onto a ball.</summary>
    Spherical,

    /// <summary>
    /// Round the walls picked on an upright part with flat sides - a box, a house, a hexagonal
    /// tower - as one strip that turns their corners. Picked the whole way round, it closes on itself.
    /// </summary>
    Walls
}

/// <summary>
/// Where a point of flat lettering ends up in space.
///
/// Lettering is laid out flat - that is what a font gives you - and then put onto a shape. Making
/// that a separate step is what lets the same outlines go flat onto a face, round a cylinder, or
/// over a ball, without the letters themselves knowing anything about it.
/// </summary>
public interface IPlacementSurface
{
    /// <param name="uv">Position in the flat layout, in millimetres.</param>
    /// <param name="height">Distance out of the surface: positive stands proud, negative sinks in.</param>
    Vector3 At(Vector2 uv, float height);

    /// <summary>
    /// How far a straight line between two layout points strays from the surface - the gap
    /// between the middle of the chord and the surface under it.
    ///
    /// This is what says whether a step needs breaking up, rather than its length. Length is the
    /// obvious measure and is wrong on a barrel: nothing bends along the axis, so a step straight
    /// up one is already perfect however long it is, while the same step round the barrel is not.
    /// Asking about the gap instead splits only what actually strays, which on ordinary lettering
    /// is the difference between a few thousand triangles and a hundred and fifty thousand.
    /// </summary>
    float Sag(Vector2 from, Vector2 to);

    /// <summary>
    /// How far outside the surface a cutter has to start to be sure of clearing it.
    ///
    /// A boolean handles two faces that meet exactly worst of all, so lettering always starts a
    /// little past the surface. On a face a hair is enough. On anything round it is not: the
    /// object is a many-sided prism pretending to be a barrel, so its real surface wanders either
    /// side of the smooth one the lettering was laid on, and a hair leaves the cutter grazing the
    /// material instead of crossing it. That produced a couple of torn edges every time and the
    /// lettering was refused rather than applied.
    /// </summary>
    float ClearanceMm { get; }

    /// <summary>
    /// How far the object's own surface stands proud of where <see cref="At"/> puts height
    /// nought, and how far it falls short of it - the corners and the flats of a many-sided barrel
    /// laid on as a smooth one. Nought for a face, which is exactly where it says it is.
    ///
    /// A texture field has to clear the one and stay inside the other. Laid a hair off the smooth
    /// barrel, grain round a 60 mm barrel of 32 sides had the bottoms of its grooves crossing the
    /// barrel's corners, which stand a tenth of a millimetre proud of it, and the union fell
    /// back to the slow engine and came back torn after nearly three minutes.
    /// </summary>
    float ProudMm => 0f;

    /// <inheritdoc cref="ProudMm"/>
    float ShortMm => 0f;

    /// <summary>
    /// Where the surface folds between two places across the layout, as lines straight up it: the
    /// corners of the walls a texture goes round. Anything laid on it needs an edge on every one,
    /// or it is laid across the corner on a chord - a brick over the corner of a house came out
    /// with its face cut off at forty-five degrees. None on anything smooth.
    /// </summary>
    IReadOnlyList<float> FoldsAcross(float from, float to) => [];
}

/// <summary>The gap measured for any surface, from nothing but where it puts three points.</summary>
public static class SurfaceSag
{
    /// <summary>
    /// A fiftieth of the radius, which comfortably clears both the flats of a thirty-two sided
    /// barrel and the small amount the lettering itself chords across the curve.
    /// </summary>
    public static float ClearanceFor(float radius) => MathF.Max(radius * 0.02f, 0.05f);

    public static float Of(IPlacementSurface surface, Vector2 from, Vector2 to)
    {
        var onTheSurface = surface.At((from + to) * 0.5f, 0);
        var acrossTheChord = (surface.At(from, 0) + surface.At(to, 0)) * 0.5f;

        return (onTheSurface - acrossTheChord).Length();
    }
}

/// <summary>
/// Flat on a picked face.
///
/// The origin of the layout is the middle of the face, not the face's own origin - that is
/// whichever triangle corner the search happened to start from, which would drop lettering in a
/// corner of the wall rather than the middle of it.
/// </summary>
public sealed class PlanarSurface(FacePatch face) : IPlacementSurface
{
    /// <summary>The face itself, for the one caller that can do better than a boolean on it.</summary>
    public FacePatch Face { get; } = face;

    /// <summary>Where the layout's origin sits in the face's own frame.</summary>
    public Vector2 Middle { get; } = (face.Min + face.Max) * 0.5f;

    public Vector3 At(Vector2 uv, float height) => Face.ToLocal(Middle + uv, height);

    // A straight line in the layout is a straight line on the face, so nothing ever strays.
    public float Sag(Vector2 from, Vector2 to) => 0;

    // The face is exactly where it says it is, so a hair past it is enough.
    public float ClearanceMm => 0.02f;
}

/// <summary>
/// Wrapped around an upright cylinder.
///
/// Across is arc length, so a letter keeps its proportions however big the barrel is, and text
/// long enough to go right round meets itself rather than piling up.
///
/// Given the object's <see cref="SurfaceProfile"/>, heights are measured from its real surface
/// rather than from the circle, so an oval or tapered barrel is cut to an even depth and the
/// cutter never crosses the surface at a shallow angle. Its centre must be the profile's axis.
/// </summary>
public sealed class CylinderSurface(
    Vector3 centre, float radius, float startAngle = 0, SurfaceProfile? profile = null) : IPlacementSurface
{
    public Vector3 At(Vector2 uv, float height)
    {
        float angle = startAngle + (radius > 0 ? uv.X / radius : 0);
        float surface = profile?.RadiusAt(angle, centre.Z + uv.Y) ?? radius;
        float out_ = surface + height;

        return new Vector3(
            centre.X + out_ * MathF.Cos(angle),
            centre.Y + out_ * MathF.Sin(angle),
            centre.Z + uv.Y);
    }

    public float Sag(Vector2 from, Vector2 to) => SurfaceSag.Of(this, from, to);

    public float ClearanceMm => SurfaceSag.ClearanceFor(radius);

    public float ProudMm => profile?.ProudMm ?? 0f;

    public float ShortMm => profile?.ShortMm ?? 0f;
}

/// <summary>
/// Another surface with a placement put on first: the layout slid and turned before it is laid.
///
/// Outlines can be moved before they are laid, and lettering and the flat textures are. A field
/// has no outlines - it is a grid of heights laid point by point - so it is the surface that moves
/// under it instead, which comes to the same thing.
/// </summary>
public sealed class PlacedSurface(IPlacementSurface surface, SurfacePlacement placement) : IPlacementSurface
{
    public Vector3 At(Vector2 uv, float height) => surface.At(placement.Apply(uv), height);

    public float Sag(Vector2 from, Vector2 to) => surface.Sag(placement.Apply(from), placement.Apply(to));

    public float ClearanceMm => surface.ClearanceMm;

    public float ProudMm => surface.ProudMm;

    public float ShortMm => surface.ShortMm;
}

/// <summary>
/// The walls picked round an upright part, unrolled into one strip: across is along the walls,
/// corners and all, and up is up them.
///
/// What a pattern laid on this has is no seam at a corner. A wall of flat faces unrolls exactly,
/// so nothing is stretched, and the pattern goes round each corner without a break, since the
/// corner is only a place on the strip. At a corner the surface it is stood off the walls by is
/// the two walls' offsets joined along their mitre, so the corner is as sharp as the part's is.
/// Picked the whole way round the strip closes on itself, and the pattern meets itself at the
/// click as it does round a barrel.
/// </summary>
public sealed class WallsSurface(WallRun run) : IPlacementSurface
{
    private readonly float middle = (run.Low + run.High) / 2f;

    /// <summary>The walls it goes round, for the places that have to know where the corners are.</summary>
    public WallRun Run { get; } = run;

    /// <summary>Across is along the walls from the middle of the strip; up is up from the middle of the walls.</summary>
    public Vector3 At(Vector2 uv, float height)
    {
        var plan = Run.At(uv.X, height);
        return new Vector3(plan.X, plan.Y, middle + uv.Y);
    }

    public float Sag(Vector2 from, Vector2 to) => SurfaceSag.Of(this, from, to);

    public float ClearanceMm => 0.02f;

    public IReadOnlyList<float> FoldsAcross(float from, float to) => Run.FoldsAcross(from, to);
}

/// <summary>
/// Wrapped over a ball. Across is arc length around the equator, up is arc length towards the
/// pole, so lettering keeps its shape near the middle and gathers as it climbs - which is what
/// happens to anything wrapped over a sphere.
///
/// The starting latitude is where the middle of the lettering sits. Without it every word would
/// be pinned to the equator, and the point of picking a spot on the ball is to letter that spot.
/// </summary>
public sealed class SphereSurface(
    Vector3 centre, float radius, float startAngle = 0, float startLatitude = 0) : IPlacementSurface
{
    public Vector3 At(Vector2 uv, float height)
    {
        if (radius <= 0) return centre;

        float latitude = Math.Clamp(
            startLatitude + uv.Y / radius, -MathF.PI / 2 + 0.001f, MathF.PI / 2 - 0.001f);
        float ring = MathF.Cos(latitude);

        // Across is measured on the ring the letter actually sits on, so a word does not stretch
        // as it climbs away from the equator.
        float angle = startAngle + (ring > 1e-4f ? uv.X / (radius * ring) : 0);
        float out_ = radius + height;

        return new Vector3(
            centre.X + out_ * ring * MathF.Cos(angle),
            centre.Y + out_ * ring * MathF.Sin(angle),
            centre.Z + out_ * MathF.Sin(latitude));
    }

    /// <summary>
    /// Round dots spread evenly over the whole ball, as on a golf ball, in the layout the surface takes.
    ///
    /// Drawn in with the rest of the patterns they went oval on the way up and left both ends bare. Rows
    /// and columns cannot be kept on a ball, and dots do not need them: along a spiral from one pole to
    /// the other, each a golden angle round from the last, they come out near enough as far apart
    /// everywhere, with none on the pole itself, which the layout has no place for.
    /// </summary>
    /// <param name="pitchMm">From the middle of one to the middle of the next.</param>
    /// <param name="lineMm">What is left between them.</param>
    public List<TextShape> Dotted(float pitchMm, float lineMm)
    {
        // The nearest two of N on a ball of radius one are 3.09 over the root of N apart, and most are
        // farther. Taking 3.4 for it puts the nearest at nine tenths of the pitch.
        int count = Math.Clamp((int)MathF.Round(MathF.Pow(3.4f * radius / pitchMm, 2)), 4, SurfaceTexture.MostPads);
        float dot = MathF.Min(pitchMm - lineMm, 0.9f * pitchMm - 0.2f) / 2f / radius;
        if (dot <= 0) return [];

        float golden = MathF.PI * (3f - MathF.Sqrt(5f));
        var made = new List<TextShape>(count);
        for (int i = 0; i < count; i++)
        {
            float z = 1f - (2f * i + 1f) / count;
            float latitude = MathF.Asin(z);
            float round = MathF.IEEERemainder(i * golden, MathF.Tau);

            // Toward a pole the layout is stretched so far that a straight side would come out bent.
            int corners = MathF.Abs(latitude) > 1f ? 32 : 20;
            var loop = new List<Vector2>(corners);
            for (int k = 0; k < corners; k++)
            {
                float a = MathF.Tau * k / corners;
                float up = MathF.Asin(Math.Clamp(z * MathF.Cos(dot) + MathF.Cos(latitude) * MathF.Sin(dot) * MathF.Sin(a), -1f, 1f));
                float across = MathF.Atan2(MathF.Sin(dot) * MathF.Cos(a) * MathF.Cos(latitude), MathF.Cos(dot) - z * MathF.Sin(up));
                loop.Add(new Vector2((round + across) * radius * MathF.Cos(up), (up - startLatitude) * radius));
            }
            made.Add(new TextShape(loop, []));
        }
        return made;
    }

    /// <summary>
    /// A pattern laid out as wide as the ball is round its middle, drawn in toward the poles as the
    /// segments of an orange are, so that it goes round once at every height and meets itself.
    ///
    /// A word keeps its width as it climbs, which is right for a word. A pattern that did wound round the
    /// top more than once and crossed itself: the boolean could not take it, and the way that is left
    /// when it cannot was still at it minutes later. Leaving out what did not fit was tried first, and
    /// left a bare strip down the back.
    /// </summary>
    public List<TextShape> OnMeridians(IReadOnlyList<TextShape> pattern)
    {
        float Latitude(Vector2 p) => startLatitude + p.Y / radius;
        // In steps up the ball, or the long side of a rib would run straight where the ball narrows.
        float step = radius * 0.1f;
        List<Vector2> Drawn(IReadOnlyList<Vector2> loop)
        {
            var made = new List<Vector2>();
            for (int i = 0; i < loop.Count; i++)
            {
                Vector2 from = loop[i], to = loop[(i + 1) % loop.Count];
                int parts = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(to.Y - from.Y) / step));
                for (int k = 0; k < parts; k++)
                {
                    var p = Vector2.Lerp(from, to, k / (float)parts);
                    made.Add(new Vector2(p.X * MathF.Cos(Latitude(p)), p.Y));
                }
            }
            return made;
        }

        return [.. pattern
            .Where(s => s.Outline.All(p => MathF.Abs(Latitude(p)) < MathF.PI / 2 - 0.1f))
            .Select(s => new TextShape(Drawn(s.Outline), s.Holes.Select(h => (IReadOnlyList<Vector2>)Drawn(h)).ToList()))];
    }

    public float Sag(Vector2 from, Vector2 to) => SurfaceSag.Of(this, from, to);

    public float ClearanceMm => SurfaceSag.ClearanceFor(radius);
}
