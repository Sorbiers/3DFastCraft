using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using FastCraft3D.Geometry;
using FastCraft3D.Mcp;
using FastCraft3D.Web;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace FastCraft3D.Tests;

public class McpTests
{
    [Fact]
    public void AFaceNamedByItsSideIsFoundOnTheSurfaceLookingThatWay()
    {
        var box = Primitives.Box(20, 10, 6);
        var moved = Matrix4x4.CreateTranslation(5, 0, 3);

        var top = WebSession.FaceFrom(box, moved, WebSession.Sides["top"])!.Value;
        Assert.Equal(6, top.Point.Z, 3);
        Assert.Equal(1, top.Normal.Z, 3);

        var front = WebSession.FaceFrom(box, moved, WebSession.Sides["front"])!.Value;
        Assert.Equal(-5, front.Point.Y, 3);
        Assert.Equal(-1, front.Normal.Y, 3);
    }

    [Fact]
    public void TheTopOfARingIsFoundOnTheRingAndNotThroughTheHole()
    {
        var ring = Primitives.Torus(20, 4, 48, 24);

        var top = WebSession.FaceFrom(ring, Matrix4x4.Identity, WebSession.Sides["top"])!.Value;

        Assert.True(top.Normal.Z > 0.5f);
        float across = new Vector2(top.Point.X, top.Point.Y).Length();
        Assert.InRange(across, 16, 24);
    }

