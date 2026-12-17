using System.Numerics;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Split with a screw: one threaded stud on the lower half, its threaded hole in the upper.</summary>
public class ScrewConnectorTests
{
    private static ConnectorOptions Screw => ConnectorOptions.Default with
    {
        Style = ConnectorStyle.Screw, Count = 4, Diameter = 10f, Depth = 10f, Clearance = 0.2f
    };

    [Fact]
    public void ALevelCutGetsOneScrewInTheMiddleWhateverCountIsAsked()
    {
        var block = MeshTransform.Transformed(Primitives.Box(40, 40, 40), Matrix4x4.CreateTranslation(5, -3, 0));
        var layout = Connectors.Survey(block, Vector3.UnitZ, 0f, Screw);

        var at = Assert.Single(layout.Points);
        Assert.Equal(5f, at.X, 1f);
        Assert.Equal(-3f, at.Y, 1f);
    }

    [Fact]
    public void OnALongFaceTheScrewGoesInTheMiddleNotAtOneEndOfItsThickestLine()
    {
        var block = MeshTransform.Transformed(Primitives.Box(100, 60, 40), Matrix4x4.CreateTranslation(0, 65, 20));
        var at = Assert.Single(Connectors.Survey(block, Vector3.UnitZ, 30f, Screw).Points);

        Assert.Equal(0f, at.X, 1f);
        Assert.Equal(65f, at.Y, 1f);
    }

    [Fact]
    public void AFrameWithNothingInTheMiddleGetsNoScrewRatherThanOneInItsRim()
    {
        // 60 mm square with a 30 mm square hollow inside: 15 mm walls, room for M10 in any of them.
        var cavity = Primitives.Box(30, 30, 30).Clone();
        cavity.FlipWinding();
        var frame = Mesh.Combine([Primitives.Box(60, 60, 40), cavity]);

        Assert.Empty(Connectors.Survey(frame, Vector3.UnitZ, 0f, Screw).Points);
    }

    [Fact]
    public void TheStudStandsOnTheLowerHalfAndTheUpperGetsItsHoleBothClosed()
    {
        var block = Primitives.Box(40, 40, 40);
        var (front, back) = PlaneSplit.Split(block, Vector3.UnitZ, 0f, SplitKeep.Both);
        var layout = Connectors.Survey(block, Vector3.UnitZ, 0f, Screw);

        var joined = Connectors.Join(front!, back!, layout.Points, Vector3.UnitZ, Screw);

        Assert.NotNull(joined);
        var (top, bottom, pins) = joined.Value;
        Assert.Empty(pins);
        Assert.True(top.CheckHealth().IsWatertight);
        Assert.True(bottom.CheckHealth().IsWatertight);

        // The stud stands 10 mm above the cut on the lower half; the upper half loses about as much.
        Assert.Equal(10f, bottom.ComputeBounds().Max.Z, 0.05f);
        double half = 40 * 40 * 20;
        double stud = Math.PI * 5 * 5 * 10;
        Assert.InRange(bottom.ComputeSignedVolume() - half, stud * 0.7, stud * 1.05);
        Assert.InRange(half - top.ComputeSignedVolume(), stud * 0.8, stud * 1.4);
    }
}
