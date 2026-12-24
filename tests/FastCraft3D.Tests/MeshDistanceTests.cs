using System.Numerics;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

public class MeshDistanceTests
{
    private static Mesh At(Mesh mesh, float x, float y, float z, float turned = 0f) =>
        MeshTransform.Transformed(mesh, MeshTransform.Rotation(new Vector3(turned, turned, 0)) * Matrix4x4.CreateTranslation(x, y, z));

    [Fact]
    public void BoxesSideBySideAreAsFarApartAsTheirFaces()
    {
        var found = MeshDistance.Between(Primitives.Box(10, 10, 10), At(Primitives.Box(10, 10, 10), 12.6f, 3, 0))!.Value;

        Assert.Equal(2.6f, found.Distance, 4);
        Assert.Equal(5f, found.OnA.X, 4);
        Assert.Equal(7.6f, found.OnB.X, 4);
    }

    [Fact]
    public void APinInItsHoleIsAsFarFromTheWallAsItsClearance()
    {
        // One surface wholly within the other, where the boxes would say they overlap.
        var found = MeshDistance.Between(Primitives.Box(20, 20, 20), Primitives.Box(19, 19.4f, 18))!.Value;

        Assert.Equal(0.3f, found.Distance, 4);
    }

    [Fact]
    public void PartsThatCrossWithNoCornerInsideTheOtherAreNoDistanceApart()
    {
        var found = MeshDistance.Between(Primitives.Box(40, 4, 4), Primitives.Box(4, 40, 2))!.Value;

        Assert.Equal(0f, found.Distance);
    }

    [Fact]
    public void AMeshWithNothingInItHasNoDistance() =>
        Assert.Null(MeshDistance.Between(new Mesh(), Primitives.Box(1, 1, 1)));

    /// <summary>
    /// A hinge's leaves are apart by their clearance. Cut round, they have triangles a few thousandths
    /// of a millimetre across, and in single precision an edge that came nowhere near one of those was
    /// found to go through it: every hinge was said to touch.
    /// </summary>
    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.3f)]
    [InlineData(0.5f)]
    public void PartsWithHairThinTrianglesAreAsFarApartAsTheyAre(float clearance)
    {
        var hinge = new FastCraft3D.Generators.Hinges.Hinge();
        var made = hinge.Make(new(Width: 60f, Leaf: 24f, Thickness: 3f, Diameter: 9f, PinDiameter: 3.6f, Clearance: clearance), FastCraft3D.Generators.Printer.Default);

        // A little less than the clearance round the pin, whose circle has corners.
        Assert.InRange(MeshDistance.Between(made.Parts[0].Mesh, made.Parts[1].Mesh)!.Value.Distance, clearance - 0.03f, clearance + 0.001f);
    }

    /// <summary>
    /// The boxes within boxes are only there to skip triangles that cannot matter, so trying every
    /// pair has to give the same answer wherever the parts stand.
    /// </summary>
    [Fact]
    public void SkippingFarTrianglesNeverChangesTheAnswer()
    {
        var random = new Random(7);
        float Any(float reach) => (float)(random.NextDouble() * 2 - 1) * reach;

        for (int n = 0; n < 40; n++)
        {
            var a = At(Primitives.Torus(12, 3, 16, 8), 0, 0, 0, Any(180));
            var b = At(Primitives.Torus(8, 2, 14, 7), Any(25), Any(25), Any(25), Any(180));

            float everyPair = float.MaxValue;
            for (int i = 0; i < a.TriangleCount; i++)
                for (int j = 0; j < b.TriangleCount; j++)
                    everyPair = MathF.Min(everyPair, MeshDistance.Between(One(a, i), One(b, j))!.Value.Distance);

            var found = MeshDistance.Between(a, b)!.Value;
            Assert.InRange(found.Distance, everyPair - 1e-4f, everyPair + 1e-4f);
            Assert.InRange(Vector3.Distance(found.OnA, found.OnB), found.Distance - 1e-4f, found.Distance + 1e-4f);
        }

        static Mesh One(Mesh from, int i) => new(
            [from.Positions[from.Indices[i * 3]], from.Positions[from.Indices[i * 3 + 1]], from.Positions[from.Indices[i * 3 + 2]]],
            [0, 1, 2]);
    }
}