    [Fact]
    public async Task AModelBuildsChecksDrawsAndSavesAPartThroughTheTools()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-").FullName;
        try
        {
            await using var tools = new McpTools(folder);

            var inserted = (await tools.Run("insert", "Cube"))!;
            string id = (string)inserted["selected"]![0]!;

            await tools.SetObject(id, size: [60, 40, 20], position: [0, 0, 10]);
            var scene = (await tools.GetScene())!;
            var cube = scene["objects"]![0]!;
            Assert.Equal([60.0, 40.0, 20.0], cube["size"]!.AsArray().Select(v => (double)v!));
            Assert.Equal(0, (double)cube["min"]![2]!, 3);

            var check = (await tools.Check(id))!;
            Assert.True((bool)check["watertight"]!);
            Assert.Equal(48, (double)check["volumeCm3"]!, 2);

            await tools.Run("split");
            var clicked = (await tools.Click(id, face: "top"))!;
            Assert.NotNull(clicked["title"]);
            Assert.Null(clicked["notices"]);
            await tools.Run("cancel");

            var picture = (await tools.Picture()).ToList();
            Assert.IsType<ImageContentBlock>(picture[0]);

            // From behind and below, small: still a picture, and it says what it shows.
            var photo = (await tools.Photo(width: 400, height: 320)).ToList();
            Assert.IsType<ModelContextProtocol.Protocol.ImageContentBlock>(photo[0]);
            Assert.Contains("400 x 320 pixels. Saved as ", ((ModelContextProtocol.Protocol.TextContentBlock)photo[1]).Text);

            var view = (await tools.View(azimuth: 180, elevation: -20, size: 300)).ToList();
            Assert.IsType<ImageContentBlock>(view[0]);
            Assert.Contains("1 part(s)", Assert.IsType<TextContentBlock>(view[1]).Text);
            // And kept as a file, for a client that shows the model the picture but not the person.
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "pictures"), "* view *.png"));

            var saved = (await tools.SaveFile("box.stl"))!;
            Assert.True(File.Exists((string)saved["written"]!));

            await Assert.ThrowsAsync<McpException>(() => tools.Run("explode"));
            await Assert.ThrowsAsync<McpException>(() => tools.Check(Guid.NewGuid().ToString()));
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task MakeBuildsALibraryPartToSettingsByLabelChecksItAndSavesIt()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-").FullName;
        try
        {
            await using var tools = new McpTools(folder);

            var box = (await tools.Make("box.lidded", new() { ["Width"] = "100", ["Depth"] = "60", ["Height"] = "30", ["Lid"] = "sliding" }, "box.stl"))!;
            Assert.True((bool)box["watertight"]!);
            Assert.Equal(2, box["made"]!.AsArray().Count);
            Assert.True(File.Exists((string)box["written"]!));
            Assert.Null((await tools.GetTool())!["title"]);

            var settings = (await tools.PartSettings("clip.snap-fit"))!["settings"]!.AsArray();
            Assert.Contains(settings, s => (string?)s!["label"] == "Material");

            // What is left out is at its default and not at what the last one was made with, which nothing said.
            string? Width() => (string?)((JsonNode?)tools.PartSettings("box.lidded").Result)!["settings"]!.AsArray().First(s => (string?)s!["label"] == "Width")!["value"];
            string? usual = await Task.Run(Width);
            Assert.NotEqual("100", usual);
            var plain = (await tools.Make("box.lidded"))!;
            Assert.NotEqual(box["size"]!.ToJsonString(), plain["size"]!.ToJsonString());
            var clip = (await tools.Make("clip.snap-fit", new() { ["Material"] = "PETG" }))!;
            Assert.True((bool)clip["watertight"]!);

            // Settings that are there only once others are set: listed with what brings them out, and
            // taken whatever order they come in.
            var takes = (await tools.PartSettings("box.enclosure"))!;
            Assert.Contains("Front, Back, Left, Right; with Opening 1", (string?)takes["appear_later"]!["Opening 1 side"]);
            Assert.Contains("with Opening 1 Rectangle", (string?)takes["appear_later"]!["Opening 1 tall"]);
            Assert.Null(takes["appear_later"]!["Opening 1"]);
            var cased = (await tools.Make("box.enclosure", new()
            {
                ["opening 1 width"] = "6", ["Opening 1 side"] = "Left", ["Opening 1"] = "Round hole", ["Board"] = "Raspberry Pi 5", ["Openings for its sockets"] = "false"
            }))!;
            Assert.True((bool)cased["watertight"]!);
            Assert.Null(cased["not_as_given"]);
            var absent = await Assert.ThrowsAsync<McpException>(() => tools.Make("box.enclosure", new() { ["Opening 1 tall"] = "5" }));
            Assert.Contains("only with other settings", absent.Message);

            // One that cannot be made is refused at once and with the panel's reason. The wait for a part
            // still being made went on for the whole two minutes, for a button that was never coming on.
            var since = System.Diagnostics.Stopwatch.StartNew();
            var cannot = await Assert.ThrowsAsync<McpException>(() => tools.Make("hinge.knuckle", new() { ["Knuckles"] = "4" }));
            Assert.Contains("odd number of knuckles", cannot.Message);
            var corner = await Assert.ThrowsAsync<McpException>(() => tools.Make("box.enclosure", new() { ["Opening 1"] = "HDMI", ["Opening 1 along"] = "60" }));
            Assert.Contains("runs into the corner", corner.Message);
            Assert.True(since.Elapsed < TimeSpan.FromSeconds(30), $"two refusals took {since.Elapsed.TotalSeconds:0} s");

            var wrong = await Assert.ThrowsAsync<McpException>(() => tools.Make("box.open", new() { ["Colour"] = "red" }));
            Assert.Contains("Width", wrong.Message);
            await Assert.ThrowsAsync<McpException>(() => tools.Make("box.nonesuch"));
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// tools/examples/house.py built through the MCP tools rather than the web interface: walls,
    /// a hip roof, a door and windows from the Library set into openings cut in the walls, brick
    /// laid round all four walls by naming their faces, a chimney, all of it one assembly.
    /// </summary>
    [Fact]
    public async Task AModelBuildsAHouseFromTheLibraryWithBrickWallsThroughTheTools()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            var house = new Builder(tools);
            const double w = 60, d = 40, h = 30, roof = 18, eaves = 3, depth = 1.6;

            string walls = await house.Insert("Cube", [-w / 2, -d / 2, 0], [w / 2, d / 2, h], "Walls");

            double pitch = Math.Min(75, Math.Max(5, Math.Atan2(roof, d / 2) * 180 / Math.PI));
            var top = await house.FromLibrary("building.roof", new()
            {
                ["Shape"] = "1", ["Across"] = $"{d}", ["Along"] = $"{w}", ["Pitch"] = $"{pitch:0.0}", ["Eaves overhang"] = $"{eaves}",
            });
            await house.Turn(top, 90);
            var (lo, hi) = await house.Box(top);
            await house.Shift(top, [-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, h - lo[2]]);
            var (_, roofTop) = await house.Box(top);

            double cw = Math.Min(w, d) * 0.1;
            string chimney = await house.Insert("Cube", [w * 0.2, -cw / 2, h + (roofTop[2] - h) * 0.3],
                [w * 0.2 + cw, cw / 2, roofTop[2] + cw * 0.6], "Chimney");

            double doorW = Math.Min(w * 0.18, h * 0.45), doorH = h * 0.62, span = w / 2 - doorW / 2;
            double winW = Math.Min(h * 0.32, span * 0.55), winH = Math.Min(winW * 1.2, doorH * 0.6), sill = doorH - winH;
            double[] front = [-(doorW / 2 + span / 2), doorW / 2 + span / 2];
            double[] back = [-w / 4, w / 4];

            List<string> openings = [], fittings = [];
            async Task Fit(List<string> ids, double x, bool onBack)
            {
                if (onBack) await house.Turn(ids, 180);
                var (l, u) = await house.Box(ids);
                double y = onBack ? d / 2 - depth - l[1] : -d / 2 + depth - u[1];
                await house.Shift(ids, [x - (l[0] + u[0]) / 2, y, doorH - u[2]]);
                fittings.AddRange(ids);
            }

            var door = await house.FromLibrary("building.door", new() { ["Width"] = $"{doorW:0.00}", ["Height"] = $"{doorH:0.00}", ["Depth"] = $"{depth}" });
            await Fit(door, 0, false);
            openings.Add(await house.Insert("Cube", [-doorW / 2, -d / 2 - 1, -1], [doorW / 2, -d / 2 + depth, doorH], "Door opening"));

            foreach (var (x, onBack) in front.Select(x => (x, false)).Concat(back.Select(x => (x, true))))
            {
                var window = await house.FromLibrary("building.window", new() { ["Width"] = $"{winW:0.00}", ["Height"] = $"{winH:0.00}", ["Depth"] = $"{depth}" });
                await Fit(window, x, onBack);
                var (y0, y1) = onBack ? (d / 2 - depth, d / 2 + 1) : (-d / 2 - 1, -d / 2 + depth);
                openings.Add(await house.Insert("Cube", [x - winW / 2, y0, sill], [x + winW / 2, y1, doorH], "Window opening"));
            }

            await tools.Select([.. openings]);
            string cutter = (string)(await tools.Run("boolean", "Union"))!["selected"]![0]!;
            await tools.Select([walls, cutter]);
            await tools.Run("subtract");
            walls = (string)(await tools.Run("apply"))!["selected"]![0]!;

            await tools.Select([walls]);
            await tools.Run("cladding");
            await tools.SetField("texture", "Brick");
            foreach (var (side, i) in new[] { "front", "right", "back", "left" }.Select((s, i) => (s, i)))
                Assert.Null((await tools.Click(walls, face: side, add: i > 0))!["notices"]);
            var clad = (await tools.Run("apply"))!;
            Assert.Null(clad["notices"]);
            walls = (string)clad["selected"]![0]!;

            List<string> parts = [walls, .. top, chimney, .. fittings];
            await tools.Select([.. parts]);
            await tools.Run("assemble");

            var scene = (await tools.GetScene())!;
            Assert.Equal(parts.Count, scene["objects"]!.AsArray().Count);
            Assert.Equal(12, parts.Count);
            var bricks = (await tools.Check(walls))!;
            Assert.True((bool)bricks["watertight"]!, (string?)bricks["verdict"]);
            Assert.True((int)bricks["triangles"]! > 1000, "the walls are clad");

            // The door in the middle of the front, the windows either side of it alike.
            var (doorLow, doorHigh) = await house.Box(door);
            Assert.Equal(0, (doorLow[0] + doorHigh[0]) / 2, 1);
            var (all, allHigh) = await house.Box(parts);
            Assert.Equal(0, all[2], 1);
            Assert.True(allHigh[2] > h + roof * 0.9);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    /// <summary>What house.py does with the web interface's own messages, done with the MCP tools a model has.</summary>
    private sealed class Builder(McpTools tools)
    {
        private async Task<List<JsonObject>> Objects() =>
            [.. (await tools.GetScene())!["objects"]!.AsArray().OfType<JsonObject>()];

        public async Task<(double[] Low, double[] High)> Box(IEnumerable<string> ids)
        {
            var chosen = (await Objects()).Where(o => ids.Contains((string)o["id"]!)).ToList();
            double[] Corner(string which, Func<IEnumerable<double>, double> pick) =>
                [.. Enumerable.Range(0, 3).Select(i => pick(chosen.Select(o => (double)o[which]![i]!)))];
            return (Corner("min", v => v.Min()), Corner("max", v => v.Max()));
        }

        public async Task<string> Insert(string shape, double[] low, double[] high, string name)
        {
            string id = (string)(await tools.Run("insert", shape))!["selected"]![0]!;
            await tools.SetObject(id, size: [.. low.Zip(high, (a, b) => b - a)], position: [.. low.Zip(high, (a, b) => (a + b) / 2)], name: name);
            return id;
        }

        /// <summary>A Library part to these settings, by their labels; the ids of what it put on the plate.</summary>
        public async Task<List<string>> FromLibrary(string part, Dictionary<string, string> settings)
        {
            await tools.Run("library", part);
            // The panel opens once the part's first preview is made, which can take a moment.
            for (int i = 0; i < 100 && (await tools.GetTool())!["title"] is null; i++) await Task.Delay(100);
            foreach (var (label, value) in settings) await tools.SetField(label, value);
            await tools.SetField("Insert", "");
            return [.. (await Objects()).Where(o => (bool)o["selected"]!).Select(o => (string)o["id"]!)];
        }

        public async Task Shift(IEnumerable<string> ids, double[] by)
        {
            foreach (var o in (await Objects()).Where(o => ids.Contains((string)o["id"]!)))
                await tools.SetObject((string)o["id"]!, position: [.. Enumerable.Range(0, 3).Select(i => ((double)o["min"]![i]! + (double)o["max"]![i]!) / 2 + by[i])]);
        }

        /// <summary>A quarter or half turn together about the upright through the middle of their box.</summary>
        public async Task Turn(List<string> ids, double degrees)
        {
            var (low, high) = await Box(ids);
            double cx = (low[0] + high[0]) / 2, cy = (low[1] + high[1]) / 2;
            double c = Math.Round(Math.Cos(degrees * Math.PI / 180)), s = Math.Round(Math.Sin(degrees * Math.PI / 180));
            foreach (var o in (await Objects()).Where(o => ids.Contains((string)o["id"]!)))
            {
                double x = ((double)o["min"]![0]! + (double)o["max"]![0]!) / 2 - cx, y = ((double)o["min"]![1]! + (double)o["max"]![1]!) / 2 - cy;
                double z = ((double)o["min"]![2]! + (double)o["max"]![2]!) / 2;
                var r = o["rotation"]!.AsArray().Select(v => (double)v!).ToArray();
                await tools.SetObject((string)o["id"]!, rotation: [r[0], r[1], r[2] + degrees], position: [cx + x * c - y * s, cy + x * s + y * c, z]);
            }
        }
    }
    /// <summary>
    /// File > AI link: the tools work in the window's own scene, so what a model does is there to
    /// see, and the scene is the person's - not closed when the model goes, not swapped for another.
    /// </summary>
    [Fact]
    public async Task ThroughAnAiLinkAModelWorksInTheWindowsOwnSceneAndLeavesItOpen()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-window-").FullName;
        var made = new TaskCompletionSource<(ViewModels.MainViewModel, WebSession, System.Windows.Threading.Dispatcher)>();
        var thread = new Thread(() =>
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            var window = new ViewModels.MainViewModel { LeavesTheComputerAlone = true };
            made.SetResult((window, WebSession.OfTheWindow(window, new WebProjects(folder)), System.Windows.Threading.Dispatcher.CurrentDispatcher));
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        var (model, scene, dispatcher) = await made.Task;

        try
        {
            var tools = new McpTools(folder, scene);
            await tools.Run("insert", "Cube");
            Assert.Equal(1, await dispatcher.InvokeAsync(() => model.Scene.Objects.Count));

            var refused = await Assert.ThrowsAsync<McpException>(() => tools.OpenScene("another"));
            Assert.Contains("window", refused.Message);

            await tools.DisposeAsync();
            Assert.Equal(1, await dispatcher.InvokeAsync(() => model.Scene.Objects.Count));

            // And over the wire, as a client reaches it: the address answers with the tools.
            var link = await await dispatcher.InvokeAsync(() => WindowMcp.Start(model));
            try
            {
                using var http = new System.Net.Http.HttpClient();
                using var ask = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, link.Address)
                {
                    Content = new System.Net.Http.StringContent(
                        """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""", System.Text.Encoding.UTF8, "application/json")
                };
                ask.Headers.Accept.ParseAdd("application/json");
                ask.Headers.Accept.ParseAdd("text/event-stream");
                using var answer = await http.SendAsync(ask);
                string body = await answer.Content.ReadAsStringAsync();
                Assert.True(answer.IsSuccessStatusCode, body);
                Assert.Contains("\"view\"", body);
            }
            finally { await link.DisposeAsync(); }
        }
        finally
        {
            dispatcher.InvokeShutdown();
            Directory.Delete(folder, recursive: true);
        }
    }
    /// <summary>
    /// A round tower textured as a model does it: the texture, then a click on its side. Planar, the
    /// default, landed on one narrow facet and came to nothing, and the panel told it to type something.
    /// </summary>
    [Fact]
    public async Task ATowerClickedOnItsSideIsTexturedRoundIt()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-tower-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            string id = (string)(await tools.Run("insert", "Cylinder"))!["selected"]![0]!;
            await tools.SetObject(id, size: [42, 42, 110], position: [0, 0, 55]);
            int before = (int)(await tools.GetScene())!["objects"]![0]!["triangles"]!;

            await tools.Run("texture");
            await tools.SetField("texture", "CoursedStone");
            var clicked = (await tools.Click(id, face: "front"))!;
            Assert.Equal("Cylindrical", (string?)clicked["fields"]!.AsArray().First(f => (string?)f!["id"] == "wrap")!["value"]);

            await tools.Run("apply");
            int after = (int)(await tools.GetScene())!["objects"]![0]!["triangles"]!;
            Assert.True(after > before * 10, $"{before} triangles before, {after} after");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
    /// <summary>
    /// Edit hole went out in 4.15.0 told of in the instructions and refused as unknown: the commands a
    /// model may give are a list of their own, and nothing had asked for this one that way.
    /// </summary>
    [Fact]
    public async Task AHoleAlreadyInAPartIsMovedResizedAndRemovedThroughTheTools()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-hole-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            string plate = (string)(await tools.Run("insert", "Cube"))!["selected"]![0]!;
            await tools.SetObject(plate, size: [60, 30, 6], position: [0, 0, 3]);
            string drill = (string)(await tools.Run("insert", "Cylinder"))!["selected"]![0]!;
            await tools.SetObject(drill, size: [8, 8, 20], position: [-15, 0, 3]);
            await tools.Select([plate, drill]);
            await tools.Run("subtract");
            string id = (string)(await tools.Run("apply"))!["selected"]![0]!;

            await tools.Run("edithole");
            await tools.Click(id, point: [-11, 0, 3], normal: [-1, 0, 0]);
            await tools.SetField("shift", "30");
            await tools.SetField("diameter", "5");
            id = (string)(await tools.Run("apply"))!["selected"]![0]!;

            // Only there to be clicked if it was moved there, and made that wide.
            await tools.Run("edithole");
            var taken = (await tools.Click(id, point: [17.5, 0, 3], normal: [-1, 0, 0]))!;
            Assert.StartsWith("5 mm hole, all the way through", (string?)taken["summary"]);

            await tools.SetField("remove", "");
            Assert.Equal(12, (int)(await tools.Check(id = (string)(await tools.GetScene())!["objects"]![0]!["id"]!))!["triangles"]!, 20.0);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task ManyShapesGoInWithOneCallSizedAndPlacedAndOneUndoTakesThemAllAway()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-shapes-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            var added = (await tools.AddShapes([
                new McpTools.ShapeSpec("Cube", size: [10, 10, 10], position: [20, 0, 5], name: "Battlement"),
                new McpTools.ShapeSpec("Cube", size: [10, 10, 10], position: [40, 0, 5], name: "Battlement"),
                new McpTools.ShapeSpec("cone", size: [30, 30, 20], position: [0, 50, 60], colour: "#AA2233"),
            ]))!;
            Assert.Equal(3, added["selected"]!.AsArray().Count);

            var objects = (await tools.GetScene())!["objects"]!.AsArray();
            Assert.Equal(["Battlement", "Battlement 2", "Cone"], objects.Select(o => (string?)o!["name"]));
            Assert.Equal([20.0, 0.0, 5.0], objects[0]!["position"]!.AsArray().Select(v => (double)v!));
            Assert.Equal([30.0, 30.0, 20.0], objects[2]!["size"]!.AsArray().Select(v => (double)v!));
            Assert.Equal([0.0, 50.0, 60.0], objects[2]!["position"]!.AsArray().Select(v => (double)v!));

            await tools.Run("undo");
            Assert.Empty((await tools.GetScene())!["objects"]!.AsArray());

            await Assert.ThrowsAsync<McpException>(() => tools.AddShapes([new McpTools.ShapeSpec("Dodecahedron")]));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
    [Fact]
    public async Task AnImportSaysWhichOfItsPartsAreNotClosed()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-import-").FullName;
        try
        {
            static string Stl(string folder, string name, Mesh mesh)
            {
                string path = Path.Combine(folder, name + ".stl");
                using var file = File.Create(path);
                FastCraft3D.Io.StlWriter.WriteBinary(file, mesh);
                return path;
            }
            var box = Primitives.Box(10, 10, 10);
            var open = new Mesh(box.Positions, box.Indices.Skip(6));   // two triangles - one side - gone

            await using var tools = new McpTools(folder);
            var closed = (await tools.ImportModel(Stl(folder, "closed", box)))!;
            Assert.Null(closed["not_closed"]);

            var broken = (await tools.ImportModel(Stl(folder, "broken", open)))!;
            Assert.Single(broken["not_closed"]!.AsArray());
            Assert.Contains("repair", (string?)broken["next"]);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
