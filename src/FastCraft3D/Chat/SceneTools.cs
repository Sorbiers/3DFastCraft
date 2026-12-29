using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FastCraft3D.Mcp;
using FastCraft3D.Web;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastCraft3D.Chat;

/// <param name="Pictures">As base64, for a model that sees.</param>
internal sealed record ToolAnswer(string Text, bool Failed, IReadOnlyList<(string Type, string Data)> Pictures);

/// <summary>
/// The MCP tools in the window's scene, for the chat beside it. Through the MCP library's own client
/// and server, joined by a pipe within the app: a model is told and answered exactly as one connected
/// by AI link is, and nothing has to be shared on a port for it.
/// </summary>
internal sealed partial class SceneTools : IAsyncDisposable
{
    /// <summary>
    /// Kept from the chat. Files are the person's: they are at the window, with Save and Export in it,
    /// and a small model's guess at a path could write over something. A drawing and a photo show what
    /// view does already, or are for somebody who cannot see the window.
    /// </summary>
    private static readonly HashSet<string> LeftOut =
        ["list_projects", "open_scene", "save_project", "save_file", "import_model", "read_plan", "make_house", "picture", "photo"];

    private readonly McpTools tools;
    private readonly McpServer server;
    private readonly McpClient client;
    private readonly Dictionary<string, McpClientTool> known;

    private SceneTools(McpTools tools, McpServer server, McpClient client, IEnumerable<McpClientTool> known)
    {
        this.tools = tools;
        this.server = server;
        this.client = client;
        this.known = known.Where(t => !LeftOut.Contains(t.Name)).ToDictionary(t => t.Name);
    }

    public static async Task<SceneTools> Open(string folder, WebSession scene)
    {
        var tools = new McpTools(folder, scene);
        Pipe asked = new(), answered = new();
        var options = new McpServerOptions { ToolCollection = [.. tools.All()] };
        options.Filters.Request.CallToolFilters.Add(tools.Arguments());
        var server = McpServer.Create(new StreamServerTransport(asked.Reader.AsStream(), answered.Writer.AsStream()), options);
        _ = server.RunAsync();
        var client = await McpClient.CreateAsync(new StreamClientTransport(asked.Writer.AsStream(), answered.Reader.AsStream()));
        return new SceneTools(tools, server, client, await client.ListToolsAsync());
    }

    public Task BeginAnswer() => tools.BeginAnswer();

    public Task<WebSession.AnswerSteps> EndAnswer(string label) => tools.EndAnswer(label);

