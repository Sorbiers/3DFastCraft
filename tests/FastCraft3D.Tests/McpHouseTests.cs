using System.IO;
using System.Text.Json.Nodes;
using FastCraft3D.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace FastCraft3D.Tests;

public class McpHouseTests
{
    private static async Task WithPlan(Func<McpTools, string, Task> test)
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-house-").FullName;
        try
        {
            string plan = Path.Combine(folder, "my flat.png");
            var saved = new Thread(() => SketchPictureTests.Save(HousePlanTests.House(), plan));
            saved.SetApartmentState(ApartmentState.STA);
            saved.Start();
            saved.Join();
            await using var tools = new McpTools(folder);
            await test(tools, plan);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static JsonObject Json(ContentBlock said)
    {
        string text = ((TextContentBlock)said).Text;
        return (JsonObject)JsonNode.Parse(text[..(text.LastIndexOf('}') + 1)])!;
    }

    /// <summary>What a model does: looks, puts one opening right, says the size, and builds with doors of two kinds.</summary>
    [Fact]
    public Task APlanIsReadPutRightAndBuilt() => WithPlan(async (tools, file) =>
    {
        var read = (await tools.ReadPlan(file)).ToList();
        Assert.IsType<ImageContentBlock>(read[0]);
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } pictures)
            await File.WriteAllBytesAsync(Path.Combine(pictures, "mcp-plan.png"), Convert.FromBase64String(Base64(((ImageContentBlock)read[0]))));
        var said = Json(read[1]);
        Assert.Contains("guessed", (string)said["size_is"]!);
        var openings = said["openings"]!.AsArray().Select(o => ((int)o!["n"]!, (string)o["is"]!, (string)o["in"]!)).ToList();
        // From the top: the window; the sliding door; the hole in the outside wall and the passage, on much the same height; the front door.
        Assert.Equal([1, 2, 3, 4, 5], openings.Select(o => o.Item1));
        Assert.Equal((1, "window", "outside wall"), openings[0]);
        Assert.Equal((2, "door", "inside wall"), openings[1]);
        Assert.Equal((5, "door", "outside wall"), openings[4]);

        // Across it is 8 m, and its front door is a window after all.
        int passage = openings.Single(o => o.Item2 == "passage").Item1;
        var made = (JsonObject)(await tools.MakeHouse(file, new() { ["5"] = "window", [$"{passage}"] = "door" }, scale: 50, real_width: "8 m",
            windows: new() { ["Type"] = "Sliding", ["Sash"] = "1" }, inside_doors: new() { ["Preset"] = "Half glazed" }))!;
        var house = (JsonObject)made["house"]!;
        Assert.Equal("as given", (string)house["size_is"]!);
        Assert.Equal("1:50", (string)house["scale"]!);
        Assert.Equal([160.0, 100.0, 52.0], house["size_mm"]!.AsArray().Select(v => Math.Round((double)v!)));
        Assert.Equal(5, (int)house["doors_and_windows_made"]!);
        Assert.Null(house["left_open"]);

        var objects = (await tools.GetScene())!["objects"]!.AsArray().Select(o => (string)o!["name"]!).ToList();
        Assert.Contains("my flat", objects);
        Assert.Equal(3, objects.Count(n => n.StartsWith("Window") && !n.EndsWith("glass")));
        Assert.Equal(2, objects.Count(n => n.StartsWith("Inside door") && !n.EndsWith("glass")));

        // One step, as in the window.
        await tools.Run("undo");
        Assert.Empty((await tools.GetScene())!["objects"]!.AsArray());
    });

    [Fact]
    public Task WithNothingSaidItFitsThePlateAndStandsOnItsFloor() => WithPlan(async (tools, file) =>
    {
        var house = (JsonObject)(await tools.MakeHouse(file, doors_and_windows: "none"))!["house"]!;
        // Whatever the plate is set to, no larger than it and not lost in the middle of it either.
        Assert.InRange((double)house["size_mm"]![0]!, 60, 600);
        Assert.Equal(0, (int)house["doors_and_windows_made"]!);
        Assert.Null(house["larger_than_the_plate"]);
        Assert.Single((await tools.GetScene())!["objects"]!.AsArray());

        var large = (JsonObject)(await tools.MakeHouse(file, scale: 20, floor: 0, doors_and_windows: "none"))!["house"]!;
        Assert.Contains(" it fits", (string)large["larger_than_the_plate"]!);
    });

    /// <summary>Round windows were asked for, rectangular holes came, and the answer did not mention it.</summary>
    [Fact]
    public Task AStyleThatIsInNothingMadeIsSaidToBeUnused() => WithPlan(async (tools, file) =>
    {
        async Task<JsonNode?> Unused(string filling, Dictionary<string, string>? inside = null, Dictionary<string, string>? openings = null) =>
            (await tools.MakeHouse(file, openings, scale: 50, real_width: "8 m", doors_and_windows: filling, windows: new() { ["Shape"] = "Round" }, inside_doors: inside))!["house"]!["not_used"];

        var said = Assert.Single((await Unused("none"))!.AsArray());
        Assert.StartsWith("windows: with doors_and_windows none", (string)said!);
        Assert.Null(await Unused("flat"));
        Assert.Contains("inside_doors: this plan has none", (string)Assert.Single((await Unused("in_place", new() { ["Leaf"] = "Plain" }, new() { ["2"] = "passage" }))!.AsArray())!);
    });

    /// <summary>What a model gets wrong is said so that it can put it right, and nothing goes on the plate.</summary>
    [Fact]
    public Task WhatIsWrongIsSaidAndNothingIsMade() => WithPlan(async (tools, file) =>
    {
        async Task<string> Refused(Func<Task> call) => (await Assert.ThrowsAsync<McpException>(call)).Message;
        Assert.Contains("no picture at", await Refused(() => tools.ReadPlan(file + "x")));
        Assert.Contains("needs its unit", await Refused(() => tools.MakeHouse(file, wall_height: "2.5")));
        Assert.Contains("go from 1 to 5", await Refused(() => tools.MakeHouse(file, new() { ["9"] = "door" })));
        Assert.Contains("door, window, passage or wall", await Refused(() => tools.MakeHouse(file, new() { ["1"] = "gate" })));
        Assert.Contains("There are: Two by two sash", await Refused(() => tools.MakeHouse(file, windows: new() { ["Preset"] = "Gothic" })));
        Assert.Contains("It takes: Type, Shape", await Refused(() => tools.MakeHouse(file, windows: new() { ["Colour"] = "red" })));
        Assert.Contains("Each takes its opening's", await Refused(() => tools.MakeHouse(file, outside_doors: new() { ["Width"] = "20" })));
        Assert.Contains("one of Plain, Panelled", await Refused(() => tools.MakeHouse(file, inside_doors: new() { ["Leaf"] = "Steel" })));
        Assert.Contains("windows cannot be made like that", await Refused(() => tools.MakeHouse(file, scale: 100, windows: new() { ["Frame"] = "10" })));
        Assert.Contains("in_place, flat or none", await Refused(() => tools.MakeHouse(file, doors_and_windows: "yes")));
        Assert.Contains("darkness is from", await Refused(() => tools.ReadPlan(file, darkness: 3)));
        Assert.Empty((await tools.GetScene())!["objects"]!.AsArray());
    });

    private static string Base64(ImageContentBlock image) =>
        System.Text.Json.JsonSerializer.SerializeToNode<ContentBlock>(image, ModelContextProtocol.McpJsonUtilities.DefaultOptions)!["data"]!.ToString();
}
