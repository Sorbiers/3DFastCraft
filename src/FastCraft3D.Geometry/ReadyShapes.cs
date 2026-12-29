using System.Numerics;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Geometry;

/// <summary>The shapes behind Shape... on the Insert tab, in the order they are shown.</summary>
public enum ReadyShape
{
    Star,
    Heart,
    Arrow,
    WavyRibbon,
    Egg,
    Cove,
    FlaredCone,
    Hourglass,
    SpinningTop,
    SodaBottle,
    SodaCan,
    Vase,
    ToolHandle,
    Spring,
    TwistedColumn,
    Brilliant,
    Crystals,
    Die,
    Octahedron,
    Dodecahedron,
    Icosahedron,
    TrefoilKnot,
    MobiusStrip
}

/// <summary>
/// Solids that are tedious or impossible to put together from the plain ones: ready to put on the plate as
/// they are and resize like anything else. They have no settings on purpose - a shape made to numbers is a
/// generator, and belongs in the Library.
///
/// Every one is laid face by face and closed by construction, but for the crystals and the die, which are made
/// through Manifold. All stand on Z = 0 about the Z axis.
/// </summary>
public static class ReadyShapes
{
    private const int Round = 96;

    public static IReadOnlyList<ReadyShape> All { get; } = Enum.GetValues<ReadyShape>();

    /// <summary>What it is called on the plate and in the panel.</summary>
    public static string Name(ReadyShape shape) => shape switch
    {
        ReadyShape.WavyRibbon => "Wavy ribbon",
        ReadyShape.FlaredCone => "Flared cone",
        ReadyShape.SpinningTop => "Spinning top",
        ReadyShape.SodaBottle => "Soda bottle",
        ReadyShape.SodaCan => "Soda can",
        ReadyShape.ToolHandle => "Tool handle",
        ReadyShape.TwistedColumn => "Twisted column",
        ReadyShape.TrefoilKnot => "Trefoil knot",
        ReadyShape.MobiusStrip => "Möbius strip",
        _ => shape.ToString()
    };

    public static string About(ReadyShape shape) => shape switch
    {
        ReadyShape.Star => "Five points, flat",
        ReadyShape.Heart => "Flat, with rounded lobes",
        ReadyShape.Arrow => "A flat block arrow",
        ReadyShape.WavyRibbon => "A strip standing on its edge, bent to and fro",
        ReadyShape.Egg => "Thicker at the bottom, as a real one stands",
        ReadyShape.Cove => "A strip with a quarter round hollow: a molding, or a fillet for an inside corner",
        ReadyShape.FlaredCone => "A cone with a curved side, like the bell of a trumpet",
        ReadyShape.Hourglass => "Narrow at the waist, wide at both ends: a hyperboloid",
        ReadyShape.SpinningTop => "A toy to twirl by its stem",
        ReadyShape.SodaBottle => "With a waist to hold it by, and its cap on. Solid: Hollow makes it an empty one.",
        ReadyShape.SodaCan => "The true size of a 355 ml can, to make a holder or a sleeve round. Solid.",
        ReadyShape.Vase => "Hollow and open at the top",
        ReadyShape.ToolHandle => "For a file, a chisel or a screwdriver. The Library makes one to your sizes, with the hole for the tang in it.",
        ReadyShape.Spring => "Five turns, with flat ends to stand on",
        ReadyShape.TwistedColumn => "Four lobes winding up between two round ends",
        ReadyShape.Brilliant => "A round cut gem with 57 facets",
        ReadyShape.Crystals => "Five pointed crystals grown together",
        ReadyShape.Die => "A cube with its edges and corners rounded off, a die for 6",
        ReadyShape.Octahedron => "Eight triangles, a die for 8",
        ReadyShape.Dodecahedron => "Twelve pentagons, a die for 12",
        ReadyShape.Icosahedron => "Twenty triangles, a die for 20",
        ReadyShape.TrefoilKnot => "A closed ring tied in a knot",
        _ => "A band with a half turn in it: one side, one edge"
    };

