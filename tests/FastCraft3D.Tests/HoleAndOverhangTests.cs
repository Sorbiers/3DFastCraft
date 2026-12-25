using System.Numerics;
using System.Runtime.ExceptionServices;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.View;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Screw holes and insert pockets, and the faces that will need support.</summary>
public class HoleAndOverhangTests
{
    private static void Closed(Mesh mesh)
    {
        var health = mesh.CheckHealth();
        Assert.True(health.IsWatertight, health.Describe());
        Assert.True(mesh.ComputeSignedVolume() > 0, "inside out");
    }

    private static float Reach(Mesh mesh, float atZ) =>
        mesh.Positions.Where(p => MathF.Abs(p.Z - atZ) < 1e-3f).Max(p => new Vector2(p.X, p.Y).Length());

    [Fact]
    public void APlainHoleIsTheClearanceWideAndAsDeepAsAsked()
    {
        var cutter = HoleCutter.Build(new HoleOptions { Size = "M4", Head = HoleHead.Plain, Depth = 12f, ExtraClearance = 0.2f }, 12f);

        Assert.NotNull(cutter);
        Closed(cutter);
        Assert.Equal(-12f, cutter.ComputeBounds().Min.Z, 3);
        Assert.Equal(HoleCutter.Overshoot, cutter.ComputeBounds().Max.Z, 3);
        Assert.Equal((4.5f + 0.2f) / 2f, Reach(cutter, -12f), 3);
    }

    [Fact]
    public void ACountersinkIsTheHeadWideAtTheSurfaceAndNarrowsAtNinetyDegrees()
    {
        var cutter = HoleCutter.Build(new HoleOptions { Size = "M3", Head = HoleHead.Countersunk, ExtraClearance = 0f }, 10f)!;

        Closed(cutter);
        float head = 6.72f / 2f, shaft = 3.4f / 2f;
        Assert.Equal(head, Reach(cutter, 0f), 3);
        Assert.Equal(shaft, Reach(cutter, -(head - shaft)), 3);
    }

    [Fact]
    public void ACounterboreSinksACapHeadBelowTheSurface()
    {
        var cutter = HoleCutter.Build(new HoleOptions { Size = "M5", Head = HoleHead.Counterbored, ExtraClearance = 0f }, 15f)!;

        Closed(cutter);
        Assert.Equal((8.5f + 1f) / 2f, Reach(cutter, -5.5f), 3);
    }

    [Fact]
    public void ANutPocketIsAHexagonAtTheFarEnd()
    {
        var cutter = HoleCutter.Build(new HoleOptions { Size = "M3", Head = HoleHead.Plain, NutPocket = true, ExtraClearance = 0f }, 10f);

        Assert.NotNull(cutter);
        Closed(cutter);

        // Across the corners of a 5.5 mm nut, at the bottom; the plain shaft above it.
        var bottom = cutter.ComputeBounds();
        Assert.Equal(-10f - HoleCutter.Overshoot, bottom.Min.Z, 2);
        float corners = cutter.Positions.Where(p => p.Z < -9f).Max(p => new Vector2(p.X, p.Y).Length());
        Assert.Equal(5.5f / MathF.Sqrt(3f), corners, 2);
    }

    [Fact]
    public void AnInsertPocketIsTheInsertsHoleAndALittleDeeperThanItIsLong()
    {
        var options = new HoleOptions { Kind = HoleKind.Insert, Size = "M3", ExtraClearance = 1f };
        var cutter = HoleCutter.Build(options, 50f)!;

        Closed(cutter);
        Assert.Equal(-(5.7f + 1f), cutter.ComputeBounds().Min.Z, 3);
        Assert.Equal(4f / 2f, Reach(cutter, cutter.ComputeBounds().Min.Z), 3);
    }

    [Fact]
    public void AHoleTooShallowForItsHeadIsMadeDeepEnough()
    {
        float depth = HoleCutter.DepthOf(new HoleOptions { Size = "M8", Head = HoleHead.Counterbored, NutPocket = true }, 2f);

        Assert.True(depth >= 8f + 1.5f + 6.8f, $"{depth} mm is not room for the head and the nut");
    }

