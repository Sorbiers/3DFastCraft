using System.Globalization;
using System.Text.Json.Nodes;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Sketches;
using FastCraft3D.Model;
using FastCraft3D.Web;
using ModelContextProtocol;

namespace FastCraft3D.Mcp;

/// <summary>
/// What the tools take and what they answer with: short ids, arguments refused with what is
/// allowed, and what each call did to the scene.
/// </summary>
internal sealed partial class McpTools
{
    // --- Ids ---------------------------------------------------------------------------------

    private readonly Dictionary<string, string> shorts = [];
    private readonly Dictionary<string, string> fulls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// An object's id as a model is given it: an o, and the start of the real one. Thirty-six characters came
    /// back for every object in every answer, and small models copied them wrong.
    ///
    /// The start of it rather than a number counted up here, so that it still means the same object
    /// to the next connection. Once given it stays, whatever is added later. The o is there because
    /// "4021" and "12e5" are numbers to a careless client, and come back as 4021 and 1200000.
    /// </summary>
    private string Short(string full)
    {
        if (shorts.TryGetValue(full, out var known)) return known;

        string bare = "o" + full.Replace("-", "");
        int length = 5;
        while (length < bare.Length && fulls.ContainsKey(bare[..length])) length++;

        fulls[bare[..length]] = full;
        return shorts[full] = bare[..length];
    }

    private JsonArray Shorts(IEnumerable<string> ids) => new(ids.Select(id => (JsonNode?)Short(id)).ToArray());