    /// <summary>The shape by its name or its id, capitals and spaces aside: "flared cone", "FlaredCone", "Mobius strip".</summary>
    public static ReadyShape? Find(string? text)
    {
        static string Plain(string s) => s.Replace(" ", "").Replace('ö', 'o').Replace('Ö', 'O').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var shape in All)
            if (Plain(shape.ToString()) == Plain(text)) return shape;
        return null;
    }

    public static Mesh Create(ReadyShape shape)
    {
        var made = shape switch
        {
            ReadyShape.Star => Prism(StarOutline(5, 13f, 5.2f), 6f),
            ReadyShape.Heart => Prism(HeartOutline(25f), 6f),
            ReadyShape.Arrow => Prism([new(-15, -4), new(3, -4), new(3, -10), new(15, 0), new(3, 10), new(3, 4), new(-15, 4)], 6f),
            ReadyShape.WavyRibbon => Prism(RibbonOutline(5, 7f, 12f, 3f), 14f),
            ReadyShape.Egg => Egg(),
            ReadyShape.Cove => Cove(20f, 1f, 40f),
            ReadyShape.FlaredCone => FlaredCone(),
            ReadyShape.Hourglass => Hourglass(),
            ReadyShape.SpinningTop => SpinningTop(),
            ReadyShape.SodaBottle => SodaBottle(),
            ReadyShape.SodaCan => SodaCan(),
            ReadyShape.Vase => Vase(),
            ReadyShape.ToolHandle => ToolHandle(HandleForm.Usual),
            ReadyShape.Spring => Spring(20.8f, 1.4f * 2f, 5f, 30.72f),
            ReadyShape.TwistedColumn => TwistedColumn(),
            ReadyShape.Brilliant => Brilliant(),
            ReadyShape.Crystals => Crystals(),
            ReadyShape.Die => Die(),
            ReadyShape.Octahedron => OnAFace([new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)], 14f),
            ReadyShape.Dodecahedron => OnAFace(DodecahedronCorners(), 13f),
            ReadyShape.Icosahedron => OnAFace(IcosahedronCorners(), 13f),
            ReadyShape.TrefoilKnot => TrefoilKnot(),
            _ => MobiusStrip()
        };

        // Laid whichever way round was simplest above, and turned outwards here.
        if (made.ComputeSignedVolume() < 0) made.FlipWinding();
        float low = made.ComputeBounds().Min.Z;
        return MeshTransform.Transformed(made, Matrix4x4.CreateTranslation(0, 0, -low));
    }

    // --- Flat ones -------------------------------------------------------------------------------

    private static List<Vector2> StarOutline(int points, float outer, float inner)
    {
        var loop = new List<Vector2>();
        for (int i = 0; i < 2 * points; i++)
        {
            float a = MathF.PI / 2f + MathF.PI * i / points, r = i % 2 == 0 ? outer : inner;
            loop.Add(new Vector2(r * MathF.Cos(a), r * MathF.Sin(a)));
        }
        return loop;
    }

    private static List<Vector2> HeartOutline(float width)
    {
        const int steps = 120;
        var loop = new List<Vector2>();
        for (int i = 0; i < steps; i++)
        {
            float t = MathF.Tau * i / steps, s = MathF.Sin(t);
            loop.Add(width / 32f * new Vector2(16f * s * s * s,
                13f * MathF.Cos(t) - 5f * MathF.Cos(2 * t) - 2f * MathF.Cos(3 * t) - MathF.Cos(4 * t)));
        }
        return loop;
    }

    /// <summary>A strip of one thickness that goes up and down, with half circles between and round ends.</summary>
    /// <param name="legs">How many times it goes up or down.</param>
    /// <param name="apart">From the middle of one leg to the middle of the next.</param>
    /// <param name="straight">How long a leg is between its bends.</param>
    private static List<Vector2> RibbonOutline(int legs, float apart, float straight, float thick)
    {
        const int bend = 24, end = 12;
        float half = thick / 2f, first = -(legs - 1) * apart / 2f;

        // Along its middle, each point with the way across the strip there; then up one side of it and back by the other.
        var middle = new List<(Vector2 At, Vector2 Across)>();
        for (int leg = 0; leg < legs; leg++)
        {
            float x = first + leg * apart, up = leg % 2 == 0 ? 1f : -1f;
            middle.Add((new(x, -up * straight / 2f), new(-up, 0)));
            middle.Add((new(x, up * straight / 2f), new(-up, 0)));
            if (leg == legs - 1) break;
            for (int i = 1; i < bend; i++)
            {
                float a = MathF.PI * i / bend;
                Vector2 outward = new(-MathF.Cos(a), up * MathF.Sin(a));
                middle.Add((new Vector2(x + apart / 2f, up * straight / 2f) + apart / 2f * outward, up * outward));
            }
        }

        var loop = middle.Select(m => m.At + half * m.Across).ToList();
        Round(middle[^1].At, middle[^1].Across);
        loop.AddRange(middle.AsEnumerable().Reverse().Select(m => m.At - half * m.Across));
        Round(middle[0].At, -middle[0].Across);
        return loop;

        // Half a circle on from the side it is at, to the other.
        void Round(Vector2 at, Vector2 from)
        {
            for (int i = 1; i < end; i++)
            {
                float a = -MathF.PI * i / end, c = MathF.Cos(a), s = MathF.Sin(a);
                loop.Add(at + half * new Vector2(from.X * c - from.Y * s, from.X * s + from.Y * c));
            }
        }
    }

    private static Mesh Prism(IReadOnlyList<Vector2> outline, float height)
    {
        var anticlockwise = Polygon2.SignedArea(outline) > 0 ? outline.ToList() : outline.Reverse().ToList();
        var (points, triangles) = Polygon2.Triangulate(anticlockwise, []);
        var mesh = new Mesh();
        for (int i = 0; i < triangles.Count; i += 3)
        {
            Vector2 a = points[triangles[i]], b = points[triangles[i + 1]], c = points[triangles[i + 2]];
            if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) < 0) (b, c) = (c, b);
            mesh.AddTriangle(new Vector3(a, height), new Vector3(b, height), new Vector3(c, height));
            mesh.AddTriangle(new Vector3(a, 0), new Vector3(c, 0), new Vector3(b, 0));
        }
        for (int i = 0; i < anticlockwise.Count; i++)
        {
            Vector2 a = anticlockwise[i], b = anticlockwise[(i + 1) % anticlockwise.Count];
            mesh.AddTriangle(new Vector3(a, 0), new Vector3(b, 0), new Vector3(b, height));
            mesh.AddTriangle(new Vector3(a, 0), new Vector3(b, height), new Vector3(a, height));
        }
        return mesh.Welded();
    }

    /// <param name="lip">
    /// How thick the two edges are. A true quarter round ends in edges of no thickness, which no printer makes.
    /// </param>
    private static Mesh Cove(float size, float lip, float length)
    {
        const int steps = 32;
        float radius = size - lip;
        var outline = new List<Vector2> { new(0, 0), new(size, 0) };
        for (int i = 0; i <= steps; i++)
        {
            float a = MathF.PI / 2f * i / steps;
            outline.Add(new Vector2(size - radius * MathF.Sin(a), size - radius * MathF.Cos(a)));
        }
        outline.Add(new Vector2(0, size));

        // Drawn as it is seen from the end, then laid along Y with its back upright.
        var along = Prism(outline, length);
        return new Mesh(along.Positions.Select(p => new Vector3(p.X - size / 2f, p.Z - length / 2f, p.Y)), along.Indices);
    }

    // --- Turned ones -----------------------------------------------------------------------------

    /// <summary>
    /// Loops one above another, all with as many points, joined into a skin and closed at each end over the
    /// middle of its loop. A loop shrunk to a point - the tip of an egg - is welded into one.
    /// </summary>
    private static Mesh Skin(IReadOnlyList<IReadOnlyList<Vector3>> loops)
    {
        int n = loops[0].Count;
        var positions = loops.SelectMany(l => l).ToList();
        var indices = new List<int>();
        for (int j = 0; j + 1 < loops.Count; j++) Band(indices, j * n, (j + 1) * n, n, 0);
        Cap(positions, indices, loops[0], 0, flip: true);
        Cap(positions, indices, loops[^1], (loops.Count - 1) * n, flip: false);

        // Which way out is depends on which way round the loops go along the stack, and a spring's go the other way.
        var skin = new Mesh(positions, indices).Welded();
        if (skin.ComputeSignedVolume() < 0) skin.FlipWinding();
        return skin;
    }

    private static void Band(List<int> indices, int low, int high, int n, int shift)
    {
        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n, a = low + i, b = low + k, c = high + (k + shift) % n, d = high + (i + shift) % n;
            indices.AddRange([a, b, c, a, c, d]);
        }
    }

    private static void Cap(List<Vector3> positions, List<int> indices, IReadOnlyList<Vector3> loop, int first, bool flip)
    {
        int middle = positions.Count;
        positions.Add(loop.Aggregate(Vector3.Zero, (sum, p) => sum + p) / loop.Count);
        for (int i = 0; i < loop.Count; i++)
        {
            int a = first + i, b = first + (i + 1) % loop.Count;
            indices.AddRange(flip ? [middle, b, a] : [middle, a, b]);
        }
    }

    private static Vector3[] Ring(float radius, float z, float turn = 0, Func<float, float>? lobes = null, float squash = 1f)
    {
        var ring = new Vector3[Round];
        for (int i = 0; i < Round; i++)
        {
            float a = MathF.Tau * i / Round, r = radius * (lobes?.Invoke(a) ?? 1f);
            ring[i] = new Vector3(r * MathF.Cos(a + turn), squash * r * MathF.Sin(a + turn), z);
        }
        return ring;
    }

    private static Mesh Egg()
    {
        const int steps = 48;
        return Skin(Enumerable.Range(0, steps + 1).Select(i =>
        {
            float t = MathF.PI * i / steps;
            float r = i is 0 or steps ? 0 : 10.8f * MathF.Sin(t) * (1f + 0.16f * MathF.Cos(t));
            return Ring(r, -14f * MathF.Cos(t));
        }).ToList());
    }

    private static Mesh FlaredCone()
    {
        const float foot = 12f, tip = 1.8f, height = 26f;
        var rings = Enumerable.Range(0, 49).Select(i =>
        {
            float u = i / 48f;
            return Ring(tip + (foot - tip) * MathF.Pow(1f - u, 2.6f), height * u);
        }).ToList();
        for (int i = 1; i <= 8; i++)
        {
            float a = MathF.PI / 2f * i / 8f;
            rings.Add(Ring(i == 8 ? 0 : tip * MathF.Cos(a), height + tip * MathF.Sin(a)));
        }
        return Skin(rings);
    }

    private static Mesh Hourglass()
    {
        const float waist = 5f, rim = 12f, half = 13f;
        float c = half / MathF.Sqrt(rim * rim / (waist * waist) - 1f);
        return Skin(Enumerable.Range(0, 49).Select(i =>
        {
            float z = half * (i / 24f - 1f);
            return Ring(waist * MathF.Sqrt(1f + z * z / (c * c)), z);
        }).ToList());
    }

    private static Mesh SpinningTop()
    {
        // From the point it turns on, out to the rim and in again to the stem: how wide, how high.
        Vector2[] side =
        [
            new(0, 0), new(1.2f, 0.5f), new(1.9f, 1.7f), new(2.6f, 3.4f), new(4.4f, 5.4f), new(8.4f, 7.4f), new(12.4f, 9.4f), new(14f, 11.2f),
            new(13.2f, 12.8f), new(9.6f, 14f), new(5.8f, 15.6f), new(3.4f, 18.4f), new(2.5f, 22.4f), new(2.4f, 27f), new(2.6f, 30f), new(2.2f, 31.6f), new(1.2f, 32.4f), new(0, 32.6f)
        ];
        return Skin(Eased(side, 5).Select(p => Ring(p.X, p.Y)).ToList());
    }

    /// <summary>A curve through a few points of a side, each how wide and how high, with so many steps from one to the next.</summary>
    private static List<Vector2> Eased(Vector2[] side, int steps)
    {
        var curve = new List<Vector2>();
        for (int i = 0; i + 1 < side.Length; i++)
        {
            Vector2 a = side[Math.Max(0, i - 1)], b = side[i], c = side[i + 1], d = side[Math.Min(side.Length - 1, i + 2)];
            for (int s = 0; s < steps; s++)
            {
                float u = s / (float)steps;
                var p = 0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * u * u + (3f * b - a - 3f * c + d) * u * u * u);
                curve.Add(new Vector2(MathF.Max(0f, p.X), p.Y));
            }
        }
        curve.Add(side[^1]);
        return curve;
    }

    /// <summary>
    /// A bottle for soda such as any maker's could be. Not the fluted one everybody knows: the outline of that is a
    /// trademark of its own. The collar under the cap widens at 45 degrees, to print without support.
    /// </summary>
    private static Mesh SodaBottle()
    {
        var side = new List<Vector2> { new(27f, 0) };
        side.AddRange(Eased([new(31f, 4f), new(32.5f, 12f), new(32.5f, 55f), new(31f, 76f), new(28.2f, 94f), new(30f, 113f), new(32.5f, 132f), new(31.5f, 148f), new(25.5f, 169f), new(18f, 187f), new(13.8f, 199f), new(13.2f, 204f)], 6));
        // The collar, and the cap.
        side.AddRange([new(16f, 206.8f), new(16f, 208.8f), new(15f, 208.8f), new(15f, 220f), new(14f, 221f)]);
        return Skin(side.Select(p => Ring(p.X, p.Y)).ToList());
    }

    /// <summary>
    /// A 355 ml can: 66.2 mm across and 122.2 tall. Its bottom is flat here, where a real one is hollowed: the hollow
    /// would be a wide roof over nothing on the first layers of a print.
    /// </summary>
    private static Mesh SodaCan()
    {
        const float r = 33.1f, high = 122.2f, lid = high - 3.4f;
        Vector2[] side =
        [
            new(24f, 0), new(25f, 0.8f), new(29f, 5f), new(32f, 9f), new(r, 13f), new(r, 104f), new(32f, 107.5f), new(28.4f, 114f), new(26.6f, 117f), new(26.4f, 118.4f),
            new(27.6f, 119.6f), new(27.9f, 121f), new(27.7f, high), new(26.7f, high), new(25.6f, lid)
        ];
        var can = Skin(side.Select(p => Ring(p.X, p.Y)).ToList());

        // The tab, sunk a little into the lid, with the hole for a finger.
        static List<Vector2> Oval(float wide, float along, float at) => [.. Enumerable.Range(0, 48).Select(i =>
        {
            float a = MathF.Tau * i / 48f;
            return new Vector2(wide / 2f * MathF.Cos(a), at + (along - wide) / 2f * MathF.Sign(MathF.Sin(a)) * (MathF.Abs(MathF.Sin(a)) > 1e-3f ? 1f : 0f) + wide / 2f * MathF.Sin(a));
        })];
        Mesh At(Mesh flat, float z) => MeshTransform.Transformed(flat, Matrix4x4.CreateTranslation(0, 0, z));
        var tab = ManifoldCsg.Subtract(At(Prism(Oval(15f, 25f, 6f), 2.2f), lid - 0.6f), At(Prism(Oval(8f, 10f, 11f), 6f), lid + 0.01f));
        return tab is { TriangleCount: > 0 } && ManifoldCsg.Union(can, tab) is { TriangleCount: > 0 } whole ? whole : throw new InvalidOperationException("The can could not be joined.");
    }

    /// <summary>Up the outside, over the lip and down the inside to its floor.</summary>
    private static Mesh Vase()
    {
        const float wall = 2.2f, floor = 3f;
        var outside = Eased([new(25f, 0), new(29f, 8f), new(39f, 34f), new(42f, 56f), new(35f, 84f), new(23.5f, 108f), new(21f, 121f), new(26f, 138.8f)], 6);
        var inside = outside.Where(p => p.Y > floor + 1f).Select(p => p with { X = p.X - wall }).Reverse().ToList();
        inside.Add(new Vector2(inside[^1].X - 1.5f, floor));
        return Skin([.. outside.Select(p => Ring(p.X, p.Y)), Ring(25.6f, 140f), Ring(24.4f, 140f), .. inside.Select(p => Ring(p.X, p.Y))]);
    }

    /// <summary>
    /// A handle turned about Z, standing on the end the tool goes in, which is flat; the other is rounded for the
    /// palm. The collar is round, for a ferrule, and the grip may be flattened so that it does not turn in the hand.
    /// </summary>
    public static Mesh ToolHandle(HandleForm form)
    {
        var rings = new List<Vector3[]>();
        float edge = MathF.Min(0.6f, form.CollarLength / 4f);
        rings.Add(Ring(form.Collar / 2f - edge, 0));
        rings.Add(Ring(form.Collar / 2f, edge));
        rings.Add(Ring(form.Collar / 2f, form.CollarLength));

        const int grip = 60, butt = 16;
        for (int i = 0; i < grip; i++)
        {
            float z = form.GripFrom + (form.GripTo - form.GripFrom) * i / grip;
            rings.Add(Ring(form.RadiusAt(z), z, squash: form.SquashAt(z)));
        }
        for (int i = 0; i <= butt; i++)
        {
            float z = form.GripTo + (form.Length - form.GripTo) * MathF.Sin(MathF.PI / 2f * i / butt);
            rings.Add(Ring(i == butt ? 0 : form.RadiusAt(z), i == butt ? form.Length : z, squash: form.SquashAt(z)));
        }
        return Skin(rings);
    }

    internal static float Eased(float u)
    {
        u = Math.Clamp(u, 0f, 1f);
        return u * u * (3f - 2f * u);
    }

    private static Mesh TwistedColumn()
    {
        const float end = 10.5f, body = 7.6f, height = 60f, foot = 3f, neck = 7f;
        const int steps = 100;
        float Lobes(float a) => 1f + 0.15f * MathF.Cos(4f * a);

        // The ends widen at 45 degrees or steeper, so that the top one prints without support.
        var rings = new List<Vector3[]> { Ring(end, 0), Ring(end, foot) };
        for (int i = 0; i <= steps; i++)
        {
            float u = i / (float)steps;
            rings.Add(Ring(body, neck + u * (height - 2f * neck), 1.5f * MathF.PI * u, Lobes));
        }
        rings.Add(Ring(end, height - foot, 1.5f * MathF.PI));
        rings.Add(Ring(end, height, 1.5f * MathF.PI));
        return Skin(rings);
    }

    // --- Swept ones ------------------------------------------------------------------------------

    /// <summary>How much of a turn lies flat at each end of a spring: over half, or it tips off it.</summary>
    public const float SpringEnd = 0.58f;

    /// <summary>How far a spring climbs in a turn, between its flat ends.</summary>
    public static float SpringPitch(float turns, float length) => length / (turns - 2f * SpringEnd);

    /// <summary>
    /// The gap where the wire comes round over its own flat end, which is the tightest place in a spring. Under
    /// nought the coils run into each other.
    /// </summary>
    public static float SpringGap(float wire, float turns, float length) => SpringPitch(turns, length) * (1f - SpringEnd) - wire;

    /// <summary>
    /// A compression spring. The first and the last coil lie flat for more than half a turn, or it would rest on the
    /// one point the wire starts at. Their middle is in the plane the spring is cut off at, and what is beyond it is
    /// laid flat into it: any lower, and the wire's own width would fold out as a fin of no thickness.
    /// </summary>
    /// <param name="across">The diameter over the outside of the coils.</param>
    /// <param name="wire">The wire's own diameter.</param>
    /// <param name="turns">All its turns, the flat ends included.</param>
    /// <param name="length">How tall it stands, unloaded.</param>
    public static Mesh Spring(float across, float wire, float turns, float length)
    {
        float radius = (across - wire) / 2f, pitch = SpringPitch(turns, length);
        int perTurn = Math.Clamp((int)(MathF.Tau * across / 2f / 0.8f), 48, 120), steps = (int)MathF.Round(perTurn * turns);
        int round = Math.Clamp((int)(MathF.PI * wire / 0.4f), 12, 32) / 4 * 4;

        var loops = new List<Vector3[]>();
        for (int j = 0; j <= steps; j++)
        {
            float turn = turns * j / steps, a = MathF.Tau * turn;
            float climb = turn > SpringEnd && turn < turns - SpringEnd ? pitch / (MathF.Tau * radius) : 0f;
            Vector3 outward = new(MathF.Cos(a), MathF.Sin(a), 0), ahead = Vector3.Normalize(new Vector3(-MathF.Sin(a), MathF.Cos(a), climb));
            Vector3 up = Vector3.Cross(outward, ahead);
            var middle = radius * outward + new Vector3(0, 0, Math.Clamp(pitch * (turn - SpringEnd), 0f, length));
            var loop = new Vector3[round];
            for (int i = 0; i < round; i++)
            {
                float b = MathF.Tau * i / round;
                var p = middle + wire / 2f * (MathF.Cos(b) * outward + MathF.Sin(b) * up);
                loop[i] = p with { Z = Math.Clamp(p.Z, 0f, length) };
            }
            loops.Add(loop);
        }
        return Skin(loops);
    }

    private static Mesh TrefoilKnot()
    {
        const float ring = 9f, away = 4f, thick = 2.6f;
        const int steps = 288, round = 28;

        Vector3 At(float t) => new((ring + away * MathF.Cos(3 * t)) * MathF.Cos(2 * t), (ring + away * MathF.Cos(3 * t)) * MathF.Sin(2 * t), away * MathF.Sin(3 * t));

        var positions = new List<Vector3>();
        var indices = new List<int>();
        for (int j = 0; j < steps; j++)
        {
            float t = MathF.Tau * j / steps;
            var at = At(t);
            var ahead = Vector3.Normalize(At(t + 1e-2f) - At(t - 1e-2f));

            // Away from the ring it winds round: the one direction that comes back to itself after the whole way.
            var away1 = at - new Vector3(ring * MathF.Cos(2 * t), ring * MathF.Sin(2 * t), 0);
            var side = Vector3.Normalize(away1 - Vector3.Dot(away1, ahead) * ahead);
            var up = Vector3.Cross(ahead, side);
            for (int i = 0; i < round; i++)
            {
                float b = MathF.Tau * i / round;
                positions.Add(at + thick * (MathF.Cos(b) * side + MathF.Sin(b) * up));
            }
            Band(indices, j * round, (j + 1) % steps * round, round, 0);
        }
        return new Mesh(positions, indices).Welded();
    }

    /// <summary>
    /// A flat bar bent into a ring with half a turn in it. Its section is the same turned end for end, so the last
    /// one meets the first half its points along.
    /// </summary>
    private static Mesh MobiusStrip()
    {
        const float ring = 15f, half = 5.5f, thin = 1.2f;
        const int steps = 240, across = 10;

        var section = new List<Vector2>();
        for (int i = 0; i < across; i++) section.Add(new Vector2(half - 2f * half * i / across, thin));
        for (int i = 0; i < across; i++) section.Add(new Vector2(-half + 2f * half * i / across, -thin));
        int n = section.Count;

        var positions = new List<Vector3>();
        var indices = new List<int>();
        for (int j = 0; j < steps; j++)
        {
            float t = MathF.Tau * j / steps, c = MathF.Cos(t / 2f), s = MathF.Sin(t / 2f);
            var outward = new Vector3(MathF.Cos(t), MathF.Sin(t), 0);
            foreach (var p in section) positions.Add((ring + p.X * c - p.Y * s) * outward + new Vector3(0, 0, p.X * s + p.Y * c));
            Band(indices, j * n, (j + 1) % steps * n, n, j == steps - 1 ? n / 2 : 0);
        }
        return new Mesh(positions, indices).Welded();
    }

    // --- Faceted ones ----------------------------------------------------------------------------

    /// <summary>
    /// The round brilliant: a table, eight stars, eight kites and sixteen girdle facets above, sixteen girdle facets
    /// and eight mains below. The corners between are found on the kites' and the mains' own planes, which is what
    /// keeps a facet of four corners flat.
    /// </summary>
    private static Mesh Brilliant()
    {
        const float r = 10f, table = 5.7f, crown = 3.2f, girdle = 0.6f, pavilion = 8.6f;
        float eighth = MathF.Tau / 8f, cos = MathF.Cos(eighth / 2f);
        float star = (table * cos + r) / 2f, low = 0.23f * r;

        Vector3 Polar(float radius, float angle, float z) => new(radius * MathF.Cos(angle), radius * MathF.Sin(angle), z);
        Vector3 T(int k) => Polar(table, k * eighth, crown);
        Vector3 P(int k) => Polar(star, (k + 0.5f) * eighth, crown * (r - star * cos) / (r - table));
        Vector3 G(int j) => Polar(r, j * eighth / 2f, 0);
        Vector3 B(int j) => Polar(r, j * eighth / 2f, -girdle);
        Vector3 Q(int k) => Polar(low, (k + 0.5f) * eighth, -girdle - pavilion * (1f - low * cos / r));
        Vector3 tip = new(0, 0, -girdle - pavilion), inside = new(0, 0, -1);

        var mesh = new Mesh();
        void Facet(params Vector3[] corners)
        {
            for (int i = 1; i + 1 < corners.Length; i++)
            {
                Vector3 a = corners[0], b = corners[i], c = corners[i + 1];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), a - inside) < 0) (b, c) = (c, b);
                mesh.AddTriangle(a, b, c);
            }
        }

        Facet([.. Enumerable.Range(0, 8).Select(T)]);
        for (int k = 0; k < 8; k++)
        {
            Facet(T(k), P(k), T((k + 1) % 8));
            Facet(T(k), P((k + 7) % 8), G(2 * k), P(k));
            Facet(P(k), G(2 * k), G(2 * k + 1));
            Facet(P(k), G(2 * k + 1), G((2 * k + 2) % 16));
            Facet(tip, Q((k + 7) % 8), B(2 * k), Q(k));
            Facet(Q(k), B(2 * k), B(2 * k + 1));
            Facet(Q(k), B(2 * k + 1), B((2 * k + 2) % 16));
        }
        for (int j = 0; j < 16; j++) Facet(G(j), B(j), B((j + 1) % 16), G((j + 1) % 16));
        return mesh.Welded();
    }

    /// <summary>What a cube and a ball have in common. The ball is a little short of the middles of the edges, so none is left sharp.</summary>
    private static Mesh Die() =>
        ManifoldCsg.Intersect(Primitives.Box(20f, 20f, 20f), Primitives.Sphere(13.6f, 128, 64)) is { TriangleCount: > 0 } die
            ? die
            : throw new InvalidOperationException("The die could not be cut.");

    private static Mesh Crystals()
    {
        // Where each stands, how thick and long it is, and how far it leans and which way.
        (float X, float Y, float R, float Long, float Lean, float Way)[] all =
        [
            (0f, 0f, 5f, 30f, 4f, 0.4f), (5f, 2f, 3.4f, 20f, 24f, 0.3f), (-4.5f, 3f, 3.6f, 17f, 26f, 2.6f),
            (-2f, -5f, 3f, 14f, 30f, 4.2f), (4f, -4.5f, 2.6f, 11f, 32f, 5.4f)
        ];
        var grown = all.Select((c, i) =>
        {
            var column = Hexagonal(c.R, c.Long, 0.35f * i);
            var way = new Vector3(-MathF.Sin(c.Way), MathF.Cos(c.Way), 0);
            return MeshTransform.Transformed(column,
                Matrix4x4.CreateFromAxisAngle(way, c.Lean * MathF.PI / 180f) * Matrix4x4.CreateTranslation(c.X, c.Y, 0));
        }).ToList();

        var below = MeshTransform.Transformed(Primitives.Box(80f, 80f, 40f), Matrix4x4.CreateTranslation(0, 0, -20f));
        return ManifoldCsg.UnionAll(grown) is { TriangleCount: > 0 } joined && ManifoldCsg.Subtract(joined, below) is { TriangleCount: > 0 } cut
            ? cut
            : throw new InvalidOperationException("The crystals could not be joined.");
    }

    /// <summary>One crystal, begun below the plate so that a leaning one still reaches it all round, its point off the middle.</summary>
    private static Mesh Hexagonal(float radius, float length, float turn)
    {
        Vector3[] Loop(float r, float z) => [.. Enumerable.Range(0, 6).Select(i =>
            new Vector3(r * MathF.Cos(turn + MathF.Tau * i / 6f), r * MathF.Sin(turn + MathF.Tau * i / 6f), z))];

        var point = new Vector3(0.18f * radius, 0.1f * radius, length);
        return Skin([Loop(radius, -8f), Loop(0.94f * radius, length - 1.4f * radius), [.. Enumerable.Repeat(point, 6)]]);
    }

    private static List<Vector3> IcosahedronCorners()
    {
        float g = (1f + MathF.Sqrt(5f)) / 2f;
        var corners = new List<Vector3>();
        foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -g, g })
                corners.AddRange([new(0, a, b), new(a, b, 0), new(b, 0, a)]);
        return corners;
    }

    private static List<Vector3> DodecahedronCorners()
    {
        float g = (1f + MathF.Sqrt(5f)) / 2f;
        var corners = new List<Vector3>();
        foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -1f, 1f })
            {
                corners.AddRange([new(a, b, -1), new(a, b, 1)]);
                corners.AddRange([new(0, a / g, b * g), new(a / g, b * g, 0), new(b * g, 0, a / g)]);
            }
        return corners;
    }

    /// <summary>The solid with these corners, <paramref name="radius"/> from its middle to each, turned to stand on one of its faces.</summary>
    private static Mesh OnAFace(IReadOnlyList<Vector3> corners, float radius)
    {
        var at = corners.Select(c => radius * Vector3.Normalize(c)).ToList();
        var faces = ConvexHull.Build(at);
        var (a, b, c) = faces[0];
        var facing = Vector3.Normalize(Vector3.Cross(at[b] - at[a], at[c] - at[a]));

        // And round a little, or an octahedron seen from the front corner passes for a pyramid.
        var turn = MeshTransform.RotationBetween(facing, -Vector3.UnitZ) * Matrix4x4.CreateRotationZ(0.45f);
        return new Mesh(at.Select(p => Vector3.Transform(p, turn)), faces.SelectMany(f => new[] { f.A, f.B, f.C })).Welded();
    }
}

