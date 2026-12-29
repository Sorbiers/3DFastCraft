using System.IO;
using System.Numerics;
using System.Text;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// STEP files, by way of the converter beside the app. What it answers is read here from bytes made by hand;
/// the converter itself is tried only where tools/step/build.ps1 has made it.
/// </summary>
public class StepFileTests
{
    /// <summary>A box as the converter gives it: each face with points of its own.</summary>
    private static void Box(BinaryWriter to, string name, string assembly, byte[]? colour, float size, Vector3 at)
    {
        void Text(string text) { var bytes = Encoding.UTF8.GetBytes(text); to.Write(bytes.Length); to.Write(bytes); }
        Text(name);
        Text(assembly);
        to.Write((byte)(colour is null ? 0 : 1));
        to.Write(colour ?? new byte[3]);

        var box = Primitives.Box(size, size, size);
        to.Write(box.Indices.Count);
        foreach (int i in box.Indices)
        {
            var p = box.Positions[i] + at;
            to.Write(p.X); to.Write(p.Y); to.Write(p.Z);
        }
        to.Write(box.Indices.Count / 3);
        for (int i = 0; i < box.Indices.Count; i++) to.Write(i);
    }

    private static byte[] Answer(Action<BinaryWriter> parts, int count, int version = 1)
    {
        using var memory = new MemoryStream();
        using var to = new BinaryWriter(memory);
        to.Write("FCST"u8);
        to.Write(version);
        to.Write(count);
        parts(to);
        to.Flush();
        return memory.ToArray();
    }

    [Fact]
    public void ThePartsComeWithTheirNamesAndColoursAndTheirFacesJoined()
    {
        var parts = StepFile.Parse(new MemoryStream(Answer(to =>
        {
            Box(to, "Корпус", "Motor", [255, 0, 51], 20, Vector3.Zero);
            Box(to, "", "Motor", null, 5, new(30, 0, 0));
        }, 2)));

        Assert.Equal(["Корпус", ""], parts.Select(p => p.Name));
        Assert.Equal(new Vector3(1, 0, 0.2f), parts[0].Colour);
        Assert.Null(parts[1].Colour);
        Assert.All(parts, p => Assert.True(p.Mesh.CheckHealth().IsWatertight));
        Assert.Equal(8, parts[0].Mesh.Positions.Count);
        Assert.Equal(8000, parts[0].Mesh.ComputeSignedVolume(), 1.0);
    }

    [Fact]
    public void EdgesThatMissEachOtherByAHairAreJoinedAndAGapIsLeftAGap()
    {
        static Mesh Apart(float by)
        {
            var box = Primitives.Box(20, 20, 20);
            var points = box.Indices.Select((i, n) => box.Positions[i] + (n % 6 == 0 ? new Vector3(by, 0, 0) : Vector3.Zero)).ToList();
            return new Mesh(points, Enumerable.Range(0, points.Count));
        }
        Assert.True(StepFile.Joined(Apart(0.004f)).CheckHealth().IsWatertight);
        Assert.False(StepFile.Joined(Apart(0.3f)).CheckHealth().IsWatertight);
    }

    [Fact]
    public void AnAnswerCutShortOrOfAnotherVersionIsRefusedInWords()
    {
        var whole = Answer(to => Box(to, "A", "", null, 10, Vector3.Zero), 1);
        foreach (int cut in new[] { 2, 11, 20, whole.Length - 1 })
            Assert.Throws<InvalidDataException>(() => StepFile.Parse(new MemoryStream(whole[..cut])));
        Assert.Contains("another version", Assert.Throws<InvalidDataException>(() => StepFile.Parse(new MemoryStream(Answer(_ => { }, 0, version: 9)))).Message);
        Assert.Throws<InvalidDataException>(() => StepFile.Parse(new MemoryStream(Answer(to => to.Write(int.MaxValue), 1))));
    }

    [Fact]
    public void TheEndingIsKnownWhereverFilesComeIn()
    {
        Assert.True(IncomingFiles.Understood(@"C:\a\Motor.STEP"));
        Assert.True(IncomingFiles.Understood(@"C:\a\motor.stp"));
        Assert.True(StepFile.IsStep("x.Stp"));
        Assert.False(StepFile.IsStep("x.stl"));
    }

    /// <summary>A real one through the real converter: FC_STEP names a file or a folder of them.</summary>
    [Fact]
    public async Task ARealFileComesInAtItsSizeStandingInTheMiddleOfThePlate()
    {
        if (!StepFile.CanRead || Environment.GetEnvironmentVariable("FC_STEP") is not { Length: > 0 } given) return;

        var said = new StringBuilder();
        foreach (string file in Directory.Exists(given) ? Directory.GetFiles(given) : [given])
        {
            var model = new MainViewModel { LeavesTheComputerAlone = true };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await model.ImportWithSteps([file]);
            var all = model.Scene.Objects.ToList();
            Assert.NotEmpty(all);
            var box = all.Select(o => o.WorldBounds).Aggregate(Bounds.Empty, (a, b) => a.Union(b));
            Assert.Equal(0, box.Min.Z, 0.01f);
            Assert.Equal(0, box.Center.X, 0.01f);
            int closed = all.Count(o => o.Mesh.CheckHealth().IsWatertight);
            said.AppendLine($"{Path.GetFileName(file)}: {watch.Elapsed.TotalSeconds:0.0} s, {all.Count} parts, {closed} closed, {all.Sum(o => o.Mesh.TriangleCount):N0} triangles, "
                            + $"{box.Size.X:0.##} x {box.Size.Y:0.##} x {box.Size.Z:0.##}, {all.Select(o => o.Colour).Distinct().Count()} colours: {string.Join(", ", all.Take(6).Select(o => o.Name))}");
        }
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "fc-step.txt"), said.ToString());
    }
}
