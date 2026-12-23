using System.IO;
using System.Text.Json.Nodes;
using FastCraft3D.Mcp;
using ModelContextProtocol;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What the MCP tools answer: enough to go on without asking again, and no more.</summary>
public class McpAnswerTests
{
    internal static async Task With(Func<McpTools, Task> body)
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-mcp-answers-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            await body(tools);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    private static string[] Keys(JsonNode? map) => map is JsonObject o ? [.. o.Select(p => p.Key)] : [];

    [Fact]
    public Task EachChangeSaysWhatItMadeAlteredAndTookAway() => With(async tools =>
    {
        var inserted = (await tools.Run("insert", "cube"))!;
        string a = Assert.Single(Keys(inserted["created"]));
        Assert.Equal("Cube", (string?)inserted["created"]![a]);
        Assert.Equal(a, (string?)inserted["selected"]![0]);
        Assert.Null(inserted["nothing_changed"]);

        var set = (await tools.SetObject(a, size: [10, 10, 10], colour: "#AA2233"))!;
        Assert.Contains("size", (string?)set["changed"]![a]);
        Assert.Contains("colour", (string?)set["changed"]![a]);
        Assert.Null(set["created"]);

        Assert.True((bool)(await tools.SetObject(a, colour: "#AA2233"))!["nothing_changed"]!);
        Assert.True((bool)(await tools.Run("redo"))!["nothing_changed"]!);

        string b = Keys((await tools.Run("insert", "Cylinder"))!["created"])[0];
        await tools.SetObject(b, size: [4, 4, 60], position: [0, 0, 10]);
        await tools.SetObject(a, position: [0, 0, 10]);
        await tools.Select([a, b]);
        var joined = (await tools.Run("boolean", "union"))!;
        Assert.Single(Keys(joined["created"]).Concat(Keys(joined["changed"])));
        Assert.NotEmpty(Keys(joined["deleted"]));

        var gone = (await tools.Run("delete"))!;
        Assert.Single(Keys(gone["deleted"]));
    });

    [Fact]
    public Task IdsAreShortAndTheWholeOnesStillWork() => With(async tools =>
    {
        var added = (await tools.AddShapes([.. Enumerable.Range(0, 60).Select(i => new McpTools.ShapeSpec("Cube", [2, 2, 2], [i * 3, 0, 1]))]))!;
        var ids = added["selected"]!.AsArray().Select(i => (string)i!).ToList();

        Assert.Equal(60, ids.Distinct().Count());
        Assert.All(ids, id => Assert.InRange(id.Length, 5, 8));
        // Never one that reads as a number, which a careless client would send as one.
        Assert.All(ids, id => Assert.False(double.TryParse(id, out _), id));
        Assert.Equal(ids, (await tools.GetScene())!["objects"]!.AsArray().Select(o => (string)o!["id"]!));
        Assert.Equal(50, Keys(added["created"]).Count(k => k != "more"));

        Assert.Equal(ids[7], (string?)(await tools.Check(ids[7].ToUpperInvariant()))!["id"]);
        var none = await Assert.ThrowsAsync<McpException>(() => tools.Check(Guid.NewGuid().ToString()));
        Assert.Contains("get_scene", none.Message);
    });

    [Fact]
    public Task AnUnknownIdIsAnsweredWithTheOnesThereAre() => With(async tools =>
    {
        string a = Keys((await tools.Run("insert", "Cube"))!["created"])[0];

        var none = await Assert.ThrowsAsync<McpException>(() => tools.SetObject("zzzz", size: [1, 1, 1]));
        Assert.Contains($"{a} (Cube)", none.Message);
    });

