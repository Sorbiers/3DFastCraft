using System.Numerics;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The merge by winding number, offered when the boolean tears: closed whatever it is given.</summary>
public class WindingMergeTests
{
    private static Mesh Moved(Mesh m, Vector3 by) => new(m.Positions.Select(p => p + by), m.Indices);

    [Fact]
    public void TwoOverlappingCubesComeOutOneClosedSolidOfTheRightVolume()
    {
        var parts = new[] { Primitives.Box(20, 20, 20), Moved(Primitives.Box(20, 20, 20), new Vector3(10, 0, 0)) };
        var made = WindingMerge.Union(parts, 100);

        Assert.NotNull(made);
        Assert.True(made.Mesh.CheckHealth().IsWatertight);
        Assert.Equal(12_000, made.Mesh.ComputeSignedVolume(), 12_000 * 0.03);
        Assert.Equal(30f, made.Mesh.ComputeBounds().Size.X, 0.6f);
        // Corners round off by about a cell; flat faces stay on their planes.
        Assert.InRange(made.FurthestMm, 0f, 1.5f);
        Assert.InRange(made.TypicalMm, 0f, 0.5f);
    }

    [Fact]
    public void ASphereWithAHoleInItStillComesOutClosed()
    {
        var sphere = Primitives.Sphere(15, 48, 24);
        var torn = new Mesh(sphere.Positions, sphere.Indices.Skip(3 * 6));   // six triangles gone
        Assert.False(torn.CheckHealth().IsWatertight);

        var made = WindingMerge.Union([torn, Moved(Primitives.Box(10, 10, 40), new Vector3(0, 0, 5))], 100);

        Assert.NotNull(made);
        Assert.True(made.Mesh.CheckHealth().IsWatertight);
        double sphereVolume = 4.0 / 3 * Math.PI * 15 * 15 * 15;
        Assert.InRange(made.Mesh.ComputeSignedVolume(), sphereVolume, sphereVolume * 1.15);
    }

    [Fact]
    public void WhereRebuildLeaksOutThroughAHoleFuseKeepsTheShape()
    {
        var sphere = Primitives.Sphere(15, 48, 24);
        var torn = new Mesh(sphere.Positions, sphere.Indices.Where((_, i) => i / 3 % 97 != 5));
        Assert.False(torn.CheckHealth().IsWatertight);
        double volume = 4.0 / 3 * Math.PI * 15 * 15 * 15;

        var fused = WindingMerge.Union([torn], 100);
        var rebuilt = VoxelRebuild.Rebuild(torn, 100);

        Assert.NotNull(fused);
        Assert.Equal(volume, fused.Mesh.ComputeSignedVolume(), volume * 0.05);
        Assert.True(Math.Abs(rebuilt.Mesh.ComputeSignedVolume() - volume) > volume * 0.05
                    || !rebuilt.Mesh.CheckHealth().IsWatertight);
    }

    private static Mesh Flipped(Mesh mesh) { var turned = mesh.Clone(); turned.FlipWinding(); return turned; }

    private static Mesh Soup(params Mesh[] parts)
    {
        var soup = new Mesh();
        foreach (var p in parts)
            for (int i = 0; i + 2 < p.Indices.Count; i += 3) soup.AddTriangle(p.Positions[p.Indices[i]], p.Positions[p.Indices[i + 1]], p.Positions[p.Indices[i + 2]]);
        return soup;
    }

    /// <summary>
    /// It took the place of Rebuild's ray, which never minded which way a face looks. This did: a solid inside out
    /// was nothing to it, and one of two took itself away from the other.
    /// </summary>
    [Fact]
    public void WhichWayTheFacesLookDoesNotMatter()
    {
        var box = Primitives.Box(20, 20, 20);
        var ball = Primitives.Sphere(10, 48, 24);
        var turnedHereAndThere = new Mesh(ball.Positions, ball.Indices.Chunk(3).SelectMany((t, i) => i % 5 == 0 ? new[] { t[1], t[0], t[2] } : t));
        foreach (var (name, mesh, volume) in new (string, Mesh, double)[]
        {
            ("inside out", Flipped(box), 8000), ("one of two that overlap", Soup(box, Flipped(Moved(box, new Vector3(10, 0, 0)))), 12000),
            ("one of two apart", Soup(box, Flipped(Moved(box, new Vector3(30, 0, 0)))), 16000), ("here and there", turnedHereAndThere, ball.ComputeSignedVolume()),
            ("the wall of a hollow, which is meant", Soup(box, Flipped(Primitives.Box(12, 12, 12))), 8000 - 1728)
        })
        {
            var made = WindingMerge.Union([mesh], 96);
            Assert.True(made is not null, name);
            Assert.True(made!.Mesh.CheckHealth().IsWatertight, name);
            Assert.True(Math.Abs(made.Mesh.ComputeSignedVolume() - volume) < volume * 0.02, $"{name}: {made.Mesh.ComputeSignedVolume():0} of {volume:0}");
        }
    }

    [Fact]
    public void ACurvedSurfaceComesOutSmoothRatherThanInTerracesAVoxelApart()
    {
        // Left on the grid, the vertices sat half way along its edges and a sphere showed rings.
        var made = WindingMerge.Union([Primitives.Sphere(20, 96, 48)], 100);

        Assert.NotNull(made);
        Assert.True(made.Mesh.CheckHealth().IsWatertight);
        var radii = made.Mesh.Positions.Select(p => p.Length()).ToList();
        Assert.InRange(radii.Max(r => Math.Abs(r - 20f)), 0f, made.VoxelMm * 0.15f);
    }

    [Fact]
    public void AFlatBaseStaysFlatWhenTheSurfaceIsFittedToTheParts()
    {
        var made = WindingMerge.Union([Primitives.Sphere(20, 96, 48)], 100, floorZ: -15f);

        Assert.NotNull(made);
        float lowest = made.Mesh.ComputeBounds().Min.Z;
        var onBase = made.Mesh.Positions.Where(p => p.Z < lowest + made.VoxelMm * 0.5f).ToList();
        Assert.All(onBase, p => Assert.Equal(lowest, p.Z, 0.01f));
        Assert.True(onBase.Count > 50);
    }
}