    [Fact]
    public void ACutterTakesACleanHoleOutOfABlock()
    {
        var block = MeshTransform.Transformed(Primitives.Box(30, 30, 10), Matrix4x4.CreateTranslation(0, 0, 5));
        var cutter = MeshTransform.Transformed(
            HoleCutter.Build(new HoleOptions { Size = "M3", Head = HoleHead.Countersunk }, 11f)!,
            Matrix4x4.CreateTranslation(0, 0, 10));

        var drilled = LocalCsg.Subtract(block, cutter);

        Closed(drilled);
        Assert.True(drilled.ComputeSignedVolume() < block.ComputeSignedVolume() - 100, "hardly anything was taken out");
    }

    [Fact]
    public void ARowIsCentredOnTheHandlesAndACircleStartsOnX()
    {
        var row = HoleCutter.Stations(new HoleOptions { Count = 3, Pattern = HolePattern.Row, Spacing = 10f });
        var circle = HoleCutter.Stations(new HoleOptions { Count = 4, Pattern = HolePattern.Circle, CircleDiameter = 30f });

        Assert.Equal([new Vector2(-10, 0), Vector2.Zero, new Vector2(10, 0)], row);
        Assert.Equal(4, circle.Count);
        Assert.Equal(15f, circle[0].X, 3);
        Assert.Equal(15f, circle[1].Y, 3);
        Assert.Single(HoleCutter.Stations(new HoleOptions { Count = 1, Pattern = HolePattern.Circle }));
    }

    [Fact]
    public void TheFarSideIsWhereARayLeavesThePart()
    {
        var box = Primitives.Box(20, 20, 20);

        Assert.Equal(21f, HoleCutter.FarSide(box, new Vector3(0, 0, 11), -Vector3.UnitZ)!.Value, 3);
        Assert.Null(HoleCutter.FarSide(box, new Vector3(30, 0, 11), -Vector3.UnitZ));
    }

