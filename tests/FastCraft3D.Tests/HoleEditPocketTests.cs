using System.Numerics;
using FastCraft3D.Generators.Fasteners;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Engraving;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Edit hole on everything that is more than one straight wall: what is cut into the plate is taken
/// whole from a click on any of its walls, moved, and is there again exactly as it was.
/// </summary>
public class HoleEditPocketTests
{
    private static Mesh At(Mesh m, float x, float y, float z) => new(m.Positions.Select(p => p + new Vector3(x, y, z)), m.Indices);

    private static Mesh Box(float sx, float sy, float sz, float x, float y, float z) => At(Primitives.Box(sx, sy, sz), x, y, z);

    private static Mesh Drill(float radius, float x, float y, float bottom, float top, int sides = 48) =>
        At(Primitives.Prism(radius, top - bottom, sides), x, y, (bottom + top) / 2);

    /// <summary>120 x 60 x 10, its top at 10.</summary>
    private static Mesh Plate() => Box(120, 60, 10, 0, 0, 5);

    /// <summary>What is cut at the origin of the plate, and a place on a wall of it to click.</summary>
    private static List<Mesh> Cutters(string name)
    {
        switch (name)
        {
            case "slot": return [Drill(4, -8, 0, -1, 11), Drill(4, 8, 0, -1, 11), Box(16, 8, 12, 0, 0, 5)];
            case "blind slot": return [Drill(4, -8, 0, 4, 11), Drill(4, 8, 0, 4, 11), Box(16, 8, 7, 0, 0, 7.5f)];
            case "L pocket": return [Box(20, 6, 6, 0, 0, 8), Box(6, 20, 6, -7, 7, 8)];
            case "square pocket": return [Box(15, 15, 6, 0, 0, 8)];
            case "nut pocket": return [Drill(5, 0, 0, 5, 11, 6)];
            case "countersunk": return [At(HoleCutter.Build(new HoleOptions { Head = HoleHead.Countersunk }, 10, true)!, 0, 0, 10)];
            case "counterbored": return [At(HoleCutter.Build(new HoleOptions { Head = HoleHead.Counterbored }, 10, true)!, 0, 0, 10)];
            case "counterbored, blind": return [At(HoleCutter.Build(new HoleOptions { Head = HoleHead.Counterbored, Depth = 7 }, 7)!, 0, 0, 10)];
            case "bolt and nut": return [At(HoleCutter.Build(new HoleOptions { Head = HoleHead.Countersunk, NutPocket = true }, 10, true)!, 0, 0, 10)];
            case "two drills crossing": return [Drill(4, -3, 0, -1, 11), Drill(4, 3, 0, -1, 11)];

            // What is left standing in the middle of the ring is an island in the pocket.
            case "ring": return [ManifoldCsg.Subtract(Drill(9, 0, 0, 6, 11), Drill(4, 0, 0, 5, 12))!];
            case "keyhole":
            {
                var o = new KeyholeOptions { Count = 1 };
                var surface = new PlanarSurface(FacePatch.Find(Plate(), new Vector3(0, 0, 10), Vector3.UnitZ)!);
                return [TextSolid.Build(Keyholes.Mouth(o, 0.2f), surface, -o.Depth, 0.3f), TextSolid.Build(Keyholes.Undercut(o, 0.2f), surface, -o.Depth, -o.Lip)];
            }
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    private static Mesh Cut(Mesh part, IReadOnlyList<Mesh> cutters, float x = 0, float y = 0) =>
        ManifoldCsg.SubtractAll(part, cutters.Select(c => At(c, x, y, 0)).ToList())!;

    /// <summary>What is in one and not the other, in cubic millimetres.</summary>
    private static double Differs(Mesh a, Mesh b) =>
        Math.Abs(ManifoldCsg.Subtract(a, b)?.ComputeSignedVolume() ?? 1e9) + Math.Abs(ManifoldCsg.Subtract(b, a)?.ComputeSignedVolume() ?? 1e9);

    [Theory]
    [InlineData("slot", true)]
    [InlineData("blind slot", false)]
    [InlineData("L pocket", false)]
    [InlineData("square pocket", false)]
    [InlineData("nut pocket", false)]
    [InlineData("countersunk", true)]
    [InlineData("counterbored", true)]
    [InlineData("counterbored, blind", false)]
    [InlineData("bolt and nut", true)]
    [InlineData("two drills crossing", true)]
    [InlineData("ring", false)]
    [InlineData("keyhole", false)]
    public void ItIsTakenWholeFromAnyWallAndMovedAsItWas(string name, bool through)
    {
        var cutters = Cutters(name);
        var part = Cut(Plate(), cutters);
        var expected = Cut(Plate(), cutters, 25, 5);

        // Every face of the pocket in turn: all there is off the plate's own six sides.
        int clicked = 0;
        for (int t = 0; t < part.Indices.Count; t += 3)
        {
            var a = part.Positions[part.Indices[t]];
            var b = part.Positions[part.Indices[t + 1]];
            var c = part.Positions[part.Indices[t + 2]];
            var middle = (a + b + c) / 3;
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.Length() < 0.05f || Outside(middle)) continue;
            if (clicked++ % 5 != 0) continue;

            var hole = HoleEdit.Find(part, middle, Vector3.Normalize(normal), out string? refusal);
            Assert.True(hole is not null, $"{refusal} at {middle}");
            Assert.Equal(through, hole!.IsThrough);
            Assert.True(Differs(hole.Removed(), Plate()) < 0.5, $"left something behind from {middle}");

            var result = hole.Changed(new Vector2(25, 5));
            Assert.True(result.Mesh is not null, result.Said);
            Assert.True(result.Mesh!.CheckHealth().IsWatertight);
            double off = Differs(result.Mesh, expected);
            Assert.True(off < 0.5, $"{off:0.##} mm3 out from {middle}");
            Assert.True(hole.Marker(new Vector2(25, 5), 1f).CheckHealth().IsWatertight);
        }

        Assert.True(clicked > 0);
    }

    private static bool Outside(Vector3 p) =>
        MathF.Abs(p.X) > 59.99f || MathF.Abs(p.Y) > 29.99f || p.Z < 0.01f || p.Z > 9.99f;

    /// <summary>Only a hole that is one round wall has a diameter: with a head's cone on it, it has two.</summary>
    [Fact]
    public void ACountersunkHoleIsMovedButHasNoDiameterToType()
    {
        var part = Cut(Plate(), Cutters("countersunk"));
        Assert.False(HoleEdit.Find(part, new Vector3(1.8f, 0, 2), -Vector3.UnitX, out _)!.IsRound);

        var plain = Cut(Plate(), [Drill(4, 0, 0, -1, 11)]);
        Assert.True(HoleEdit.Find(plain, new Vector3(4, 0, 2), -Vector3.UnitX, out _)!.IsRound);
    }

    [Fact]
    public void AHoleInTheFloorOfATrayIsTakenWithoutTheTray()
    {
        var tray = Cut(Plate(), [Box(100, 40, 10, 0, 0, 10)]);
        var part = Cut(tray, [Drill(4, 0, 0, -1, 11)]);

        var hole = HoleEdit.Find(part, new Vector3(4, 0, 2.5f), -Vector3.UnitX, out string? refusal);
        Assert.True(hole is not null, refusal);
        Assert.True(Differs(hole!.Removed(), tray) < 0.5);

        // And the tray itself is a pocket, holes in its floor and all.
        var whole = HoleEdit.Find(part, new Vector3(50, 3, 8), -Vector3.UnitX, out refusal);
        Assert.True(whole is not null, refusal);
        Assert.True(Differs(whole!.Removed(), Plate()) < 0.5);
    }

    [Fact]
    public void AHoleWithARoundedRimIsTakenWithItsRim()
    {
        // The rim by a stack of ever wider discs, as a fillet's facets are.
        var cutters = new List<Mesh> { Drill(4, 0, 0, -1, 11) };
        for (int i = 1; i <= 6; i++) cutters.Add(Drill(4 + (i * 0.3f), 0, 0, 10 - ((7 - i) * 0.05f), 11));
        var hole = HoleEdit.Find(Cut(Plate(), cutters), new Vector3(4, 0, 3), -Vector3.UnitX, out string? refusal);

        Assert.True(hole is not null, refusal);
        Assert.True(Differs(hole!.Removed(), Plate()) < 0.5);
    }

    [Fact]
    public void TheOutsideOfThePartIsNeverTakenForAHole()
    {
        var part = Cut(ManifoldCsg.Union(Plate(), Drill(6, 40, 0, 9, 20))!, [Drill(4, 0, 0, -1, 11), Drill(4, -30, 30, -1, 11)]);

        foreach (var (point, normal) in new (Vector3, Vector3)[]
                 {
                     (new(20, 10, 10), Vector3.UnitZ), (new(20, 10, 0), -Vector3.UnitZ), (new(60, 3, 5), Vector3.UnitX),
                     (new(46, 0, 15), Vector3.UnitX), (new(40, 1, 20), Vector3.UnitZ),
                     (new(-30, 26, 5), Vector3.UnitY) // a hole half off the edge
                 })
        {
            Assert.Null(HoleEdit.Find(part, point, normal, out string? refusal));
            Assert.NotNull(refusal);
        }
    }

    [Fact]
    public void AStepInTheHoleComesOutTheSameWhereThePartIsThinner()
    {
        var part = Cut(ManifoldCsg.Subtract(Plate(), Box(50, 80, 4, 45, 0, 0))!, Cutters("counterbored"));
        var hole = HoleEdit.Find(part, new Vector3(1.8f, 0, 2), -Vector3.UnitX, out string? refusal);
        Assert.True(hole is not null, refusal);

        var result = hole!.Changed(new Vector2(40, 0));

        var expected = Cut(ManifoldCsg.Subtract(Plate(), Box(50, 80, 4, 45, 0, 0))!, Cutters("counterbored"), 40);
        Assert.True(Differs(result.Mesh!, expected) < 0.5, result.Said);
    }
}
