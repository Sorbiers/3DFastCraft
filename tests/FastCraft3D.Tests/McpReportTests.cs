using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Mcp;
using ModelContextProtocol;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What a test of 5.0.0 through its own MCP server found wrong, each as it was found.</summary>
public class McpReportTests
{
    private static string[] Ids(JsonNode? scene) => [.. scene!["objects"]!.AsArray().Select(o => (string)o!["id"]!)];

    private static string TempFile(string extension) => Path.Combine(Path.GetTempPath(), $"fc3d-report-{Guid.NewGuid():N}{extension}");

    private static async Task Fresh(McpTools tools)
    {
        if (Ids(await tools.GetScene()).Length == 0) return;
        await tools.Run("selectall");
        await tools.Run("delete");
    }

    [Fact]
    public Task CubesThatOnlyTouchAreLeftAsTheyWereByAnIntersection() => McpAnswerTests.With(async tools =>
    {
        foreach (double[] beside in new double[][] { [20, 0, 10], [0, 20, 10], [0, 0, 30] })
        {
            await Fresh(tools);
            await tools.AddShapes([new("Cube", [20, 20, 20], [0, 0, 10]), new("Cube", [20, 20, 20], beside)]);
            var said = (await tools.Run("boolean", "Intersect"))!;
            Assert.True((bool?)said["nothing_changed"], said.ToJsonString());
            Assert.Equal(2, Ids(await tools.GetScene()).Length);
        }

        // A hundredth of a millimetre in common is a part, thin as it is.
        await Fresh(tools);
        await tools.AddShapes([new("Cube", [20, 20, 20], [0, 0, 10]), new("Cube", [20, 20, 20], [19.99, 0, 10])]);
        await tools.Run("boolean", "Intersect");
        var left = await tools.Check(Assert.Single(Ids(await tools.GetScene())));
        Assert.True((bool)left!["watertight"]!);
    });

    [Fact]
    public void AMeshWithNothingInItIsNotReadyToPrint()
    {
        var nothing = new Mesh().CheckHealth();
        Assert.False(nothing.IsPrintable);
        Assert.Contains("empty", nothing.Describe());

        var sheet = new Mesh([new(0, 0, 0), new(20, 0, 0), new(0, 20, 0)], [0, 1, 2, 0, 2, 1]).CheckHealth();
        Assert.True(sheet.IsWatertight);
        Assert.False(sheet.IsPrintable);
        Assert.Contains("flat", sheet.Describe());

        Assert.Equal("Watertight - ready to print", Primitives.Box(0.1f, 0.1f, 0.1f).CheckHealth().Describe());
    }

    [Fact]
    public void AnStlCutShortIsRefusedAndOneWithSomethingAfterItIsRead()
    {
        using var whole = new MemoryStream();
        StlWriter.WriteBinary(whole, Primitives.Box(12, 10, 14));
        byte[] bytes = whole.ToArray();

        Mesh Read(byte[] file) { using var s = new MemoryStream(file); return StlReader.Read(s, s.Length); }

        foreach (int length in new[] { 84, 90, 134, 400, bytes.Length - 1 })
        {
            var refused = Assert.Throws<InvalidDataException>(() => Read(bytes[..length]));
            Assert.Contains("cut short", refused.Message);
        }
        Assert.Equal(12, Read([.. bytes, 0, 0, 0, 0]).TriangleCount);
        Assert.Equal(12, Read([.. bytes, .. new byte[513]]).TriangleCount);

        Assert.Contains("no triangles", Assert.Throws<InvalidDataException>(() => Read(System.Text.Encoding.ASCII.GetBytes("solid nothing\n" + new string(' ', 200) + "\nendsolid nothing\n"))).Message);
        var text = new StringWriter();
        StlWriter.WriteAscii(text, Primitives.Box(5, 5, 5), "box");
        Assert.Equal(12, Read(System.Text.Encoding.ASCII.GetBytes(text.ToString())).TriangleCount);
    }

