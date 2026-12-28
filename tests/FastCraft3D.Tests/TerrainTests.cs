using System.Buffers.Binary;
using System.IO;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Ground from a LiDAR survey: a .las file read, binned to a grid and made a solid.</summary>
public class TerrainTests
{
    /// <summary>
    /// A LAS 1.2 file of point format 1: a hill of ground 200 by 100 m, rising 20 m in the middle,
    /// with a house 10 m tall on it and a tree beside it, and a lake with no returns.
    /// </summary>
    private static string Survey(int format = 1, bool compressedFlag = false)
    {
        var points = new List<(double X, double Y, double Z, byte Class)>();
        for (double y = 0; y <= 100; y += 1)
            for (double x = 0; x <= 200; x += 1)
            {
                if (Math.Pow(x - 160, 2) + Math.Pow(y - 70, 2) < 15 * 15) continue;   // the lake
                double ground = 100 + 20 * Math.Exp(-(Math.Pow(x - 100, 2) + Math.Pow(y - 50, 2)) / 1500);
                points.Add((x, y, ground, 2));
                if (x is >= 40 and <= 50 && y is >= 40 and <= 50) points.Add((x, y, ground + 10, 6));
                if (x is >= 60 and <= 64 && y is >= 20 and <= 24) points.Add((x, y, ground + 15, 5));
            }
        points.Add((10, 10, 900, 7));   // a bird, as noise

        int length = format >= 6 ? 30 : 28;
        const int header = 227;
        var bytes = new byte[header + points.Count * length];
        var b = bytes.AsSpan();
        "LASF"u8.CopyTo(b);
        b[24] = 1;
        b[25] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(b[94..], header);
        BinaryPrimitives.WriteUInt32LittleEndian(b[96..], header);
        b[104] = (byte)(format | (compressedFlag ? 0x80 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(b[105..], (ushort)length);
        BinaryPrimitives.WriteUInt32LittleEndian(b[107..], (uint)points.Count);
        double[] scaleOffsetBox = [0.01, 0.01, 0.01, 500_000, 4_000_000, 0, 500_200, 500_000, 4_000_100, 4_000_000, 900, 100];
        for (int k = 0; k < scaleOffsetBox.Length; k++)
            BinaryPrimitives.WriteDoubleLittleEndian(b[(131 + 8 * k)..], scaleOffsetBox[k]);

        for (int n = 0; n < points.Count; n++)
        {
            var r = b.Slice(header + n * length, length);
            var p = points[n];
            BinaryPrimitives.WriteInt32LittleEndian(r, (int)Math.Round(p.X / 0.01));
            BinaryPrimitives.WriteInt32LittleEndian(r[4..], (int)Math.Round(p.Y / 0.01));
            BinaryPrimitives.WriteInt32LittleEndian(r[8..], (int)Math.Round(p.Z / 0.01));
            if (format >= 6) r[16] = p.Class;
            else r[15] = p.Class;
        }

        // Projected coordinates far from zero, as a real survey's are.
        for (int n = 0; n < points.Count; n++)
        {
            var r = b.Slice(header + n * length, length);
            BinaryPrimitives.WriteInt32LittleEndian(r, BinaryPrimitives.ReadInt32LittleEndian(r) + 50_000_000);
            BinaryPrimitives.WriteInt32LittleEndian(r[4..], BinaryPrimitives.ReadInt32LittleEndian(r[4..]) + 400_000_000);
        }
        for (int k = 3; k < 5; k++)
            BinaryPrimitives.WriteDoubleLittleEndian(b[(131 + 8 * k)..], 0);

        string path = Path.Combine(Path.GetTempPath(), $"terrain-{Guid.NewGuid():N}.las");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Mesh Made(string path, TerrainOptions options)
    {
        var survey = LasFile.Survey(path);
        var grid = Terrain.Grid(LasFile.Points(path), survey.Bounds, options);
        Assert.NotNull(grid);
        return Terrain.Build(grid, options);
    }

    [Fact]
    public void ASurveyComesOutAClosedTileOfTheWidthAskedFor()
    {
        string path = Survey();
        try
        {
            var mesh = Made(path, new TerrainOptions { Width = 120, Detail = 101, Base = 3 });
            var box = mesh.ComputeBounds();

            Assert.True(mesh.CheckHealth().IsWatertight);
            Assert.Equal(120f, box.Size.X, 0.01f);
            Assert.Equal(60f, box.Size.Y, 0.7f);
            Assert.Equal(0f, box.Min.Z, 0.001f);
            // Lowest point 3 mm up, and the hill's 20 m at 0.6 mm a metre above it.
            Assert.InRange(box.Max.Z, 3f + 18 * 0.6f, 3f + 22 * 0.6f);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheSurveyKnowsItsClassesAndLeavesTheNoiseOut()
    {
        string path = Survey();
        try
        {
            var survey = LasFile.Survey(path, samples: 1_000_000);
            Assert.True(survey.HasGround);
            Assert.True(survey.HasBuildings);
            Assert.Equal(200, survey.Bounds.Across, 0.01);
            Assert.Equal(100, survey.Bounds.Along, 0.01);
            Assert.InRange(survey.HighestZ, 119, 121);   // the hilltop, not the bird at 900
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BareGroundLeavesTheHouseAndTheTreeOut()
    {
        string path = Survey(format: 6);
        try
        {
            var everything = Made(path, new TerrainOptions { Width = 200, Detail = 201, Base = 2 });
            var ground = Made(path, new TerrainOptions { Width = 200, Detail = 201, Base = 2, Surface = TerrainSurface.GroundOnly });

            float HighestNear(Mesh m, float x, float y) => m.Positions
                .Where(p => MathF.Abs(p.X - x) < 3 && MathF.Abs(p.Y - y) < 3).Max(p => p.Z);

            // The house's middle is at 45, 45 on ground centred at 100, 50 - that is -55, -5 on the tile.
            Assert.True(HighestNear(everything, -55, -5) - HighestNear(ground, -55, -5) > 8);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ALakeWithNoReturnsIsFilledLevelWithItsShore()
    {
        string path = Survey();
        try
        {
            var mesh = Made(path, new TerrainOptions { Width = 200, Detail = 201, Base = 2 });
            // The lake's middle at 160, 70 is 60, 20 on the tile; its shore is about 2 mm above the base.
            float middle = mesh.Positions.Where(p => MathF.Abs(p.X - 60) < 1 && MathF.Abs(p.Y - 20) < 1).Max(p => p.Z);
            Assert.InRange(middle, 2f, 2f + 5f);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ACompressedSurveyThatDoesNotSayHowIsCalledDamaged()
    {
        string path = Survey(compressedFlag: true);
        try
        {
            var refusal = Assert.Throws<InvalidDataException>(() => LasFile.Survey(path));
            Assert.Contains("damaged LAZ file", refusal.Message);
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Real files, for there is no LASzip here to make one with: FC_LAZ is a folder of .laz files, each
    /// with the plain .las it was made from beside it where there is one. Writes what it found to
    /// laz.txt in there.
    /// </summary>
    [Fact]
    public void RealCompressedSurveysHaveThePointsOfTheirPlainTwins()
    {
        if (Environment.GetEnvironmentVariable("FC_LAZ") is not { Length: > 0 } folder) return;

        var said = new List<string>();
        foreach (string packed in Directory.GetFiles(folder, "*.laz").Order())
        {
            string name = Path.GetFileNameWithoutExtension(packed), plain = Path.ChangeExtension(packed, ".las");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var survey = LasFile.Survey(packed);
                long looked = clock.ElapsedMilliseconds;
                var points = LasFile.Points(packed).ToList();
                said.Add($"{name}: format {survey.Format}, {points.Count} points of {survey.Points}, looked {looked} ms, read {clock.ElapsedMilliseconds - looked} ms, "
                    + $"box {survey.Bounds}, classes {string.Join(' ', points.GroupBy(p => p.Class).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"))}");
                Assert.Equal(survey.Points, points.Count);

                if (!File.Exists(plain)) continue;
                // A file in blocks, as COPC is, has its points in another order.
                // It may count from another corner too, so to the thousandth.
                static List<TerrainPoint> Sorted(IEnumerable<TerrainPoint> p) => [.. p.Select(q => new TerrainPoint(Math.Round(q.X, 3), Math.Round(q.Y, 3), Math.Round(q.Z, 3), q.Class))
                    .OrderBy(q => q.X).ThenBy(q => q.Y).ThenBy(q => q.Z).ThenBy(q => q.Class)];
                bool blocks = LasFile.Survey(plain).Format != survey.Format;
                List<TerrainPoint> twin = [.. LasFile.Points(plain)];
                Assert.Equal(blocks ? Sorted(twin) : twin, blocks ? Sorted(points) : points);
                said.Add("    the same as its twin, every point");
            }
            catch (InvalidDataException refusal) { said.Add($"{name}: {refusal.Message.Split('\n')[0].Trim()}"); }
            finally { File.WriteAllLines(Path.Combine(folder, "laz.txt"), said); }
        }
    }

    /// <summary>A download that stopped short, and bytes gone wrong: said plainly, never an answer and never without end.</summary>
    [Fact]
    public void ADamagedCompressedSurveyIsRefusedOrReadAndNeverHangs()
    {
        if (Environment.GetEnvironmentVariable("FC_LAZ") is not { Length: > 0 } folder) return;

        string path = Path.Combine(Path.GetTempPath(), $"terrain-{Guid.NewGuid():N}.laz");
        try
        {
            foreach (string name in new[] { "point-color-time.laz", "1.2-with-color.laz", "extrabytes.laz" })
            {
                var whole = File.ReadAllBytes(Path.Combine(folder, name));
                File.WriteAllBytes(path, whole[..(whole.Length * 2 / 3)]);
                Assert.Contains("damaged LAZ file", Assert.Throws<InvalidDataException>(() => LasFile.Points(path).Count()).Message);

                var random = new Random(7);
                for (int n = 0; n < 150; n++)
                {
                    var bytes = (byte[])whole.Clone();
                    for (int k = 0; k < 3; k++) bytes[random.Next(94, bytes.Length)] = (byte)random.Next(256);
                    File.WriteAllBytes(path, bytes);
                    try { LasFile.Points(path).Count(); }
                    catch (InvalidDataException) { }
                }
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheLibraryTileIsClosed()
    {
        var made = new FastCraft3D.Generators.Terrain.LidarTerrain().Make(new FastCraft3D.Generators.Terrain.LidarTerrain.Settings(), FastCraft3D.Generators.Printer.Default);
        Assert.All(made.Parts, p => Assert.True(p.Mesh.CheckHealth().IsWatertight));
    }

    /// <summary>A scan of a garden, in metres from its own corner, has numbers as small as degrees and was made hundreds of kilometres wide.</summary>
    [Theory]
    [InlineData(0.001, false)]
    [InlineData(0.0000001, true)]
    public void ASmallScanInMetresIsNotTakenForDegrees(double scale, bool degrees)
    {
        string path = Survey();
        try
        {
            // The same file with its box and its steps made those of a plot 4 by 2 across.
            var bytes = File.ReadAllBytes(path);
            var b = bytes.AsSpan();
            for (int k = 0; k < 2; k++) BinaryPrimitives.WriteDoubleLittleEndian(b[(131 + 8 * k)..], scale);
            foreach (int k in new[] { 3, 4 }) BinaryPrimitives.WriteDoubleLittleEndian(b[(131 + 8 * k)..], 0);
            int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[107..]), length = BinaryPrimitives.ReadUInt16LittleEndian(b[105..]);
            for (int n = 0; n < count; n++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(b[(227 + n * length)..], (int)(n % 100 * 0.04 / scale));
                BinaryPrimitives.WriteInt32LittleEndian(b[(231 + n * length)..], (int)(n / 100 * 100 / (double)count * 2 / scale));
            }
            foreach (int k in new[] { 6, 7, 8, 9 }) BinaryPrimitives.WriteDoubleLittleEndian(b[(131 + 8 * k)..], 0);
            File.WriteAllBytes(path, bytes);

            var survey = LasFile.Survey(path);
            Assert.Equal(degrees, survey.Geographic);
            Assert.Equal(degrees ? 111_320 * 4 : 4, survey.Bounds.Across, degrees ? 10_000 : 0.1);
        }
        finally { File.Delete(path); }
    }
}
