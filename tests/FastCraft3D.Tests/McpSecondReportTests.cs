using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Mcp;
using ModelContextProtocol;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What the second test of 5.0.0 through MCP found, on 26 December 2026, each as it was found.</summary>
public class McpSecondReportTests
{
    private static string[] Ids(JsonNode? scene) => [.. scene!["objects"]!.AsArray().Select(o => (string)o!["id"]!)];

    private static string TempFile(string extension) => Path.Combine(Path.GetTempPath(), $"fc3d-report-{Guid.NewGuid():N}{extension}");

    private static McpTools.ShapeSpec Cube(string name, double x = 0) => new("Cube", [40, 30, 20], [x, 0, 10], name: name);

    private static async Task<JsonObject[]> Objects(McpTools tools) => [.. (await tools.GetScene())!["objects"]!.AsArray().Select(o => (JsonObject)o!)];

    private static double[] Of(JsonNode? list) => [.. list!.AsArray().Select(v => (double)v!)];

    [Fact]
    public void ATriangleOfNothingFarAwayDoesNotCountInTheSize()
    {
        var box = MeshTransform.Transformed(Primitives.Box(10, 20, 8), Matrix4x4.CreateTranslation(-60, 0, 4));
        box.AddTriangle(Vector3.Zero, Vector3.Zero, Vector3.Zero);
        using var file = new MemoryStream();
        StlWriter.WriteBinary(file, box);
        file.Position = 0;

        var read = StlReader.Read(file, file.Length);
        Assert.Equal(8, read.VertexCount);
        var part = new FastCraft3D.Model.SceneObject("Part", read).Centred();
        Assert.Equal(10f, part.SizeX, 3);
        part.SizeX = 20;
        Assert.Equal(20f, part.ToWorldMesh().ComputeBounds().Size.X, 3);

        // Nor does a point that some other file left without a triangle.
        var stray = new Mesh([.. Primitives.Box(10, 20, 8).Positions, new(500, 0, 0)], Primitives.Box(10, 20, 8).Indices);
        Assert.Equal(10f, stray.ComputeBounds().Size.X, 3);
        Assert.Equal(1f, new Mesh([new(0, 0, 0), new(1, 0, 0)], []).ComputeBounds().Size.X, 3);
    }

    [Fact]
    public Task PartsThatTouchAreToldOfWhenSavedAsOneStl() => McpAnswerTests.With(async tools =>
    {
        string stl = TempFile(".stl"), apart = TempFile(".3mf");
        try
        {
            // Edge to edge: that edge is in four triangles once the two are one mesh.
            await tools.AddShapes([new("Cube", [20, 20, 20], [0, 0, 10], name: "A"), new("Cube", [20, 20, 20], [20, 20, 10], name: "B")]);
            var joined = (await tools.SaveFile(stl))!;
            Assert.Contains("Parts that touch run together", joined["notes"]!.ToJsonString());
            Assert.False((bool)joined["file_watertight"]!);
            var kept = (await tools.SaveFile(apart))!;
            Assert.Null(kept["notes"]);
            Assert.Null(kept["file_watertight"]);

            await tools.SetObject(Ids(await tools.GetScene())[1], position: [40, 40, 10]);
            Assert.Null((await tools.SaveFile(stl))!["notes"]);
        }
        finally { File.Delete(stl); File.Delete(apart); }
    });

