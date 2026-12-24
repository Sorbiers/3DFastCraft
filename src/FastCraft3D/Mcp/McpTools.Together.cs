using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FastCraft3D.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FastCraft3D.Mcp;

/// <summary>
/// Several calls in one: a tool opened, set, applied and checked, and a list of steps that is all
/// done or not at all. Every call costs a model a turn, and one that stopped half-way through a
/// job left it to work out what to undo.
/// </summary>
internal sealed partial class McpTools
{
    // --- One tool in one call ----------------------------------------------------------------

    /// <summary>One face for a tool that wants one, as click takes it.</summary>
    public sealed record FaceSpec(
        [property: Description("The object it is on.")] string id,
        [property: Description("top, bottom, front, back, left or right; or leave it out and give point and normal, as faces lists them.")] string? face = null,
        double[]? point = null, double[]? normal = null,
        [property: Description("Adds it to the ones before, as Ctrl+click does.")] bool add = false);

    /// <summary>How long a panel's button is given to come live: some make the part again after each setting.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    [McpServerTool(Name = "use_tool"), Description(
        "Does a whole tool in one call: selects the objects, opens it, sets it, clicks the faces, applies it and checks what came " +
        "out. E.g. use_tool(\"hollow\", {\"Wall\": \"2\"}, ids=[id]). The commands are run's; settings go by the labels in its panel, " +
        "choices by name, ticks true or false, and what is left out keeps its value. Refused, it changes nothing and says what the " +
        "panel takes. For the Library use make.")]
    public Task<JsonNode?> UseTool(string command,
        [Description("{label: value}, e.g. {\"Across\": \"Z\", \"At\": \"12\"}.")] Dictionary<string, string>? settings = null,
        [Description("Faces to click, in order, for a tool that asks for them.")] FaceSpec[]? faces = null,
        [Description("What to select first, the last being the cutter of a subtraction. Left out, the selection stays.")] string[]? ids = null) => Do(async () =>
    {
        command = command.Trim().ToLowerInvariant();
        if (!Known.Contains(command)) throw new McpException($"There is no command \"{command}\". run's description lists them.");
        if (command == "library") throw new McpException("A part of the Library is made with make(part, settings).");
        if (command is "apply" or "cancel" or "undo" or "redo") throw new McpException($"{command} is not a tool: run(\"{command}\").");

        await Ensure();
        if (state!["tool"] is JsonObject open)
            throw new McpException($"{(string?)open["title"]} is open: run(\"apply\") or run(\"cancel\") first.");
        var clicks = (faces ?? []).Select(f => FaceOf(Full(f.id), f.face, f.point, f.normal, f.add)).ToList();
        if (ids is not null && await Choose(ids.Select(Full).Distinct().ToList()) is { Left: { Count: > 0 } left })
            throw new McpException($"Not everything could be selected: {string.Join(", ", left.Select(l => $"{l.Key} is {l.Value}"))}.");

        try { return await Whole(command, settings ?? [], clicks); }
        catch (McpException)
        {
            // Left open, it would be in the way of whatever comes next.
            if (state["tool"] is not null && state["busy"] is null) await PutDown();
            throw;
        }
    });

    private async Task<JsonNode?> Whole(string command, Dictionary<string, string> settings, List<JsonObject> clicks)
    {
        // What was said before is not this tool's.
        Said();
        bool finished = await Ask("run", new JsonObject { ["cmd"] = command, ["arg"] = Argument(command, "") });

        // Some look the part over first, off the scene's thread, and only then open their panel.
        var waited = Stopwatch.StartNew();
        while (finished && state!["tool"] is null && !Noticed() && !Altered() && waited.Elapsed < TimeSpan.FromSeconds(3) && !AtOnce.Contains(command))
            await Task.Delay(100);

        string title = (string?)state!["tool"]?["title"] ?? command;
        if (state["tool"] is null)
        {
            if (finished && Noticed() && !Altered()) throw new McpException($"{command} did nothing: {Words(null)}");
            var done = await Done(finished, null);
            if (settings.Count + clicks.Count > 0) done["note"] = $"{command} opens no panel, so there was nothing to set or click: it was done as it is.";
            return done;
        }

        var left = settings.ToList();
        var instead = new JsonObject();
        var stood = new List<(string Label, string Wanted, JsonNode? Value)>();

        async Task Set(string label, string wanted)
        {
            var field = Setting(label)!;
            string id = (string)field["id"]!, value = Given(field, wanted);
            finished = await Ask("field", new JsonObject { ["id"] = id, ["value"] = value });
            instead.Remove(Called(field));
            stood.RemoveAll(s => s.Label == label);
            if (Instead(id, value) is { } stands) instead[Called(field)] = $"given {value}, stands at {stands}";
            if ((string?)field["kind"] != "button" && Setting(label) is { } now) stood.Add((label, wanted, now["value"]?.DeepClone()));
        }

        // A setting may be there only once another is set or a face is clicked, so what is not there yet is
        // come back to rather than refused, and the order they are given in need not be known.
        async Task Fill(bool wait)
        {
            var since = Stopwatch.StartNew();
            while (left.Count > 0 && state!["tool"] is JsonObject)
            {
                int next = left.FindIndex(s => Setting(s.Key) is { } f && (bool?)f["enabled"] != false);
                if (next < 0)
                {
                    if (!wait || since.Elapsed > Patience || !left.Any(s => (string?)Setting(s.Key)?["kind"] == "button")) return;
                    await Task.Delay(100);
                    continue;
                }

                var (label, wanted) = left[next];
                left.RemoveAt(next);
                await Set(label, wanted);
            }

            // Turning a split to another axis puts it back to the middle, so a height given before the
            // axis was lost without a word. Once: two settings that will not stand together would go round for ever.
            foreach (var (label, wanted, value) in stood.ToList())
                if (Setting(label) is { } now && (bool?)now["enabled"] != false && !JsonNode.DeepEquals(now["value"], value)) await Set(label, wanted);
        }

        foreach (var click in clicks)
        {
            await Fill(wait: false);
            if (state!["tool"] is null) break;
            lock (notices) notices.Clear();
            finished = await Ask("face", click);
            if (state!["tool"] is not null && Noticed()) throw new McpException($"{title} would not take that face, and nothing was changed: {Words(null)}");
        }
        await Fill(wait: true);

        if (finished && state!["tool"] is JsonObject tool)
        {
            if (left.Count > 0) throw new McpException(NotTaken(title, left.Select(l => l.Key).ToList(), tool));

            if ((string?)tool["id"] != "panel" && string.IsNullOrEmpty((string?)tool["apply"]))
            {
                // Nothing to apply: it reads something off, or does its work on the click.
                if (clicks.Count == 0 && tool["picks"] is not null)
                    throw new McpException($"{title} wants a {(string?)tool["picks"]} to be clicked: give it in faces. {Plain((string?)tool["summary"])}");
                if (!Altered())
                {
                    var read = Tool();
                    read.Remove("apply");
                    read.Remove("ready");
                    await PutDown();
                    return read;
                }
            }
            else finished = await Apply(title);
        }

        if (finished && state!["tool"] is not null) await PutDown();
        var answer = await Done(finished, instead);
        if (left.Count > 0) answer["not_used"] = new JsonArray(left.Select(l => (JsonNode?)l.Key).ToArray());
        return answer;
    }

    /// <summary>Applies the tool that is open. Refused, it says so with the panel's own words.</summary>
    private async Task<bool> Apply(string title)
    {
        var since = Stopwatch.StartNew();
        while (true)
        {
            lock (notices) notices.Clear();
            bool ready = (bool?)state!["tool"]?["ready"] != false;
            bool finished = await Ask("run", new JsonObject { ["cmd"] = "apply" });
            if (!finished || state!["tool"] is not JsonObject tool || Altered()) return finished;

            // Its button may only be greyed out until the panel has made the part again.
            bool greyed;
            lock (notices) greyed = !ready || notices.Any(n => n.StartsWith("The panel has nothing to apply yet", StringComparison.Ordinal));
            if (!greyed || since.Elapsed > Patience) throw new McpException($"{title} was not applied, and nothing was changed: {Words(tool)}");
            await Task.Delay(200);
        }
    }

    /// <summary>A setting of the open tool by its id or its label; null when it has none, or none yet.</summary>
    private JsonObject? Setting(string name)
    {
        var fields = Fields(state?["tool"]).Where(f => (string?)f["kind"] != "note").ToList();
        return fields.FirstOrDefault(f => (string?)f["id"] == name)
               ?? fields.FirstOrDefault(f => string.Equals((string?)f["label"], name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private string NotTaken(string title, List<string> left, JsonObject tool)
    {
        var greyed = left.Where(l => Setting(l) is not null).ToList();
        var unknown = left.Except(greyed).ToList();
        return "Nothing was changed. " + string.Join(" ", new[]
        {
            greyed.Count > 0 ? $"As {title} stands, {string.Join(", ", greyed)} {(greyed.Count == 1 ? "is" : "are")} greyed out." : "",
            unknown.Count > 0 ? $"{title} has no setting \"{string.Join("\", \"", unknown)}\". It takes: "
                                + string.Join(", ", Fields(tool).Where(f => (string?)f["kind"] != "note" && f["value"]?.ToString() != "cancel").Select(Called).Where(l => l.Length > 0)) + "." : "",
        }.Where(s => s.Length > 0));
    }

    private bool Noticed()
    {
        lock (notices) return notices.Count > 0;
    }

    private bool Altered()
    {
        var what = new JsonObject();
        Changes(what, orNothing: false);
        return what.Count > 0;
    }

    /// <summary>Why something was not done, as far as the app has said.</summary>
    private string Words(JsonObject? tool)
    {
        var said = Said();
        var words = new List<string?>();
        if (said["notices"] is JsonArray told) words.AddRange(told.Select(n => (string?)n));
        words.Add((string?)said["status"]);
        words.Add((string?)said["notice"]);
        if (tool is not null)
        {
            words.Add(Plain((string?)tool["summary"]));
            // What a panel says about itself, not the headings over its boxes.
            words.AddRange(Fields(tool).Where(f => (string?)f["kind"] == "note" && f["value"] is null && ((string?)f["label"])?.Contains(' ') == true)
                .Select(f => Plain((string?)f["label"])).TakeLast(3));
        }
        var kept = words.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct().ToList();
        return kept.Count > 0 ? string.Join(" ", kept) : "it gave no reason.";
    }

    /// <summary>What the call came to, with a look at each part it made or altered the shape of.</summary>
    private async Task<JsonObject> Done(bool finished, JsonObject? instead)
    {
        var answer = Summary(finished);
        if (instead?.Count > 0) answer["not_as_given"] = instead;
        if (!finished) return answer;

        const int most = 12;
        var shaped = Shaped(before);
        var looked = new JsonObject();
        foreach (string id in shaped.Take(most))
        {
            if (JsonSerializer.SerializeToNode(await session!.Check(Guid.Parse(id)), WebSession.Json) is not JsonObject check) continue;
            var one = new JsonObject();
            foreach (string key in new[] { "size", "watertight", "volumeCm3", "verdict" }) one[key] = check[key]?.DeepClone();
            looked[Short(id)] = one;
        }
        if (looked.Count > 0) answer["checked"] = looked;
        if (shaped.Count > most) await NotClosed(answer, shaped);
        return answer;
    }

    /// <summary>The objects that are new since then, or have another shape.</summary>
    private List<string> Shaped(Dictionary<string, JsonObject> since) =>
        Objects().Where(o => !since.TryGetValue(o.Key, out var was) || !JsonNode.DeepEquals(o.Value["mesh"], was["mesh"])).Select(o => o.Key).ToList();

    private async Task NotClosed(JsonObject answer, List<string> ids)
    {
        var broken = await session!.NotClosed(ids.Select(Guid.Parse).ToHashSet());
        if (broken.Count > 0) answer["not_closed"] = Shorts(broken.Take(20).Select(o => o.Id.ToString()));
    }

    // --- Many calls that stand or fall together ----------------------------------------------

    /// <summary>Set while a batch runs its steps, and seen only by those: another call still waits its turn.</summary>
    private readonly AsyncLocal<bool> inBatch = new();

    private const int MostSteps = 50;

    /// <summary>
    /// What a batch may do. Not what leaves something behind that undo does not reach - a file, a
    /// project, a model fetched - nor what steps through the history it goes back by.
    /// </summary>
    private static readonly string[] InBatch = ["run", "select", "set_object", "add_shapes", "use_tool", "make", "check", "distance", "faces"];

    /// <summary>Commands that, doing nothing, have failed. Resting a part that already stands on the plate has not.</summary>
    private static readonly HashSet<string> MustDo =
        ["insert", "paste", "duplicate", "delete", "cut", "group", "ungroup", "boolean", "hull", "assemble"];

    /// <summary>One step of batch.</summary>
    public sealed record BatchStep(
        [property: Description("run, select, set_object, add_shapes, use_tool, make, check, distance or faces.")] string tool,
        [property: Description("Its arguments by name, as that tool takes them. Where it takes an object, \"$1\" is what step 1 made and \"$1.2\" the second of several.")]
        Dictionary<string, JsonElement>? args = null);

    [McpServerTool(Name = "batch"), Description(
        "Does up to 50 steps in one call, in order; if one fails the scene goes back to how it was before the first. A later step " +
        "names what an earlier one made: \"$1\" is the object step 1 made. E.g. [{\"tool\": \"add_shapes\", \"args\": {\"shapes\": [...]}}, " +
        "{\"tool\": \"use_tool\", \"args\": {\"command\": \"subtract\", \"ids\": [\"$1.1\", \"$1.2\"]}}, {\"tool\": \"check\", \"args\": {\"id\": \"$2\"}}]. " +
        "What a person does in a shared window meanwhile is never undone.")]
    public Task<JsonNode?> Batch(BatchStep[] steps) => Do(async () =>
    {
        await Ensure();
        if (steps.Length is 0 or > MostSteps) throw new McpException($"Give 1 to {MostSteps} steps.");
        if (state!["tool"] is JsonObject open)
            throw new McpException($"{(string?)open["title"]} is open: run(\"apply\") or run(\"cancel\") first.");
        for (int i = 0; i < steps.Length; i++)
            if (Unfit(steps[i]) is { } wrong) throw new McpException($"Step {i + 1}: {wrong} Nothing was done.");
        if (await session!.Follow(client!) is { } why) throw new McpException(why);

        var start = before;
        var made = new List<List<string>>();
        var told = new JsonArray();
        string? stopped = null;
        var since = Stopwatch.StartNew();
        inBatch.Value = true;
        try
        {
            for (int i = 0; i < steps.Length && stopped is null; i++)
            {
                // A client gives up on a call before long, and would not hear how it ended.
                if (since.Elapsed > Longest)
                {
                    stopped = $"This took too long for one call. Steps 1 to {i} are done and stand; the rest were not begun.";
                    break;
                }

                var step = steps[i];
                var had = Objects().Keys.ToHashSet();
                JsonObject answer;
                try
                {
                    answer = await Step(step, made);
                    if (Refusal(step, answer) is { } refusal) throw new McpException(refusal);
                }
                catch (McpException ex)
                {
                    throw new McpException($"Step {i + 1}, {step.tool}, failed: {ex.Message} {await GoBack(start)}");
                }

                bool looks = step.tool is "check" or "distance" or "faces";
                var fresh = Objects().Keys.Where(id => !had.Contains(id)).ToList();
                made.Add(looks ? [] : fresh.Count > 0 ? fresh : state["picks"]!.AsArray().Select(p => (string)p!).ToList());

                var one = new JsonObject { ["step"] = i + 1, ["tool"] = step.tool };
                if (!looks) one["made"] = Shorts(made[^1]);
                foreach (var (key, value) in answer)
                    // What it did to the scene is told once, for all of them.
                    if (key is not ("created" or "changed" or "deleted" or "nothing_changed" or "objects" or "selected" or "tool" or "undo" or "status" or "made"))
                        one[key] = value?.DeepClone();
                told.Add(one);
                if (answer["running"] is not null)
                    stopped = $"Step {i + 1} is still running, so the rest were not begun, and nothing was taken back. Look again with get_scene in a while.";
            }
        }
        finally
        {
            inBatch.Value = false;
            if (session is not null) await session.Unfollow(client!);
        }

        before = start;
        var result = new JsonObject { ["steps"] = told };
        foreach (var (key, value) in Summary(!unfinished)) result[key] = value?.DeepClone();
        if (stopped is not null) result["stopped"] = stopped;
        else await NotClosed(result, Shaped(start));
        return result;
    });

    /// <summary>What can be told to be wrong with a step before any is done; null when nothing is.</summary>
    private static string? Unfit(BatchStep step)
    {
        if (!InBatch.Contains(step.tool)) return $"a batch takes {string.Join(", ", InBatch)}, not \"{step.tool}\".";
        if (Misnamed(step.tool, step.args?.Keys ?? (IEnumerable<string>)[]) is { } wrong) return wrong;
        if (step.tool == "make" && step.args?.ContainsKey("file") == true) return "in a batch make saves no file, which could not be taken back: save_file after it.";
        if (step.tool == "run" && step.args!["command"] is { ValueKind: JsonValueKind.String } command
            && command.GetString()!.Trim().ToLowerInvariant() is "undo" or "redo" or "apply" or "cancel")
            return $"{command.GetString()} has no place in a batch, which goes back by itself when a step fails.";
        return null;
    }

    /// <summary>Numbers and ticks taken where words are wanted: a model writes {"Width": 60}.</summary>
    private sealed class AnyWord : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            JsonTokenType.Number => reader.GetDouble().ToString("0.######", CultureInfo.InvariantCulture),
            _ => throw new JsonException(),
        };

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

        public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetString()!;
    }

    private static readonly JsonSerializerOptions Loose = new(JsonSerializerDefaults.Web) { Converters = { new AnyWord() } };

    private async Task<JsonObject> Step(BatchStep step, List<List<string>> made)
    {
        var method = Tools[step.tool];
        var arguments = method.GetParameters().Select(p =>
        {
            if (step.args is null || !step.args.TryGetValue(p.Name!, out var given) || given.ValueKind == JsonValueKind.Null)
                return p.HasDefaultValue ? p.DefaultValue : throw new McpException($"{step.tool} needs {p.Name}.");
            try { return Named(p.Name!, JsonNode.Parse(given.GetRawText())!, made).Deserialize(p.ParameterType, Loose); }
            catch (JsonException) { throw new McpException($"{p.Name} is not of the kind {step.tool} takes."); }
        }).ToArray();
        return await (Task<JsonNode?>)method.Invoke(this, arguments)! as JsonObject ?? [];
    }

    [GeneratedRegex(@"^\$(\d+)(?:\.(\d+))?$")]
    private static partial Regex Earlier();

    /// <summary>An argument with "$1" in it, wherever an object goes, as the id of what step 1 made. Only there: a name may well begin with a $.</summary>
    private JsonNode Named(string name, JsonNode value, List<List<string>> made)
    {
        List<string> Meant(string text)
        {
            if (Earlier().Match(text.Trim()) is not { Success: true } match) return [text];
            int step = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (step < 1 || step > made.Count) throw new McpException($"{text} means what step {step} made, and no such step comes before this one.");
            var ids = made[step - 1];
            if (ids.Count == 0) throw new McpException($"{text} means what step {step} made, and it made nothing.");
            if (!match.Groups[2].Success) return ids.Select(Short).ToList();
            int which = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            return which >= 1 && which <= ids.Count ? [Short(ids[which - 1])] : throw new McpException($"Step {step} made {ids.Count}, so there is no {text}.");
        }

        string One(string text) => Meant(text) is [var only] ? only
            : throw new McpException($"{text} is {Meant(text).Count} objects, and one is wanted: {text}.1, {text}.2...");

        switch (name)
        {
            case "id" or "a" or "b" when value is JsonValue v && v.GetValueKind() == JsonValueKind.String: return One((string)v!)!;
            case "ids" when value is JsonArray list && list.All(i => i?.GetValueKind() == JsonValueKind.String):
                return new JsonArray(list.SelectMany(i => Meant((string)i!)).Select(i => (JsonNode?)i).ToArray());
            case "faces" when value is JsonArray faces:
                foreach (var face in faces.OfType<JsonObject>())
                    if (face["id"]?.GetValueKind() == JsonValueKind.String) face["id"] = One((string)face["id"]!);
                return faces;
            default: return value;
        }
    }

    /// <summary>
    /// Why a step that came back is taken to have failed all the same. The app refuses in words rather
    /// than with an error, and the steps after it would go on with something that is not there.
    /// </summary>
    private string? Refusal(BatchStep step, JsonObject answer)
    {
        if (answer["running"] is not null) return null;
        if (answer["not_selected"] is JsonObject missed)
            return $"not everything could be selected: {string.Join(", ", missed.Select(m => $"{m.Key} is {m.Value}"))}.";
        if (state!["tool"] is JsonObject tool)
            return $"{(string?)tool["title"]} opened a panel. In a batch a tool with settings goes in one step: use_tool.";
        if ((bool?)answer["nothing_changed"] != true) return null;
        if (answer["notices"] is JsonArray said) return string.Join(" ", said.Select(n => (string?)n));
        return step.tool == "run" && MustDo.Contains(step.args!["command"].GetString()!.Trim().ToLowerInvariant())
            ? (string?)state["status"] is { Length: > 0 } status ? $"it did nothing. {status}" : "it did nothing."
            : null;
    }

    /// <summary>Takes a batch back after a step of it failed, and says whether the scene is as it was.</summary>
    private async Task<string> GoBack(Dictionary<string, JsonObject> start)
    {
        if (state!["tool"] is not null && state["busy"] is null) await PutDown();
        string? why = await session!.TakeBack(client!);

        // Nothing in itself, but answered only once what was taken back is told of.
        await Ask("name", new JsonObject { ["name"] = "" });
        Said();
        if (why is null) return "Nothing of the batch was kept: the scene is as it was before it.";

        before = start;
        var stands = new JsonObject();
        Changes(stands, orNothing: false);
        return $"The steps before it were NOT taken back, because {why}. "
               + (stands.Count > 0 ? "Since the batch began: " + stands.ToJsonString(WebSession.Json) : "They had changed nothing.");
    }
}
