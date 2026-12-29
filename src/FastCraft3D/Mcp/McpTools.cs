using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FastCraft3D.Web;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastCraft3D.Mcp;

/// <summary>
/// What a model can do, as MCP tools. Two dozen rather than one for each command: every tool
/// described to a model costs it context on every turn, and a model does better choosing a
/// command by name from a list it is given than picking among a hundred tools.
///
/// Underneath, one scene at a time, joined as a browser would join it: requests go in as the web
/// interface's messages and the scene's state comes back as it does to a browser.
/// </summary>
/// <param name="window">
/// The scene in the app's window, when the tools work there rather than in scenes of their own:
/// File > AI link. Every step then shows in the window as it is taken, and the scene is the
/// person's - it is never closed, and no other project is opened over it.
/// </param>
internal sealed partial class McpTools(string folder, WebSession? window = null) : IAsyncDisposable
{
    /// <summary>Said instead of opening a project, while the tools work in the app's window.</summary>
    private const string WindowOnly =
        "This is the scene open in the 3DFastCraft window, which the person there chose to share. " +
        "Work in it as it is; projects are opened in the app, not from here.";

    public const string Instructions = """
        You are working in 3DFastCraft, a 3D modelling app for 3D printing.

        Units are millimetres, Z is up, the plate lies at Z = 0 with its middle at X = 0, Y = 0.
        Every object has a short id, as "oa3f9"; get_scene gives each one's size and its box (min, max) in the world.

        How to work:
        - A new scene is open from the start. open_scene(name) opens a saved project instead;
          list_projects shows them. Scenes save themselves among the projects; save_project names one.
        - Every change answers with what it created, changed and deleted, by id, or nothing_changed. A cut or a
          boolean makes a new object with a new id. get_scene gives the sizes and places.
        - Look as you go: view to see a shape, picture for its sizes, check(id) after a boolean or a cut to see
          that the part is still closed (watertight), distance(a, b) for the true gap or overlap of two parts.
        - Many plain shapes - battlements, posts, steps - go in with one add_shapes call, each sized and placed,
          rather than an insert and a set_object for every one.
        - faces(id) lists a part's flat faces, round ones and holes, each with where it is and a point and
          normal to click it by. Never work those out by hand.
        - Simple changes are one command: run("insert", "Cube"), run("duplicate"), run("delete"),
          run("mirror", "X"), run("boolean", "Union"), run("undo"). Commands work on the selection,
          so select([...ids]) first: it selects exactly those, the last being a subtraction's cutter.
        - Size, place, name and color exactly with set_object(id, size=..., position=..., rotation=...,
          name=..., colour=...): position is where the middle of its box goes. It needs no selection.
          Resting it on the plate: run("settle") with it selected.
        - Tools with settings (split, subtract, hollow, emboss, text, round...) go in one call:
          use_tool("hollow", {"Wall": "2"}, ids=[id]) selects, opens, sets, applies and checks what came
          out; faces=[{"id": id, "face": "top"}] for a tool that wants one clicked. Refused, it changes
          nothing and says what the panel takes.
        - Several steps that belong together go in one batch: if one fails, all are taken back. "$1" in a
          later step stands for what step 1 made.
        - Step by step instead, to look at a panel first: run the command, read get_tool, set_field each setting - it answers with what that
          altered in the panel, so there is no need to read get_tool again - then run("apply"), or
          run("cancel") to put it down. One tool is open at a time. Some panels (Hollow, Round, Text,
          the Library...) carry their own buttons, listed among the fields as kind "button": press one
          with set_field(its label, "").
        - A tool that asks for a face (Split along a face, Emboss, Cladding, Keyhole, Studs, Place on
          face, Measure, Set pivot) is given one with click(id, face="top"): top, bottom, front, back,
          left or right. Front faces -Y, the way Library windows and doors face. For any other face
          give a point on the surface and the way it looks: click(id, point=[x,y,z], normal=[x,y,z]).
          Read get_tool's summary for what it wants next.
        - A hole already in a part is moved, resized or removed with run("edithole") and a click on its
          wall: a point on the wall, and the normal looking in to the middle of the hole.
        - Surfaces: cladding lays brick or stone on flat upright walls with square corners only. For
          a round part - a tower, a barrel - run("texture"), set its Wrap to Cylindrical, and
          click the round part itself with point and normal; it wraps round that part even when it
          is joined to others. Texturing parts before joining them is the surest way. A texture or
          cladding with Wrap = Walls starts on the wall clicked; press "All the way round" for every wall.
        - Repeat round a circle turns about Z, or about X or Y ("Along X") for a ring standing up -
          the hour marks of a clock face.
        - For anything the Library makes - boxes, gears, hinges, brackets, threads, signs, windows,
          roofs... - do not build it from cubes: library("box") to find the part, part_settings(id)
          to read what it takes, then make(id, {label: value, ...}, file) makes it, checks it and
          saves it in one call. Choices are given by their names. Settings left out are at their defaults.
        - A house from a picture of its floor plan: read_plan(file) shows what it finds, with a number for every door
          and window; make_house(file, openings, scale, ...) builds it with those put right. Do not build it wall by wall.
        - When something is refused, the reason is in the result's notices or status. Do not repeat
          the same call; change what it says is wrong, or undo.
        - save_file writes STL, 3MF or OBJ. photo makes a picture to show the person when the work is done.
        """;

    private const string Commands = """
        Runs one command; most work on the selection.
        Insert: insert (Cube, Cylinder, Cone, Sphere, Pyramid, Wedge, Torus, Hexagon, Tetrahedron, or a ready-made
          Star, Heart, Arrow, WavyRibbon, Egg, Cove, FlaredCone, Hourglass, SpinningTop, SodaBottle, SodaCan (355 ml, true size), Vase, ToolHandle, Spring, TwistedColumn, Brilliant, Crystals, Die,
          Octahedron, Dodecahedron, Icosahedron, TrefoilKnot, MobiusStrip),
          custom, text, sketch, hole, library (a part's id from library()).
        Edit: copy, cut, paste, duplicate (argument InPlace keeps it where it is), delete, undo, redo,
          colour (#RRGGBB), group, ungroup, selectall, deselect, invert, plate (number), filament (number).
        Shape: simplify, melt (opens a panel: one object softened all over, or two or more made one and flowing into each other where they meet, like clay), round, twist, taper, bend, grow, stretch (longer or shorter at a plane, corners and holes kept), trim, hollow, fillup (up to a height, for a cup or a mold; a hole is removed with edithole), repeat, hull,
          repair, rebuild (opens a panel: keep the shape, from scratch, or make printable), mould, voronoi, sprue, cornertabs, extrude, editpart,
          printable (opens Rebuild at Make printable: height, flat base, detail - for a model from import_model).
        Combine: boolean (Union or Intersect, two or more selected), subtract (opens a panel), split,
          splitconnect, splitfit (a part too big for the printer cut into pieces that fit, with pins, each on a plate),
          connect, fitcheck, melt (above), fuse (opens Rebuild from scratch: one closed solid from what is inside the selection, for parts that
          boolean refuses - holes, faces through each other; costs fine detail).
        Surface: emboss, texture, cladding, studs, keyhole, edithole (move, resize or remove a hole already there), surface.
        Align: settle (drop to plate), dropdown, lay (place on face), bestface, alignface,
          centreface, fitbed, distribute, align (X:Minimum, Y:Centre, Z:Maximum, X:Distribute...),
          mirror (X, Y or Z), toaxes, pivot, pivotcentre.
        Look: measure, hideselection, showonly, showall, lockselection, unlockall.
        With a panel open: apply, cancel.
        """;

    // The commands the app takes; anything else it ignores without a word, which a model would take for success.
    private static readonly HashSet<string> Known =
    [
        "insert", "custom", "text", "sketch", "hole", "library", "copy", "cut", "paste", "duplicate", "delete", "undo", "redo",
        "colour", "group", "ungroup", "selectall", "deselect", "invert", "plate", "filament", "simplify", "smooth", "round",
        "twist", "taper", "bend", "grow", "stretch", "trim", "hollow", "fillup", "repeat", "hull", "repair", "rebuild", "melt", "fuse", "printable", "mould", "voronoi",
        "sprue", "cornertabs", "extrude", "editpart", "boolean", "subtract", "split", "splitconnect", "splitfit", "connect", "fitcheck",
        "emboss", "texture", "cladding", "studs", "keyhole", "edithole", "surface", "settle", "dropdown", "lay", "bestface",
        "alignface", "centreface", "fitbed", "distribute", "align", "mirror", "toaxes", "pivot", "pivotcentre", "measure",
        "hideselection", "showonly", "showall", "hideall", "lockselection", "unlockall", "lockall", "swaphidden", "swaplocked",
        "assemble", "leaveassembly", "reassemble", "updateassembly", "apply", "cancel",
    ];

