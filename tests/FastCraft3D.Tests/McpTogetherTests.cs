using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using FastCraft3D.Mcp;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using ModelContextProtocol;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Several MCP calls in one: a whole tool, a batch that is all done or not at all, and what a part has on it.</summary>
public class McpTogetherTests
{
    private static McpTools.BatchStep Step(string tool, object args) =>
        new(tool, JsonSerializer.SerializeToElement(args).EnumerateObject().ToDictionary(p => p.Name, p => p.Value));

    private static string[] Keys(JsonNode? map) => map is JsonObject o ? [.. o.Select(p => p.Key)] : [];

    private static async Task<List<JsonObject>> Objects(McpTools tools) => [.. (await tools.GetScene())!["objects"]!.AsArray().OfType<JsonObject>()];

    private static async Task<string> Cube(McpTools tools, double size = 20) =>
        (string)(await tools.AddShapes([new("Cube", [size, size, size], [0, 0, size / 2])]))!["selected"]![0]!;

    // --- use_tool ----------------------------------------------------------------------------

    [Fact]
    public Task AToolIsOpenedSetAppliedAndCheckedInOneCall() => McpAnswerTests.With(async tools =>
    {
        string cube = await Cube(tools);

        var split = (await tools.UseTool("split", new() { ["At"] = "12", ["Across"] = "Z" }, ids: [cube]))!;
        Assert.Null(split["tool"]);
        Assert.Equal(2, Keys(split["checked"]).Length);
        Assert.All(split["checked"]!.AsObject(), c => Assert.True((bool)c.Value!["watertight"]!));
        Assert.Equal([3.2, 4.8], split["checked"]!.AsObject().Select(c => Math.Round((double)c.Value!["volumeCm3"]!, 2)).Order());

        // One whose settings are not there until another is set, given the wrong way round.
        await tools.Run("undo");
        var ring = (await tools.UseTool("repeat", new() { ["X"] = "30", ["Line"] = "true" }, ids: [cube]))!;
        Assert.Equal(5, Keys(ring["created"]).Length);
    });

    /// <summary>A model reads the answer and not the plate: "all watertight" for a cutter that never met the part had it go on.</summary>
    [Fact]
    public Task SubtractingWhatMissesSaysSoAndLeavesBoth() => McpAnswerTests.With(async tools =>
    {
        string cube = await Cube(tools), far = await Cube(tools);
        await tools.SetObject(far, position: [60, 0, 10]);
        string said;
        try { said = (await tools.UseTool("subtract", ids: [cube, far]))!.ToJsonString(); }
        catch (McpException refused) { said = refused.Message; }
        Assert.Contains("Nothing was cut", said);
        Assert.Contains("The gap is", said);
        Assert.Equal(2, (await tools.GetScene())!["objects"]!.AsArray().Count);
    });

    [Fact]
    public Task AToolThatWantsAFaceIsGivenOne() => McpAnswerTests.With(async tools =>
    {
        string cube = await Cube(tools);
        var hint = await Assert.ThrowsAsync<McpException>(() => tools.UseTool("lay", ids: [cube]));
        Assert.Contains("faces", hint.Message);

        await tools.SetObject(cube, size: [20, 30, 40]);
        var laid = (await tools.UseTool("lay", faces: [new(cube, "front")], ids: [cube]))!;
        Assert.Contains("rotation", (string?)laid["changed"]![cube]);
        Assert.Null((await tools.GetTool())!["title"]);
    });

    [Fact]
    public Task ARefusedToolSaysWhyAndLeavesNothingBehind() => McpAnswerTests.With(async tools =>
    {
        string cube = await Cube(tools);

        var unknown = await Assert.ThrowsAsync<McpException>(() => tools.UseTool("split", new() { ["Wobble"] = "3", ["At"] = "5" }, ids: [cube]));
        Assert.Contains("Wobble", unknown.Message);
        Assert.Contains("Across", unknown.Message);

        // A repeat with nowhere to put its copies has its button greyed out.
        var greyed = await Assert.ThrowsAsync<McpException>(() => tools.UseTool("repeat", ids: [cube]));
        Assert.Contains("nothing was changed", greyed.Message);

        await Assert.ThrowsAsync<McpException>(() => tools.UseTool("subtract", ids: [cube]));
        await Assert.ThrowsAsync<McpException>(() => tools.UseTool("library"));

        Assert.Null((await tools.GetTool())!["title"]);
        Assert.Equal([20.0, 20.0, 20.0], Assert.Single(await Objects(tools))["size"]!.AsArray().Select(v => (double)v!));
    });