    [Fact]
    public Task RedoSelectsWhatWasSelectedBeforeTheUndo() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("A"), Cube("B", 60)]);
        await tools.UseTool("sprue", ids: Ids(await tools.GetScene()));
        async Task<string[]> Picked() => [.. (await Objects(tools)).Where(o => (bool)o["selected"]!).Select(o => (string)o["name"]!).Order()];
        var made = await Picked();
        Assert.Equal(3, made.Length);

        for (int i = 0; i < 2; i++)
        {
            await tools.Run("undo");
            await tools.Run("redo");
            Assert.Equal(made, await Picked());
        }
    });

    [Fact]
    public Task APictureOfTheSelectionIsRefusedWhenNothingIsSelected() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("A"), Cube("B", 60)]);
        await tools.Run("deselect");
        Assert.Contains("Nothing shown is selected", (await Assert.ThrowsAsync<McpException>(() => tools.Picture(selected_only: true))).Message);

        await tools.Select([Ids(await tools.GetScene())[0]]);
        Assert.NotEmpty(await tools.Picture(selected_only: true));
    });

    [Fact]
    public Task AnAssemblyPutIntoAnotherIsAChange() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("A"), Cube("B", 50), Cube("C", 100), Cube("D", 150)]);
        string[] ids = Ids(await tools.GetScene());
        await tools.Select(ids[..2]);
        await tools.Run("assemble");
        await tools.Select(ids[2..]);
        await tools.Run("assemble");
        await tools.Select(ids);

        var nested = (await tools.Run("assemble"))!;
        Assert.Null(nested["nothing_changed"]);
        Assert.Contains("assembly", nested["changed"]!.ToJsonString());

        // Asked again without anything done, there is nothing to tell of.
        Assert.True((bool)(await tools.SetObject(ids[0], name: "A"))!["nothing_changed"]!);
    });

    [Fact]
    public void APartUpInTheAirIsNotSaidToBeReadyToPrint()
    {
        var model = new FastCraft3D.ViewModels.MainViewModel();
        var part = new FastCraft3D.Model.SceneObject("Part", Primitives.Box(20, 20, 20)) { Position = new Vector3(0, 0, 10) };
        model.Scene.Objects.Add(part);
        part.IsSelected = true;
        Assert.EndsWith("Watertight - ready to print", model.SelectionSummary);

        part.Position = new Vector3(0, 0, 13.5f);
        Assert.DoesNotContain("ready to print", model.SelectionSummary);
        Assert.Contains("above the plate", model.SelectionSummary);

        part.Position = new Vector3(0, 0, 8);
        Assert.Contains("below the plate", model.SelectionSummary);
    }

    [Fact]
    public Task ABatchThatFailedLeavesWhatThereWasToRedo() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("K")]);
        string id = Ids(await tools.GetScene())[0];
        await tools.SetObject(id, position: [25, 0, 10]);
        await tools.Run("undo");
        await Assert.ThrowsAsync<McpException>(() => tools.Batch([
            new("set_object", Json($$"""{"id":"{{id}}","position":[80,0,10]}""")), new("check", Json("""{"id":"missing"}"""))]));

        await tools.Run("redo");
        Assert.Equal(25, Of((await Objects(tools))[0]["position"])[0], 2);

        // With nothing to redo before it, there is nothing after it either.
        await Assert.ThrowsAsync<McpException>(() => tools.Batch([
            new("set_object", Json($$"""{"id":"{{id}}","position":[80,0,10]}""")), new("check", Json("""{"id":"missing"}"""))]));
        Assert.Null((await tools.GetScene())!["redo"]);
    });

    private static Dictionary<string, System.Text.Json.JsonElement> Json(string text) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(text)!;

    [Fact]
    public Task PartsOnTwoPlatesInTheSamePlaceAreNotSaidToBeSideBySide() => McpAnswerTests.With(async tools =>
    {
        string file = TempFile(".3mf");
        try
        {
            await tools.AddShapes([Cube("A"), Cube("B")]);
            string b = Ids(await tools.GetScene())[1];
            await tools.SetObject(b, plate: 2);
            var both = (await tools.SaveFile(file))!;
            Assert.Contains("A and B, on different plates, are in the same place", both["notes"]!.ToJsonString());
            Assert.True((bool)both["plates_overlap"]!);

            await tools.SetObject(b, position: [300, 0, 10]);
            var apart = (await tools.SaveFile(file))!;
            Assert.Null(apart["plates_overlap"]);
            string said = apart["notes"]!.ToJsonString();
            Assert.Contains("on plates 1, 2", said);
            Assert.DoesNotContain("same place", said);
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public Task ARebuildThatWouldLeaveItWorseLeavesItAlone() => McpAnswerTests.With(async tools =>
    {
        // A box with one side missing.
        var whole = Primitives.Box(10, 20, 8);
        var open = new Mesh();
        for (int i = 0; i < whole.Indices.Count; i += 3)
        {
            var (a, b, c) = (whole.Positions[whole.Indices[i]], whole.Positions[whole.Indices[i + 1]], whole.Positions[whole.Indices[i + 2]]);
            if (a.X < -4.9f && b.X < -4.9f && c.X < -4.9f) continue;
            open.AddTriangle(a, b, c);
        }
        string file = TempFile(".stl");
        try
        {
            StlWriter.Write(file, open);
            await tools.ImportModel(file);
            string id = Ids(await tools.GetScene())[0];
            string said;
            try { said = (await tools.UseTool("rebuild", new() { ["From scratch"] = "true" }, ids: [id]))!.ToJsonString(); }
            catch (McpException refused) { said = refused.Message; }
            Assert.Contains("worse than before", said);
            var left = Assert.Single(await Objects(tools));
            Assert.Equal(10, Of(left["size"])[0], 2);
            Assert.Equal(10, (int)left["triangles"]!);

            await tools.Run("repair");
            await tools.UseTool("rebuild", new() { ["From scratch"] = "true" }, ids: Ids(await tools.GetScene()));
            left = Assert.Single(await Objects(tools));
            Assert.Equal(10, Of(left["size"])[0], 0);
            Assert.True((bool)(await tools.Check((string)left["id"]!))!["watertight"]!);
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public Task AProjectThatIsNotThereLeavesTheSceneOpen() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("Keep")]);
        await tools.SaveProject("Here");
        await tools.SetObject(Ids(await tools.GetScene())[0], position: [10, 10, 10]);

        var refused = await Assert.ThrowsAsync<McpException>(() => tools.OpenScene("Nowhere"));
        Assert.Contains("still is", refused.Message);
        Assert.Equal(10, Of(Assert.Single(await Objects(tools))["position"])[0], 2);
        await tools.Run("undo");
        Assert.Equal(0, Of(Assert.Single(await Objects(tools))["position"])[0], 2);
        await tools.Run("redo");

        // The one that is open, opened again, has what was done to it since.
        await tools.OpenScene("Here");
        Assert.Equal(10, Of(Assert.Single(await Objects(tools))["position"])[0], 2);
        await tools.OpenScene();
        Assert.Empty(await Objects(tools));
        await tools.OpenScene("Here");
        Assert.Single(await Objects(tools));
    });

    [Fact]
    public Task ARenameIsAStepOfItsOwn() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("Keep")]);
        await tools.SetObject(Ids(await tools.GetScene())[0], name: "Renamed");
        await tools.Run("undo");
        Assert.Equal("Keep", (string?)Assert.Single(await Objects(tools))["name"]);
        await tools.Run("redo");
        Assert.Equal("Renamed", (string?)Assert.Single(await Objects(tools))["name"]);
    });

    [Fact]
    public Task ALockedPartKeepsItsNameColorPlateAndFilament() => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([Cube("K")]);
        string id = Ids(await tools.GetScene())[0];
        await tools.Run("lockselection");
        string was = (await Objects(tools))[0].ToJsonString();

        foreach (var attempt in new Func<Task<JsonNode?>>[] {
            () => tools.SetObject(id, name: "Z"), () => tools.SetObject(id, colour: "#FF0000"), () => tools.SetObject(id, plate: 2),
            () => tools.SetObject(id, filament: 3), () => tools.SetObject(id, position: [50, 0, 10], name: "Z") })
        {
            string said;
            try { said = (await attempt())!.ToJsonString(); }
            catch (McpException refused) { said = refused.Message; }
            Assert.Contains("is locked", said);
            Assert.Equal(was, (await Objects(tools))[0].ToJsonString());
        }

        // Unlocked in the same call, it takes the rest of it.
        await tools.SetObject(id, name: "Z", locked: false);
        Assert.Equal("Z", (string?)(await Objects(tools))[0]["name"]);
    });

    [Theory]
    [InlineData(1, "on one plate")]
    [InlineData(3, "on plate 3")]
    public Task SplitToFitCountsThePlatesItUsed(int plate, string says) => McpAnswerTests.With(async tools =>
    {
        await tools.AddShapes([new("Cube", [390, 50, 24])]);
        string id = Ids(await tools.GetScene())[0];
        await tools.SetObject(id, plate: plate);
        string said = (await tools.UseTool("splitfit", ids: [id]))!.ToJsonString();
        Assert.True(said.Contains(says) || (await Objects(tools)).Select(o => (int?)o["plate"] ?? 1).Distinct().Count() > 1, said);
    });

    /// <summary>A 3MF as a slicer writes it, with a box whose nearest corner is at the place given.</summary>
    private static string Slicer3mf(params (float X, float Y, float Size)[] boxes)
    {
        string path = TempFile(".3mf");
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open());
        string N(float v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        w.Write("<model unit=\"millimeter\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources>");
        for (int b = 0; b < boxes.Length; b++)
        {
            var (x, y, size) = boxes[b];
            var mesh = MeshTransform.Transformed(Primitives.Box(size, size, size), Matrix4x4.CreateTranslation(x + size / 2, y + size / 2, size / 2));
            w.Write($"<object id=\"{b + 1}\" name=\"Part {b + 1}\" type=\"model\"><mesh><vertices>");
            foreach (var p in mesh.Positions) w.Write($"<vertex x=\"{N(p.X)}\" y=\"{N(p.Y)}\" z=\"{N(p.Z)}\"/>");
            w.Write("</vertices><triangles>");
            for (int t = 0; t < mesh.Indices.Count; t += 3) w.Write($"<triangle v1=\"{mesh.Indices[t]}\" v2=\"{mesh.Indices[t + 1]}\" v3=\"{mesh.Indices[t + 2]}\"/>");
            w.Write("</triangles></mesh></object>");
        }
        w.Write("</resources><build>" + string.Concat(boxes.Select((_, b) => $"<item objectid=\"{b + 1}\"/>")) + "</build></model>");
        return path;
    }

    [Fact]
    public Task A3mfPlacedByTheCornerOfABedComesInToTheMiddleOfThePlate() => McpAnswerTests.With(async tools =>
    {
        async Task<double[][]> Places(string file)
        {
            try
            {
                await tools.OpenScene();
                await tools.ImportModel(file);
                return [.. (await Objects(tools)).Select(o => Of(o["position"]))];
            }
            finally { File.Delete(file); }
        }

        // Two parts from the middle of a 256 mm bed: together, and as far apart as they were.
        var two = await Places(Slicer3mf((58, 118, 20), (178, 118, 20)));
        Assert.Equal([-60.0, 0, 10], two[0].Select(v => Math.Round(v, 2)));
        Assert.Equal([60.0, 0, 10], two[1].Select(v => Math.Round(v, 2)));
        // A small one there is on the plate, and far from where it was meant to be all the same.
        Assert.Equal([0.0, 0, 5], (await Places(Slicer3mf((123, 123, 10))))[0].Select(v => Math.Round(v, 2)));

        // Drawn round the origin, or with a corner on it, it was put there by its maker.
        Assert.Equal([0.0, 0, 10], (await Places(Slicer3mf((-10, -10, 20))))[0].Select(v => Math.Round(v, 2)));
        Assert.Equal([10.0, 10, 10], (await Places(Slicer3mf((0, 0, 20))))[0].Select(v => Math.Round(v, 2)));

        // And a file of ours comes back where it was, off the plate too.
        await tools.OpenScene();
        await tools.AddShapes([Cube("Parked", 300)]);
        await tools.SetObject(Ids(await tools.GetScene())[0], position: [300, 200, 10]);
        string own = TempFile(".3mf");
        await tools.SaveFile(own);
        Assert.Equal([300.0, 200, 10], (await Places(own))[0].Select(v => Math.Round(v, 2)));
    });
}
