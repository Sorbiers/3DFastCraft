using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>A hole already in a part, moved, resized and closed by its wall.</summary>
public class HoleEditTests
{
    private static Mesh Moved(Mesh m, float x, float y, float z) =>
        new(m.Positions.Select(p => p + new Vector3(x, y, z)), m.Indices);

    private static Mesh Box(float sx, float sy, float sz, float x, float y, float z) => Moved(Primitives.Box(sx, sy, sz), x, y, z);

    /// <summary>100 x 20 x 6, standing on the plate, with something cut out of it.</summary>
    private static Mesh Bar(params Mesh[] cutters) =>
        cutters.Length == 0 ? Box(100, 20, 6, 0, 0, 3) : ManifoldCsg.SubtractAll(Box(100, 20, 6, 0, 0, 3), cutters)!;

    private static Mesh Drill(float radius, float x, float y, float bottom = -1, float height = 10, int sides = 48) =>
        Moved(Primitives.Prism(radius, height, sides), x, y, bottom + height / 2);

    /// <summary>Whether there is material at a place, asked by cutting a speck out of it.</summary>
    private static bool Solid(Mesh mesh, float x, float y, float z) =>
        ManifoldCsg.Intersect(mesh, Box(0.2f, 0.2f, 0.2f, x, y, z)) is { TriangleCount: > 0 };

    private static HoleEdit Take(Mesh part, float radius, float x, float y, float z = 3)
    {
        var hole = HoleEdit.Find(part, new Vector3(x + radius, y, z), -Vector3.UnitX, out string? refusal);
        Assert.True(hole is not null, refusal);
        return hole!;
    }

    private static void Sound(Mesh? mesh, string? said = null) =>
        Assert.True(mesh is not null && mesh.CheckHealth().IsWatertight, said ?? mesh?.CheckHealth().Describe());

    [Fact]
    public void AHoleTakenOutLeavesThePartAsIfItHadNeverBeenDrilled()
    {
        var part = Bar(Drill(4, -30, 0), Drill(4, 30, 0));
        var closed = Take(part, 4, -30, 0).Removed();

        Sound(closed);
        Assert.Equal(Bar(Drill(4, 30, 0)).ComputeSignedVolume(), closed.ComputeSignedVolume(), 0.5);
        Assert.True(Solid(closed, -30, 0, 3));
        Assert.False(Solid(closed, 30, 0, 3)); // the other hole is let alone

        // And no web of slivers where it was: a bar never drilled is twelve triangles.
        Assert.True(Take(Bar(Drill(4, 0, 0)), 4, 0, 0).Removed().TriangleCount <= 20);
    }

    [Theory]
    [InlineData(12, 0)]
    [InlineData(3, 0)] // over where it already was, in part
    [InlineData(-7, 4)]
    [InlineData(0.1f, 0)]
    public void AThroughHoleGoesThroughWhereItWasPutAndNowhereElse(float x, float y)
    {
        var part = Bar(Drill(4, -30, 0));
        var hole = Take(part, 4, -30, 0);
        Assert.True(hole.IsThrough);
        Assert.Equal(8, hole.Diameter, 0.05);

        var result = hole.Changed(new Vector2(x, y));

        Sound(result.Mesh, result.Said);
        Assert.Null(result.Said);
        Assert.Equal(part.ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 0.5);
        foreach (float z in new[] { 0.2f, 3f, 5.8f }) Assert.False(Solid(result.Mesh, -30 + x, y, z));
        if (x >= 12) Assert.True(Solid(result.Mesh, -30, 0, 3));
    }

    [Fact]
    public void AHoleWithAFloorKeepsItsDepth()
    {
        var part = Bar(Drill(3, 0, 0, bottom: 2));
        var hole = Take(part, 3, 0, 0, 4);
        Assert.False(hole.IsThrough);
        Assert.Equal(4, hole.Depth, 0.01);

        var result = hole.Changed(new Vector2(20, 0));

        Sound(result.Mesh, result.Said);
        Assert.Equal(part.ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 0.5);
        Assert.True(Solid(result.Mesh, 20, 0, 1.5f));
        Assert.False(Solid(result.Mesh, 20, 0, 2.5f));
        Assert.True(Solid(hole.Removed(), 0, 0, 4));
    }