/// <summary>The form of a turned tool handle, in millimetres.</summary>
/// <param name="Length">From the collar's flat end to the top of the rounded one.</param>
/// <param name="Thickness">At its fullest.</param>
/// <param name="Collar">The diameter of the round part a ferrule goes on.</param>
/// <param name="CollarLength">How long that part is.</param>
/// <param name="Flattened">How much thinner the grip is one way than the other, as a share.</param>
public readonly record struct HandleForm(float Length, float Thickness, float Collar, float CollarLength, float Flattened)
{
    public static HandleForm Usual => new(106f, 28f, 16f, 14.6f, 0.14f);

    /// <summary>Where the shoulder over the collar ends and the grip begins. At 45 degrees, to print without support.</summary>
    public float GripFrom => CollarLength + Shoulder - Collar / 2f;

    /// <summary>Where the rounding for the palm begins.</summary>
    public float GripTo => Length - Butt;

    /// <summary>The radius of the step that keeps a ferrule from sliding up the grip.</summary>
    public float Shoulder => Collar / 2f * 1.175f;
    private float Fullest => Thickness / 2f;
    private float Butt => MathF.Max(Shoulder, Fullest * 0.857f);

    /// <summary>The slim part behind the shoulder, for the finger and thumb.</summary>
    private float Neck => Collar / 2f + 0.1f * (Fullest - Collar / 2f);

    public float RadiusAt(float z)
    {
        if (z <= CollarLength) return Collar / 2f;
        if (z < GripFrom) return Collar / 2f + (z - CollarLength);
        if (z >= GripTo)
        {
            float up = Math.Clamp((z - GripTo) / Butt, 0f, 1f);
            return Butt * MathF.Sqrt(1f - up * up);
        }

        float u = (z - GripFrom) / (GripTo - GripFrom);
        return u < 0.256f ? Between(Shoulder, Neck, u / 0.256f)
             : u < 0.641f ? Between(Neck, Fullest, (u - 0.256f) / 0.385f)
             : Between(Fullest, Butt, (u - 0.641f) / 0.359f);
    }

    /// <summary>How deep the section is front to back, as a share of its width: round at the shoulder, and flatter from there.</summary>
    public float SquashAt(float z) => 1f - Flattened * ReadyShapes.Eased((z - GripFrom) / (0.4f * (GripTo - GripFrom)));

    private static float Between(float from, float to, float u) => from + ReadyShapes.Eased(u) * (to - from);
}