    [Fact]
    public Task AnEmptyFileAddsNothingToThePlate() => McpAnswerTests.With(async tools =>
    {
        string file = TempFile(".stl");
        await File.WriteAllBytesAsync(file, new byte[84]);
        try
        {
            try { await tools.ImportModel(file); } catch (McpException) { }
            Assert.Empty(Ids(await tools.GetScene()));
        }
        finally { File.Delete(file); }
    });

    [Theory]
    [InlineData("Hip, slated")]
    [InlineData("Half hip, tiled")]
    [InlineData("Barn, gambrel shingles")]
    [InlineData("Mansard, slated")]
    [InlineData("Gable, tiled")]
    public void ARoofComesBackFromAnObjAsItWent(string preset)
    {
        Generator roof = new Roof();
        var made = roof.Make(roof.Presets.Single(p => p.Name == preset).Settings, Printer.Default).Parts[0].Mesh;
        Assert.True(made.CheckHealth().IsPrintable);

        string file = TempFile(".obj");
        try
        {
            ObjWriter.Write(file, [new ObjObject("Roof", made, Vector3.One)], writeMaterials: false);
            var back = Assert.Single(ObjReader.Read(file)).Mesh;
            Assert.Equal("Watertight - ready to print", back.CheckHealth().Describe());
            Assert.Equal(made.ComputeSignedVolume(), back.ComputeSignedVolume(), 1);
        }
        finally { File.Delete(file); }
    }

    /// <summary>Every preset of the ones it was found in, and the defaults of the rest.</summary>
    [Theory]
    [InlineData("building.roof")]
    [InlineData("building.window")]
    [InlineData("hinge.knuckle")]
    [InlineData("mechanism.geneva")]
    public void ALibraryPartHasNoTriangleWithoutArea(string id)
    {
        var generator = GeneratorRegistry.Find(id)!;
        var found = new[] { generator.Defaults(Printer.Default) }.Concat(generator.Presets.Select(p => p.Settings)).AsParallel()
            .SelectMany(s => generator.Make(s, Printer.Default).Parts.Select(p => (p.Name, Empty: Empty(p.Mesh), Sound: p.Mesh.CheckHealth().IsPrintable)))
            .Where(p => p.Empty > 0 || !p.Sound).Select(p => $"{p.Name}: {p.Empty}, closed {p.Sound}").ToList();
        Assert.True(found.Count == 0, string.Join("; ", found));

        static int Empty(Mesh mesh) => Enumerable.Range(0, mesh.TriangleCount).Count(t =>
            Vector3.Cross(mesh.Positions[mesh.Indices[t * 3 + 1]] - mesh.Positions[mesh.Indices[t * 3]],
                          mesh.Positions[mesh.Indices[t * 3 + 2]] - mesh.Positions[mesh.Indices[t * 3]]).Length() == 0f);
    }

    [Fact]
    public Task RoundTakesAShapeHoweverItWasPutDown() => McpAnswerTests.With(async tools =>
    {
        foreach (var shape in new McpTools.ShapeSpec[] { new("Cube"), new("Cylinder"), new("Cube", [30, 20, 10]), new("Cube", null, [40, 0, 10]) })
        {
            await Fresh(tools);
            await tools.AddShapes([shape]);
            var open = (await tools.Run("round"))!;
            Assert.True(open["tool"] is not null, open.ToJsonString());
            await tools.Run("cancel");
        }
    });