    [Theory]
    [InlineData(3f)]
    [InlineData(14f)]
    public void ARoundHoleTakesANewDiameterWhereItIs(float diameter)
    {
        var result = Take(Bar(Drill(4, 0, 0)), 4, 0, 0).Changed(Vector2.Zero, diameter);

        Sound(result.Mesh, result.Said);
        Assert.Equal(Bar(Drill(diameter / 2, 0, 0)).ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 1.0);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void AHoleWithFlatSidesIsMovedAsItIs(int sides)
    {
        var part = Bar(Drill(5, 0, 0, sides: sides));

        // The middle of one flat side: its corners come from where the prism really has them.
        var corners = Primitives.Prism(5, 1, sides).Positions
            .Where(p => p.Z > 0 && new Vector2(p.X, p.Y).Length() > 1)
            .DistinctBy(p => (MathF.Round(p.X, 2), MathF.Round(p.Y, 2)))
            .OrderBy(p => MathF.Atan2(p.Y, p.X)).ToList();
        var middle = (corners[0] + corners[1]) / 2;
        middle.Z = 0;
        var hole = HoleEdit.Find(part, middle with { Z = 3 }, -Vector3.Normalize(middle), out string? refusal);
        Assert.True(hole is not null, refusal);
        Assert.False(hole!.IsRound);

        var result = hole.Changed(new Vector2(20, 0));

        Sound(result.Mesh, result.Said);
        Assert.Equal(part.ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 0.5);
        Assert.False(Solid(result.Mesh, 20, 0, 3));
        Assert.True(Solid(result.Mesh, 0, 0, 3));
    }

    [Fact]
    public void AThroughHoleStillGoesThroughWhereThePartIsThicker()
    {
        var part = ManifoldCsg.Subtract(ManifoldCsg.Union(Bar(), Box(30, 20, 20, 35, 0, -4))!, Drill(4, -30, 0))!;

        var result = Take(part, 4, -30, 0).Changed(new Vector2(65, 0));

        Sound(result.Mesh, result.Said);
        foreach (float z in new[] { 5.5f, 0f, -8f, -13.5f }) Assert.False(Solid(result.Mesh!, 35, 0, z));
    }

    [Fact]
    public void AHoleMovedOverAGapDoesNotReachTheLegPastIt()
    {
        // Twelve thick at the hole; at the far end two legs three thick with a gap between.
        var part = ManifoldCsg.SubtractAll(Box(100, 20, 12, 0, 0, 6),
            [Drill(4, -30, 0, height: 20), Box(40, 30, 6, 40, 0, 6)])!;

        var result = Take(part, 4, -30, 0, 6).Changed(new Vector2(65, 0));

        Sound(result.Mesh, result.Said);
        Assert.False(Solid(result.Mesh!, 35, 0, 10.5f));
        Assert.True(Solid(result.Mesh!, 35, 0, 2.5f));
    }

    [Fact]
    public void AHoleIsNotCutOffTheFaceNorUnderSomethingStandingOnIt()
    {
        var part = Bar(Drill(4, -30, 0));
        Assert.Null(Take(part, 4, -30, 0).Changed(new Vector2(0, 40)).Mesh);

        var bossed = ManifoldCsg.Union(part, Box(10, 10, 10, 20, 0, 10))!;
        var under = Take(bossed, 4, -30, 0).Changed(new Vector2(43, 0));
        Assert.Null(under.Mesh);
        Assert.Contains("raised", under.Said);

        var notch = Take(part, 4, -30, 0).Changed(new Vector2(0, 9));
        Sound(notch.Mesh, notch.Said);
        Assert.Contains("edge", notch.Said);
    }

    [Fact]
    public void WhatCannotBeSlidAlongAFlatFaceIsRefusedAndSaysWhy()
    {
        Assert.Null(HoleEdit.Find(Bar(), new Vector3(0, 0, 6), Vector3.UnitZ, out string? why));
        Assert.Contains("Click the wall", why);

        // Through a pipe's side: neither end is flat.
        var rod = ManifoldCsg.Subtract(Primitives.Prism(10, 40, 64), MeshTransform.Transformed(Primitives.Prism(3, 40, 32), Matrix4x4.CreateRotationY(MathF.PI / 2)))!;
        Assert.Null(HoleEdit.Find(rod, new Vector3(0, 3, 0), -Vector3.UnitY, out why));
        Assert.NotNull(why);

        // Down from the top and out of the side.
        var elbow = Bar(Box(6, 6, 6, 0, 0, 5), Box(6, 20, 2, 0, 10, 3));
        Assert.Null(HoleEdit.Find(elbow, new Vector3(-3, 0, 5), Vector3.UnitX, out why));
        Assert.Contains("more than one side", why);
    }

    [Fact]
    public void AHoleDrilledAtASlantKeepsItsSlant()
    {
        var drill = MeshTransform.Transformed(Primitives.Prism(3, 40, 48), Matrix4x4.CreateRotationY(0.5f) * Matrix4x4.CreateTranslation(-20, 0, 3));
        var part = Bar(drill);
        var way = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, Matrix4x4.CreateRotationY(0.5f)));
        var hole = HoleEdit.Find(part, new Vector3(-20, 0, 3) + (way * 3), -way, out string? refusal);
        Assert.True(hole is not null, refusal);