    // --- faces -------------------------------------------------------------------------------

    [Fact]
    public Task AHoleIsFoundByItsPlaceAndEditedByTheWallItGives() => McpAnswerTests.With(async tools =>
    {
        var drilled = (await tools.Batch([
            Step("add_shapes", new { shapes = new object[] {
                new { shape = "Cube", size = new[] { 60, 40, 10 }, position = new[] { 50, 0, 5 } },
                new { shape = "Cylinder", size = new[] { 6, 6, 30 }, position = new[] { 40, 5, 5 } } } }),
            Step("use_tool", new { command = "subtract", ids = new[] { "$1.1", "$1.2" } }),
        ]))!;
        string part = (string)drilled["steps"]![1]!["made"]![0]!;

        var found = (await tools.Faces(part))!;
        Assert.Equal(6, found["faces"]!.AsArray().Count);
        Assert.Contains(found["faces"]!.AsArray(), f => (string?)f!["side"] == "top");
        var hole = Assert.Single(found["holes"]!.AsArray())!;
        Assert.Equal(6, (double)hole["diameter"]!, 1);
        Assert.Equal([40.0, 5.0, 10.0], hole["middle"]!.AsArray().Select(v => Math.Round((double)v!, 1)));
        Assert.True((bool)hole["through"]!);

        double[] point = [.. hole["wall"]!["point"]!.AsArray().Select(v => (double)v!)], normal = [.. hole["wall"]!["normal"]!.AsArray().Select(v => (double)v!)];
        await tools.UseTool("edithole", new() { ["Diameter"] = "10" }, [new(part, point: point, normal: normal)], [part]);
        var wider = Assert.Single((await tools.Faces((string)(await Objects(tools))[0]["id"]!))!["holes"]!.AsArray())!;
        Assert.Equal(10, (double)wider["diameter"]!, 1);

        Assert.Equal(1, (int)(await tools.Faces((string)(await Objects(tools))[0]["id"]!, most: 5))!["not_listed"]!["faces"]!);
    });

    // --- batch -------------------------------------------------------------------------------

    [Fact]
    public Task ABatchUsesWhatItsEarlierStepsMade() => McpAnswerTests.With(async tools =>
    {
        var done = (await tools.Batch([
            Step("run", new { command = "insert", argument = "Cube" }),
            Step("set_object", new { id = "$1", size = new[] { 30, 30, 10 }, position = new[] { 0, 0, 5 }, name = "Base" }),
            Step("run", new { command = "insert", argument = "Cylinder" }),
            Step("set_object", new { id = "$3", size = new[] { 10, 10, 30 }, position = new[] { 0, 0, 20 } }),
            Step("select", new { ids = new[] { "$1", "$3" } }),
            Step("run", new { command = "boolean", argument = "union" }),
            Step("check", new { id = "$6" }),
            // A number where the tool takes words, as models write them.
            Step("use_tool", new { command = "repeat", settings = new { X = 40 }, ids = new[] { "$6" } }),
        ]))!;

        Assert.Equal(8, done["steps"]!.AsArray().Count);
        Assert.True((bool)done["steps"]![6]!["watertight"]!);
        Assert.Null(done["not_closed"]);
        Assert.Equal(6, Keys(done["created"]).Length);
        Assert.Equal(6, (await Objects(tools)).Count);
    });

    [Theory]
    [InlineData("boolean")]
    [InlineData("id")]
    [InlineData("panel")]
    [InlineData("tool")]
    [InlineData("locked")]
    public Task AFailedStepTakesTheWholeBatchBack(string how) => McpAnswerTests.With(async tools =>
    {
        string cube = await Cube(tools);
        await tools.SetObject(cube, name: "Mine");
        string was = (await tools.GetScene())!["objects"]!.ToJsonString();

        var last = how switch
        {
            "boolean" => Step("run", new { command = "boolean", argument = "Union" }), // only one is selected
            "id" => Step("check", new { id = "zzzz" }),
            "panel" => Step("run", new { command = "split" }),
            "tool" => Step("use_tool", new { command = "split", settings = new { Wobble = 1 } }),
            _ => Step("set_object", new { id = cube, size = new[] { 1, 1, 1 } }),
        };
        var failed = await Assert.ThrowsAsync<McpException>(() => tools.Batch([
            Step("set_object", new { id = cube, name = "Theirs", colour = "#112233", position = new[] { 9, 9, 9 } }),
            Step("run", new { command = "insert", argument = "Sphere" }),
            Step("run", new { command = "duplicate" }),
            Step("select", new { ids = new[] { cube } }),
            Step("set_object", new { id = cube, locked = how == "locked" }),
            last,
        ]));

        Assert.Contains("Step 6", failed.Message);
        Assert.Contains("as it was before", failed.Message);
        Assert.Equal(was, (await tools.GetScene())!["objects"]!.ToJsonString());
        Assert.Null((await tools.GetTool())!["title"]);
        // And it goes on: nothing is left held.
        await tools.Batch([Step("run", new { command = "insert", argument = "Cone" })]);
    });

