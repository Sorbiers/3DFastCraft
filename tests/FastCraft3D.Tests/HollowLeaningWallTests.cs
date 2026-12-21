using System.Numerics;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Hollowing with a side open where the walls do not stand square to it. The opening was drilled
/// straight out from the whole cavity, which took every wall leaning in over it: a twisted cup came
/// back as claws, closed and so reported as sound. Watertight is no test of this, so these look for
/// the wall itself, all the way round and up to the rim.
/// </summary>
public class HollowLeaningWallTests
{
    private const float Wall = 2.4f;

    private static Mesh Shape(string name) => name switch
    {
        "hexagon" => Primitives.Prism(35, 100, 6),
        "hexagon 30" => MeshDeform.Twist(Primitives.Prism(35, 100, 6), 30),
        "hexagon 60" => MeshDeform.Twist(Primitives.Prism(35, 100, 6), 60),
        "hexagon 150" => MeshDeform.Twist(Primitives.Prism(35, 100, 6), 150),
        "hexagon -60" => MeshDeform.Twist(Primitives.Prism(35, 100, 6), -60),
        "box 45" => MeshDeform.Twist(Primitives.Box(60, 40, 70), 45),
        "box 90" => MeshDeform.Twist(Primitives.Box(60, 40, 70), 90),
        "narrowing" => Tapered(0.5f),
        "widening" => Tapered(1.8f),
        "cone" => Primitives.Cone(30, 60, 48),
        "pyramid" => Primitives.Pyramid(60, 60),
        "sphere" => Primitives.Sphere(30, 48, 24),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private static Mesh Tapered(float top)
    {
        var prism = Primitives.Prism(25, 60, 32);
        var b = prism.ComputeBounds();
        return new Mesh(prism.Positions.Select(p =>
        {
            float s = 1 + (top - 1) * (p.Z - b.Min.Z) / b.Size.Z;
            return new Vector3(p.X * s, p.Y * s, p.Z);
        }), prism.Indices);
    }

    [Theory]
    [InlineData("hexagon", OpenSide.Top)]
    [InlineData("hexagon 30", OpenSide.Top)]
    [InlineData("hexagon 60", OpenSide.Top)]
    [InlineData("hexagon 60", OpenSide.Bottom)]
    [InlineData("hexagon 150", OpenSide.Top)]
    [InlineData("hexagon -60", OpenSide.Top)]
    [InlineData("box 45", OpenSide.Top)]
    [InlineData("box 90", OpenSide.Bottom)]
    [InlineData("narrowing", OpenSide.Top)]
    [InlineData("narrowing", OpenSide.Bottom)]
    [InlineData("widening", OpenSide.Top)]
    [InlineData("cone", OpenSide.Top)]
    [InlineData("cone", OpenSide.Bottom)]
    [InlineData("pyramid", OpenSide.Top)]
    [InlineData("sphere", OpenSide.Top)]
    [InlineData("sphere", OpenSide.Left)]
    public void AnOpenSideTakesTheSkinAndLeavesTheLeaningWalls(string name, OpenSide side)
    {
        var solid = Shape(name);
        var result = MeshHollow.Hollow(solid, Wall, 100, side, default, null, HollowMethod.KeepOutside);

        Assert.Null(result.Note);
        Assert.True(result.Mesh.CheckHealth().IsWatertight, result.Mesh.CheckHealth().Describe());

        var outward = side switch
        {
            OpenSide.Top => Vector3.UnitZ,
            OpenSide.Bottom => -Vector3.UnitZ,
            _ => -Vector3.UnitX
        };

        var centre = solid.ComputeBounds().Center;
        Assert.True(Crossings(result.Mesh, centre + new Vector3(0.013f, 0.017f, 0.011f), outward) == 0, "it did not open");

        // The tip of a cone or pyramid is what its opening takes, so the wall is looked for below it.
        bool pointed = (name is "cone" or "pyramid") && side == OpenSide.Top;
        float end = solid.Positions.Max(p => Vector3.Dot(p, outward)) - (pointed ? 12f : 0.3f);

        // In from a leaning side is also past the end of the part, close to its other end.
        var probes = WallProbes(solid, outward, end).Where(p => Inside(solid, p)).ToList();
        Assert.True(probes.Count > 40, $"only {probes.Count} probes");

        var missing = probes.Where(p => !Inside(result.Mesh, p)).ToList();
        Assert.True(missing.Count == 0, $"no wall at {missing.Count} of {probes.Count}, first {missing.FirstOrDefault()}");
    }

    /// <summary>Points in the middle of the wall, all over the sides of the solid. Not deeper: the cavity is only
    /// good to about a grid step. A face tilted past sixty degrees from the opening counts as a side.</summary>
    private static IEnumerable<Vector3> WallProbes(Mesh solid, Vector3 outward, float end)
    {
        var all = new List<Vector3>();
        for (int i = 0; i < solid.Indices.Count; i += 3)
        {
            var a = solid.Positions[solid.Indices[i]];
            var b = solid.Positions[solid.Indices[i + 1]];
            var c = solid.Positions[solid.Indices[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.Length() < 1e-5f) continue;
            normal = Vector3.Normalize(normal);
            if (MathF.Abs(Vector3.Dot(normal, outward)) > 0.5f) continue;

            int n = Math.Clamp((int)(Vector3.Distance(a, b) + Vector3.Distance(a, c)) / 8, 2, 12);
            for (int i1 = 0; i1 < n; i1++)
            for (int i2 = 0; i1 + i2 < n; i2++)
            {
                float u = (i1 + 0.33f) / n, v = (i2 + 0.33f) / n;
                var p = a + (b - a) * u + (c - a) * v - normal * (Wall * 0.5f);
                if (Vector3.Dot(p, outward) < end) all.Add(p);
            }
        }

        int step = Math.Max(1, all.Count / 120);
        return all.Where((_, i) => i % step == 0);
    }

    // Two ways out, because a ray through the very edge between two triangles counts wrong.
    private static bool Inside(Mesh mesh, Vector3 p) =>
        Crossings(mesh, p, Vector3.Normalize(new Vector3(0.531f, 0.297f, 0.793f))) % 2 == 1 ||
        Crossings(mesh, p, Vector3.Normalize(new Vector3(-0.347f, 0.811f, -0.471f))) % 2 == 1;

    private static int Crossings(Mesh mesh, Vector3 from, Vector3 along)
    {
        int count = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Positions[mesh.Indices[i]];
            var e1 = mesh.Positions[mesh.Indices[i + 1]] - a;
            var e2 = mesh.Positions[mesh.Indices[i + 2]] - a;
            var h = Vector3.Cross(along, e2);
            float det = Vector3.Dot(e1, h);
            if (MathF.Abs(det) < 1e-12f) continue;
            var s = from - a;
            float u = Vector3.Dot(s, h) / det;
            if (u < 0 || u > 1) continue;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(along, q) / det;
            if (v < 0 || u + v > 1) continue;
            if (Vector3.Dot(e2, q) / det > 0) count++;
        }

        return count;
    }
}