    [Fact]
    public void AHoleAllTheWayThroughGoesJustPastTheFarSide()
    {
        var options = new HoleOptions { Size = "M3", Head = HoleHead.Plain, NutPocket = true };
        var cutter = HoleCutter.Build(options, 20f, through: true)!;

        Closed(cutter);
        Assert.Equal(-20f - HoleCutter.Overshoot, cutter.ComputeBounds().Min.Z, 3);

        // The nut sits in the far face, its pocket reaching up from it.
        float corners = cutter.Positions.Where(p => p.Z < -19f).Max(p => new Vector2(p.X, p.Y).Length());
        Assert.True(corners > 3f, "no nut pocket at the far side");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheHolePanelOpensForAPartOrForACutter(bool intoAPart) => RunSta(() =>
    {
        int previews = 0;
        var dialog = new HoleDialog(new HoleOptions(), intoAPart ? "Block" : null, (options, _) =>
        {
            if (options is not null) previews++;
            return true;
        });

        Assert.Equal(1, previews);
        Assert.Equal(intoAPart, dialog.Through);
        dialog.Close();
    });

    private static void RunSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    // --- Overhangs ---------------------------------------------------------------------

    private static Mesh Box(Matrix4x4 place) => MeshTransform.Transformed(Primitives.Box(20, 20, 20), place);

    [Fact]
    public void ABoxOnTheBedHasNoOverhangs()
    {
        var onTheBed = Box(Matrix4x4.CreateTranslation(0, 0, 10));

        Assert.Equal(0, Overhangs.Faces(onTheBed, 45f).TriangleCount);
    }

    [Fact]
    public void AFloatingBoxOverhangsWithItsWholeUnderside()
    {
        var floating = Box(Matrix4x4.CreateTranslation(0, 0, 30));

        Assert.Equal(2, Overhangs.Faces(floating, 45f).TriangleCount);
        Assert.Equal(400.0, Overhangs.Area(floating, 45f), 1);
    }

    /// <summary>
    /// Tipped 30 degrees about X and lifted clear, its underside leans 60 degrees from upright and
    /// one side 30: at 45 only the underside counts, at 25 the side does too.
    /// </summary>
    [Fact]
    public void AFaceCountsOnlyWhenItLeansFurtherThanTheAngle()
    {
        var tipped = Box(Matrix4x4.CreateRotationX(MathF.PI / 6f) * Matrix4x4.CreateTranslation(0, 0, 50));

        Assert.Equal(400.0, Overhangs.Area(tipped, 45f), 1);
        Assert.Equal(800.0, Overhangs.Area(tipped, 25f), 1);
    }

    // --- Bridges -----------------------------------------------------------------------

    private static Mesh Slab(float x0, float y0, float z0, float x1, float y1, float z1) => FastCraft3D.Generators.Shapes.Box(x0, y0, z0, x1, y1, z1);
    private static Mesh Join(params Mesh[] parts) => FastCraft3D.Generators.Shapes.Union(parts);
    private static Mesh Cut(Mesh solid, params Mesh[] tools) => FastCraft3D.Generators.Shapes.Subtract(solid, tools);

    /// <summary>A block 40 long with a doorway through it.</summary>
    private static Mesh Doorway(float wide) => Cut(Slab(-20, -5, 0, 20, 5, 30), Slab(-wide / 2, -6, -1, wide / 2, 6, 20));

    [Theory]
    [InlineData(5f, 10f, true)]
    [InlineData(10f, 10f, true)]
    [InlineData(20f, 10f, false)]
    [InlineData(20f, 20f, true)]
    [InlineData(5f, 0f, false)]
    public void TheTopOfADoorwayIsABridgeAndNeedsNoSupportUpToALength(float wide, float allowed, bool spared)
    {
        var found = Overhangs.Sorted(Doorway(wide), 45f, allowed);

        Assert.Equal(spared ? 0.0 : wide * 10.0, found.Area, 1);
        Assert.Equal(spared, found.Bridged.TriangleCount > 0);
        if (spared) Assert.Equal(wide, Assert.Single(found.Short), 2);
        else if (allowed > 0) Assert.Equal(wide, Assert.Single(found.Long), 2);
    }

    /// <summary>Each is as level as a doorway's top, and has somewhere a strand would start or end on nothing.</summary>
    [Fact]
    public void AShelfATableAndANutsPocketAreNoBridges()
    {
        var shelf = Join(Slab(0, 0, 0, 3, 8, 20), Slab(2, 0, 16, 9, 8, 20));
        var table = Join(Slab(0, 0, 10, 9, 9, 12), Slab(0, 0, 0, 1, 1, 11), Slab(8, 0, 0, 9, 1, 11), Slab(0, 8, 0, 1, 9, 11), Slab(8, 8, 0, 9, 9, 11));
        var pocket = Cut(Slab(-10, -10, 0, 10, 10, 10), Slab(-4, -4, -1, 4, 4, 5), FastCraft3D.Generators.Shapes.Cylinder(2f, -1, 11));

        foreach (var mesh in new[] { shelf, table, pocket })
        {
            var found = Overhangs.Sorted(mesh, 45f, 10f);
            Assert.Empty(found.Short);
            Assert.Empty(found.Long);
            Assert.Equal(Overhangs.Area(mesh, 45f), found.Area, 3);
        }
    }

    /// <summary>The short way across counts, however the part is turned, and only up to the middle is it a wall that holds.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(17f)]
    [InlineData(61f)]
    public void ASlotIsCrossedTheShortWayWhicheverWayItIsTurned(float degrees)
    {
        var slot = Cut(Slab(-30, -10, 0, 30, 10, 12), Slab(-25, -3, -1, 25, 3, 8));
        var turned = MeshTransform.Transformed(slot, Matrix4x4.CreateRotationZ(degrees * MathF.PI / 180f) * Matrix4x4.CreateTranslation(40, -12, 0));

        Assert.Equal(6f, Assert.Single(Bridges.Find(turned)).Span, 1);
        Assert.Equal(0.0, Overhangs.Sorted(turned, 45f, 10f).Area, 3);
    }

    // --- Small ones --------------------------------------------------------------------

    private const float Line = 0.4f;

    /// <summary>A wall with a ledge on it: how far out it stands, how long it is along the wall.</summary>
    private static Mesh Ledge(float outward, float along) => Join(Slab(0, 0, 0, 5, 40, 30), Slab(4, 20 - along / 2, 20, 5 + outward, 20 + along / 2, 25));

    [Theory]
    // Raised lettering, a lip: next to nothing once a line is taken off all round.
    [InlineData(1f, 30f, true)]
    [InlineData(1.5f, 4f, true)]
    [InlineData(1.8f, 30f, false)]
    [InlineData(5f, 30f, false)]
    // Narrow enough, but the end of it is too far from the wall.
    [InlineData(2.8f, 1.2f, true)]
    [InlineData(8f, 1.2f, false)]
    public void ALedgeIsLeftOutWhileItIsNarrowAndKeepsNearTheWall(float outward, float along, bool ignored)
    {
        var found = Overhangs.Sorted(Ledge(outward, along), 45f, 10f, line: Line);
        Assert.Equal(ignored ? 0 : outward * along, found.Area, 1);
        Assert.Equal(ignored ? 1 : 0, found.Small);
        // Only when asked.
        Assert.Equal(outward * along, Overhangs.Sorted(Ledge(outward, along), 45f, 10f).Area, 1);
    }

    /// <summary>However small, what starts in the air has nothing to be laid on.</summary>
    [Fact]
    public void WhatStartsInMidAirIsMarkedHoweverSmall()
    {
        var hook = Join(Slab(0, 0, 0, 5, 10, 30), Slab(4, 4, 20, 6.2f, 5, 22), Slab(5.2f, 4, 18, 6.2f, 5, 21));
        var found = Overhangs.Sorted(hook, 45f, 10f, line: Line);
        Assert.True(found.Area > 0.9, $"{found.Area} mm2");

        // A pin's point under a ceiling, and one loose above the bed.
        var loose = MeshTransform.Transformed(Primitives.Box(1, 1, 1), Matrix4x4.CreateTranslation(0, 0, 10));
        Assert.Equal(1.0, Overhangs.Sorted(loose, 45f, 10f, line: Line).Area, 3);
    }

    /// <summary>The top of a hole through a wall closes as an arch, layer by layer: a bridge in all but being level.</summary>
    [Theory]
    [InlineData(3f, true)]
    [InlineData(10f, true)]
    [InlineData(20f, false)]
    public void TheTopOfASmallHoleThroughAWallIsLeftOut(float across, bool ignored)
    {
        var lying = Matrix4x4.CreateRotationX(MathF.PI / 2f) * Matrix4x4.CreateTranslation(0, 0, 20);
        var hole = MeshTransform.Transformed(FastCraft3D.Generators.Shapes.Cylinder(across / 2, -8, 8), lying);
        var wall = Cut(Slab(-25, -4, 0, 25, 4, 40), hole);

        double all = Overhangs.Area(wall, 45f);
        Assert.True(all > 5);
        var found = Overhangs.Sorted(wall, 45f, 10f, line: Line);
        // Of the wide one the crown, near enough level, is a bridge between the sides that are marked.
        if (ignored) Assert.Equal((0.0, 1, 0), (Math.Round(found.Area, 2), found.Small, found.Short.Count));
        else Assert.InRange(found.Area, all * 0.4, all);
    }

    /// <summary>Turned on the plate, or a ring seen from below, a narrow patch is as narrow.</summary>
    [Fact]
    public void NarrowIsNarrowWhicheverWayItRuns()
    {
        var turned = MeshTransform.Transformed(Ledge(0.7f, 30), Matrix4x4.CreateRotationZ(0.6f));
        Assert.Equal(0.0, Overhangs.Sorted(turned, 45f, 10f, line: Line).Area, 3);

        Mesh Rim(float outward) => Join(FastCraft3D.Generators.Shapes.Cylinder(20, 0, 30), FastCraft3D.Generators.Shapes.Cylinder(20 + outward, 20, 25));
        Assert.Equal(0.0, Overhangs.Sorted(Rim(0.7f), 45f, 10f, line: Line).Area, 3);
        Assert.True(Overhangs.Sorted(Rim(4f), 45f, 10f, line: Line).Area > 400);
    }

    [Fact]
    public void AModelWithManyOverhangsIsLookedOverInGoodTime()
    {
        var ball = Primitives.Sphere(40, 400, 200);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = Overhangs.Sorted(MeshTransform.Transformed(ball, Matrix4x4.CreateTranslation(0, 0, 60)), 45f, 10f, line: Line);
        Assert.True(found.Area > 100);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed} for {ball.TriangleCount} triangles");
    }

    /// <summary>What was marked before is what is marked now, less the bridges: nothing lost and nothing counted twice.</summary>
    [Fact]
    public void WhatWantsSupportAndWhatBridgesComeToWhatOverhangs()
    {
        var both = Join(Doorway(8f), Slab(19, -5, 24, 30, 5, 30));
        var found = Overhangs.Sorted(both, 45f, 10f);

        Assert.Equal(100.0, found.Area, 1);
        Assert.Equal(Overhangs.Faces(both, 45f).TriangleCount, found.Faces.TriangleCount + found.Bridged.TriangleCount);
    }
}