    [Fact]
    public Task ABatchThatCannotBeRightIsNotBegun() => McpAnswerTests.With(async tools =>
    {
        foreach (var (step, says) in new[]
        {
            (Step("save_file", new { path = "x.stl" }), "a batch takes"), (Step("run", new { command = "undo" }), "undo"),
            (Step("run", new { cmd = "insert" }), "It needs command"), (Step("make", new { part = "box.open", file = "x.stl" }), "save_file"),
        })
        {
            var refused = await Assert.ThrowsAsync<McpException>(() => tools.Batch([Step("run", new { command = "insert", argument = "Cube" }), step]));
            Assert.Contains("Step 2", refused.Message);
            Assert.Contains(says, refused.Message);
        }
        Assert.Empty(await Objects(tools));
        Assert.Null((await tools.GetScene())!["undo"]);
    });

    // --- In the app's window, with a person at it ----------------------------------------------

    private static async Task InWindow(Func<McpTools, MainViewModel, Dispatcher, Task> body)
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-together-").FullName;
        var made = new TaskCompletionSource<(MainViewModel, WebSession, Dispatcher)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var window = new MainViewModel { LeavesTheComputerAlone = true };
            made.SetResult((window, WebSession.OfTheWindow(window, new WebProjects(folder)), Dispatcher.CurrentDispatcher));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var (model, scene, dispatcher) = await made.Task;
        try
        {
            await using var tools = new McpTools(folder, scene);
            await body(tools, model, dispatcher);
        }
        finally
        {
            dispatcher.InvokeShutdown();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The person puts a part of their own on the plate the moment the batch's sphere appears there,
    /// and a step after that fails. Their part has to be there still, and so, being under it in the
    /// history, does what the batch had done - which is said.
    /// </summary>
    [Fact]
    public Task WhatThePersonDidMeanwhileIsNeverUndone() => InWindow(async (tools, model, dispatcher) =>
    {
        bool answered = false;
        await dispatcher.InvokeAsync(() => model.Undo.Executed += _ =>
        {
            if (answered || !model.Scene.Objects.Any(o => o.Name.StartsWith("Sphere"))) return;
            answered = true;
            // Later, as a hand on the mouse would be, and not in the midst of the step itself.
            dispatcher.BeginInvoke(() => model.InsertCommand.Execute("Torus"), DispatcherPriority.ContextIdle);
        });

        var failed = await Assert.ThrowsAsync<McpException>(() => tools.Batch([
            Step("run", new { command = "insert", argument = "Sphere" }),
            Step("run", new { command = "hideselection" }),
            Step("use_tool", new { command = "split", settings = new { Wobble = 1 } }),
        ]));

        Assert.Contains("NOT taken back", failed.Message);
        Assert.Contains("Sphere", failed.Message);
        var names = await dispatcher.InvokeAsync(() => model.Scene.Objects.Select(o => o.Name).ToList());
        Assert.Contains(names, n => n.StartsWith("Torus"));
        Assert.Contains(names, n => n.StartsWith("Sphere"));
    });

    [Fact]
    public Task AFailedBatchInTheWindowGoesBackToThePersonsOwnWorkAndNoFurther() => InWindow(async (tools, model, dispatcher) =>
    {
        await dispatcher.InvokeAsync(() => model.InsertCommand.Execute("Cube"));

        var failed = await Assert.ThrowsAsync<McpException>(() => tools.Batch([
            Step("run", new { command = "insert", argument = "Sphere" }),
            Step("run", new { command = "duplicate" }),
            Step("run", new { command = "boolean", argument = "Union" }),
        ]));

        Assert.Contains("as it was before", failed.Message);
        Assert.Equal("Cube", (await dispatcher.InvokeAsync(() => model.Scene.Objects.Select(o => o.Name).ToList())).Single());
        Assert.True(await dispatcher.InvokeAsync(() => model.Undo.History.Count == 1));
    });
}
