using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

/// <summary>A part made longer or shorter through its straight walls, everything else as it was.</summary>
public class MeshStretchTests(ITestOutputHelper output)
{
    private static Mesh At(Mesh m, float x, float y, float z) => new(m.Positions.Select(p => p + new Vector3(x, y, z)), m.Indices);

    private static Mesh Drill(float radius, float height, float x, float y, float z) => At(Primitives.Prism(radius, height, 48), x, y, z);

    /// <summary>An open case 80 by 40 by 20 with walls of 2, a screw hole of 3 through the floor near each end, and a round window in the front wall at 15.</summary>
    private static Mesh Case()
    {
        var solid = At(Primitives.Box(80, 40, 20), 0, 0, 10);
        solid = CsgSolid.Subtract(solid, At(Primitives.Box(76, 36, 20), 0, 0, 12));
        solid = CsgSolid.Subtract(solid, Drill(1.5f, 10, -30, 0, 0));
        solid = CsgSolid.Subtract(solid, Drill(1.5f, 10, 30, 0, 0));
        var window = MeshTransform.Transformed(Primitives.Prism(4, 10, 48), Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(15, -19, 11));
        return CsgSolid.Subtract(solid, window);
    }

    private static MeshStretch.Span Longest(Mesh mesh, Axis axis) => MeshStretch.Straight([mesh], axis).MaxBy(s => s.Length);

    private static Mesh Made(Mesh mesh, Axis axis, float at, float by)
    {
        var straight = MeshStretch.Straight([mesh], axis).Where(s => s.Holds(at)).Select(s => (MeshStretch.Span?)s).FirstOrDefault();
        var (made, refusal) = MeshStretch.Stretch(mesh, axis, at, by, straight);
        Assert.True(made is not null, refusal);
        Assert.True(made.CheckHealth().IsWatertight, made.CheckHealth().Describe());
        return made;
    }

    [Fact]
    public void ACaseIsStraightBetweenItsHolesAndNotAcrossThem()
    {
        var spans = MeshStretch.Straight([Case()], Axis.X);
        Assert.Contains(spans, s => MathF.Abs(s.From + 28.5f) < 0.05f && MathF.Abs(s.To - 11f) < 0.05f);
        Assert.DoesNotContain(spans, s => s.Holds(15) || s.Holds(30) || s.Holds(-30));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(-25)]
    public void ACaseKeepsItsWallsItsEndsAndItsHoles(float by)
    {
        var before = Case();
        var after = Made(before, Axis.X, -10, by);

        Assert.Equal(80 + by, after.ComputeBounds().Size.X, 0.01);
        Assert.Equal(40, after.ComputeBounds().Size.Y, 0.001);
        // What is added is the walls and the floor, seen from the end: two walls of 2 by 18 and a floor of 40 by 2.
        Assert.Equal(by * 152, after.ComputeSignedVolume() - before.ComputeSignedVolume(), 0.5);

        // Everything of the original is there, moved or not: the corners round the holes too.
        var there = after.Positions.ToHashSet();
        bool Has(Vector3 p) => there.Any(q => Vector3.Distance(p, q) < 0.01f);
        foreach (var p in before.Positions.Where(p => MathF.Abs(p.X + 10) > 12.6f)) Assert.True(Has(p.X > -10 ? p + new Vector3(by, 0, 0) : p), $"{p} is gone");
    }

    [Fact]
    public void ThroughAHoleItIsDrawnOutIntoASlotAndNeverMadeShorter()
    {
        var before = Case();
        var after = Made(before, Axis.X, 15, 10);
        Assert.Equal(90, after.ComputeBounds().Size.X, 0.01);

        var refused = MeshStretch.Stretch(before, Axis.X, 15, -10);
        Assert.Null(refused.Mesh);
        Assert.Contains("not straight", refused.Refusal);
    }

    [Fact]
    public void NoMoreIsTakenOutThanIsStraight()
    {
        var before = Case();
        var span = Longest(before, Axis.X);
        Assert.NotNull(MeshStretch.Stretch(before, Axis.X, span.Middle, -span.Spare, span).Mesh);
        Assert.Null(MeshStretch.Stretch(before, Axis.X, span.Middle, -span.Length - 1, span).Mesh);
    }