    /// <summary>How long the scene has to stay still before a request counts as done: a command that opens a panel answers more than once.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);

    /// <summary>After this the model is told the work is still running rather than kept waiting: a client gives up on a call before long.</summary>
    internal static TimeSpan Longest { get; set; } = TimeSpan.FromMinutes(2);

    private readonly WebProjects projects = new(folder);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> notices = [];
    private WebSession? session;
    private WebClient? client;
    private volatile JsonObject? state;
    private string? toldStatus, toldNotice;
    private TaskCompletionSource changed = Fresh();
    private int sent;

    private static TaskCompletionSource Fresh() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Refuses a call with an argument the tool does not take, or without one it needs, saying what
    /// it does take. Left to the SDK, a wrong name - "id" where part_settings takes "part" - came
    /// back as "An error occurred invoking 'part_settings'", with nothing to correct it by.
    /// </summary>
    public McpRequestFilter<CallToolRequestParams, CallToolResult> Arguments()
    {
        return next => async (context, token) =>
            context.Params is { } call && Misnamed(call.Name, call.Arguments?.Keys ?? []) is { } wrong
                ? new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = wrong }] }
                : await next(context, token);
    }

    private static readonly Dictionary<string, MethodInfo> Tools = typeof(McpTools).GetMethods()
        .Where(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name is not null)
        .ToDictionary(m => m.GetCustomAttribute<McpServerToolAttribute>()!.Name!);

    /// <summary>What is wrong with the names of the arguments a tool was given; null when nothing is.</summary>
    private static string? Misnamed(string tool, IEnumerable<string> arguments)
    {
        if (!Tools.TryGetValue(tool, out var method)) return null;

        var parameters = method.GetParameters();
        var given = arguments.ToList();
        var unknown = given.Where(g => parameters.All(p => p.Name != g)).ToList();
        var missing = parameters.Where(p => !p.HasDefaultValue && !given.Contains(p.Name!)).Select(p => p.Name!).ToList();
        if (unknown.Count == 0 && missing.Count == 0) return null;

        string wrong = string.Join(" ", new[]
        {
            unknown.Count > 0 ? $"It has no {string.Join(", ", unknown)}." : "",
            missing.Count > 0 ? $"It needs {string.Join(", ", missing)}." : "",
        }.Where(s => s.Length > 0));
        return $"{wrong} {tool} takes: {string.Join(", ", parameters.Select(p => p.HasDefaultValue ? p.Name + " (optional)" : p.Name))}.";
    }

    /// <summary>Every tool, for the server's list.</summary>
    public IEnumerable<McpServerTool> All() =>
        GetType().GetMethods().Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(m => McpServerTool.Create(m, this));

    // --- The tools -------------------------------------------------------------------

    [McpServerTool(Name = "list_projects", ReadOnly = true), Description("The saved projects and folders, the newest first, and models (STL, OBJ) kept beside them.")]
    public Task<JsonNode?> ListProjects([Description("A folder among them, or \"\" for the top.")] string folder = "") => Do(() =>
    {
        if (!projects.HasFolder(folder)) throw new McpException($"There is no folder {folder}.");
        return Task.FromResult(JsonSerializer.SerializeToNode(projects.List(folder), WebSession.Json));
    });

    [McpServerTool(Name = "open_scene"), Description("Opens a saved project by its name, or \"\" for a new empty scene. The scene open before is saved and closed.")]
    public Task<JsonNode?> OpenScene(string name = "") => Do(async () =>
    {
        await Open(name.Trim());
        return Summary(true, changes: false);
    });

    [McpServerTool(Name = "get_scene", ReadOnly = true), Description(
        "Every object with its id, name, size and box in millimetres, where it is and how it is turned, " +
        "its color, and whether it is selected, hidden or locked. Its filament and build plate are given when they are " +
        "not the first. Also what can be undone.")]
    public Task<JsonNode?> GetScene() => Do(async () =>
    {
        // What a call that gave up waiting went on to do is told here, where it says to look.
        bool late = unfinished;
        await Ensure();
        var s = state!;
        var picks = s["picks"]!.AsArray().Select(p => (string?)p).ToHashSet();
        var objects = new JsonArray();
        foreach (var o in s["objects"]!.AsArray().OfType<JsonObject>())
        {
            var (low, high) = Box(o);
            var one = new JsonObject
            {
                ["id"] = Short((string)o["id"]!),
                ["name"] = (string?)o["name"],
                ["size"] = Numbers(low.Zip(high, (a, b) => b - a)),
                ["min"] = Numbers(low),
                ["max"] = Numbers(high),
                // The middle of the box, which is what set_object takes. The app's own position is
                // its origin, often the bottom: read back and written again, it moved the object.
                ["position"] = Numbers(low.Zip(high, (a, b) => (a + b) / 2)),
                ["rotation"] = Numbers(o["r"]!.AsArray().Select(v => (double)v!)),
                ["colour"] = (string?)o["colour"],
                ["triangles"] = (int)o["tris"]!,
                ["selected"] = picks.Contains((string?)o["id"]),
            };
            if ((int)o["filament"]! > 1) one["filament"] = (int)o["filament"]!;
            if ((int)o["plate"]! > 1) one["plate"] = (int)o["plate"]!;
            if ((bool)o["hidden"]!) one["hidden"] = true;
            if ((bool)o["locked"]!) one["locked"] = true;
            if ((string?)o["assembly"] is { } assembly) one["assembly"] = assembly;
            objects.Add(one);
        }
        // Only those that stand in another: of the rest a part's own line says all there is.
        var nested = s["assemblies"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var answer = Summary(true, changes: false);
        if (nested.Any(a => a["within"] is not null))
            answer["assemblies"] = new JsonArray(nested.Select(a => (JsonNode?)a.DeepClone()).ToArray());
        if (late)
        {
            Changes(answer, orNothing: false);
            if (s["busy"] is not null) (unfinished, answer["running"]) = (true, StillRunning);
        }
        answer["objects"] = objects;
        answer["plate"] = s["plate"]?.DeepClone();
        answer["redo"] = s["redo"]?.DeepClone();
        return answer;
    });

    [McpServerTool(Name = "run"), Description(Commands)]
    public Task<JsonNode?> Run(string command, string argument = "") => Do(async () =>
    {
        command = command.Trim().ToLowerInvariant();
        if (!Known.Contains(command)) throw new McpException($"There is no command \"{command}\". The tool's description lists them.");
        argument = Argument(command, argument);
        await Ensure();

        // The app passes over both without a word: with a tool open only its own buttons are live.
        if (state!["tool"] is JsonObject open && command is not ("apply" or "cancel"))
            throw new McpException($"{(string?)open["title"]} is open: run(\"apply\") or run(\"cancel\") first.");
        if (state["tool"] is null && command == "apply" && state["held"] is null)
            throw new McpException("No tool is open, so there is nothing to apply.");

        var message = new JsonObject { ["cmd"] = command };
        if (argument.Length > 0) message["arg"] = argument;
        return Summary(await Ask("run", message));
    });

    [McpServerTool(Name = "select"), Description("Selects exactly these objects, by id, in this order - the last is the cutter of a subtraction. An empty list selects nothing.")]
    public Task<JsonNode?> Select(string[] ids) => Do(async () =>
    {
        await Ensure();
        var wanted = ids.Select(Full).Distinct().ToList();
        var (finished, left) = await Choose(wanted);
        var answer = Summary(finished, changes: false);
        if (left.Count > 0) answer["not_selected"] = left;
        return answer;
    });

    /// <summary>Selects exactly these, and says of any that would not be why.</summary>
    private async Task<(bool Finished, JsonObject Left)> Choose(List<string> wanted)
    {
        bool finished = await Ask("select", new JsonObject { ["ids"] = new JsonArray(wanted.Select(i => (JsonNode?)i).ToArray()) });

        // Left out without a word, a locked part was thought to be selected and the next command missed it.
        var picked = state!["picks"]!.AsArray().Select(p => (string?)p).ToHashSet();
        var left = new JsonObject();
        foreach (var o in wanted.Where(id => !picked.Contains(id)).Select(Object))
            left[Short((string)o["id"]!)] = (bool)o["hidden"]! ? "hidden" : (bool)o["locked"]! ? "locked" : "it cannot be selected now";
        return (finished, left);
    }

    [McpServerTool(Name = "set_object"), Description(
        "Sets one object's properties by its id, without selecting it; each change is a step to undo. " +
        "Leave out what is not to change.")]
    public Task<JsonNode?> SetObject(string id,
        [Description("Where the middle of its box goes, [x, y, z] in mm.")] double[]? position = null,
        [Description("[x, y, z] in degrees.")] double[]? rotation = null,
        [Description("[width, depth, height] in mm along its own axes.")] double[]? size = null,
        string? name = null,
        [Description("\"#RRGGBB\"")] string? colour = null,
        int? plate = null, int? filament = null, bool? hidden = null, bool? locked = null) => Do(async () =>
    {
        await Ensure();
        id = Full(id);
        Three("position", position);
        Three("rotation", rotation);
        Three("size", size);
        Colour(colour);
        if (plate is not null) Whole("plate", plate, Model.SceneObject.MostPlates);
        if (filament is not null) Whole("filament", filament, Model.SceneObject.MostFilaments);
        if (name is not null && name.Trim().Length is 0 or > 200) throw new McpException("name takes 1 to 200 characters.");
        if (position is null && rotation is null && size is null && name is null && colour is null
            && plate is null && filament is null && hidden is null && locked is null)
            throw new McpException("Nothing was given to set: position, rotation, size, name, colour, plate, filament, hidden or locked.");

        var changes = new JsonObject { ["id"] = id };
        if (rotation is not null) changes["rotation"] = Numbers(rotation);
        if (size is not null) changes["size"] = Numbers(size);
        if (name is not null) changes["name"] = name;
        if (colour is not null) changes["colour"] = colour;
        if (plate is not null) changes["plate"] = plate;
        if (filament is not null) changes["filament"] = filament;
        if (hidden is not null) changes["hidden"] = hidden;
        if (locked is not null) changes["locked"] = locked;
        bool finished = changes.Count == 1 || await Ask("set", changes);

        if (position is not null && finished)
        {
            // The app places an object by its origin, which is not always the middle of its box.
            var o = Object(id);
            var (low, high) = Box(o);
            var at = o["p"]!.AsArray().Select(v => (double)v!).ToArray();
            finished = await Ask("set", new JsonObject
            {
                ["id"] = id,
                ["position"] = Numbers(Enumerable.Range(0, 3).Select(i => at[i] + position[i] - (low[i] + high[i]) / 2)),
            });
        }
        return Summary(finished);
    });

    /// <summary>One shape of add_shapes.</summary>
    public sealed record ShapeSpec(
        [property: Description("Cube, Cylinder, Cone, Sphere, Pyramid, Wedge, Torus, Hexagon or Tetrahedron.")] string shape,
        [property: Description("[width, depth, height] in mm along its own axes.")] double[]? size = null,
        [property: Description("Where the middle of its box goes, [x, y, z] in mm. Left out, it stands on the plate at the middle.")] double[]? position = null,
        [property: Description("[x, y, z] in degrees.")] double[]? rotation = null,
        [property: Description("\"#RRGGBB\"")] string? colour = null,
        string? name = null);

    [McpServerTool(Name = "add_shapes"), Description(
        "Adds many shapes in one call and one step to undo - battlements, posts, a row of windows, steps - each " +
        "sized, placed and turned. Far quicker than insert and set_object one at a time. They come back selected, " +
        "their ids in the order given. Up to 500.")]
    public Task<JsonNode?> AddShapes(ShapeSpec[] shapes) => Do(async () =>
    {
        await Ensure();
        if (shapes.Length == 0) throw new McpException("Give at least one shape.");
        if (shapes.Length > ViewModels.MainViewModel.MostShapes) throw new McpException($"Up to {ViewModels.MainViewModel.MostShapes} shapes at a time.");

        var list = new JsonArray();
        foreach (var s in shapes)
        {
            if (!Enum.TryParse<FastCraft3D.Geometry.PrimitiveKind>(s.shape, true, out _))
                throw new McpException($"There is no shape \"{s.shape}\": Cube, Cylinder, Cone, Sphere, Pyramid, Wedge, Torus, Hexagon or Tetrahedron.");
            Three("size", s.size);
            Three("position", s.position);
            Three("rotation", s.rotation);
            Colour(s.colour);

            var one = new JsonObject { ["shape"] = s.shape };
            if (s.size is not null) one["size"] = Numbers(s.size);
            if (s.position is not null) one["position"] = Numbers(s.position);
            if (s.rotation is not null) one["rotation"] = Numbers(s.rotation);
            if (s.colour is not null) one["colour"] = s.colour;
            if (s.name is not null) one["name"] = s.name;
            list.Add(one);
        }
        return Summary(await Ask("shapes", new JsonObject { ["list"] = list }));
    });

    [McpServerTool(Name = "get_tool", ReadOnly = true), Description(
        "The panel of the tool that is open: what it says it wants, and each setting with its id, label, kind, " +
        "value, unit and the choices it takes. Null when no tool is open.")]
    public Task<JsonNode?> GetTool() => Do(async () =>
    {
        await Ensure();
        return Tool();
    });

    [McpServerTool(Name = "set_field"), Description(
        "Sets one setting of the open tool, by its id or its label. A tick takes \"true\" or \"false\", " +
        "a choice the id or the name of one of its choices, a button \"\" to press it. Answers with how it now stands " +
        "and whatever else in the panel that altered, not with the whole panel.")]
    public Task<JsonNode?> SetField(string field, string value) => Do(async () =>
    {
        await Ensure();
        if (state!["tool"] is not JsonObject tool) throw new McpException("No tool is open.");
        var fields = tool["fields"]!.AsArray().OfType<JsonObject>().ToList();
        var found = fields.FirstOrDefault(f => (string?)f["id"] == field)
            ?? fields.FirstOrDefault(f => string.Equals((string?)f["label"], field.Trim(), StringComparison.OrdinalIgnoreCase)
                                          && (string?)f["kind"] != "note")
            ?? throw new McpException($"{(string?)tool["title"]} has no setting \"{field}\". It takes: "
                + string.Join(", ", Fields(tool).Where(f => (string?)f["kind"] != "note").Select(Called)) + ".");

        // A Library panel greys its Insert out while the part is made again, for a second or so after
        // each setting; refused at once, the setting before it had only to be a slow one.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while ((bool?)found["enabled"] == false && (string?)found["kind"] == "button" && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(100);
            if (Fields(state["tool"]).FirstOrDefault(f => (string?)f["id"] == (string?)found["id"]) is not { } again) break;
            found = again;
        }
        if ((bool?)found["enabled"] == false)
            throw new McpException($"{Called(found)} is greyed out as the panel stands. " +
                string.Join(" ", Fields(tool).Where(f => (string?)f["kind"] == "note" && f["value"] is null).Select(f => Plain((string?)f["label"])).TakeLast(2)));
        string given = Given(found, value);
        bool finished = await Ask("field", new JsonObject { ["id"] = (string?)found["id"], ["value"] = given });
        return Came(found, given, tool, finished);
    });

    [McpServerTool(Name = "click"), Description(
        "Clicks a face of an object, for a tool that asks for one. Name the side it faces - top, bottom, " +
        "front (-Y), back, left (-X) or right - or give a point on its surface and the way that face looks.")]
    public Task<JsonNode?> Click(string id,
        [Description("top, bottom, front, back, left or right; or leave it out and give point and normal.")] string face = "",
        [Description("[x, y, z] in mm, on the surface.")] double[]? point = null,
        [Description("[x, y, z], the way the face looks.")] double[]? normal = null,
        [Description("Adds this face to the ones picked, as Ctrl+click does - cladding round several walls.")] bool add = false) => Do(async () =>
    {
        await Ensure();
        id = Full(id);
        var message = FaceOf(id, face, point, normal, add);

        if (state!["tool"] is not JsonObject was) throw new McpException("No tool is open that wants a face. Run one first, e.g. run(\"split\").");
        bool finished = await Ask("face", message);
        // Some do their work on the click and are done: place on face, align to face.
        if (state["tool"] is null) return Summary(finished);
        bool same = finished && JsonNode.DeepEquals(was, state["tool"]);
        var answer = Tool();
        Changes(answer, orNothing: same);
        if (same && !state["picks"]!.AsArray().Any(p => (string?)p == id))
            answer["next"] = "The part clicked is not selected, and this tool works on the selection: cancel, select it, and run the tool again.";
        if (!finished) answer["running"] = StillRunning;
        return answer;
    });

    /// <summary>The click that means a face, named by its side or given by a point and the way it looks.</summary>
    private static JsonObject FaceOf(string id, string? face, double[]? point, double[]? normal, bool add)
    {
        var message = new JsonObject { ["id"] = id };
        if (face?.Trim() is { Length: > 0 } side)
        {
            if (!WebSession.Sides.ContainsKey(side)) throw new McpException("face is one of top, bottom, front, back, left or right.");
            message["side"] = side;
        }
        else if (point is { Length: 3 } && normal is { Length: 3 })
        {
            Three("point", point);
            Three("normal", normal);
            // Any length will do for a way to look, but the app takes it for one unit long.
            double length = Math.Sqrt(normal.Sum(n => n * n));
            if (length < 1e-6) throw new McpException("normal is the way the face looks, and cannot be [0, 0, 0].");
            message["point"] = Numbers(point);
            message["normal"] = Numbers(normal.Select(n => n / length));
        }
        else throw new McpException("Name a face, or give a point and a normal of three numbers each. faces(id) lists them.");
        if (add) message["add"] = true;
        return message;
    }

    [McpServerTool(Name = "faces", ReadOnly = true), Description(
        "What one object has on it, so no coordinate is worked out by hand: its flat faces, biggest first, its round faces " +
        "(pins, barrels, holes across something round) and its holes and pockets - where each is, its size, and the way it " +
        "looks. A face's point (its middle, unless one is given) and normal are what click and use_tool take; for a " +
        "hole, to edit it, its wall's.")]
    public Task<JsonNode?> Faces(string id,
        [Description("The most of each to list, 1 to 200.")] int most = 12) => Do(async () =>
    {
        await Ensure();
        Whole("most", most, 200);
        id = Full(id);
        var found = JsonSerializer.SerializeToNode(await session!.Surfaces(Guid.Parse(id), most), WebSession.Json) as JsonObject
                    ?? throw new McpException("It is not there any more. get_scene lists what is.");

        var answer = new JsonObject { ["id"] = Short(id) };
        foreach (var (key, value) in found)
        {
            if (key is "more" or "notAllLookedAt") continue;
            // Null for what does not go for this one, and there are many of them.
            if (value is JsonArray list)
                foreach (var one in list.OfType<JsonObject>())
                    foreach (string none in one.Where(p => p.Value is null).Select(p => p.Key).ToList()) one.Remove(none);
            answer[key] = value?.DeepClone();
        }
        var more = new JsonObject();
        foreach (var (key, count) in found["more"]!.AsObject())
            if ((int)count! > 0) more[key] = (int)count!;
        if (more.Count > 0) answer["not_listed"] = more;
        if ((bool)found["notAllLookedAt"]!) answer["note"] = "There is more cut into it than was looked at, as engraving or a texture has; not every small hole is listed.";
        return answer;
    });

    [McpServerTool(Name = "check", ReadOnly = true), Description(
        "Whether one object is closed and ready to print (watertight), its volume in cm3, surface area in mm2, " +
        "size and triangles. Worth asking after a boolean, a cut or a repair.")]
    public Task<JsonNode?> Check(string id) => Do(async () =>
    {
        await Ensure();
        id = Full(id);
        var answer = JsonSerializer.SerializeToNode(await session!.Check(Guid.Parse(id)), WebSession.Json) as JsonObject
                     ?? throw new McpException($"No object {id}.");
        answer["id"] = Short(id);
        return answer;
    });

    [McpServerTool(Name = "distance", ReadOnly = true), Description(
        "How two objects stand to each other, measured on their surfaces and not their boxes: the gap at the nearest in mm " +
        "and where it is, or how much they overlap. For a clearance, or to see that parts meet. Selects nothing.")]
    public Task<JsonNode?> Distance(string a, string b) => Do(async () =>
    {
        await Ensure();
        (a, b) = (Full(a), Full(b));
        if (a == b) throw new McpException("Those are the same object. Give two.");
        return JsonSerializer.SerializeToNode(await session!.Distance(Guid.Parse(a), Guid.Parse(b)), WebSession.Json)
               ?? throw new McpException("One of them is not there any more. get_scene lists what is.");
    });

    [McpServerTool(Name = "library", ReadOnly = true), Description(
        "Parts the Library makes to your numbers - gears, boxes, hinges, threads, windows, roofs... - by id, title " +
        "and what each is. Insert one with run(\"library\", id), then set it in its panel.")]
    public Task<JsonNode?> Library(string search = "") => Do(() =>
    {
        var words = search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = WebSession.Library
            .Where(g => words.All(w => $"{g.Title} {g.Category} {g.Summary}".Contains(w, StringComparison.InvariantCultureIgnoreCase)))
            .Select(g => (JsonNode?)new JsonObject { ["id"] = g.Id, ["title"] = g.Title, ["category"] = g.Category, ["about"] = g.Summary });
        return Task.FromResult<JsonNode?>(new JsonArray(found.ToArray()));
    });

    [McpServerTool(Name = "picture", ReadOnly = true), Description(
        "A drawing of the parts: front, top and right views and an isometric, with the overall dimensions. " +
        "The selection when asked, otherwise everything shown.")]
    public async Task<IEnumerable<ContentBlock>> Picture(bool selected_only = false)
    {
        await gate.WaitAsync();
        try
        {
            await Ensure();
            // The drawing takes everything when nothing is picked, as the app's own does. Asked for the
            // selection only, that showed parts which were not meant to be in it.
            if (selected_only && (await session!.ShownParts(client!.Id)).Count == 0) throw new McpException("Nothing shown is selected.");

            // Drawn for nobody in particular, nothing is selected, so everything shown is drawn.
            // Without hidden lines: on a textured part the far side's grain or tiles came through
            // as dashes over the near side, and a model took the texture to be on the wrong face.
            var drawn = await session!.Blueprint(selected_only ? client!.Id : "",
                new WebBlueprint(Parts: false, Title: "", Paper: 0, Landscape: true, ThirdAngle: false, Hidden: false, Dimensions: true,
                    Every: false, Isometric: true, Fill: true, HideSmall: false, HideOverlaps: false, ScaleFormat: "", Page: 0, Dpi: 72))
                ?? throw new McpException(selected_only ? "Nothing shown is selected." : "There is nothing on the plate to draw.");
            return [ImageContentBlock.FromBytes(drawn.Png, "image/png"), new TextContentBlock { Text = drawn.Summary + " " + Kept(drawn.Png, "drawing") }];
        }
        catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        finally { gate.Release(); }
    }

    [McpServerTool(Name = "view", ReadOnly = true), Description(
        "A rendered picture of the parts in their colors, from any direction - to see what a shape looks like, " +
        "where picture gives a dimensioned drawing. Orthographic, with no perspective: parallel edges stay parallel, and near and far " +
        "parts are to one scale, so sizes and alignment can be compared in it. Flat shading, so facets, steps, rings and holes show as they are. " +
        "azimuth 0 looks from the front, 90 from the right, 180 from the back; elevation 90 from straight above, " +
        "negative from below. The selection when asked, otherwise everything shown.")]
    public async Task<IEnumerable<ContentBlock>> View(
        [Description("Degrees round from the front toward the right. 38 is the app's own view.")] double azimuth = 38,
        [Description("Degrees up from level, -90 to 90.")] double elevation = 31,
        [Description("Pixels across and down, 256 to 1280.")] int size = 768,
        bool selected_only = false)
    {
        await gate.WaitAsync();
        try
        {
            await Ensure();
            var parts = await session!.ShownParts(selected_only ? client!.Id : null);
            if (parts.Count == 0) throw new McpException(selected_only ? "Nothing shown is selected." : "There is nothing on the plate to show.");

            double a = azimuth * Math.PI / 180, e = Math.Clamp(elevation, -89.5, 89.5) * Math.PI / 180;
            // From the model towards the camera: the front is -Y, the right +X, up +Z.
            var from = new System.Numerics.Vector3((float)(Math.Sin(a) * Math.Cos(e)), (float)(-Math.Cos(a) * Math.Cos(e)), (float)Math.Sin(e));
            int pixels = Math.Clamp(size, 256, 1280);
            var png = await Task.Run(() => FastCraft3D.Io.MeshThumbnail.Render(parts, pixels, from, new System.Numerics.Vector3(0.88f, 0.89f, 0.91f)))
                      ?? throw new McpException("The parts could not be drawn.");

            int triangles = parts.Sum(p => p.Mesh.TriangleCount);
            string text = $"{parts.Count} part(s), {triangles:N0} triangles, seen from azimuth {azimuth:0.#} and elevation {elevation:0.#} degrees, {pixels} pixels square. "
                          + "Faces that look away from the camera are not drawn, so a part turned inside out shows as missing. "
                          + Kept(png, "view");
            return [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = text }];
        }
        catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        finally { gate.Release(); }
    }

    [McpServerTool(Name = "photo", ReadOnly = true), Description(
        "A picture of the model to show the person: in perspective, on a pale floor, with soft light and shadows, like a product photograph. " +
        "Take one when the work is done, and give them its file. For your own checking use view, which has no perspective and hides nothing in shadow.")]
    public async Task<IEnumerable<ContentBlock>> Photo(
        [Description("Degrees round from the front toward the right.")] double azimuth = 32,
        [Description("Degrees up from level, -90 to 90. Low, 10 to 25, looks like standing before it.")] double elevation = 20,
        [Description("Pixels across, 320 to 1920.")] int width = 1280,
        [Description("Pixels down, 320 to 1920.")] int height = 960,
        bool selected_only = false)
    {
        await gate.WaitAsync();
        try
        {
            await Ensure();
            var parts = await session!.ShownParts(selected_only ? client!.Id : null);
            if (parts.Count == 0) throw new McpException(selected_only ? "Nothing shown is selected." : "There is nothing on the plate to show.");

            (int across, int down) = (Math.Clamp(width, 320, 1920), Math.Clamp(height, 320, 1920));
            var png = await Task.Run(() => FastCraft3D.View.StudioShot.Png(parts, across, down, (float)azimuth, (float)elevation))
                      ?? throw new McpException("The parts could not be drawn.");
            string text = $"{parts.Count} part(s) from azimuth {azimuth:0.#} and elevation {elevation:0.#} degrees, {across} x {down} pixels. " + Kept(png, "photo");
            return [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = text }];
        }
        catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Writes a picture into the projects folder and says where. The image in the answer reaches
    /// the model, but some clients do not show it to the person: Codex said "here is the picture"
    /// to someone who saw nothing, then spent minutes writing base64 out through PowerShell to
    /// give them a file. Now there is a file from the start.
    /// </summary>
    private string Kept(byte[] png, string kind)
    {
        try
        {
            string pictures = Path.Combine(folder, "pictures");
            Directory.CreateDirectory(pictures);
            string name = (string?)state?["project"] is { } project ? WebProjects.Clean(WebProjects.TitleOf(project)) ?? "scene" : "scene";
            string file = Path.Combine(pictures, $"{name} {kind} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            File.WriteAllBytes(file, png);
            return $"Saved as {file} - if the person cannot see the image, show them this file.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    [McpServerTool(Name = "save_file"), Description(
        "Writes the parts to a file: .stl, .3mf or .obj by the path's ending. A path that is not whole goes " +
        "among the projects. Everything shown, or only the selection. With one_file_per_plate, a file for each " +
        "build plate in use, its parts in the middle of the printer: after splitfit, say.")]
    public Task<JsonNode?> SaveFile(string path, bool selected_only = false, bool one_file_per_plate = false) => Do(async () =>
    {
        await Ensure();
        return await Write(path, selected_only, one_file_per_plate);
    });

    [McpServerTool(Name = "import_model"), Description(
        "Puts a model on the plate from an https address or a file on this computer: .glb, .obj, .stl, .3mf or .ply. " +
        "This is how a figure, an animal or anything organic gets in - make it with a text-to-3D service " +
        "(Meshy, Tripo, Rodin, Hunyuan3D, TRELLIS), import what it gives, then run printable on it to scale it, " +
        "close it and cut a flat base.")]
    public Task<JsonNode?> ImportModel([Description("An https:// address, or a whole path on this computer.")] string source) => Do(async () =>
    {
        await Ensure();
        if (state!["tool"] is not null) await PutDown();

        source = source.Trim();
        string folder = Path.Combine(Path.GetTempPath(), "3DFastCraft-mcp", Guid.NewGuid().ToString("N"));
        try
        {
            string path;
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            {
                if (uri.Scheme != "https") throw new McpException("Only https:// addresses are fetched.");
                Directory.CreateDirectory(folder);
                path = await Fetch(uri, folder);
            }
            else if (Path.IsPathFullyQualified(source) && File.Exists(source)) path = source;
            else throw new McpException($"{source} is neither an https:// address nor a file on this computer.");

            string kind = Path.GetExtension(path).ToLowerInvariant();
            if (kind is not (".glb" or ".gltf" or ".obj" or ".stl" or ".3mf" or ".ply"))
                throw new McpException("Only .glb, .gltf, .obj, .stl, .3mf and .ply models are imported.");

            var before = state!["objects"]!.AsArray().Select(o => (string?)o!["id"]).ToHashSet();
            var waiting = changed.Task;
            await session!.Import(client!.Id, path);
            await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(30)));
            await Task.Delay(Quiet);
            var came = state!["objects"]!.AsArray().Select(o => (string?)o!["id"]).Where(id => id is not null && !before.Contains(id))
                .Select(id => Guid.Parse(id!)).ToList();
            if (came.Count == 0) throw new McpException("Nothing came in. " + Said().ToJsonString());

            // Said straight away: a castle of 260 generated parts came in with 38 open ones, and the
            // model went on to its screenshot until the person saw the app's warning and asked.
            var answer = Summary(true);
            var open = await session!.NotClosed(came);
            if (open.Count > 0)
            {
                answer["not_closed"] = new JsonArray(open.Take(20).Select(o => (JsonNode?)new JsonObject { ["id"] = Short(o.Id.ToString()), ["name"] = o.Name }).ToArray());
                answer["next"] = $"{open.Count} of the {came.Count} part(s) that came in are not closed and will not print. "
                                 + "select them and run repair; what repair cannot close, run fuse on. Then check.";
            }
            return answer;
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    });

    /// <summary>The most a download may be: a dense generated figure is tens of megabytes, not hundreds.</summary>
    private const long LargestDownload = 300L * 1024 * 1024;

    private static readonly System.Net.Http.HttpClient web = new() { Timeout = TimeSpan.FromMinutes(3) };

    /// <summary>
    /// Downloads a model, named by its address's ending, or as a .glb when the address has none
    /// but the file starts as one - the services hand out signed links like .../download?id=...
    /// </summary>
    private static async Task<string> Fetch(Uri uri, string folder)
    {
        using var response = await web.GetAsync(uri, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode) throw new McpException($"The address answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        if (response.Content.Headers.ContentLength > LargestDownload) throw new McpException("The file is over 300 MB.");

        string name = Path.GetFileName(uri.AbsolutePath);
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        if (name.Length == 0) name = "model";
        string path = Path.Combine(folder, name);

        await using (var from = await response.Content.ReadAsStreamAsync())
        await using (var to = File.Create(path))
        {
            var block = new byte[81920];
            long total = 0;
            int read;
            while ((read = await from.ReadAsync(block)) > 0)
            {
                total += read;
                if (total > LargestDownload) throw new McpException("The file is over 300 MB.");
                await to.WriteAsync(block.AsMemory(0, read));
            }
        }

        if (Path.GetExtension(name).ToLowerInvariant() is ".glb" or ".gltf" or ".obj" or ".stl" or ".3mf" or ".ply") return path;

        var start = new byte[4];
        await using (var file = File.OpenRead(path)) _ = await file.ReadAsync(start);
        if (!FastCraft3D.Io.GltfReader.LooksLikeGlb(start))
            throw new McpException("The address does not end in .glb, .obj, .stl, .3mf or .ply, and the file is not a .glb.");
        string glb = path + ".glb";
        File.Move(path, glb);
        return glb;
    }

    [McpServerTool(Name = "part_settings", ReadOnly = true), Description(
        "What a Library part is made to: each setting's label, kind, default, unit, range and choices. Read it before make.")]
    public Task<JsonNode?> PartSettings([Description("The part's id, from library().")] string part) => Do(async () =>
    {
        await Ensure();
        var tool = await OpenPart(part);
        var settings = new JsonArray();
        foreach (var f in tool["fields"]!.AsArray().OfType<JsonObject>().Where(IsSetting))
        {
            var one = new JsonObject { ["label"] = (string?)f["label"], ["kind"] = (string?)f["kind"], ["value"] = Shown(f) };
            if (f["choices"] is JsonArray choices) one["choices"] = new JsonArray(choices.Select(c => (JsonNode?)(string?)c!["label"]).ToArray());
            foreach (var key in new[] { "unit", "min", "max" })
                if (!IsEmpty(f[key])) one[key] = f[key]!.DeepClone();
            if (Tip((string?)f["tip"]) is { Length: > 0 } tip) one["tip"] = tip;
            settings.Add(one);
        }
        if (part == OfAPicture)
            settings.Insert(0, new JsonObject
            {
                ["label"] = ItsPicture, ["kind"] = "file",
                ["tip"] = "The whole path of a picture on this computer. Several with | between them make a lamp with one on each side. It has to be given."
            });
        var answer = new JsonObject
        {
            ["part"] = part,
            ["title"] = tool["title"]?.DeepClone(),
            ["about"] = WebSession.Library.FirstOrDefault(g => g.Id == part)?.Summary,
            ["settings"] = settings,
        };
        if (Caution(part) is { } caution) answer["caution"] = caution;
        if (Later(part, settings.Select(s => (string)s!["label"]!)) is { Count: > 0 } later) answer["appear_later"] = later;
        await PutDown();
        return answer;
    });

    /// <summary>What the part must not be used for, to be passed on to whoever asked for it.</summary>
    private static string? Caution(string part) =>
        FastCraft3D.Generators.GeneratorRegistry.Find(part)?.Caution is { } caution ? $"Tell the person: {caution}" : null;

    /// <summary>
    /// The settings a part has that its panel does not show as it opens, each with what it takes and
    /// what brings it out. Unlisted, a model that wanted an opening on the left could only guess that
    /// there was a side to set.
    /// </summary>
    private static JsonObject Later(string part, IEnumerable<string> shown)
    {
        var there = shown.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var later = new JsonObject();
        if (FastCraft3D.Generators.GeneratorRegistry.Find(part) is not { } made) return later;

        foreach (var p in made.Parameters.Where(p => !there.Contains(p.Label)))
        {
            string takes = p.Kind switch
            {
                FastCraft3D.Generators.ParameterKind.Choice => string.Join(", ", p.Choices.Select(c => c.Label)),
                FastCraft3D.Generators.ParameterKind.Toggle => "true or false",
                _ => $"{p.Min:0.##} to {p.Max:0.##}{(p.Unit is null ? "" : $" {p.Unit}")}"
            };
            string with = made.Parameters.FirstOrDefault(o => o.Name == p.ShownWhen) is not { } other ? ""
                : other.Kind == FastCraft3D.Generators.ParameterKind.Choice && p.ShownFor.Count < other.Choices.Count - 1
                    ? $"; with {other.Label} {string.Join(" or ", other.Choices.Where(c => p.ShownFor.Contains(c.Value)).Select(c => c.Label))}"
                    : $"; with {other.Label}";
            later[p.Label] = takes + with + (Tip(p.Hint) is { Length: > 0 } hint ? $". {hint}" : "");
        }
        return later;
    }

    /// <summary>Every setting of a part by its label, whether its panel showed it as it opened or not.</summary>
    private static HashSet<string> SettingsOf(string part, JsonObject tool)
    {
        var shown = tool["fields"]!.AsArray().OfType<JsonObject>().Where(IsSetting).Select(f => (string)f["label"]!).ToList();
        return new HashSet<string>(shown.Concat(Later(part, shown).Select(l => l.Key)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Why a setting was not taken: it is not one of the part's, or the others as they are leave it out.</summary>
    private static string Absent(string part, string label, JsonObject tool)
    {
        var shown = tool["fields"]!.AsArray().OfType<JsonObject>().Where(IsSetting).Select(f => (string)f["label"]!).ToList();
        var later = Later(part, shown);
        return later.FirstOrDefault(l => string.Equals(l.Key, label.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: { } known, Value: { } takes }
            ? $"{part} has \"{known}\" only with other settings than these: {takes}"
            : $"{part} has no setting \"{label}\". It takes: {string.Join(", ", shown.Concat(later.Select(l => l.Key)))}.";
    }

    [McpServerTool(Name = "make"), Description(
        "Makes a Library part to your settings in one call and puts it on the plate: settings by their labels as part_settings " +
        "lists them - appear_later too, with what brings them out, in any order - choices by name, ticks true or false; what is left out is at its default, whatever was made before. Says how big it came out and " +
        "whether it is closed, and saves it when given a file (.stl, .3mf or .obj).")]
    public Task<JsonNode?> Make(
        [Description("The part's id, from library().")] string part,
        [Description("{label: value}, e.g. {\"Width\": \"60\", \"Lid\": \"true\"}.")] Dictionary<string, string>? settings = null,
        [Description("Where to save it; a path that is not whole goes among the projects. Empty: not saved.")] string file = "") => Do(async () =>
    {
        await Ensure();
        var left = (settings ?? []).ToList();
        string[]? pictures = null;
        if (part == OfAPicture)
        {
            pictures = Pictures(left.FirstOrDefault(s => s.Key.Trim().Equals(ItsPicture, StringComparison.OrdinalIgnoreCase)).Value ?? "");
            left.RemoveAll(s => s.Key.Trim().Equals(ItsPicture, StringComparison.OrdinalIgnoreCase));
        }
        var tool = await OpenPart(part, pictures);
        var instead = new JsonObject();
        HashSet<string>? opened = null;
        JsonObject? There(string label) => (state!["tool"] as JsonObject)?["fields"]?.AsArray().OfType<JsonObject>().Where(IsSetting)
            .FirstOrDefault(f => string.Equals((string?)f["label"], label.Trim(), StringComparison.OrdinalIgnoreCase));
        while (left.Count > 0)
        {
            // Some are there only once another is set - an opening's side, when it is one - so what is not
            // there yet is come back to, and the order they are given in need not be known.
            int next = left.FindIndex(s => There(s.Key) is not null);

            // One the part does have may only not be there for the moment, while the panel lays itself out
            // again: on a busy computer it was refused, with its own name among those the part takes.
            for (var since = System.Diagnostics.Stopwatch.StartNew(); next < 0 && since.Elapsed < TimeSpan.FromSeconds(1.5) && (opened ??= SettingsOf(part, tool)).Overlaps(left.Select(s => s.Key.Trim()));)
            {
                await Task.Delay(100);
                next = left.FindIndex(s => There(s.Key) is not null);
            }
            if (next < 0)
            {
                string why = Absent(part, left[0].Key, tool);
                await PutDown();
                throw new McpException(why);
            }
            var (label, wanted) = left[next];
            left.RemoveAt(next);
            var field = There(label)!;
            string value;
            try { value = Given(field, wanted); }
            catch (McpException) { await PutDown(); throw; }
            await Ask("field", new JsonObject { ["id"] = (string?)field["id"], ["value"] = value });
            if (Instead((string)field["id"]!, value) is { } stands) instead[Called(field)] = $"given {value}, stands at {stands}";
        }

        JsonObject? InsertButton() => (state!["tool"] as JsonObject)?["fields"]?.AsArray().OfType<JsonObject>()
            .FirstOrDefault(f => (string?)f["kind"] == "button" && (string?)f["label"] == (part == OfAPicture ? "Add" : "Insert"));
        static bool Greyed(JsonObject button) => button["enabled"] is JsonValue on && !(bool)on;

        // The panel rebuilds the part after each setting and greys Insert out until it is done. A
        // shingled roof takes a second or so, longer than the quiet a request waits for, and was
        // refused as a part that could not be made, with no reason given because there was none.
        //
        // Only while the panel says it is at work. A part that cannot be made leaves the button grey for
        // good, and waited for until the end it kept the model for two minutes, or lost it: a client gives
        // up on a call sooner than that. Looked at twice, for the panel may be between two things.
        string Told() => Plain(Fields(state!["tool"]).Where(f => (string?)f["kind"] == "note" && f["value"] is null)
            .Select(f => (string?)f["label"]).LastOrDefault(l => l?.Contains(' ') == true || l?.StartsWith("Working", StringComparison.Ordinal) == true)) ?? "";
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (int idle = 0; idle < 2 && InsertButton() is { } busy && Greyed(busy) && waited.Elapsed < Longest;)
        {
            await Task.Delay(200);
            idle = Told().StartsWith("Working", StringComparison.Ordinal) ? 0 : idle + 1;
        }

        var insert = InsertButton() ?? throw new McpException("The part's panel has no Insert button.");
        if (Greyed(insert))
        {
            string why = Told();
            await PutDown();
            throw new McpException($"The part cannot be made like that, and nothing was made. {why}".Trim());
        }
        bool finished = await Ask("field", new JsonObject { ["id"] = (string?)insert["id"], ["value"] = "" });
        if (state!["tool"] is not null)
        {
            await PutDown();
            throw new McpException("The part was not made: " + (Said().ToJsonString()));
        }

        var made = state!["picks"]!.AsArray().Select(p => (string)p!).ToList();
        var answer = Said();
        answer["made"] = Shorts(made);
        if (Caution(part) is { } caution) answer["caution"] = caution;
        if (instead.Count > 0) answer["not_as_given"] = instead;
        var objects = state["objects"]!.AsArray().OfType<JsonObject>().Where(o => made.Contains((string)o["id"]!)).ToList();
        if (objects.Count > 0)
        {
            var low = Enumerable.Range(0, 3).Select(i => objects.Min(o => Box(o).Low[i])).ToArray();
            var high = Enumerable.Range(0, 3).Select(i => objects.Max(o => Box(o).High[i])).ToArray();
            answer["size"] = Numbers(low.Zip(high, (a, b) => b - a));
            answer["min"] = Numbers(low);
            answer["max"] = Numbers(high);
        }
        bool closed = true;
        double volume = 0;
        foreach (var id in made)
            if (JsonSerializer.SerializeToNode(await session!.Check(Guid.Parse(id)), WebSession.Json) is { } check)
            {
                closed &= (bool)check["watertight"]!;
                volume += (double)check["volumeCm3"]!;
            }
        answer["watertight"] = closed;
        answer["volumeCm3"] = Math.Round(volume, 3);
        if (answer["min"] is JsonArray min && answer["max"] is JsonArray max && state["plate"] is JsonArray plate
            && (Math.Max(-(double)min[0]!, (double)max[0]!) > (double)plate[0]! / 2 + 0.01
                || Math.Max(-(double)min[1]!, (double)max[1]!) > (double)plate[1]! / 2 + 0.01))
            answer["note"] = state["objects"]!.AsArray().Count > made.Count
                ? "There was no room beside what is on the plate, so it stands off the plate's edge. "
                  + "Move it where it belongs with set_object."
                // Said of an empty plate, "no room beside what is on it" sent a model looking for
                // parts that were not there.
                : $"It is bigger than the {(double)plate[0]!:0.#} x {(double)plate[1]!:0.#} mm plate even on its own. "
                  + "Make it smaller, or print the parts in more than one go.";
        if (!finished) answer["running"] = StillRunning;
        if (file.Trim().Length > 0)
            foreach (var (key, value) in await Write(file.Trim(), selectedOnly: true)) answer[key] = value?.DeepClone();
        return answer;
    });

    [McpServerTool(Name = "save_project"), Description(
        "Saves the scene among the projects now; it saves itself anyway as you work, under a name made up for it. " +
        "Given a name, it is Save As: the scene goes on under the new name and the project it was stays as it was.")]
    public Task<JsonNode?> SaveProject(string name = "") => Do(async () =>
    {
        await Ensure();
        await Ask("save", null);

        // As Save As, not a rename. Renamed, the project it had been went with it: a model that saved
        // its parts as "cottage-parts", joined them and saved "stone-cottage" found the parts gone.
        if (name.Trim().Length > 0 && (string?)state!["project"] is { } was && was != name.Trim() && projects.Has(was))
        {
            var kept = await File.ReadAllBytesAsync(projects.FileFor(was));
            await Ask("project", new JsonObject { ["name"] = name.Trim() });
            await Ask("save", null);
            if (!projects.Has(was)) await File.WriteAllBytesAsync(projects.FileFor(was), kept);
        }
        var answer = Summary(true, changes: false);
        answer["project"] = state!["project"]?.DeepClone();
        return answer;
    });

    // --- The scene underneath ----------------------------------------------------------------

    private const string StillRunning = "It is still running: look again with get_scene in a while.";

    /// <summary>One call at a time: the client may send several at once, and each waits on the scene settling.</summary>
    private async Task<JsonNode?> Do(Func<Task<JsonNode?>> work)
    {
        // A batch's own steps, which it holds the gate for.
        if (inBatch.Value)
        {
            try { return await work(); }
            catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        }

        await gate.WaitAsync();
        try { return await work(); }
        catch (Exception ex) when (ex is not McpException) { throw Fault(ex); }
        finally { gate.Release(); }
    }

    /// <summary>The client is told only that a call failed, unless the failure is an McpException; the model needs the reason to do anything else.</summary>
    private static McpException Fault(Exception ex) => new($"Something went wrong: {ex.GetBaseException().Message}", ex);

    private async Task Ensure()
    {
        if (session is null)
        {
            if (window is not null) await Attach(window);
            else await Open("");
        }
        Mark();
    }

    private async Task Open(string name)
    {
        if (window is not null) throw new McpException(WindowOnly);

        // Opened first and only then left: a name mistyped closed the scene that was open and left an
        // empty one. Not when it is this very project, which has to be saved before it is read again.
        bool again = name.Length == 0 || session is { } open && name.Equals(open.Project, StringComparison.OrdinalIgnoreCase);
        if (again) await Leave();
        WebSession made;
        try { made = await WebSession.New(projects, name.Length > 0 ? name : null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        {
            throw new McpException($"The project \"{name}\" could not be opened: {ex.Message} list_projects shows what there is."
                + (again ? "" : " The scene that was open still is."));
        }

        if (!again) await Leave();
        await Attach(made);
    }

    private async Task Attach(WebSession made)
    {
        var me = new WebClient();
        state = null;
        unfinished = false;
        sent = 0;
        session = made;
        client = me;
        _ = Listen(me);
        await made.Join(me, []);
        for (int i = 0; i < 100 && state is null; i++) await Task.Delay(50);
        if (state is null) throw new McpException("The scene did not answer.");
    }

    private async Task Leave()
    {
        if (session is null) return;
        var (was, me) = (session, client!);
        session = null;
        client = null;
        await was.Leave(me);
        me.Finish();
        // The window's scene is the person's own: only left, never closed.
        if (!ReferenceEquals(was, window)) await was.Close();
    }

    private async Task Listen(WebClient me)
    {
        await foreach (var bytes in me.Heard.ReadAllAsync())
        {
            if (JsonNode.Parse(bytes) is not JsonObject message) continue;
            switch ((string?)message["t"])
            {
                case "state":
                    state = message;
                    Interlocked.Exchange(ref changed, Fresh()).TrySetResult();
                    break;
                case "notice":
                    lock (notices) notices.Add((string?)message["text"] ?? "");
                    break;
                case "files":
                    lock (notices) notices.Add("The tool wants a file to work from, which cannot be given here.");
                    break;
            }
        }
    }

    /// <summary>
    /// Commands that are over once they have been done: no panel, nothing worked out off the scene's
    /// thread. The state that says they were dealt with is already the whole result, and waiting
    /// for quiet after each was most of the time a long job took.
    /// </summary>
    private static readonly HashSet<string> AtOnce =
        ["insert", "duplicate", "delete", "mirror", "settle", "align", "colour", "plate", "filament", "selectall", "deselect", "invert"];

    /// <summary>
    /// Sends a request and waits until it has been dealt with and, unless it is over at once, the scene
    /// has stayed still for a moment. False when it is still running after <see cref="Longest"/>.
    /// </summary>
    private async Task<bool> Ask(string command, JsonObject? more)
    {
        var message = more ?? [];
        message["c"] = command;
        message["n"] = ++sent;
        int number = sent;
        bool atOnce = command is "select" or "set" or "shapes" or "name" || command == "run" && AtOnce.Contains((string?)message["cmd"] ?? "");
        await session!.Handle(client!, JsonSerializer.SerializeToElement(message));

        var until = DateTime.UtcNow + Longest;
        while (DateTime.UtcNow < until)
        {
            var waiting = changed.Task;
            if (atOnce && Settled(number)) return true;
            if (await Task.WhenAny(waiting, Task.Delay(Quiet)) == waiting) continue;
            if (Settled(number)) return true;
        }
        unfinished = true;
        return false;
    }

    private bool Settled(int number) => state is { } s && (int)s["done"]! >= number && s["busy"] is null;

    private async Task<JsonObject> Write(string path, bool selectedOnly, bool byPlate = false)
    {
        string kind = Path.GetExtension(path).ToLowerInvariant();
        if (kind is not (".stl" or ".3mf" or ".obj")) throw new McpException("The path has to end in .stl, .3mf or .obj.");
        string? who = selectedOnly ? client!.Id : null;
        var (plates, notes, runTogether, clash) = await session!.AboutExport(who, oneShell: kind == ".stl", byPlate);
        string target = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(folder, path));
        JsonObject answer;

        if (byPlate && plates.Count > 1)
        {
            var files = new JsonArray();
            foreach (int plate in plates)
            {
                string one = FastCraft3D.Io.ExportComposer.PlateFile(target, plate);
                files.Add(new JsonObject { ["plate"] = plate, ["written"] = one, ["bytes"] = await Put(one, plate) });
            }
            answer = new JsonObject { ["files"] = files };
        }
        else
        {
            answer = new JsonObject { ["written"] = target, ["bytes"] = await Put(target, null) };
        }
        if (notes.Count > 0) answer["notes"] = new JsonArray(notes.Select(n => (JsonNode?)n).ToArray());

        // Beside make's "watertight", which is of the parts: read alone, that was taken for the file.
        if (runTogether) answer["file_watertight"] = false;

        // As well as in the notes, which a client that goes on by itself does not read.
        if (clash) answer["plates_overlap"] = true;
        return answer;

        async Task<int> Put(string file, int? plate)
        {
            var bytes = await session!.Export(kind, who, plate) ?? throw new McpException("There is nothing to save.");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes);
            return bytes.Length;
        }
    }

    private static void KnownPart(string part)
    {
        if (WebSession.Library.Any(g => g.Id == part)) return;
        var like = WebSession.Library.Where(g => part.Split('.', ' ').Any(w => w.Length > 2 &&
            $"{g.Id} {g.Title}".Contains(w, StringComparison.OrdinalIgnoreCase))).Select(g => g.Id).Take(8).ToList();
        throw new McpException($"There is no part \"{part}\"." + (like.Count > 0 ? " Perhaps: " + string.Join(", ", like) + "." : " library() lists them."));
    }

    /// <summary>The one Library part made from a picture rather than from numbers, and the setting it is given by.</summary>
    private const string OfAPicture = "lithophane.picture", ItsPicture = "Picture";

    /// <summary>The pictures a "Picture" setting names, each looked at before the panel is opened on it.</summary>
    private static string[] Pictures(string given)
    {
        var files = given.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (files.Length == 0) throw new McpException($"{OfAPicture} is made from a picture: give \"{ItsPicture}\" the whole path of one on this computer.");
        foreach (var file in files)
        {
            if (!Path.IsPathFullyQualified(file) || !File.Exists(file)) throw new McpException($"There is no picture at {file}. It takes a whole path on this computer.");
            if (!FastCraft3D.Io.PictureReader.Reads(file)) throw new McpException($"{Path.GetFileName(file)} is not a picture this reads: {string.Join(", ", FastCraft3D.Io.PictureReader.Extensions)}.");
        }
        return files;
    }

    /// <summary>A grey square to open the lithophane's panel on, only to read its settings: it does not open without a picture.</summary>
    private static string Blank()
    {
        string file = Path.Combine(Path.GetTempPath(), "3DFastCraft-mcp", "blank.bmp");
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var encoder = new System.Windows.Media.Imaging.BmpBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
                8, 8, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, Enumerable.Repeat((byte)128, 64).ToArray(), 8)));
            using var stream = File.Create(file);
            encoder.Save(stream);
        }
        return file;
    }

    /// <summary>A Library part's panel, open: whatever tool was open is put down first.</summary>
    /// <param name="pictures">For the part made from a picture, which ones.</param>
    private async Task<JsonObject> OpenPart(string part, IReadOnlyList<string>? pictures = null)
    {
        KnownPart(part);
        if (state!["tool"] is not null) await PutDown();
        if (part == OfAPicture)
            foreach (var file in pictures ?? [Blank()]) await session!.Offer(file);
        await Ask("run", new JsonObject { ["cmd"] = "library", ["arg"] = part, ["fresh"] = true });
        // The panel opens once the part's first preview is made, which can take a moment.
        for (int i = 0; i < 100 && state!["tool"] is null; i++) await Task.Delay(100);
        return state!["tool"] as JsonObject ?? throw new McpException($"The {part} panel did not open. " + Said().ToJsonString());
    }

    /// <summary>A setting a model may give, not a note, a button or one kept out of sight.</summary>
    private static bool IsSetting(JsonObject f) => (string?)f["kind"] is not ("note" or "button" or "hidden") && (string?)f["label"] is { Length: > 0 };

    /// <summary>A field's value as a person would read it: a choice by its name.</summary>
    private static JsonNode? Shown(JsonObject f) =>
        f["choices"] is not JsonArray choices ? f["value"]?.DeepClone()
        : choices.FirstOrDefault(c => (string?)c!["id"] == f["value"]?.ToString()) is { } chosen ? (string?)chosen["label"]
        // A preset none of whose sizes are in use stands at -1, which reads as a number to be kept.
        : "(none)";

    /// <summary>A tip without the panel's "Double-click to go back to..." - there is no double-click here.</summary>
    private static string? Tip(string? tip) =>
        tip is null ? null
        : string.Join(Environment.NewLine, tip.Split(["\r\n", "\n"], StringSplitOptions.None)
            .Where(line => !line.TrimStart().StartsWith("Double-click", StringComparison.Ordinal))).Trim();

    /// <summary>The panel's own words, put for a model: it has no Ctrl key, it has click(add=true).</summary>
    private static string? Plain(string? text) =>
        text?.Replace("Ctrl+click", "click(add=true)").Replace("Ctrl+Click", "click(add=true)");

    /// <summary>
    /// Puts down a tool this opened for itself, to read a part's settings or after a refusal. The
    /// app says "Canceled - nothing was changed", and that went on standing in every answer after
    /// it, read as though the model's own next step had been thrown away.
    /// </summary>
    private async Task PutDown()
    {
        await Ask("run", new JsonObject { ["cmd"] = "cancel" });
        toldStatus = (string?)state?["status"];
        toldNotice = (string?)state?["notice"];
        lock (notices) notices.Clear();
    }

    private static (double[] Low, double[] High) Box(JsonObject o)
    {
        var b = o["box"]!.AsArray().Select(v => Math.Round((double)v!, 3)).ToArray();
        return (b[..3], b[3..]);
    }

    private static JsonArray Numbers(IEnumerable<double> values) =>
        new(values.Select(v => (JsonNode?)Math.Round(v, 3)).ToArray());

    /// <summary>What the app has said since it was last asked: what the status bar and its notices would show.</summary>
    private JsonObject Said()
    {
        // Only when they have changed since they were last told: the status bar keeps its last
        // words until something else is said, so "Inserted Cube" came back from every set_object
        // after it, as though each had inserted a cube.
        var s = state!;
        var answer = new JsonObject();
        if ((string?)s["status"] is { Length: > 0 } status && status != toldStatus) answer["status"] = Plain(status);
        toldStatus = (string?)s["status"];
        if ((string?)s["notice"] is { Length: > 0 } notice && notice != toldNotice) answer["notice"] = Plain(notice);
        toldNotice = (string?)s["notice"];
        lock (notices)
        {
            if (notices.Count > 0) answer["notices"] = new JsonArray(notices.Select(n => (JsonNode?)n).ToArray());
            notices.Clear();
        }
        if (s["held"] is { } held) answer["held"] = held.DeepClone();
        return answer;
    }

    /// <param name="changes">Whether the call could have altered the scene, and is to say what it did.</param>
    private JsonObject Summary(bool finished, bool changes = true)
    {
        var s = state!;
        var answer = Said();
        if (changes) Changes(answer, orNothing: finished);
        answer["objects"] = s["objects"]!.AsArray().Count;
        answer["selected"] = Shorts(s["picks"]!.AsArray().Select(p => (string)p!));
        answer["tool"] = s["tool"] is JsonObject t
            ? new JsonObject { ["title"] = t["title"]?.DeepClone(), ["summary"] = t["summary"]?.DeepClone(), ["ready"] = t["ready"]?.DeepClone() }
            : null;
        answer["undo"] = s["undo"]?.DeepClone();
        if (!finished) answer["running"] = StillRunning;
        return answer;
    }

    /// <summary>A setting as a model is told of it: what is empty left out, and no list longer than it is any use.</summary>
    private static JsonObject Described(JsonObject f)
    {
        var kept = new JsonObject();
        foreach (var (key, value) in f)
            if (key is "value" or "enabled" || !IsEmpty(value)) kept[key] = value?.DeepClone();
        if (kept["tip"] is not null)
        {
            if (Tip((string?)kept["tip"]) is { Length: > 0 } tip) kept["tip"] = tip;
            else kept.Remove("tip");
        }
        if (kept["label"] is not null) kept["label"] = Plain((string?)kept["label"]);

        // Every font on the machine is hundreds of names, read again on every get_tool. A few
        // say what kind of thing goes there; set_field takes any of them by name.
        if (kept["choices"] is JsonArray { Count: > 40 } many)
        {
            kept["choices"] = new JsonArray(many.Take(12).Select(c => c?.DeepClone()).ToArray());
            kept["more"] = $"{many.Count - 12} more; set_field takes any of them by name.";
        }
        return kept;
    }

    private JsonObject Tool()
    {
        if (state!["tool"] is not JsonObject tool)
        {
            var none = Said();
            none["tool"] = null;
            return none;
        }
        var fields = new JsonArray();
        foreach (var f in tool["fields"]!.AsArray().OfType<JsonObject>())
        {
            if ((string?)f["kind"] == "hidden") continue;
            fields.Add(Described(f));
        }
        var answer = new JsonObject
        {
            ["title"] = tool["title"]?.DeepClone(),
            ["summary"] = Plain((string?)tool["summary"]),
            ["apply"] = tool["apply"]?.DeepClone(),
            ["ready"] = tool["ready"]?.DeepClone(),
            ["picks"] = tool["picks"]?.DeepClone(),
            ["fields"] = fields,
        };
        foreach (var (key, value) in Said()) answer[key] = value?.DeepClone();
        return answer;
    }

    private static bool IsEmpty(JsonNode? value) => value is null || value.GetValueKind() switch
    {
        JsonValueKind.False => true,
        JsonValueKind.String => ((string?)value)!.Length == 0,
        JsonValueKind.Number => (double)value == 0,
        _ => false,
    };

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try { await Leave(); }
        finally { gate.Release(); }
    }
}