    [Fact]
    public Task SettingAFieldAnswersWithItAndWhatElseItAltered() => With(async tools =>
    {
        await tools.Run("insert", "Cube");
        await tools.Run("repeat");
        int whole = (await tools.GetTool())!.ToJsonString().Length;

        var radio = (await tools.SetField("Circle", "true"))!;
        Assert.NotEmpty(radio["now_takes"]!.AsArray());
        Assert.NotEmpty(radio["no_longer_takes"]!.AsArray());

        await tools.SetField("Line", "true");
        var step = (await tools.SetField("X", "30"))!;
        Assert.Equal("X", (string?)step["field"]);
        Assert.Equal(30, double.Parse(step["value"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(step["fields"]);
        Assert.Contains("Repeat", step["no_longer_greyed_out"]!.AsArray().Select(l => (string?)l));
        Assert.Contains("new object(s)", step["says"]!.ToJsonString().Replace("\\u002B", "+"));
        Assert.True(step.ToJsonString().Length < whole / 3, step.ToJsonString());

        // The panel's own button closes it, and the answer is what that made.
        var made = (await tools.SetField("Repeat", ""))!;
        Assert.Equal(5, Keys(made["created"]).Length);
        Assert.Null(made["tool"]);
    });

    [Fact]
    public Task TheDistanceOfTwoPartsIsTheTrueOne() => With(async tools =>
    {
        var added = (await tools.AddShapes([
            new McpTools.ShapeSpec("Cube", [10, 10, 10], [0, 0, 5]),
            new McpTools.ShapeSpec("Cube", [10, 10, 10], [12.6, 0, 5]),
            new McpTools.ShapeSpec("Cube", [10, 10, 10], [20.6, 0, 5]),
        ]))!;
        var ids = added["selected"]!.AsArray().Select(i => (string)i!).ToList();

        var apart = (await tools.Distance(ids[0], ids[1]))!;
        Assert.Equal(2.6, (double)apart["gapMm"]!, 2);
        Assert.Equal(5, (double)apart["from"]![0]!, 2);
        Assert.Equal(7.6, (double)apart["to"]![0]!, 2);
        Assert.Contains("do not meet", (string?)apart["verdict"]);

        var into = (await tools.Distance(ids[1], ids[2]))!;
        Assert.Equal(0, (double)into["gapMm"]!);
        Assert.Equal([2.0, 10.0, 10.0], into["overlap"]!.AsArray().Select(v => Math.Round((double)v!, 2)));
        Assert.Equal(0.2, (double)into["sharedCm3"]!, 3);

        await Assert.ThrowsAsync<McpException>(() => tools.Distance(ids[0], ids[0]));
    });
}

/// <summary>
/// Every argument the app would pass over in silence is refused, and the refusal says what would do:
/// a model told only that something was wrong tries the same again.
/// </summary>
public class McpArgumentTests
{
    [Fact]
    public Task ACommandRefusesAnArgumentItDoesNotKnowAndSaysWhatItTakes() => McpAnswerTests.With(async tools =>
    {
        foreach (var (command, wrong, says) in new[]
        {
            ("insert", "Dodecahedron", "Tetrahedron"), ("insert", "", "Cube"), ("insert", "3", "Cube"),
            ("mirror", "W", "X, Y, Z"), ("align", "X", "X:Centre"), ("align", "X:Sideways", "Distribute"),
            ("duplicate", "there", "InPlace"), ("dropdown", "far", "Overlap"), ("sketch", "Blob", "Rectangle"),
            ("colour", "red", "#RRGGBB"), ("plate", "0", "1 to 99"), ("filament", "seventeen", "1 to 16"),
            ("library", "box.nonesuch", "box."), ("hollow", "2", "no argument"), ("apply", "", "No tool is open"),
        })
        {
            var refused = await Assert.ThrowsAsync<McpException>(() => tools.Run(command, wrong));
            Assert.Contains(says, refused.Message);
        }
        Assert.Empty((await tools.GetScene())!["objects"]!.AsArray());
    });

    [Fact]
    public Task CapitalsDoNotMatterAndAPanelLeftOpenIsNamed() => McpAnswerTests.With(async tools =>
    {
        await tools.Run("insert", "cube");
        Assert.NotNull((await tools.Run("align", "x:center"))!["status"]);
        Assert.NotNull((await tools.Run("mirror", "x"))!["changed"]);

        await tools.Run("split");
        var refused = await Assert.ThrowsAsync<McpException>(() => tools.Run("insert", "Cube"));
        Assert.Contains("cancel", refused.Message);
        await tools.Run("cancel");
        Assert.Single((await tools.GetScene())!["objects"]!.AsArray());
    });

    [Fact]
    public Task SettingsRefuseWhatTheyCannotTake() => McpAnswerTests.With(async tools =>
    {
        string id = (string)(await tools.Run("insert", "Cube"))!["selected"]![0]!;

        foreach (var wrong in new Func<Task>[]
        {
            () => tools.SetObject(id), () => tools.SetObject(id, size: [0, 1, 1]), () => tools.SetObject(id, position: [1, 2]),
            () => tools.SetObject(id, position: [1e9, 0, 0]), () => tools.SetObject(id, colour: "blue"),
            () => tools.SetObject(id, plate: 100), () => tools.SetObject(id, filament: 0),
            () => tools.AddShapes([new McpTools.ShapeSpec("Cube", colour: "blue")]),
            () => tools.Make("box.open", new() { ["Width"] = "wide" }),
        }) await Assert.ThrowsAsync<McpException>(wrong);

        await tools.Run("repeat");
        Assert.Contains("true or false", (await Assert.ThrowsAsync<McpException>(() => tools.SetField("Circle", "maybe"))).Message);
        Assert.Contains("one of several", (await Assert.ThrowsAsync<McpException>(() => tools.SetField("Line", "false"))).Message);
        Assert.Contains("a number", (await Assert.ThrowsAsync<McpException>(() => tools.SetField("X", "far"))).Message);
        Assert.Contains("Circle", (await Assert.ThrowsAsync<McpException>(() => tools.SetField("Wobble", "1"))).Message);
        await tools.Run("cancel");

        await tools.SetObject(id, locked: true);
        Assert.Equal("locked", (string?)(await tools.Select([id]))!["not_selected"]![id]);
    });
}