    [Fact]
    public Task ACutAlongAFaceLeavesThePartAlone() => McpAnswerTests.With(async tools =>
    {
        await tools.Run("insert", "Cube");
        string id = Assert.Single(Ids(await tools.GetScene()));
        foreach (string at in new[] { "20", "0" })
        {
            await tools.Run("split");
            await tools.SetField("offset", at);
            var said = (await tools.Run("apply"))!;
            Assert.Null(said["created"]);
            Assert.Contains("missed", said.ToJsonString());
            await tools.Run("cancel");
        }
        Assert.Equal(id, Assert.Single(Ids(await tools.GetScene())));
        Assert.NotNull((await tools.Run("round"))!["tool"]);
        await tools.Run("cancel");

        await tools.Run("split");
        await tools.SetField("offset", "19.9");
        await tools.Run("apply");
        Assert.Equal(2, Ids(await tools.GetScene()).Length);
    });

    [Fact]
    public Task WhatIsMadeOfAPartIsPrintedInItsFilament() => McpAnswerTests.With(async tools =>
    {
        async Task<List<(int, int)>> After(Func<Task> work, int other = 3)
        {
            await Fresh(tools);
            await tools.AddShapes([new("Cube", [20, 20, 20], [0, 0, 10]), new("Cylinder", [10, 10, 40], [8, 0, 20])]);
            var ids = Ids(await tools.GetScene());
            await tools.SetObject(ids[0], filament: 3, plate: 2);
            await tools.SetObject(ids[1], filament: other, plate: 2);
            await tools.Select(ids);
            await work();
            return [.. (await tools.GetScene())!["objects"]!.AsArray().Select(o => ((int?)o!["filament"] ?? 1, (int?)o["plate"] ?? 1))];
        }

        Assert.Equal([(3, 2), (3, 2)], await After(() => Task.CompletedTask));
        foreach (var (name, work) in new (string, Func<Task>)[]
        {
            ("union", () => tools.Run("boolean", "Union")),
            ("group", () => tools.Run("group")),
            ("ungroup", async () => { await tools.Run("group"); await tools.Run("ungroup"); }),
            ("hull", () => tools.Run("hull")),
            ("subtract", async () => { await tools.Run("subtract"); await tools.Run("apply"); }),
            ("fuse", async () => { await tools.Run("fuse"); await tools.Run("apply"); }),
            ("melt", async () => { await tools.Run("melt"); await tools.Run("apply"); }),
            ("simplify", async () => { await tools.Run("simplify"); await tools.Run("apply"); }),
            ("split", async () => { await tools.Run("split"); await tools.Run("apply"); }),
        })
            Assert.All(await After(work), o => Assert.True(o == (3, 2), $"{name}: {o}"));

        // Two spools in one part: it can only be the first's.
        Assert.Equal((3, 2), Assert.Single(await After(() => tools.Run("boolean", "Union"), other: 5)));
        await tools.Run("undo");
        Assert.Equal([3, 5], (await tools.GetScene())!["objects"]!.AsArray().Select(o => (int)o!["filament"]!));
    });