        var result = hole!.Changed(new Vector2(30, 0));

        Sound(result.Mesh, result.Said);
        var expected = Bar(Moved(drill, 30, 0, 0));
        Assert.Equal(expected.ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 0.5);
        Assert.True(Math.Abs(ManifoldCsg.Subtract(result.Mesh, expected)?.ComputeSignedVolume() ?? 0) < 0.5);
    }

    [Fact]
    public void AHoleInATurnedPartIsMovedAlongItsOwnFace()
    {
        var part = Bar(Drill(4, -30, 0));
        var turn = Matrix4x4.CreateFromYawPitchRoll(0.4f, 1.1f, -0.7f) * Matrix4x4.CreateTranslation(13, -8, 21);
        var turned = MeshTransform.Transformed(part, turn);

        var hole = HoleEdit.Find(
            turned, Vector3.Transform(new Vector3(-26, 0, 3), turn), Vector3.TransformNormal(-Vector3.UnitX, turn), out string? refusal);
        Assert.True(hole is not null, refusal);

        var along = Vector3.TransformNormal(new Vector3(20, 0, 0), turn);
        var result = hole!.Changed(new Vector2(Vector3.Dot(along, hole.U), Vector3.Dot(along, hole.V)));

        Sound(result.Mesh, result.Said);
        Assert.Equal(part.ComputeSignedVolume(), result.Mesh!.ComputeSignedVolume(), 0.5);
        var middle = Vector3.Transform(new Vector3(-10, 0, 3), turn);
        Assert.False(Solid(result.Mesh, middle.X, middle.Y, middle.Z));
    }

    /// <summary>An STL has every corner once for each triangle, and a hole in it is still a hole.</summary>
    [Fact]
    public void AHoleInAnImportedMeshIsTakenToo()
    {
        var part = Bar(Drill(4, 0, 0));
        var soup = new Mesh(part.Indices.Select(i => part.Positions[i]), Enumerable.Range(0, part.Indices.Count));

        var result = Take(soup, 4, 0, 0).Changed(new Vector2(20, 0), 6);

        Sound(result.Mesh, result.Said);
        Assert.False(Solid(result.Mesh!, 20, 0, 3));
        Assert.True(Solid(result.Mesh!, 0, 0, 3));
    }
}
