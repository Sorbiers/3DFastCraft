using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Engraving;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// A texture wrapped round a tower of a castle goes round the tower.
///
/// ChatGPT, texturing a castle it had joined into one part, reported that the round towers
/// could not take stone: the wrap's axis was the middle of the whole castle, so the texture was
/// wound round the castle rather than the tower clicked.
/// </summary>
public class BarrelTests
{
    /// <summary>A wall 60 long and 20 high, with a round tower 8 in radius and 30 high at its +X end.</summary>
    private static Mesh WallWithTower()
    {
        var wall = MeshTransform.Transformed(Primitives.Box(60f, 10f, 20f), Matrix4x4.CreateTranslation(0f, 0f, 10f));
        var tower = MeshTransform.Transformed(Primitives.Prism(8f, 30f, 32), Matrix4x4.CreateTranslation(30f, 0f, 15f));
        return CsgSolid.Union(wall, tower);
    }

    [Fact]
    public void ATowerJoinedToAWallIsFoundRoundItsOwnAxis()
    {
        var barrel = Barrel.Find(WallWithTower(), new Vector3(30f, -8f, 10f));

        Assert.NotNull(barrel);
        Assert.Equal(30f, barrel.Axis.X, 0.1f);
        Assert.Equal(0f, barrel.Axis.Y, 0.1f);
        Assert.Equal(8f, barrel.Radius, 0.1f);
        Assert.Equal(0f, barrel.Low, 0.1f);
        Assert.Equal(30f, barrel.High, 0.1f);
    }

    [Fact]
    public void ATowerIsFoundAboveTheWallItStandsIn()
    {
        var barrel = Barrel.Find(WallWithTower(), new Vector3(38f, 0f, 25f));

        Assert.NotNull(barrel);
        Assert.Equal(30f, barrel.Axis.X, 0.1f);
        Assert.Equal(8f, barrel.Radius, 0.1f);
    }

    [Fact]
    public void ABarrelOnItsOwnIsFoundRoundItsMiddle()
    {
        var barrel = Barrel.Find(Primitives.Prism(10f, 20f, 48), new Vector3(0f, -10f, 0f));

        Assert.NotNull(barrel);
        Assert.True(barrel.Axis.Length() < 0.05f);
    }

    [Fact]
    public void AFlatWallIsNoBarrel() =>
        Assert.Null(Barrel.Find(WallWithTower(), new Vector3(0f, -5f, 10f)));

    [Fact]
    public void TheSurfaceRoundATowerIsMeasuredOnTheTowerAlone()
    {
        var castle = WallWithTower();
        var barrel = Barrel.Find(castle, new Vector3(30f, -8f, 10f))!;
        var bounds = barrel.Around(castle).ComputeBounds();

        // The far end of the wall, 60 mm off, is not reached across to.
        Assert.True(bounds.Min.X > 18f, $"reached to x = {bounds.Min.X}");
        Assert.True(bounds.Max.X < 40.5f);
    }
}
