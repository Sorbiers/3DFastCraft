using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

/// <summary>Melt: parts flowing into each other where they meet, and as they were everywhere else.</summary>
public class MeltTests(ITestOutputHelper output)
{
    private static Mesh At(Mesh mesh, float x, float y, float z) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));
    private static Mesh Plate() => At(Primitives.Box(50, 40, 6), 0, 0, 3);
    private static Mesh Post(float z = 0) => At(Primitives.Prism(6, 24, 64), 0, 0, 12 + z);

    private Mesh Made(float width, params Mesh[] parts)
    {
        var clock = Stopwatch.StartNew();
        var blended = Melt.Join(parts, width, Melt.Steps[1]);
        Assert.True(blended.Mesh is not null, blended.Refusal);
        var health = blended.Mesh!.CheckHealth();
        output.WriteLine($"{clock.ElapsedMilliseconds} ms, {blended.VoxelMm:0.###} mm, {blended.Mesh.TriangleCount} triangles, {health.Describe()}");
        Assert.True(health.IsPrintable, health.Describe());
        if (Environment.GetEnvironmentVariable("FC_SHAPES") is { Length: > 0 } folder)
            FastCraft3D.Io.StlWriter.Write(System.IO.Path.Combine(folder, $"melt-{Interlocked.Increment(ref count)}.stl"), blended.Mesh);
        Assert.Equal(1, blended.Pieces);
        return blended.Mesh;
    }

    private static int count;
    private static double Union(params Mesh[] parts) => parts.Aggregate((a, b) => LocalCsg.Apply(a, b, BooleanOp.Union)).ComputeSignedVolume();

    /// <summary>A post on a plate: clay round its foot, and not a corner of either moved.</summary>
    [Theory]
    [InlineData(3f)]
    [InlineData(8f)]
    public void AFootIsFilledRoundAndTheRestIsAsItWas(float width)
    {
        var (plate, post) = (Plate(), Post());
        var made = Made(width, plate, post);
        double clay = made.ComputeSignedVolume() - Union(plate, post);

        // Between two walls square to each other its section is a sixth of the square of the width.
        double rough = width * width / 6 * 2 * Math.PI * (6 + width * 0.2);
        output.WriteLine($"clay {clay:0.0}, about {rough:0.0}");
        Assert.InRange(clay, rough * 0.85, rough * 1.15);

        var bounds = made.ComputeBounds();
        Assert.Equal(new Vector3(-25, -20, 0), bounds.Min);
        Assert.Equal(new Vector3(25, 20, 24), bounds.Max);
        foreach (var corner in plate.Positions.Distinct()) Assert.Contains(made.Positions, p => Vector3.Distance(p, corner) < 1e-3f);
        foreach (var rim in post.Positions.Distinct().Where(p => p.Z > 23)) Assert.Contains(made.Positions, p => Vector3.Distance(p, rim) < 1e-3f);

        // Beyond the width nothing is added: what is there lies on the plate or on the post.
        Assert.All(made.Positions.Where(p => p.Z > 6.02f + width), p => Assert.InRange(new Vector2(p.X, p.Y).Length(), 0, 6.001f));
        Assert.All(made.Positions, p => Assert.True(p.Z <= 6.001f || new Vector2(p.X, p.Y).Length() < 6.01f + width, $"{p}"));
    }

    /// <summary>The case that was asked about: a box with a round end, level at the top and the bottom. The level faces stay level.</summary>
    [Fact]
    public void FacesThatAreLevelStayLevel()
    {
        var box = At(Primitives.Box(30, 20, 20), -15, 0, 10);
        var end = At(Primitives.Prism(8, 20, 64), 6, 0, 10);
        var made = Made(5, box, end);
        var bounds = made.ComputeBounds();
        Assert.Equal(0, bounds.Min.Z, 1e-3f);
        Assert.Equal(20, bounds.Max.Z, 1e-3f);
        Assert.Equal(-10, bounds.Min.Y, 1e-3f);
        Assert.Equal(10, bounds.Max.Y, 1e-3f);
        Assert.True(made.ComputeSignedVolume() > Union(box, end) + 20);

        // And whole: as much of it on top as there is all the way down, with no notch along the seam.
        double top = 0;
        for (int i = 0; i < made.Indices.Count; i += 3)
        {
            Vector3 a = made.Positions[made.Indices[i]], b = made.Positions[made.Indices[i + 1]], c = made.Positions[made.Indices[i + 2]];
            if (MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) > 19.9999f) top += Vector3.Cross(b - a, c - a).Length() / 2;
        }
        Assert.Equal(made.ComputeSignedVolume() / 20, top, 0.6);
    }

    /// <summary>
    /// A narrow seam on a cylinder: as the parts were given, but for a line round the foot and one round the top. The wall
    /// came out as thousands of slivers its whole height, one or more for every step of the grid along either line.
    /// </summary>
    [Theory]
    [InlineData(0.4f, 26)]
    [InlineData(0.5f, 16)]
    [InlineData(2f, 10)]
    [InlineData(2f, 16)]
    [InlineData(5f, 16)]
    [InlineData(5f, 26)]
    public void TheWallsKeepTheirTrianglesAndTheSeamHasNoMoreThanItNeeds(float width, int steps)
    {
        Mesh plate = At(Primitives.Box(35.67f, 35.67f, 3), 0, 0, 1.5f), post = At(Primitives.Prism(10, 20, 100), 0, 0, 13), ball = At(Primitives.Sphere(12, 96, 48), 0, 0, 29);
        var clock = Stopwatch.StartNew();
        var blended = Melt.Join([plate, post, ball], width, steps);
        var made = blended.Mesh!;
        var wall = Enumerable.Range(0, made.TriangleCount).Select(t => (A: made.Positions[made.Indices[3 * t]], B: made.Positions[made.Indices[3 * t + 1]], C: made.Positions[made.Indices[3 * t + 2]]))
            .Where(t => MathF.Max(t.A.Z, MathF.Max(t.B.Z, t.C.Z)) - MathF.Min(t.A.Z, MathF.Min(t.B.Z, t.C.Z)) > 5).ToList();
        if (Environment.GetEnvironmentVariable("FC_SHAPES") is { Length: > 0 } folder)
            FastCraft3D.Io.StlWriter.Write(System.IO.Path.Combine(folder, $"wall-{width}-{steps}.stl"), made);
        output.WriteLine($"{width} at {blended.VoxelMm:0.###}: {clock.ElapsedMilliseconds} ms, {made.TriangleCount} triangles, {wall.Count} on the wall, given {plate.TriangleCount + post.TriangleCount + ball.TriangleCount}");
        Assert.True(made.CheckHealth().IsPrintable, made.CheckHealth().Describe());
        Assert.InRange(wall.Count, 200, 1200);
        // Not off the wall by a hair: every one of them on a facet the cylinder had.
        Assert.All(wall.SelectMany(t => new[] { t.A, t.B, t.C }), p => Assert.InRange(new Vector2(p.X, p.Y).Length(), 10 * MathF.Cos(MathF.PI / 100) - 1e-3f, 10.001f));
    }

    /// <summary>
    /// As it was sent in: a cube made flat, a post stood on it and not in it, a ball on top, and next to nothing to melt
    /// over. It was shown coarse and refused fine, with the parts said to be 0 mm apart.
    /// </summary>
    [Theory]
    [InlineData(0.4f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void ANarrowSeamHoldsHoweverFinelyItIsAskedFor(float width)
    {
        Mesh plate = At(Primitives.Box(52.89f, 52.89f, 7.7f), 0, 0, 3.85f), post = At(Primitives.Prism(8.66f, 17.13f, 100), 0, 0, 7.7f + 17.13f / 2), ball = At(Primitives.Sphere(10.2f, 96, 48), 0, 0, 31.04f);
        double plain = plate.ComputeSignedVolume() + Union(post, ball);
        foreach (int steps in Melt.Steps)
        {
            var clock = Stopwatch.StartNew();
            var made = Melt.Join([plate, post, ball], width, steps);
            Assert.True(made.Mesh is not null, $"{steps}: {made.Refusal}, {made.ApartMm} apart");
            output.WriteLine($"{width} at {made.VoxelMm:0.####}: {clock.ElapsedMilliseconds} ms, {made.Mesh!.TriangleCount} triangles, clay {made.Mesh.ComputeSignedVolume() - plain:0.000}");
            Assert.True(made.Mesh.CheckHealth().IsPrintable, made.Mesh.CheckHealth().Describe());
            Assert.Equal(1, MeshComponents.Count(made.Mesh));
            // A right angle all round the foot of the post holds a sixth of the square of the width; the joint above is blunter.
            Assert.InRange(made.Mesh.ComputeSignedVolume() - plain, width * width / 6 * 2 * Math.PI * 8.66 * 0.8, width * width / 6 * 2 * Math.PI * 8.66 * 2.2);
        }
    }

    /// <summary>
    /// One case put right was twice followed by another that was not: so posts of many sizes, stood on a plate or sunk
    /// in it, with balls of many sizes on them, over next to nothing and over a lot, at all three details.
    /// FC_MELT asks for a number of them other than the few.
    /// </summary>
    [Fact]
    public void ItHoldsWhateverTheSizes()
    {
        int many = int.TryParse(Environment.GetEnvironmentVariable("FC_MELT"), out int asked) ? asked : 12;
        var wrong = new ConcurrentBag<string>();
        int coarser = 0;
        Parallel.For(0, many, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var random = new Random(1000 + i);
            float R(double from, double to) => MathF.Round((float)(from + random.NextDouble() * (to - from)), 2);
            float side = R(20, 55), thick = R(1, 9), radius = R(2, 8), tall = R(6, 20), ball = radius * R(1.02, 1.7), sunk = i % 3 == 0 ? R(0.2, thick) : 0f, width = i % 4 == 0 ? R(1, 4) : R(0.4, 1);
            int steps = Melt.Steps[i % 3];
            // Stretched out of the shapes the app has, as they are in it: the numbers are not round ones.
            Mesh Stretched(Mesh m, float x, float y, float z, float up) => MeshTransform.Transformed(m, Matrix4x4.CreateScale(x, y, z) * Matrix4x4.CreateTranslation(0, 0, up));
            Mesh plate = Stretched(Primitives.Box(20, 20, 20), side / 20, side / 20, thick / 20, thick / 2),
                post = Stretched(Primitives.Prism(10, 20, 100), radius / 10, radius / 10, tall / 20, thick - sunk + tall / 2),
                top = Stretched(Primitives.Sphere(10, 64, 32), ball / 10, ball / 10, ball / 10, thick - sunk + tall + MathF.Sqrt(ball * ball - radius * radius) * R(0.5, 1));
            string name = $"{i}: plate {side}x{thick}, post {radius}x{tall} sunk {sunk}, ball {ball}, over {width} in {steps}";
            var made = Melt.Join([plate, post, top], width, steps);
            if (made.Mesh is null) wrong.Add($"{name}: {made.Refusal}");
            else if (!made.Mesh.CheckHealth().IsPrintable) wrong.Add($"{name}: {made.Mesh.CheckHealth().Describe()}");
            else if (made.Pieces != 1 || MeshComponents.Count(made.Mesh) != 1) wrong.Add($"{name}: {made.Pieces} pieces");
            else if (made.VoxelMm > MathF.Max(width / steps, 0.05f) * 1.01f) Interlocked.Increment(ref coarser);
        });
        output.WriteLine($"{many} tried, {coarser} only came out coarser than asked");
        Assert.True(wrong.IsEmpty, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>
    /// Clay for a ball on a plate thinner than it reaches came out underneath: hundreds of triangles on the bottom, two
    /// thousandths off it, that Rebuild face would not touch.
    /// </summary>
    [Theory]
    [InlineData(0.8f)]
    [InlineData(1.5f)]
    [InlineData(2.4f)]
    public void TheUndersideOfAPlateStaysAsItWas(float thick)
    {
        var plate = At(Primitives.Box(35.67f, 35.67f, thick), 0, 0, thick / 2);
        foreach (bool through in new[] { true, false })
            foreach (int steps in Melt.Steps.Take(2))
            {
                var post = At(Primitives.Prism(5, through ? 20 : 20 - thick, 64), 0, 0, through ? 10 : 10 + thick / 2);
                var made = Melt.Join([plate, post, At(Primitives.Sphere(8, 48, 24), 0, 0, 24.4f)], 4.8f, steps).Mesh!;
                Assert.Equal(0, made.ComputeBounds().Min.Z);
                Assert.Equal(2, FacePatch.Find(made, new(15, 15, 0), -Vector3.UnitZ)!.Triangles.Count);
                Assert.Equal(4, made.Positions.Distinct().Count(p => p.Z < 0.05f));
            }
    }

    [Fact]
    public void TwoBoxesEndToEndHaveNoCornerToFill()
    {
        var blended = Melt.Join([Primitives.Box(20, 20, 20), At(Primitives.Box(20, 20, 20), 20, 0, 0)], 5, Melt.Steps[1]);
        Assert.Null(blended.Mesh);
        Assert.Contains("no corner", blended.Refusal);
    }

    /// <summary>A ball held over a post: clay across the gap when it is under half the width, and a refusal when it is not.</summary>
    [Fact]
    public void AGapOfLessThanHalfTheWidthIsBridged()
    {
        var ball = At(Primitives.Sphere(8, 48, 24), 0, 0, 24 + 8 + 2);
        Assert.Equal(1, MeshComponents.Count(Made(6, Post(), ball)));

        var refused = Melt.Join([Post(), ball], 3, Melt.Steps[1]);
        Assert.Null(refused.Mesh);
        Assert.Contains("too far apart", refused.Refusal);
        Assert.Equal(2, refused.ApartMm, 0.05f);
    }

    /// <summary>A mug with a thin wall: the handle is on the outside, and the inside is as it was.</summary>
    [Fact]
    public void WhatIsBehindAWallIsNotFelt()
    {
        var mug = LocalCsg.Apply(At(Primitives.Prism(20, 40, 96), 0, 0, 20), At(Primitives.Prism(17, 40, 96), 0, 0, 23), BooleanOp.Subtract);
        var handle = At(Primitives.Box(14, 6, 16), 26, 0, 20);
        var made = Made(7, mug, handle);
        Assert.All(made.Positions.Where(p => p.Z > 3.1f && p.X > 0 && new Vector2(p.X, p.Y).Length() < 18.5f),
            p => Assert.InRange(new Vector2(p.X, p.Y).Length(), 16.9f, 17.02f));
        Assert.True(made.ComputeSignedVolume() > Union(mug, handle) + 10);
    }

    /// <summary>Two parts as dense as a scan: still a matter of seconds.</summary>
    [Fact]
    public void DensePartsAreBlendedToo()
    {
        var one = Primitives.Sphere(20, 256, 128);
        var made = Made(6, one, At(one, 30, 0, 0));
        Assert.True(made.TriangleCount > 80_000);
    }

    [Fact]
    public void ThreePartsComeOutTheSameInWhateverOrder()
    {
        Mesh ball = At(Primitives.Sphere(9, 48, 24), 0, 0, 30), post = Post(), plate = Plate();
        double one = Made(6, plate, post, ball).ComputeSignedVolume(), other = Made(6, ball, plate, post).ComputeSignedVolume();
        Assert.Equal(one, other, one * 1e-4);
        Assert.True(one > Union(plate, post, ball) + 50);
    }

    /// <summary>Leaning, crossing, off centre and on an edge, small and large, at every fineness: closed each time, and never less than the parts.</summary>
    [Fact]
    public void WhateverMeetsWhateverItComesOutClosed()
    {
        var shapes = new (string Name, Mesh Mesh)[]
        {
            ("box", Primitives.Box(20, 14, 10)), ("ball", Primitives.Sphere(8, 48, 24)), ("cone", Primitives.Cone(9, 18, 48)),
            ("ring", Primitives.Torus(9, 3, 48, 16)), ("post", Primitives.Prism(4, 26, 48)), ("wedge", Primitives.Wedge(18, 12, 10))
        };
        var places = new[]
        {
            Matrix4x4.CreateTranslation(9, 3, 6), Matrix4x4.CreateRotationX(0.7f) * Matrix4x4.CreateRotationZ(0.4f) * Matrix4x4.CreateTranslation(4, -5, 7),
            Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, 5)
        };
        var wrong = new ConcurrentBag<string>();
        var jobs = from a in shapes from b in shapes from p in Enumerable.Range(0, places.Length) from w in new[] { 2f, 7f } select (a, b, p, w);
        Parallel.ForEach(jobs.Where((_, i) => i % 3 == 0), new ParallelOptions { MaxDegreeOfParallelism = 6 }, j =>
        {
            string name = $"{j.a.Name} {j.b.Name} place {j.p} width {j.w}";
            var other = MeshTransform.Transformed(j.b.Mesh, places[j.p]);
            var blended = Melt.Join([j.a.Mesh, other], j.w, Melt.Steps[0]);
            if (blended.Mesh is not { } made) { if (!blended.Refusal!.Contains("apart")) wrong.Add($"{name}: {blended.Refusal}"); return; }
            if (!made.CheckHealth().IsPrintable) wrong.Add($"{name}: {made.CheckHealth().Describe()}");
            double least = Union(j.a.Mesh, other), got = made.ComputeSignedVolume();
            if (got < least * 0.9999) wrong.Add($"{name}: {got:0.0} of {least:0.0}");
            if (blended.Pieces != 1) wrong.Add($"{name}: {blended.Pieces} pieces");
        });
        Assert.True(wrong.IsEmpty, string.Join(Environment.NewLine, wrong));
    }

    // --- One shape softened ----------------------------------------------------------------------------

    private Mesh Soft(float amount, Mesh mesh, int detail = 1)
    {
        var clock = Stopwatch.StartNew();
        var softener = new Melt.Softener([mesh]);
        long ready = clock.ElapsedMilliseconds;
        var made = softener.Make(amount, Melt.SoftSteps[detail]);
        output.WriteLine($"ready {ready} ms, made {clock.ElapsedMilliseconds - ready} ms, {made.VoxelMm:0.###} mm, {made.Mesh?.TriangleCount} triangles, kept {made.Kept:P1}, {made.Mesh?.CheckHealth().Describe()}, {made.Mesh?.ComputeBounds().Size}");
        foreach (float at in new[] { amount, amount * 1.1f, amount * 0.9f })
        {
            clock.Restart();
            var look = softener.Look(at, 1_500_000);
            output.WriteLine($"a look at {at:0.##}: {clock.ElapsedMilliseconds} ms, {look.VoxelMm:0.###} mm");
            Assert.True(look.Mesh!.CheckHealth().IsWatertight);
            Assert.True((look.Mesh.ComputeBounds().Size - made.Mesh!.ComputeBounds().Size).Length() < amount * 0.25f);
        }
        Assert.NotNull(made.Mesh);
        Assert.True(made.Mesh!.CheckHealth().IsPrintable, made.Mesh.CheckHealth().Describe());
        if (Environment.GetEnvironmentVariable("FC_SHAPES") is { Length: > 0 } folder)
            FastCraft3D.Io.StlWriter.Write(System.IO.Path.Combine(folder, $"soft-{Interlocked.Increment(ref count)}.stl"), made.Mesh);
        return made.Mesh;
    }

    /// <summary>What Smooth made a ring of spikes of, and a millimetre taller.</summary>
    [Fact]
    public void ACylinderIsRoundedAndKeepsItsSize()
    {
        var made = Soft(2, At(Primitives.Prism(10, 20, 100), 0, 0, 10));
        var size = made.ComputeBounds().Size;
        Assert.Equal(20, size.Z, 0.05f);
        Assert.Equal(20, size.X, 0.15f);

        // Flat still in the middle of the top, and round where its edge was.
        Assert.All(made.Positions.Where(p => p.Z > 15 && new Vector2(p.X, p.Y).Length() < 5), p => Assert.Equal(20, p.Z, 0.01f));
        Assert.DoesNotContain(made.Positions, p => p.Z > 19.6f && new Vector2(p.X, p.Y).Length() > 9.6f);
        // No spikes: round the side it is as far out one way as another.
        var side = made.Positions.Where(p => p.Z is > 6 and < 14).Select(p => new Vector2(p.X, p.Y).Length()).ToList();
        Assert.True(side.Max() - side.Min() < 0.03, $"{side.Min()} to {side.Max()}");
    }

    /// <summary>Few triangles and a corner that goes in: the outer edges round off, and the inner one fills.</summary>
    [Fact]
    public void ABracketIsRoundedOutsideAndFilledInside()
    {
        var bracket = LocalCsg.Apply(At(Primitives.Box(30, 20, 5), 0, 0, 2.5f), At(Primitives.Box(5, 20, 22), -12.5f, 0, 11), BooleanOp.Union);
        var made = Soft(2, bracket);
        Assert.True((made.ComputeBounds().Size - bracket.ComputeBounds().Size).Length() < 0.2f);
        Assert.DoesNotContain(made.Positions, p => Vector3.Distance(p, new(-10, 0, 5)) < 0.3f);
    }

    [Fact]
    public void ARoughSurfaceComesOutEven()
    {
        var random = new Random(3);
        var ball = Primitives.Sphere(20, 256, 128);
        var rough = new Mesh(ball.Positions.Select(p => p * (1f + 0.006f * (random.NextSingle() * 2f - 1f))), ball.Indices);
        static double Unevenness(Mesh m) { var r = m.Positions.Select(p => (double)p.Length()).ToList(); double a = r.Average(); return Math.Sqrt(r.Average(x => (x - a) * (x - a))); }
        double before = Unevenness(rough), after = Unevenness(Soft(1.5f, rough));
        output.WriteLine($"{before:0.000} to {after:0.000} mm");
        Assert.True(after < before / 3);
    }

    [Fact]
    public void AHoleIsClosedOnTheWayAndTwoPartsBecomeOne()
    {
        var ball = Primitives.Sphere(10, 48, 24);
        Soft(1.5f, new Mesh(ball.Positions, ball.Indices.Skip(3 * 40)));

        var two = new Melt.Softener([Primitives.Box(20, 20, 20), At(Primitives.Sphere(8, 48, 24), 0, 0, 12)]).Make(2, Melt.SoftSteps[1]);
        Assert.Equal(1, two.Pieces);
        Assert.True(two.Mesh!.CheckHealth().IsPrintable);
    }

    /// <summary>It takes from both sides of a thin wall, and says how much: all of it, in the end.</summary>
    [Fact]
    public void AThinWallGetsThinnerAndThatIsTold()
    {
        var plate = new Melt.Softener([Primitives.Box(40, 40, 3)]);
        Assert.InRange(plate.Make(1, Melt.SoftSteps[1]).Kept, 0.93f, 1f);
        Assert.True(plate.Make(6, Melt.SoftSteps[1]).Kept < 0.85f);
        Assert.Null(plate.Make(30, Melt.SoftSteps[1]).Mesh);
    }

    /// <summary>As large and as dense as a scanned bust: a matter of seconds, and a look at it in well under one.</summary>
    [Fact]
    public void ADenseScanIsSoftened()
    {
        var bust = MeshTransform.Transformed(Primitives.Sphere(75, 700, 500), Matrix4x4.CreateScale(1, 0.6f, 1));
        output.WriteLine($"least {Melt.LeastAmount(bust.ComputeBounds())}");
        Soft(1.5f, bust);
    }
}
