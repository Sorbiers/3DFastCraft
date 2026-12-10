using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// The two ways of hollowing that keep the outside as it was: the grid's cavity subtracted, and
/// the model offset inward and subtracted. The grid shell resampled the outside too, so a brick
/// face came back blurred and a flat wall faintly wavy.
/// </summary>
public class HollowMethodTests
{
    private static Mesh Hollowed(Mesh mesh, float wall, HollowMethod method, OpenSide open = OpenSide.None) =>
        MeshHollow.Hollow(mesh, wall, 80, open, default, null, method).Mesh;

    [Fact]
    public void KeepingTheOutsideLeavesEveryCornerOfABoxWhereItWas()
    {
        var box = Primitives.Box(40, 40, 40);
        var shell = Hollowed(box, 3f, HollowMethod.KeepOutside);

        Assert.True(shell.CheckHealth().IsWatertight, shell.CheckHealth().Describe());
        foreach (var corner in box.Positions)
            Assert.Contains(shell.Positions, p => Vector3.Distance(p, corner) < 1e-3f);
        Assert.True(shell.ComputeSignedVolume() < box.ComputeSignedVolume() * 0.5);
    }

    [Fact]
    public void KeepingTheOutsideWithTheTopOpenLeavesTheWallsTheirFullHeight()
    {
        var box = Primitives.Box(40, 40, 40);
        var shell = Hollowed(box, 3f, HollowMethod.KeepOutside, OpenSide.Top);

        Assert.True(shell.CheckHealth().IsWatertight, shell.CheckHealth().Describe());
        Assert.Equal(20f, shell.ComputeBounds().Max.Z, 3);
        // Open: far less than a sealed shell, which would keep a 3 mm lid.
        Assert.True(shell.ComputeSignedVolume() < 40 * 40 * 40 - 33 * 33 * 34);
    }

    [Fact]
    public void ShrinkingABoxRemovesExactlyTheBoxAWallSmaller()
    {
        var result = MeshHollow.Hollow(Primitives.Box(40, 40, 40), 3f, 80, OpenSide.None, default, null, HollowMethod.Shrink);

        Assert.Null(result.Note);
        Assert.True(result.Mesh.CheckHealth().IsWatertight, result.Mesh.CheckHealth().Describe());
        Assert.Equal(34.0 * 34 * 34 / 1000, result.VolumeSavedCm3, 2);
    }

    [Fact]
    public void ShrinkingABoxOpenOnTopTakesTheLidAway()
    {
        var result = MeshHollow.Hollow(Primitives.Box(40, 40, 40), 3f, 80, OpenSide.Top, default, null, HollowMethod.Shrink);

        Assert.Null(result.Note);
        Assert.True(result.Mesh.CheckHealth().IsWatertight, result.Mesh.CheckHealth().Describe());
        Assert.Equal(34.0 * 34 * 37 / 1000, result.VolumeSavedCm3, 2);
    }

    /// <summary>
    /// A fin thinner than two walls cannot be offset inward without folding through itself; the
    /// part comes back as it was, with the reason, rather than with a hole in it.
    /// </summary>
    [Fact]
    public void ShrinkingAPartWithAFinThinnerThanTwoWallsIsRefused()
    {
        var fin = Primitives.Box(60, 2, 20);
        fin = new Mesh(fin.Positions.Select(p => p + new Vector3(30, 0, 0)), fin.Indices);
        var part = ManifoldCsg.Union(Primitives.Box(40, 40, 40), fin)!;

        var result = MeshHollow.Hollow(part, 3f, 80, OpenSide.None, default, null, HollowMethod.Shrink);

        Assert.NotNull(result.Note);
        Assert.Equal(0, result.VolumeSavedCm3);
        Assert.Same(part, result.Mesh);
    }
}