    [Fact]
    public void ABallHasNoStraightLengthAndAFlatIsNotTakenForOne()
    {
        Assert.Empty(MeshStretch.Straight([Primitives.Sphere(20, 64, 32)], Axis.X));
        // A wedge leans by a hundredth: 1 in 80 over its length, too much to join.
        var leaning = new Mesh(Primitives.Box(80, 40, 20).Positions.Select(p => p with { Y = p.Y * (1 + p.X / 8000) }), Primitives.Box(80, 40, 20).Indices);
        Assert.Empty(MeshStretch.Straight([leaning], Axis.X));
    }

    [Fact]
    public void ATurnedPartIsStretchedAlongThePlatesOwnAxis()
    {
        var turned = MeshTransform.Transformed(Case(), Matrix4x4.CreateRotationZ(0.4f));
        var after = Made(turned, Axis.Z, 17, 12);
        Assert.Equal(32, after.ComputeBounds().Size.Z, 0.01);
        Assert.Equal(20, Made(after, Axis.Z, 22, -12).ComputeBounds().Size.Z, 0.01);
    }

    /// <summary>
    /// Every part of the Library, along each axis, longer at places all along it and shorter in each straight
    /// length by some of it and by all. Closed every time, and as much more or less of it as its walls say.
    /// </summary>
    [Fact]
    public void EveryPartOfTheLibraryComesOutClosed()
    {
        int longer = 0, shorter = 0;
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        var parts = GeneratorCatalog();
        Parallel.ForEach(parts, part =>
        {
            foreach (var axis in new[] { Axis.X, Axis.Y, Axis.Z })
            {
                var bounds = part.Mesh.ComputeBounds();
                float low = axis switch { Axis.X => bounds.Min.X, Axis.Y => bounds.Min.Y, _ => bounds.Min.Z };
                float size = axis switch { Axis.X => bounds.Size.X, Axis.Y => bounds.Size.Y, _ => bounds.Size.Z };
                double volume = part.Mesh.ComputeSignedVolume();

                foreach (float share in new[] { 0f, 0.13f, 0.77f })
                {
                    var (made, why) = MeshStretch.Stretch(part.Mesh, axis, low + size * share, 7);
                    Interlocked.Increment(ref longer);
                    if (made is null) wrong.Add($"{part.Name} {axis} longer at {share}: {why}");
                }

                foreach (var span in MeshStretch.Straight([part.Mesh], axis))
                    foreach (float share in new[] { 0.3f, 1f })
                    {
                        float by = span.Spare * share;
                        var (made, why) = MeshStretch.Stretch(part.Mesh, axis, span.Middle, -by, span);
                        Interlocked.Increment(ref shorter);
                        if (made is null) { wrong.Add($"{part.Name} {axis} shorter by {by} in {span}: {why}"); continue; }

                        if (share == 1f) continue;
                        // As much is taken as the same length more would have given.
                        var back = MeshStretch.Stretch(part.Mesh, axis, span.Middle, by, span).Mesh!;
                        double taken = volume - made.ComputeSignedVolume(), given = back.ComputeSignedVolume() - volume;
                        if (Math.Abs(taken - given) > 0.05 + given * 0.005) wrong.Add($"{part.Name} {axis} {span}: {taken} taken, {given} given");
                    }
            }
        });

        output.WriteLine($"{parts.Count} parts, {longer} longer, {shorter} shorter, {wrong.Count} wrong");
        Assert.True(wrong.IsEmpty, $"{wrong.Count} of {longer + shorter}:\n" + string.Join("\n", wrong.Order().Take(40)));
        Assert.True(shorter > 200);
    }

    private static List<(string Name, Mesh Mesh)> GeneratorCatalog()
    {
        var parts = new List<(string, Mesh)>();
        foreach (var generator in GeneratorRegistry.All)
        {
            IReadOnlyList<GeneratedPart> made;
            try { made = generator.Make(generator.Defaults(), Printer.Default).Parts; }
            catch (Exception) { continue; }   // one that needs a picture
            foreach (var part in made)
                if (part.Mesh.TriangleCount < 25_000 && part.Mesh.CheckHealth().IsWatertight) parts.Add(($"{generator.Id}/{part.Name}", part.Mesh));
        }
        return parts;
    }
}
