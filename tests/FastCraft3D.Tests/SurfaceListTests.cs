using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What a part has on it, told to somebody who cannot see it: what they would point at, and where it is.</summary>
public class SurfaceListTests
{
    private static Mesh At(Mesh m, float x, float y, float z) => new(m.Positions.Select(p => p + new Vector3(x, y, z)), m.Indices);

    /// <summary>120 x 60 x 10, standing at nought.</summary>
    private static Mesh Plate() => At(Primitives.Box(120, 60, 10), 0, 0, 5);

    private static Mesh Drill(float radius, float x, float y, float bottom, float top, int sides = 48) =>
        At(Primitives.Prism(radius, top - bottom, sides), x, y, (bottom + top) / 2);

    private static void Near(Vector3 wanted, Vector3 got, float within = 0.02f) =>
        Assert.True(Vector3.Distance(wanted, got) <= within, $"wanted {wanted}, got {got}");

    [Fact]
    public void ABoxHasItsSixFacesTheBiggestFirst()
    {
        var list = SurfaceList.Of(Plate());

        Assert.Equal(6, list.Faces.Count);
        Assert.Empty(list.Holes);
        Assert.Empty(list.Rounds);
        Assert.Equal(7200, list.Faces[0].Area, 1);
        var top = list.Faces.Single(f => f.Normal.Z > 0.9f);
        Near(new Vector3(0, 0, 10), top.Middle);
        Assert.Equal(top.Middle, top.On);
        Assert.Equal(120, MathF.Max(top.Size.X, top.Size.Y), 2);
    }

    [Theory]
    [InlineData(3f, 20f, 10f, 0f, true)]
    [InlineData(4f, -30f, -12f, 6f, false)]
    public void AHoleIsListedWhereItIsAndAsDeepAsItGoes(float radius, float x, float y, float floor, bool through)
    {
        var part = ManifoldCsg.Subtract(Plate(), Drill(radius, x, y, through ? -1 : floor, 11))!;

        var hole = Assert.Single(SurfaceList.Of(part).Holes);

        Near(new Vector3(x, y, 10), hole.Centre);
        Near(Vector3.UnitZ, hole.Normal);
        Assert.Equal(2 * radius, hole.Diameter, 2);
        Assert.Equal(0, hole.Bore);
        Assert.Equal(10 - floor, hole.Depth, 2);
        Assert.Equal(through, hole.IsThrough);

        // What it is for: the wall it gives is one Edit hole takes.
        Assert.NotNull(HoleEdit.Find(part, hole.On, hole.OnNormal, out string? refusal));
        Assert.Null(refusal);
    }

    [Fact]
    public void AFaceWithAHoleInItsMiddleIsClickedBesideTheHole()
    {
        var part = ManifoldCsg.Subtract(Plate(), Drill(8, 0, 0, -1, 11))!;

        var top = SurfaceList.Of(part).Faces.Single(f => f.Normal.Z > 0.9f);

        Near(new Vector3(0, 0, 10), top.Middle);
        Assert.True(new Vector2(top.On.X, top.On.Y).Length() > 7.9f);
        Assert.NotNull(FacePatch.Find(part, top.On, top.Normal));
    }

    [Fact]
    public void AScrewHeadsHoleSaysHowNarrowItGetsAndASquareOneHasNoDiameter()
    {
        var screw = ManifoldCsg.SubtractAll(Plate(), [Drill(2, 0, 0, -1, 11), Drill(4, 0, 0, 6, 11)])!;
        var hole = Assert.Single(SurfaceList.Of(screw).Holes);
        Assert.Equal(8, hole.Diameter, 2);
        Assert.Equal(4, hole.Bore, 1);
        Assert.True(hole.IsThrough);

        var square = ManifoldCsg.Subtract(Plate(), At(Primitives.Box(15, 9, 8), 10, 5, 10))!;
        var pocket = Assert.Single(SurfaceList.Of(square).Holes);
        Assert.Equal(0, pocket.Diameter);
        Assert.Equal(15, pocket.Size.X + pocket.Size.Y - 9, 2);
        Assert.Equal(4, pocket.Depth, 2);
        Assert.False(pocket.IsThrough);
        Near(new Vector3(10, 5, 10), pocket.Centre);
    }

    [Fact]
    public void ARoundPartIsOneRoundFaceAndNotAHundredFlatOnes()
    {
        var pin = ManifoldCsg.Union(Plate(), Drill(5, 30, 0, 9, 25, 100))!;

        var list = SurfaceList.Of(pin);

        var round = Assert.Single(list.Rounds);
        Assert.Equal(10, round.Diameter, 1);
        Assert.False(round.IsHole);
        Near(new Vector3(30, 0, round.Middle.Z), round.Middle);
        // The plate's six and the pin's end.
        Assert.Equal(7, list.Faces.Count);
        Assert.Empty(list.Holes);
    }

    /// <summary>Two holes in the side of a bar, and one drilled across a rod, which opens on nothing flat.</summary>
    [Fact]
    public void HolesInASideAndAcrossARodAreFoundToo()
    {
        static Mesh Along(Mesh m, float x, float z) => new(m.Positions.Select(p => new Vector3(p.X + x, -p.Z, p.Y + z)), m.Indices);
        var side = ManifoldCsg.SubtractAll(Plate(), [Along(Primitives.Prism(2, 80, 48), -20, 5), Along(Primitives.Prism(2, 80, 48), 20, 5)])!;
        var holes = SurfaceList.Of(side).Holes;
        Assert.Equal(2, holes.Count);
        Assert.All(holes, h => Assert.Equal(60, h.Depth, 1));

        var rod = ManifoldCsg.Subtract(Drill(10, 0, 0, 0, 40, 100), Along(Primitives.Prism(2, 80, 48), 0, 20))!;
        var list = SurfaceList.Of(rod);
        Assert.Empty(list.Holes);
        Assert.Contains(list.Rounds, r => r.IsHole && MathF.Abs(r.Diameter - 4) < 0.1f);
        Assert.Contains(list.Rounds, r => !r.IsHole && MathF.Abs(r.Diameter - 20) < 0.1f);
    }

    [Fact]
    public void ABoxWithRoundedEdgesStillHasItsFacesAndABallHasNone()
    {
        var rounded = SurfaceList.Of(RoundedPrimitives.RoundedBox(40, 30, 20, 3));
        Assert.True(rounded.Faces.Count >= 6);
        Assert.Equal([34f * 24, 34f * 24], rounded.Faces.Take(2).Select(f => MathF.Round(f.Area)));
        Assert.Empty(rounded.Rounds);

        var ball = SurfaceList.Of(Primitives.Create(PrimitiveKind.Sphere, segments: 100));
        Assert.True(ball.Faces.Count < 5, $"{ball.Faces.Count} faces");
        Assert.Empty(ball.Holes);
    }
}
