using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Window = FastCraft3D.Generators.Buildings.Window;

namespace FastCraft3D.Mcp;

/// <summary>
/// House from a plan for a model to use: one tool that looks at a floor plan and says what is on it, and one that
/// builds it. Apart from the window the app has for it, which is clicked on; here the openings have numbers instead.
///
/// Nothing is kept between the two. The second reads the picture again and finds the same things under the same
/// numbers, so a model that comes back to it after an hour, or never looked, gets what it asked for.
/// </summary>
internal sealed partial class McpTools
{
    [McpServerTool(Name = "read_plan", ReadOnly = true), Description(
        "Reads a picture of a floor plan, for make_house to build. Answers with the plan drawn over: walls dark, doors orange, windows blue, open passages " +
        "gray, each opening with its number; and with what each was taken for, how wide it is, and how large the house is. " +
        "Look at the picture and correct what is wrong in make_house. Walls have to be thick, filled lines: walls of two thin lines are not found. " +
        "The size is guessed from the doors, some 10 percent off, unless you give the real width or depth of the whole house as printed on the plan.")]
    public async Task<IEnumerable<ContentBlock>> ReadPlan(
        [Description("The whole path of the picture on this computer.")] string file,
        [Description("How wide the house really is over its outer walls, left to right on the picture, with its unit: \"8.4 m\", \"27' 6\\\"\". Empty: guessed.")] string real_width = "",
        [Description("The same from top to bottom, when that is the one you know.")] string real_depth = "",
        [Description("How thick a line has to be to be a wall, in pixels of the picture. 0: found out. Raise it when lettering came in, lower it when a wall is missing.")] double thinnest_wall = 0,
        [Description("How dark a wall is, 0.05 to 0.95. 0: found out. Lower it for gray walls.")] double darkness = 0)
    {
        await gate.WaitAsync();
        try
        {
            await Ensure();
            var (plan, picture) = await PlanOf(file, real_width, real_depth, thinnest_wall, darkness);
            var png = await session!.PlanPicture(plan, picture);
            var said = Said(plan);
            said["next"] = "Look at the picture. Then make_house with the same file, and openings {number: door, window, passage or wall} for those that are wrong.";
            return [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = said.ToJsonString(Readable) + " " + Kept(png, "plan") }];
        }
        catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        finally { gate.Release(); }
    }

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [McpServerTool(Name = "make_house"), Description(
        "Builds a house from a picture of its floor plan and puts it on the plate: walls, a floor, the wall over doors and round windows, and the Library's " +
        "own doors and windows in the openings. Call read_plan first. Sizes of the house are real ones with their unit (\"2.5 m\", \"8 ft\"); floor and the settings of doors and windows are " +
        "millimeters on the model. Doors in outside walls and doors inside are set apart. The parts come as one assembly, each door and window editable later with run(\"editpart\").")]
    public Task<JsonNode?> MakeHouse(
        [Description("The whole path of the picture on this computer, as for read_plan.")] string file,
        [Description("What the openings with these numbers are, where read_plan had it wrong: {\"3\": \"window\"}. Each door, window, passage or wall.")] Dictionary<string, string>? openings = null,
        [Description("50 for 1:50. 0: the first usual scale at which it fits the plate. It becomes the scale of the project.")] double scale = 0,
        [Description("As for read_plan.")] string real_width = "",
        [Description("As for read_plan.")] string real_depth = "",
        string wall_height = "2.5 m",
        string door_height = "2.05 m",
        [Description("From the floor to the bottom of the windows.")] string window_sill = "0.9 m",
        string window_height = "1.2 m",
        [Description("How thick the floor is on the model, in millimeters. 0: no floor.")] double floor = 2,
        [Description("in_place: standing in their openings. flat: lying on a build plate of their own, which prints best. none: openings only, plain rectangles whatever windows and doors are said to be like.")] string doors_and_windows = "in_place",
        [Description("Thin panes as parts of their own, on filament 2.")] bool glass = true,
        [Description("What the windows are like: settings of building.window by their labels, as part_settings lists them, and \"Preset\" for one of its presets. Not Width or Height: each takes its opening's.")] Dictionary<string, string>? windows = null,
        [Description("What the doors in the outside walls are like: settings of building.door, the same way.")] Dictionary<string, string>? outside_doors = null,
        [Description("What the doors inside the house are like.")] Dictionary<string, string>? inside_doors = null,
        [Description("What it is called. Empty: as the picture's file.")] string name = "",
        [Description("As for read_plan.")] double thinnest_wall = 0,
        [Description("As for read_plan.")] double darkness = 0) => Do(async () =>
    {
        await Ensure();
        var filling = doors_and_windows.Trim().ToLowerInvariant() switch
        {
            "in_place" => HouseFilling.InPlace,
            "flat" => HouseFilling.Flat,
            "none" => HouseFilling.None,
            _ => throw new McpException($"doors_and_windows is in_place, flat or none, not \"{doors_and_windows}\".")
        };
        var heights = new HouseHeights(Real(wall_height, nameof(wall_height)), Real(door_height, nameof(door_height)),
            window_sill.Trim() is "0" ? 0f : Real(window_sill, nameof(window_sill)), Real(window_height, nameof(window_height)));
        if (floor is not 0 and (< 0.1 or > 50)) throw new McpException("floor is from 0.1 to 50 mm on the model, or 0 for none.");

        var (plan, picture) = await PlanOf(file, real_width, real_depth, thinnest_wall, darkness);
        var numbered = plan.InOrder();
        foreach (var (number, kind) in openings ?? [])
        {
            if (!int.TryParse(number.Trim().TrimStart('#'), out int n) || n < 1 || n > numbered.Count)
                throw new McpException(numbered.Count == 0 ? "No openings were found on this plan." : $"There is no opening {number}: they go from 1 to {numbered.Count}.");
            plan.Tell(numbered[n - 1].Opening, kind.Trim().ToLowerInvariant() switch
            {
                "door" => OpeningKind.Door,
                "window" => OpeningKind.Window,
                "passage" or "open" => OpeningKind.Open,
                "wall" => OpeningKind.Wall,
                _ => throw new McpException($"An opening is a door, window, passage or wall, not \"{kind}\".")
            });
        }

        var (across, deep) = await session!.PlateSize();
        if (scale is not 0 and (< 1 or > 5000)) throw new McpException("scale is from 1 to 5000: 50 for 1:50.");
        float at = scale > 0 ? (float)scale : MainViewModel.ScaleThatFits(MathF.Max(plan.Size.X / across, plan.Size.Y / deep)) ?? 100f;

        var printer = await session.PrinterInUse();
        var styles = new HouseStyles(
            StyleOf(plan, OpeningKind.Window, true, windows, nameof(windows), at, heights, printer, glass),
            StyleOf(plan, OpeningKind.Door, true, outside_doors, nameof(outside_doors), at, heights, printer, true),
            StyleOf(plan, OpeningKind.Door, false, inside_doors, nameof(inside_doors), at, heights, printer, true));

        // What was asked for and is in nothing that is made. Left unsaid, round windows were asked for and square holes came.
        var unused = new JsonArray();
        foreach (var (what, given, style) in new[] { (nameof(windows), windows, styles.Windows), (nameof(outside_doors), outside_doors, styles.OutsideDoors), (nameof(inside_doors), inside_doors, styles.InsideDoors) })
        {
            if (given is not { Count: > 0 }) continue;
            if (style is null) unused.Add($"{what}: this plan has none, or none large enough at this scale.");
            else if (filling == HouseFilling.None)
                unused.Add($"{what}: with doors_and_windows none every opening is a plain rectangle. For openings in the shape of what goes in them, build it flat and delete the doors and windows.");
        }

        var options = new HouseOptions(heights, plan.WidestDoor, (float)floor, filling, glass, styles);
        HouseMade house;
        try { house = await Task.Run(() => HouseMade.Of(plan, options, at, printer, name.Trim().Length > 0 ? name.Trim() : Path.GetFileNameWithoutExtension(file))); }
        catch (Refusal refused) { throw new McpException(refused.Message); }

        if (state!["tool"] is not null) await PutDown();
        var waiting = changed.Task;
        if (!await session.AddHouse(client!.Id, house)) throw new McpException("The house was not put on the plate. " + Said().ToJsonString());
        await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(30)));
        await Task.Delay(Quiet);

        var answer = Summary(true);
        var about = Said(plan);
        about["scale"] = $"1:{at:0.##}";
        var box = house.House.ComputeBounds().Size;
        about["size_mm"] = new JsonArray(Math.Round(box.X, 1), Math.Round(box.Y, 1), Math.Round(box.Z, 1));
        if (box.X > across || box.Y > deep)
            about["larger_than_the_plate"] = $"The plate is {across:0} x {deep:0} mm. "
                + (MainViewModel.ScaleThatFits(MathF.Max(plan.Size.X / across, plan.Size.Y / deep)) is { } fits ? $"At 1:{fits:0} it fits; splitfit cuts it into pieces that do." : "splitfit cuts it into pieces that fit.");
        about["doors_and_windows_made"] = house.Fittings.Count;
        if (house.LeftOpen > 0) about["left_open"] = $"{house.LeftOpen} opening(s) are too small at this scale for a door or a window.";
        if (unused.Count > 0) about["not_used"] = unused;
        if (house.HasNoFloor) about["no_floor"] = "The walls do not close round any room, so no floor could be laid.";
        answer["house"] = about;
        return answer;
    });

    /// <summary>A length of the real house. Its unit has to be there: everywhere else here a bare number is millimetres, and 2.5 of those is no wall.</summary>
    private static float Real(string given, string what)
    {
        if (RealLength.Read(given) is not { } length) throw new McpException($"{what} \"{given}\" is not a length. Write it as 2.5 m, 250 cm or 8 ft.");
        if (double.TryParse(given.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) throw new McpException($"{what} needs its unit, as it is the real house's: \"{given.Trim()} m\"?");
        return (float)length;
    }

    private static async Task<(HousePlan Plan, PictureReader.Shown Picture)> PlanOf(string file, string width, string depth, double thinnest, double darkness)
    {
        file = Pictures(file)[0];
        float? wide = width.Trim().Length > 0 ? Real(width, "real_width") : null, tall = depth.Trim().Length > 0 ? Real(depth, "real_depth") : null;
        if (darkness is not 0 and (< 0.05 or > 0.95)) throw new McpException("darkness is from 0.05 to 0.95, or 0 to have it found out.");
        if (thinnest is not 0 and (< 1 or > 200)) throw new McpException("thinnest_wall is from 1 to 200 pixels, or 0 to have it found out.");
        return await Task.Run(() =>
        {
            var picture = PictureReader.Show(file);
            var plan = new HousePlan(picture.Ink);
            plan.Take(HousePlan.Look(plan.Ink, darkness > 0 ? (float)darkness : null, thinnest > 0 ? (float)thinnest : null));
            if (plan.Now!.Walls.Count == 0)
                throw new McpException("No walls were found. They have to be thick, filled lines, darker than the rest; try a lower thinnest_wall or darkness, or another picture of the plan.");
            plan.MeasureWhole(wide, tall);
            return (plan, picture);
        });
    }

    private static JsonObject Said(HousePlan plan)
    {
        var size = plan.Size / 1000f;
        return new JsonObject
        {
            ["house_m"] = new JsonArray(Math.Round(size.X, 2), Math.Round(size.Y, 2)),
            ["size_is"] = plan.IsMeasured ? "as given" : plan.IsGuessed ? "guessed from the width of the doors; give real_width or real_depth for the true one" : "not known: there were no doors to go by; give real_width or real_depth",
            ["openings"] = new JsonArray(plan.InOrder().Select((o, i) => (JsonNode?)new JsonObject
            {
                ["n"] = i + 1,
                ["is"] = o.Kind switch { OpeningKind.Door => "door", OpeningKind.Window => "window", OpeningKind.Open => "passage", _ => "wall" },
                ["in"] = o.Opening.Outside ? "outside wall" : "inside wall",
                ["width_m"] = Math.Round(o.Opening.Long * plan.PerSample / 1000, 2)
            }).ToArray()),
            ["thinnest_wall"] = Math.Round(plan.Now!.Thinnest, 1),
            ["darkness"] = Math.Round(plan.Now.Dark, 2)
        };
    }

    /// <summary>
    /// The settings given for a kind of door or window, on one of the size most of them are here. Refused as a whole
    /// when it cannot be made like that: left to Fit, a plain one took its place and nothing said so.
    /// </summary>
    private static HouseStyle? StyleOf(HousePlan plan, OpeningKind kind, bool outside, Dictionary<string, string>? given, string what, float scale, HouseHeights heights, Printer printer, bool glass)
    {
        if (given is not { Count: > 0 }) return null;
        Generator generator = kind == OpeningKind.Window ? new Window() : new Door();
        // None of that kind here, or none large enough: there is nothing for it to be for.
        if (plan.Typical(kind, outside, scale, heights, printer, glass, null) is not { } settings) return null;

        var left = new Dictionary<string, string>(given, StringComparer.OrdinalIgnoreCase);
        if (left.Remove("Preset", out var wanted))
        {
            var preset = generator.Presets.FirstOrDefault(p => p.Name.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"{what}: there is no preset \"{wanted}\". There are: {string.Join("; ", generator.Presets.Select(p => p.Name))}.");
            settings = Looks.Fitted(generator, generator.SettingsOf(preset, printer), settings, printer);
        }
        foreach (var (label, value) in left)
        {
            var p = generator.Parameters.FirstOrDefault(p => p.Label.Equals(label.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? generator.Parameters.FirstOrDefault(p => p.Name.Equals(label.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"{what}: {generator.Id} has no setting \"{label}\". It takes: {string.Join(", ", generator.Parameters.Select(p => p.Label))}, Preset.");
            if (p.Name is "Width" or "Height" or "Flat") throw new McpException($"{what}: {p.Label} is not given here. "
                + (p.Name == "Flat" ? "doors_and_windows = flat lays them all flat." : "Each takes its opening's; the heights are window_height and door_height."));
            var before = settings;
            settings = generator.Adjusted(before, generator.Shape.With(before, p.Name, Value(p, value, what)), p.Name);
            // Choosing a double door widens it, which here is for the opening to say.
            foreach (string kept in new[] { "Width", "Height" }) settings = generator.Shape.With(settings, kept, generator.Shape.Read(before, kept));
        }
        if (generator.Problems(generator.Shape.Sane(settings), printer) is [var problem, ..]) throw new McpException($"{what} cannot be made like that at 1:{scale:0.##}. {problem}");
        return new HouseStyle(settings, scale);
    }

    private static object Value(GeneratorParameter p, string given, string what)
    {
        given = given.Trim();
        switch (p.Kind)
        {
            case ParameterKind.Choice:
                foreach (var (value, label) in p.Choices)
                    if (label.Equals(given, StringComparison.OrdinalIgnoreCase) || value.ToString()!.Equals(given, StringComparison.OrdinalIgnoreCase)) return value;
                throw new McpException($"{what}: {p.Label} is one of {string.Join(", ", p.Choices.Select(c => c.Label))}, not \"{given}\".");
            case ParameterKind.Toggle:
                return bool.TryParse(given, out bool on) ? on : throw new McpException($"{what}: {p.Label} is true or false, not \"{given}\".");
            default:
                if (!double.TryParse(given, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !p.InRange(number))
                    throw new McpException($"{what}: {p.Label} is a number from {p.Min:0.##} to {p.Max:0.##}, not \"{given}\".");
                return p.Kind == ParameterKind.Count ? (int)Math.Round(number) : (float)number;
        }
    }
}
