using System.Diagnostics;
using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Two solids put together by an alignment, whose faces are to be one and are a rounding error apart. The union
/// of a cone and an hourglass ran for minutes and was given up on.
/// </summary>
public class NearlyTouchingTests
{
    private static Mesh Moved(Mesh mesh, float x, float y, float z) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));

    [Theory]
    [InlineData(0f)]
    [InlineData(1e-5f)]
    [InlineData(5e-5f)]
    [InlineData(-1e-5f)]
    [InlineData(-5e-5f)]
    [InlineData(-1e-4f)]
    public void AConeStoodOnAnHourglassOfTheSameRimMergesAtOnceIntoOneSolid(float off)
    {
        var glass = ReadyShapes.Create(ReadyShape.Hourglass);
        var cone = Moved(ReadyShapes.Create(ReadyShape.FlaredCone), 0, 0, glass.ComputeBounds().Max.Z + off);

        // Given up on rather than waited for, if it goes the slow way again.
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clock = Stopwatch.StartNew();
        var made = LocalCsg.Apply(glass, cone, BooleanOp.Union, patience.Token);

        Assert.True(made.CheckHealth().IsPrintable, made.CheckHealth().Describe());
        Assert.Equal(1, MeshComponents.Count(made));
        Assert.Equal(glass.ComputeSignedVolume() + cone.ComputeSignedVolume(), made.ComputeSignedVolume(), 2.0);
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>The same side by side, where moving it up or down settles nothing.</summary>
    [Theory]
    [InlineData(1e-5f)]
    [InlineData(-5e-5f)]
    public void TwoStandingFaceToFaceAreJoinedWhicheverWayTheyMeet(float off)
    {
        var up = ReadyShapes.Create(ReadyShape.Hourglass);
        Mesh Lying(float turn) => MeshTransform.Transformed(up, Matrix4x4.CreateRotationY(turn));
        var left = Lying(MathF.PI / 2f);
        var right = Moved(left, left.ComputeBounds().Size.X + off, 0, 0);

        var made = LocalCsg.Apply(left, right, BooleanOp.Union, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.True(made.CheckHealth().IsPrintable, made.CheckHealth().Describe());
        Assert.Equal(1, MeshComponents.Count(made));
    }

    /// <summary>And the cone taken away from what it stands on, which is next to nothing.</summary>
    [Theory]
    [InlineData(1e-5f)]
    [InlineData(-5e-5f)]
    [InlineData(-1e-4f)]
    public void AConeCutFromTheHourglassItStandsOnLeavesTheHourglass(float off)
    {
        var glass = ReadyShapes.Create(ReadyShape.Hourglass);
        var cone = Moved(ReadyShapes.Create(ReadyShape.FlaredCone), 0, 0, glass.ComputeBounds().Max.Z + off);

        var made = LocalCsg.Apply(glass, cone, BooleanOp.Subtract, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.True(made.CheckHealth().IsPrintable, made.CheckHealth().Describe());
        Assert.Equal(1, MeshComponents.Count(made));
        Assert.Equal(glass.ComputeSignedVolume(), made.ComputeSignedVolume(), 2.0);
    }
}