    /// <summary>The tools as a chat request describes them.</summary>
    public JsonArray Described(bool vision) => new(known.Values.Where(t => vision || t.Name != "view").Select(t =>
    {
        var takes = JsonNode.Parse(t.JsonSchema.GetRawText())!.AsObject();
        if (t.Name == "make") (takes["properties"] as JsonObject)?.Remove("file");
        return (JsonNode?)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = takes },
        };
    }).ToArray());

    /// <summary>
    /// Does what the model asked for. Whatever goes wrong is an answer to it, not a fault: it is the
    /// one that can put it right.
    /// </summary>
    public async Task<ToolAnswer> Call(string name, string arguments)
    {
        if (!known.TryGetValue(name, out var tool))
            return Refused($"There is no tool \"{name}\". There are: {string.Join(", ", known.Keys)}.");
        if (Parsed(arguments) is not { } given)
            return Refused("The arguments are not valid JSON. Call the tool again with a JSON object.");
        if (name == "make" && given["file"] is { } file && file.ToString().Trim().Length > 0)
            return Refused("make saves no file here: leave file out. The person saves with the app's own Save or Export.");

        // One Ctrl+Z takes back an answer; a model that undoes by itself must not run on into the
        // person's own work, which nobody would notice until it was wanted.
        if (name == "run" && given["command"]?.ToString().Trim().ToLowerInvariant() is "undo" && !await tools.OwnStepIsNext())
            return Refused("The next step to undo is not yours but the person's. Tell them to press Ctrl+Z if they want it undone.");

        Fit(given, tool.JsonSchema);
        CallToolResult result;
        try
        {
            result = await client.CallToolAsync(name, given.ToDictionary(a => a.Key, a => (object?)JsonSerializer.SerializeToElement(a.Value)));
        }
        catch (McpException ex) { return Refused(ex.Message); }

        string text = string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(t => t.Text));
        return new ToolAnswer(text.Length > 0 ? text : "Done.", result.IsError == true,
            result.Content.OfType<ImageContentBlock>().Select(i => (i.MimeType, Convert.ToBase64String(i.DecodedData.Span))).ToList());

        static ToolAnswer Refused(string why) => new(why, true, []);
    }

    /// <summary>Whether what is being written looks like a call and not like words: not to be shown before it is known which.</summary>
    internal static bool MayBeCall(string text) =>
        text.TrimStart() is var t && (t.StartsWith('{') || t.StartsWith("[{", StringComparison.Ordinal) || t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("<tool", StringComparison.Ordinal));

    [GeneratedRegex(@"<tool_call>\s*(?<call>.*?)\s*(?:</tool_call>|$)|```(?:json|tool_call)?\s*(?<call>[\[{].*?)\s*(?:```|$)", RegexOptions.Singleline)]
    private static partial Regex Enclosed();

    /// <summary>
    /// The calls a model wrote out as text instead of making them, which small ones do: the words round
    /// them, and the calls. Null when there are none in it. What is wrong with them is for the tool to
    /// say, as it does to any call.
    /// </summary>
    internal static (string Words, IReadOnlyList<AiCall> Calls)? Written(string text, IReadOnlyCollection<string> tools)
    {
        var parts = Enclosed().Matches(text).Select(m => m.Groups["call"].Value).ToList();
        string words = parts.Count > 0 ? Enclosed().Replace(text, "").Trim() : "";
        if (parts.Count == 0) parts.Add(text);

        var calls = new List<AiCall>();
        foreach (string part in parts)
        {
            JsonNode? read;
            try { read = JsonNode.Parse(part, documentOptions: Lenient); }
            catch (JsonException) { return null; }
            foreach (var one in read is JsonArray list ? list.ToList() : [read])
            {
                if (one is not JsonObject o || Call(o, tools) is not { } call) return null;
                calls.Add(call);
            }
        }
        return calls.Count > 0 ? (words, calls) : null;
    }

    private static AiCall? Call(JsonObject written, IReadOnlyCollection<string> tools)
    {
        // {"function": {"name": ..., "arguments": ...}}, as the format itself has it.
        if (written["function"] is JsonObject inner) written = inner;
        string? by = new[] { "tool", "name", "tool_name", "function" }.FirstOrDefault(k => written[k] is JsonValue v && v.GetValueKind() == JsonValueKind.String && tools.Contains(((string)v!).Trim()));
        if (by is null) return null;

        var arguments = new[] { "arguments", "parameters", "args", "input" }.Select(k => written[k]).OfType<JsonNode>().FirstOrDefault();
        var given = arguments as JsonObject ?? (arguments is JsonValue text && text.GetValueKind() == JsonValueKind.String ? Parsed((string)text!) : null);
        if (given is null)
        {
            // Beside the name, with nothing round them.
            given = [];
            foreach (var (name, value) in written) if (name != by) given[name.Trim()] = value?.DeepClone();
        }
        return new AiCall($"call_{Guid.NewGuid():N}", ((string)written[by]!).Trim(), given.ToJsonString());
    }

    /// <summary>What the tools are called.</summary>
    public IReadOnlyCollection<string> Names => known.Keys;

    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>What a model wrote as arguments; null when it cannot be read. A comma too many is the usual slip.</summary>
    internal static JsonObject? Parsed(string arguments)
    {
        if (arguments.Trim().Length == 0) return [];
        try
        {
            return JsonNode.Parse(arguments, documentOptions: Lenient) as JsonObject;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Arguments put into the kind the tool wants, where what was meant is plain: 60 for "60", and a
    /// list written out as text. Small models do both all the time, and all the library says to it is
    /// that the call failed.
    /// </summary>
    internal static void Fit(JsonObject given, JsonElement takes)
    {
        if (!takes.TryGetProperty("properties", out var all)) return;
        foreach (var (name, value) in given.ToList())
        {
            if (value is null || !all.TryGetProperty(name, out var wanted)) continue;
            var kinds = Kinds(wanted);
            var is_ = value.GetValueKind();

            if (is_ == JsonValueKind.String && !kinds.Contains("string") && (kinds.Contains("array") || kinds.Contains("object")))
            {
                string text = (string)value!;
                try
                {
                    if (JsonNode.Parse(text) is JsonArray or JsonObject) given[name] = JsonNode.Parse(text);
                    else if (kinds.Contains("array")) given[name] = new JsonArray(text);
                }
                // One id where a list of them goes.
                catch (JsonException) { if (kinds.Contains("array")) given[name] = new JsonArray(text); }
            }
            else if (is_ == JsonValueKind.String && !kinds.Contains("string") && (kinds.Contains("number") || kinds.Contains("integer"))
                     && double.TryParse((string)value!, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                given[name] = kinds.Contains("integer") && number == Math.Floor(number) ? (long)number : number;
            else if (is_ == JsonValueKind.String && !kinds.Contains("string") && kinds.Contains("boolean") && bool.TryParse((string)value!, out bool ticked))
                given[name] = ticked;
            else if (kinds.Contains("string") && !kinds.Contains("number") && Word(value) is { } word)
                given[name] = word;

            // {"Width": 60} where every setting is a word.
            if (given[name] is JsonObject settings && wanted.TryGetProperty("additionalProperties", out var each)
                && each.ValueKind == JsonValueKind.Object && Kinds(each).Contains("string"))
                foreach (var (label, setting) in settings.ToList())
                    if (setting is not null && Word(setting) is { } said) settings[label] = said;
        }
    }

    private static string? Word(JsonNode value) => value.GetValueKind() switch
    {
        JsonValueKind.Number => ((double)value).ToString("0.######", CultureInfo.InvariantCulture),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    private static HashSet<string> Kinds(JsonElement schema) =>
        !schema.TryGetProperty("type", out var type) ? []
        : type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToHashSet()
        : [type.GetString()!];

    /// <summary>How the scene stands, put in with each question: a small model asked about "this part" does not think to look first.</summary>
    public async Task<string> Standing()
    {
        const int most = 25;
        var scene = await tools.GetScene();
        var objects = scene!["objects"]!.AsArray().OfType<JsonObject>().ToList();
        var said = new StringBuilder();
        string plate = scene["plate"]?.ToJsonString() ?? "";
        said.Append(CultureInfo.InvariantCulture, $"The scene now{(plate.Length is > 0 and < 200 ? $", plate {plate}" : "")}: ");
        if (objects.Count == 0) return said.Append("empty.").ToString();

        said.Append(CultureInfo.InvariantCulture, $"{objects.Count} object{(objects.Count == 1 ? "" : "s")}.");
        foreach (var o in objects.OrderByDescending(o => (bool)o["selected"]!).Take(most))
            said.AppendLine().Append(CultureInfo.InvariantCulture,
                $"{(string?)o["id"]} \"{(string?)o["name"]}\" size {o["size"]!.ToJsonString()} middle {o["position"]!.ToJsonString()}{((bool)o["selected"]! ? " SELECTED" : "")}");
        if (objects.Count > most) said.AppendLine().Append("and more: get_scene lists them all.");
        return said.ToString();
    }

    public async ValueTask DisposeAsync()
    {
        await client.DisposeAsync();
        await server.DisposeAsync();
        await tools.DisposeAsync();
    }
}