    /// <summary>An object of the scene's by the id a model gave, short or whole, or the model is told what there is.</summary>
    private JsonObject Object(string id)
    {
        id = id.Trim();
        var all = state!["objects"]!.AsArray().OfType<JsonObject>().ToList();
        string wanted = fulls.TryGetValue(id, out var full) ? full : id;
        if (all.FirstOrDefault(o => string.Equals((string?)o["id"], wanted, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;

        string bare = id.Replace("-", "").TrimStart('o', 'O');
        var like = bare.Length < 4 || full is not null ? []
            : all.Where(o => ((string)o["id"]!).Replace("-", "").StartsWith(bare, StringComparison.OrdinalIgnoreCase)).ToList();
        if (like.Count == 1) return like[0];

        throw new McpException($"There is no object \"{id}\". " + (all.Count == 0 ? "The scene is empty."
            : all.Count <= 12 ? "There is: " + string.Join(", ", all.Select(o => $"{Short((string)o["id"]!)} ({(string?)o["name"]})")) + "."
            : "get_scene lists them."));
    }

    private string Full(string id) => (string)Object(id)["id"]!;

    // --- What a call did ---------------------------------------------------------------------

    private Dictionary<string, JsonObject> before = [];

    /// <summary>The last call gave up waiting, so what it does is still to be told of.</summary>
    private bool unfinished;

    private Dictionary<string, JsonObject> Objects()
    {
        if (state is not { } s || s["objects"] is not JsonArray all) return [];

        // Each with every assembly it is in, outward. Its own alone stays the same when that is put
        // into another, and "Added Assembly to Assembly 2" came back together with nothing_changed.
        var assemblies = s["assemblies"]?.AsArray().OfType<JsonObject>().ToDictionary(a => (string)a["id"]!) ?? [];
        string? Chain(JsonObject o)
        {
            var links = new List<string>();
            for (string? at = (string?)o["assembly"]; at is not null && assemblies.TryGetValue(at, out var a) && links.Count <= assemblies.Count; at = (string?)a["within"])
                links.Add($"{at} {(string?)a["name"]}");
            return links.Count > 0 ? string.Join(" / ", links) : null;
        }

        var found = all.OfType<JsonObject>().ToDictionary(o => (string)o["id"]!);
        foreach (var o in found.Values) o["assemblies"] ??= Chain(o);
        return found;
    }

    /// <summary>Remembers the scene as a call finds it. Not after one still running, whose work would be missed.</summary>
    private void Mark()
    {
        if (!unfinished) before = Objects();
        unfinished = false;
    }

    private static readonly (string Key, string Said)[] Watched =
    [
        ("mesh", "shape"), ("p", "position"), ("r", "rotation"), ("s", "size"), ("name", "name"), ("colour", "colour"),
        ("hidden", "hidden"), ("locked", "locked"), ("plate", "plate"), ("filament", "filament"), ("assemblies", "assembly"), ("pivot", "pivot"),
    ];

    /// <summary>
    /// Which objects the call made, altered and took away, by id. A cut gives a new object with a new
    /// id, and a model that went on using the old one was told only that there was no such object.
    /// </summary>
    /// <param name="orNothing">Whether to say so when it did nothing: a call that failed quietly read as a success.</param>
    private void Changes(JsonObject answer, bool orNothing)
    {
        const int most = 50;
        var now = Objects();

        void Tell(string what, List<(string Id, string Said)> list)
        {
            if (list.Count == 0) return;
            var map = new JsonObject();
            foreach (var (id, said) in list.Take(most)) map[Short(id)] = said;
            if (list.Count > most) map["more"] = $"{list.Count - most} more; get_scene lists them.";
            answer[what] = map;
        }

        var created = now.Where(o => !before.ContainsKey(o.Key)).Select(o => (o.Key, (string?)o.Value["name"] ?? "")).ToList();
        var deleted = before.Where(o => !now.ContainsKey(o.Key)).Select(o => (o.Key, (string?)o.Value["name"] ?? "")).ToList();
        var changed = now.Where(o => before.ContainsKey(o.Key))
            .Select(o => (o.Key, string.Join(", ", Watched.Where(w => !JsonNode.DeepEquals(o.Value[w.Key], before[o.Key][w.Key])).Select(w => w.Said))))
            .Where(o => o.Item2.Length > 0).ToList();

        Tell("created", created);
        Tell("changed", changed);
        Tell("deleted", deleted);
        if (orNothing && created.Count + changed.Count + deleted.Count == 0) answer["nothing_changed"] = true;
    }

    // --- Arguments ---------------------------------------------------------------------------

    /// <summary>
    /// A command's argument as the app takes it, or a refusal saying what it does take. The app
    /// passes over what it does not know without a word - its buttons cannot get it wrong - and is
    /// particular about capitals, so "cube" inserted nothing and nothing said so.
    /// </summary>
    private static string Argument(string command, string given)
    {
        given = given.Trim();
        switch (command)
        {
            case "insert": return ReadyShapes.Find(given)?.ToString() ?? One(command, given, [.. Enum.GetNames<PrimitiveKind>(), .. Enum.GetNames<ReadyShape>()]);
            case "boolean": return One(command, given, Enum.GetNames<BooleanOp>());
            case "mirror": return One(command, given, Enum.GetNames<Axis>());
            case "duplicate": return given.Length == 0 ? "" : One(command, given, ["InPlace"], optional: true);
            case "dropdown": return given.Length == 0 ? "" : One(command, given, ["Overlap"], optional: true);
            case "sketch": return given.Length == 0 ? "" : One(command, given, Enum.GetNames<SketchTool>(), optional: true);
            case "library": KnownPart(given); return given;
            case "colour": Colour(given); return given;
            case "plate": return $"{Whole("plate", int.TryParse(given, out int plate) ? plate : null, SceneObject.MostPlates)}";
            case "filament": return $"{Whole("filament", int.TryParse(given, out int filament) ? filament : null, SceneObject.MostFilaments)}";
            case "align":
                var parts = given.Split(':', StringSplitOptions.TrimEntries);
                string[] axes = Enum.GetNames<Axis>(), modes = Enum.GetNames<AlignMode>();
                string? axis = axes.FirstOrDefault(a => a.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
                string? mode = parts.Length != 2 ? null
                    : modes.FirstOrDefault(m => m.Equals(parts[1].ToLowerInvariant() == "center" ? "Centre" : parts[1], StringComparison.OrdinalIgnoreCase));
                return axis is not null && mode is not null ? $"{axis}:{mode}"
                    : throw new McpException($"align takes an axis and where, as X:Centre: {string.Join(", ", axes)}, then {string.Join(", ", modes)}.");
            default:
                return given.Length == 0 ? "" : throw new McpException($"{command} takes no argument; it was given \"{given}\"."
                    + " A command with settings opens a panel: run it on its own, then set_field.");
        }
    }

    private static string One(string what, string given, string[] allowed, bool optional = false) =>
        allowed.FirstOrDefault(a => a.Equals(given, StringComparison.OrdinalIgnoreCase))
        ?? throw new McpException((given.Length == 0 ? $"{what} needs to be told which" : $"{what} does not take \"{given}\"")
            + $": it takes {string.Join(", ", allowed)}{(optional ? ", or nothing" : "")}.");

    private static void Colour(string? given)
    {
        if (given is not null && !Palette.TryFromHex(given, out _))
            throw new McpException($"colour takes #RRGGBB, as #3FA34D; it was given \"{given}\".");
    }

    private static int? Whole(string what, int? given, int most) =>
        given is >= 1 && given <= most ? given : throw new McpException($"{what} takes a whole number from 1 to {most}.");

    /// <summary>Three numbers the app would take; it dropped a change with one out of reach, and said nothing.</summary>
    private static void Three(string what, double[]? v)
    {
        if (v is null) return;
        if (v.Length != 3 || v.Any(n => !double.IsFinite(n))) throw new McpException($"{what} takes three numbers.");
        if (what == "size" && v.Any(n => n < 0.001)) throw new McpException("size takes three numbers above nought, in mm.");
        if (v.Any(n => Math.Abs(n) > 1e5)) throw new McpException($"{what} takes numbers up to 100000.");
    }

    /// <summary>
    /// What a value a model gave is, in the panel's terms: a choice by its name or its id, a tick as
    /// true or false. Refused, with the names, when it is none of the choices; a name the panel did
    /// not know was dropped without a word and the setting stayed as it was.
    /// </summary>
    private static string Given(JsonObject field, string wanted)
    {
        string value = wanted.Trim(), label = Called(field);
        if (field["choices"] is JsonArray choices)
        {
            // Without the spaces too: some lists spell a name out a letter at a time, "P e t g".
            static string Bare(string? text) => (text ?? "").Replace(" ", "");
            var choice = choices.FirstOrDefault(c => (string?)c!["id"] == value)
                         ?? choices.FirstOrDefault(c => string.Equals((string?)c!["label"], value, StringComparison.OrdinalIgnoreCase))
                         ?? choices.FirstOrDefault(c => string.Equals(Bare((string?)c!["label"]), Bare(value), StringComparison.OrdinalIgnoreCase))
                         ?? throw new McpException($"{label} is one of: "
                             + string.Join(", ", choices.Select(c => (string?)c!["label"]).Take(40)) + (choices.Count > 40 ? "..." : "") + ".");
            return (string)choice["id"]!;
        }

        switch ((string?)field["kind"])
        {
            case "check" or "radio":
                bool? on = value.ToLowerInvariant() switch
                {
                    "true" or "yes" or "on" or "1" or "" => true,
                    "false" or "no" or "off" or "0" => false,
                    _ => null,
                };
                if (on is null) throw new McpException($"{label} takes true or false; it was given \"{value}\".");
                // One of several is only ever turned off by turning on another; "false" turned it on.
                if (on == false && (string?)field["kind"] == "radio")
                    throw new McpException($"{label} is one of several: to turn it off, set another of them to true.");
                return on == true ? "true" : "false";

            case "slider":
                double least = (double?)field["min"] ?? 0, most = (double?)field["max"] ?? 0;
                if (Number(value) is not { } at || most > least && (at < least || at > most))
                    throw new McpException($"{label} takes a number from {least:0.###} to {most:0.###}; it was given \"{value}\".");
                return value;

            // A box that holds a number now takes one. "+=5" and the like are the app's own, and a
            // narrow box is called a number whatever is in it, so one that holds words is let be.
            case "number" or "length" or "angle" when value.Length > 0 && Number(value) is null && !value.Contains('=')
                                                      && (Number($"{field["value"]}") is not null || !value.Any(char.IsDigit)):
                throw new McpException($"{label} takes a number alone{((string?)field["unit"] is { Length: > 0 } unit ? $", in {unit}" : "")}; it was given \"{value}\".");
        }
        return value;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;

    // --- Settings of an open panel -----------------------------------------------------------

    private static string Called(JsonObject field) => (string?)field["label"] is { Length: > 0 } label ? Plain(label)! : (string?)field["id"] ?? "";

    private static List<JsonObject> Fields(JsonNode? tool) =>
        tool?["fields"]?.AsArray().OfType<JsonObject>().Where(f => (string?)f["kind"] != "hidden").ToList() ?? [];

    /// <summary>What a number asked for came to, when the panel would not have it as it was; null when it did.</summary>
    private string? Instead(string id, string value)
    {
        if (Number(value) is not { } wanted || Fields(state?["tool"]).FirstOrDefault(f => (string?)f["id"] == id) is not { } now) return null;
        if (now["choices"] is not null || (string?)now["kind"] is not ("number" or "length" or "angle" or "slider")) return null;
        string stands = $"{now["value"]}";
        return Number(stands) is { } got && Math.Abs(got - wanted) <= Math.Max(0.01, Math.Abs(wanted) * 0.001) ? null : stands;
    }

    /// <summary>
    /// A setting set, and what came of it: how it stands, and whatever else in the panel is not as it
    /// was. The whole panel used to come back each time, some thousands of characters to say that one
    /// number was now 12; but the settings a choice brings with it have to be told of.
    /// </summary>
    private JsonObject Came(JsonObject field, string asked, JsonObject was, bool finished)
    {
        // Its own button closed the panel, or opened another.
        if (state!["tool"] is not JsonObject tool) return Summary(finished);
        if ((string?)tool["title"] != (string?)was["title"])
        {
            var other = Tool();
            Changes(other, orNothing: false);
            return other;
        }

        static string Key(JsonObject f) => $"{(string?)f["id"]}|{(string?)f["label"]}";
        static bool IsNote(JsonObject f) => (string?)f["kind"] == "note";
        var old = Fields(was).Where(f => !IsNote(f)).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        var now = Fields(tool).Where(f => !IsNote(f)).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        var told = Fields(was).Where(IsNote).Select(f => (string?)f["label"]).ToHashSet();

        string id = (string)field["id"]!;
        var answer = new JsonObject { ["field"] = Called(field) };
        if ((string?)field["kind"] != "button" && now.Values.FirstOrDefault(f => (string?)f["id"] == id) is { } itself)
        {
            answer["value"] = Shown(itself);
            if (Instead(id, asked) is { } stands) answer["note"] = $"It was given {asked} and stands at {stands}.";
        }

        var also = new JsonObject();
        var greyed = new JsonArray();
        var live = new JsonArray();
        foreach (var (key, f) in now.Where(n => old.ContainsKey(n.Key)))
        {
            if ((string?)f["id"] != id && !JsonNode.DeepEquals(f["value"], old[key]["value"])) also[Called(f)] = Shown(f);
            bool can = (bool?)f["enabled"] ?? true;
            if (can != ((bool?)old[key]["enabled"] ?? true)) (can ? live : greyed).Add(Called(f));
        }
        var fresh = now.Where(n => !old.ContainsKey(n.Key)).Select(n => (JsonNode?)Described(n.Value)).ToArray();
        var gone = old.Where(o => !now.ContainsKey(o.Key)).Select(o => (JsonNode?)Called(o.Value)).ToArray();
        var says = Fields(tool).Where(f => IsNote(f) && !told.Contains((string?)f["label"])).Select(f => (JsonNode?)Plain((string?)f["label"])).ToArray();

        if (also.Count > 0) answer["also_changed"] = also;
        if (fresh.Length > 0) answer["now_takes"] = new JsonArray(fresh);
        if (gone.Length > 0) answer["no_longer_takes"] = new JsonArray(gone);
        if (greyed.Count > 0) answer["greyed_out"] = greyed;
        if (live.Count > 0) answer["no_longer_greyed_out"] = live;
        if (says.Length > 0) answer["says"] = new JsonArray(says);
        if ((string?)tool["summary"] is { Length: > 0 } summary) answer["summary"] = Plain(summary);
        answer["ready"] = tool["ready"]?.DeepClone();
        foreach (var (key, value) in Said()) answer[key] = value?.DeepClone();
        Changes(answer, orNothing: false);
        if (!finished) answer["running"] = StillRunning;
        return answer;
    }
}
