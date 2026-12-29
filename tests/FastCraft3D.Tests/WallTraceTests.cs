using System.IO;
using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

public class WallTraceTests(ITestOutputHelper output)
{
    /// <summary>A plan 400 x 300: walls 20 thick round one room with its corner cut off, a wall of 10 in it with a doorway, and what is no wall.</summary>
    /// <param name="askew">Degrees it was turned in the scanner, about its middle.</param>
    internal static Greyscale Plan(float askew = 0f, float wall = 1f, float floor = 0f)
    {
        const int w = 400, h = 300;
        var middle = new Vector2(w / 2f, h / 2f);
        var back = Matrix3x2.CreateRotation(-askew * MathF.PI / 180f, middle);

        static bool Box(Vector2 p, float x0, float y0, float x1, float y1) => p.X >= x0 && p.X < x1 && p.Y >= y0 && p.Y < y1;
        static bool Room(Vector2 p, float inset)
        {
            float slant = (p.X - 280 - (p.Y - 40)) / MathF.Sqrt(2); // the corner between (280, 40) and (360, 120)
            return Box(p, 40 + inset, 40 + inset, 360 - inset, 260 - inset) && slant < -inset;
        }
        float Ink(Vector2 p)
        {
            if (Room(p, 0) && !Room(p, 20)) return wall;
            if (Box(p, 60, 150, 140, 160) || Box(p, 180, 150, 340, 160)) return wall;
            if (Box(p, 100, 60, 102, 150) || Box(p, 60, 200, 300, 202) || Box(p, 20, 40, 22, 260)) return 1f; // lines, two of them into walls
            if (Vector2.Distance(p, new(200, 100)) < 6 || Box(p, 200, 220, 204, 236) || Box(p, 190, 220, 214, 224)) return 1f; // a spot and a letter
            return Room(p, 0) ? floor : 0f;
        }

        var ink = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int v = 0; v < 4; v++)
                    for (int u = 0; u < 4; u++)
                        sum += Ink(Vector2.Transform(new Vector2(x + (u + 0.5f) / 4, y + (v + 0.5f) / 4), back));
                ink[y * w + x] = sum / 16;
            }
        return new Greyscale(w, h, ink);
    }

    [Theory]
    [InlineData(0f, 1f, 0f)]
    [InlineData(1.5f, 1f, 0f)]
    [InlineData(-2f, 1f, 0f)]
    [InlineData(0f, 0.6f, 0f)] // gray walls
    [InlineData(0f, 1f, 0.35f)] // a colored floor
    public void ThickLinesAreWallsAndThinOnesAreNot(float askew, float wall, float floor)
    {
        var plan = Plan(askew, wall, floor);
        float dark = PictureTrace.Threshold(plan), thinnest = WallTrace.Thinnest(plan, dark);
        output.WriteLine($"dark {dark:0.00}, thinnest {thinnest:0.0}");
        Assert.InRange(thinnest, 3f, 10f);
        var walls = WallTrace.Find(plan, dark, thinnest);
        foreach (var l in walls) output.WriteLine(string.Join(" ", l.Select(p => $"{p.X:0.00},{p.Y:0.00}")));

        // The outside, and the room, which the wall in it does not divide for its doorway.
        Assert.Equal([5, 13], walls.Select(l => l.Count).Order());
        var turn = Matrix3x2.CreateRotation(askew * MathF.PI / 180f, new(200, 150));
        var corners = walls.SelectMany(l => l).ToList();
        foreach (var corner in new Vector2[] { new(40, 40), new(40, 260), new(360, 260), new(360, 120), new(280, 40), new(60, 60), new(60, 240), new(340, 240),
                     new(140, 150), new(140, 160), new(180, 150), new(180, 160), new(60, 150), new(340, 160) })
            Assert.InRange(corners.Min(p => Vector2.Distance(p, Vector2.Transform(corner, turn))), 0f, 0.7f);
    }

    /// <summary>A bracket filled in black, 400 long, with a tab 6 wide and a slot of 5: nothing thin beside it, so all of it is kept.</summary>
    [Fact]
    public void AFilledShapeKeepsItsNarrowestTab()
    {
        const int w = 500, h = 400;
        var ink = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (x is >= 50 and < 450 && y is >= 100 and < 350 && !(x is >= 200 and < 205 && y < 200) || x is >= 300 and < 306 && y is >= 40 and < 100) ink[y * w + x] = 1f;
        var picture = new Greyscale(w, h, ink);
        Assert.Equal(1f, WallTrace.ThinnestLine(picture, 0.5f));
        var shape = Assert.Single(WallTrace.Find(picture, 0.5f, 1f));
        Assert.Equal(12, shape.Count);
        Assert.Equal(40f, shape.Min(p => p.Y), 0.1f);
        Assert.Contains(shape, p => Vector2.Distance(p, new(205, 200)) < 0.1f);

        // On a plan there is something to be rid of.
        Assert.Equal(WallTrace.Thinnest(Plan(), 0.5f), WallTrace.ThinnestLine(Plan(), 0.5f));
    }

    /// <summary>A ring with a hair line through it: round it stays round, and the line goes when it is thinner than asked.</summary>
    [Fact]
    public void ByItsEdgesARoundShapeStaysRound()
    {
        const int w = 300;
        var ink = new float[w * w];
        for (int y = 0; y < w; y++)
            for (int x = 0; x < w; x++)
            {
                float r = Vector2.Distance(new(x + 0.5f, y + 0.5f), new(150, 150));
                ink[y * w + x] = MathF.Max(Math.Clamp(100.5f - r, 0, 1) * Math.Clamp(r - 59.5f, 0, 1), y is >= 149 and < 151 && x is >= 5 and < 295 ? 1 : 0);
            }
        var picture = new Greyscale(w, w, ink);
        var ring = WallTrace.Curves(picture, 0.5f, 6f);
        Assert.Equal(2, ring.Count);
        foreach (var loop in ring)
        {
            float round = loop.Average(p => Vector2.Distance(p, new(150, 150)));
            Assert.True(MathF.Abs(round - 100) < 0.5f || MathF.Abs(round - 60) < 0.5f, $"{round}");
            Assert.True(loop.Count > 30);
            // But for the hair's width where the line came in, a sample.
            Assert.All(loop, p => Assert.InRange(Vector2.Distance(p, new(150, 150)) - round, -1.6f, 1.6f));
        }
        // With the line, its inside is in two halves.
        Assert.Equal(3, WallTrace.Curves(picture, 0.5f, 1f).Count);
    }

    [Fact]
    public void APlanWithNothingThickHasNoWalls()
    {
        var ink = new float[200 * 200];
        for (int i = 20; i < 180; i++) ink[100 * 200 + i] = ink[i * 200 + 100] = 1f;
        Assert.Empty(WallTrace.Find(new Greyscale(200, 200, ink), 0.5f, 6f));
        Assert.True(WallTrace.Thinnest(new Greyscale(200, 200, new float[200 * 200]), 0.5f) >= 2f);
    }

    /// <summary>FC_PLAN is a picture, or several with ; between: the walls found are written beside it as a list of outlines, to look at.</summary>
    [Fact]
    public void ThePlansNamedAreTraced()
    {
        if (Environment.GetEnvironmentVariable("FC_PLAN") is not { Length: > 0 } files) return;
        foreach (string file in files.Split(';'))
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var ink = PictureReader.ReadInk(file, 1600);
            long read = clock.ElapsedMilliseconds;
            float dark = PictureTrace.Threshold(ink), thinnest = WallTrace.Thinnest(ink, dark);
            long guessed = clock.ElapsedMilliseconds;
            var walls = WallTrace.Find(ink, dark, thinnest);
            string said = $"{ink.Width} x {ink.Height}, dark {dark:0.00}, thinnest {thinnest:0.0}, {walls.Count} outlines, {walls.Sum(l => l.Count)} points, read {read} ms, guess {guessed - read} ms, find {clock.ElapsedMilliseconds - guessed} ms";
            output.WriteLine(said + $", as any picture {WallTrace.ThinnestLine(ink, dark):0.0}");
            File.WriteAllLines(file + ".walls.txt", walls.Select(l => string.Join(' ', l.Select(p => FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###}")))).Prepend(said));

            long before = clock.ElapsedMilliseconds;
            var openings = PlanOpenings.Find(ink, walls, thinnest);
            float per = PlanOpenings.MillimetresPerSample(openings) ?? 0f;
            File.WriteAllLines(file + ".openings.txt", openings.Select(o => string.Join(' ', o.Corners().Select(p => FormattableString.Invariant($"{p.X:0.#},{p.Y:0.#}")))
                + $" {PlanOpenings.KindOf(o, 1300f / per)} long={o.Long * per:0} out={o.Outside} lined={o.Lined} swings={o.Swings} ended={o.Ended}")
                .Prepend($"{per:0.00} mm to a sample, {clock.ElapsedMilliseconds - before} ms"));

            var house = new FastCraft3D.Generators.Buildings.HousePlan(ink);
            house.Take(new(dark, thinnest, walls, openings));
            before = clock.ElapsedMilliseconds;
            StlWriter.Write(file + ".stl", house.Build(50f, FastCraft3D.Generators.Buildings.HouseHeights.Default, 2f, out bool open));
            var fitted = house.Fit(50f, FastCraft3D.Generators.Buildings.HouseHeights.Default, 2f, FastCraft3D.Generators.Printer.Default, true, false, out int left);
            foreach (var set in fitted.SelectMany(f => f.Made.Parts.Select(p => (Name: p.Role == "glass" ? "glass" : f.Kind.ToString(),
                             Mesh: MeshTransform.Transformed(p.Mesh, Matrix4x4.CreateRotationZ(f.Turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(f.At))))).GroupBy(p => p.Name))
                StlWriter.Write($"{file}.{set.Key}.stl", Mesh.Combine(set.Select(p => p.Mesh).ToList()));
            output.WriteLine($"{left} left open");
            output.WriteLine($"{file}: built in {clock.ElapsedMilliseconds - before} ms, open: {open}");
        }
    }
}