    [Fact]
    public Task AFilamentComesBackFromA3mf() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([new("Cube", [20, 20, 20], [-20, 0, 10]), new("Cube", [20, 20, 20], [20, 0, 10]), new("Cube", [20, 20, 20], [60, 0, 10])]);
        var ids = Ids(await tools.GetScene());
        await tools.SetObject(ids[0], filament: 4);
        await tools.SetObject(ids[1], filament: 2);
        string file = TempFile(".3mf");
        try
        {
            await tools.SaveFile(file);
            await Fresh(tools);
            await tools.ImportModel(file);
            Assert.Equal([4, 2, 1], (await tools.GetScene())!["objects"]!.AsArray().Select(o => (int?)o!["filament"] ?? 1));
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public Task AFileForEachPlateHasItsPartsOnThePrinter() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([new("Cube", [400, 300, 30])]);
        await tools.Run("splitfit");
        await tools.Run("apply");
        string file = TempFile(".3mf");
        var written = new List<string>();
        try
        {
            var one = (await tools.SaveFile(file))!;
            written.Add(file);
            Assert.Contains("one_file_per_plate", one["notes"]!.ToJsonString());

            var each = (await tools.SaveFile(file, one_file_per_plate: true))!["files"]!.AsArray();
            written.AddRange(each.Select(f => (string)f!["written"]!));
            Assert.True(each.Count > 1);
            int parts = 0;
            foreach (var f in each)
                foreach (var part in ThreeMf.Read((string)f!["written"]!))
                {
                    var box = part.Mesh.ComputeBounds();
                    Assert.InRange(box.Min.X, -150, 150);
                    Assert.InRange(box.Max.X, -150, 150);
                    parts++;
                }
            Assert.Equal(Ids(await tools.GetScene()).Length, parts);
        }
        finally { foreach (var f in written) File.Delete(f); }
    });

    [Fact]
    public Task SavingSaysWhatIsBelowThePlate() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([new("Cube", [20, 20, 20], [0, 0, -8])]);
        string file = TempFile(".stl");
        try
        {
            var said = (await tools.SaveFile(file))!;
            Assert.Contains("18 mm", said["notes"]!.ToJsonString());
            await tools.Run("settle");
            Assert.Null((await tools.SaveFile(file))!["notes"]);
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public void GroupingTwoColorsSaysThatTheyBecomeOne()
    {
        string said = "";
        var thread = new Thread(() =>
        {
            var model = new ViewModels.MainViewModel();
            model.Scene.Objects.Add(new Model.SceneObject("A", Primitives.Box(5, 5, 5)) { Colour = Vector3.UnitX });
            model.Scene.Objects.Add(new Model.SceneObject("B", Primitives.Box(5, 5, 5)) { Colour = Vector3.UnitY, Position = new Vector3(20, 0, 0) });
            model.SelectAllCommand.Execute(null);
            model.GroupCommand.Execute(null);
            said = model.Status;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Contains("one color", said);
    }
}

[Collection("Timing")]
public class PatternOnABallTests
{
    [Theory]
    [InlineData("Dots", 2f)]
    [InlineData("Dots", 1.2f)]
    [InlineData("Dots", 6f)]
    [InlineData("Knurl", 2f)]
    [InlineData("Hex", 2f)]
    [InlineData("Ribs", 5f)]
    [InlineData("Tread", 3f)]
    [InlineData("Brick", 5f)]
    public async Task AFinePatternOnABallIsCutOrRefusedInSeconds(string texture, float pitch)
    {
        await McpAnswerTests.With(async tools =>
        {
            await tools.AddShapes([new("Sphere", [20, 20, 20], [0, 0, 10])]);
            string id = (string)(await tools.GetScene())!["objects"]![0]!["id"]!;
            await tools.Run("texture");
            await tools.Click(id, point: [0, -10, 10], normal: [0, -1, 0]);
            await tools.SetField("wrap", "Spherical");
            await tools.SetField("texture", texture);
            await tools.SetField("pitch", pitch.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var said = await tools.Run("apply");
            clock.Stop();
            Assert.True(clock.Elapsed.TotalSeconds < 20, $"{clock.Elapsed.TotalSeconds:0.0} s");
            Assert.True(said!["created"] is not null, said.ToJsonString());
            var now = await tools.Check((string)(await tools.GetScene())!["objects"]![0]!["id"]!);
            Assert.True((bool)now!["watertight"]!, now.ToJsonString());
        });
    }

    /// <summary>
    /// Clicked near the top with nothing chosen but the pattern. It was wrapped upright, round as much as
    /// the ball measures there, and every dot came out three times as wide as it was tall.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1.2f)]
    [InlineData(-0.9f)]
    public async Task ABallIsCoveredTheSameWhereverItIsClicked(float up)
    {
        await McpAnswerTests.With(async tools =>
        {
            await tools.AddShapes([new("Sphere", [20, 20, 20], [0, 0, 10])]);
            string id = (string)(await tools.GetScene())!["objects"]![0]!["id"]!;
            await tools.Run("texture");
            await tools.SetField("texture", "Dots");
            double y = -Math.Cos(up), z = Math.Sin(up);
            await tools.Click(id, point: [0, y * 9.99, 10 + z * 9.99], normal: [0, y, z]);
            Assert.Contains("Spherical", (await tools.GetTool())!["fields"]!.AsArray().Single(f => (string)f!["id"]! == "wrap")!["value"]!.ToJsonString());
            await tools.Run("apply");
            var now = await tools.Check((string)(await tools.GetScene())!["objects"]![0]!["id"]!);
            Assert.True((bool)now!["watertight"]!);
            Assert.InRange((double)now["volumeCm3"]!, 3.80, 3.90);
        });
    }

    [Fact]
    public void ABallIsToldFromWhatIsOnlyAsWideAsItIsTall()
    {
        Assert.True(RoundSurface.IsBall(Primitives.Create(PrimitiveKind.Sphere, segments: 24)));
        Assert.True(RoundSurface.IsBall(Primitives.Create(PrimitiveKind.Sphere, segments: 100)));
        foreach (var kind in new[] { PrimitiveKind.Cube, PrimitiveKind.Cylinder, PrimitiveKind.Cone, PrimitiveKind.Torus, PrimitiveKind.Pyramid, PrimitiveKind.Hexagon })
            Assert.False(RoundSurface.IsBall(Primitives.Create(kind)), kind.ToString());
        Assert.False(RoundSurface.IsBall(MeshTransform.Transformed(Primitives.Create(PrimitiveKind.Sphere, segments: 48), Matrix4x4.CreateScale(1, 1, 1.6f))));
    }

    /// <summary>At one angle in fifty a single edge out of thousands grazed another, and the whole pattern was refused.</summary>
    [Fact]
    public void ABallTakesAPatternAtAnyAngle()
    {
        var ball = Primitives.Create(PrimitiveKind.Sphere, segments: 100);
        ball = MeshTransform.Transformed(ball, Matrix4x4.CreateScale(20f / ball.ComputeBounds().Size.X));
        var refused = Enumerable.Range(0, 160).AsParallel().Where(i =>
        {
            var surface = new Geometry.Engraving.SphereSurface(Vector3.Zero, 10f, i * 0.377f);
            var made = Geometry.Engraving.TextCutter.Apply(ball, surface.Dotted(i % 2 == 0 ? 2f : 5f, 0.6f), surface, i % 4 < 2, 0.8f);
            return made is null || !made.CheckHealth().IsPrintable;
        }).ToList();
        Assert.Empty(refused);
    }

    /// <summary>The wrap a ball is given is an offer: one picked by hand stays, picked before the click or after it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWrapPickedByHandStaysOnABall(bool beforeTheClick)
    {
        await McpAnswerTests.With(async tools =>
        {
            await tools.AddShapes([new("Sphere", [20, 20, 20], [0, 0, 10])]);
            string id = (string)(await tools.GetScene())!["objects"]![0]!["id"]!;
            async Task<string> Wrap() => (await tools.GetTool())!["fields"]!.AsArray().Single(f => (string)f!["id"]! == "wrap")!["value"]!.ToJsonString();
            Task Click(double y, double z) => tools.Click(id, point: [0, y * 9.99, 10 + z * 9.99], normal: [0, y, z]);

            await tools.Run("texture");
            await tools.SetField("texture", "Dots");
            if (beforeTheClick) await tools.SetField("wrap", "Cylindrical");
            await Click(-1, 0);
            if (!beforeTheClick)
            {
                Assert.Contains("Spherical", await Wrap());
                await tools.SetField("wrap", "Cylindrical");
            }
            Assert.Contains("Cylindrical", await Wrap());

            // And when the ball is clicked again somewhere else.
            await Click(-0.8, 0.6);
            Assert.Contains("Cylindrical", await Wrap());
            Assert.NotNull((await tools.Run("apply"))!["created"]);
        });
    }
}
