using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>
/// Claude, in its own format rather than the OpenAI-like one it also takes: that one is offered for
/// trying Claude out, and has no cache - and the tools and instructions, sent with every round of an
/// answer, cost a tenth or less when they are read from it.
/// </summary>
internal sealed class ClaudeAi(string? key, string address = "https://api.anthropic.com/v1") : HostedServer(address, key)
{
    /// <summary>For one round of an answer, its thinking included.</summary>
    private const int MostWritten = 16000;

    public override string Name => "Claude";
    protected override string ChatUrl => Address + "/messages";

    protected override void Sign(HttpRequestMessage message, string key)
    {
        message.Headers.Add("x-api-key", key);
        message.Headers.Add("anthropic-version", "2026-10-21");
    }

    protected override string? Refused(HttpStatusCode status, string said) =>
        (int)status == 529 ? "Claude is overloaded just now. Try again in a minute." : base.Refused(status, said);

    public override async Task<IReadOnlyList<AiModel>> Models(CancellationToken stop = default)
    {
        if ((await Get(Address + "/models?limit=1000", stop) as JsonObject)?["data"] is not JsonArray list)
            throw new AiException("Claude did not answer with a list of models.");
        return list.OfType<JsonObject>().Where(m => (string?)m["id"] is { Length: > 0 }).Select(m => new AiModel(
            (string)m["id"]!, (string?)m["display_name"] ?? (string)m["id"]!, (bool?)m["capabilities"]?["image_input"]?["supported"] ?? true, true,
            Whole(m["max_input_tokens"]), null, Whole(m["max_input_tokens"]), Hosted: true, MostOut: Whole(m["max_tokens"]))).ToList();
    }

    public override async Task<AiAnswer> Ask(AiModel model, JsonArray messages, JsonArray tools, Action<string?> heard, CancellationToken stop)
    {
        using var answer = await Send(HttpMethod.Post, ChatUrl, Request(model, messages, tools), stop, stop);

        var blocks = new SortedDictionary<int, JsonObject>();
        var inputs = new Dictionary<int, StringBuilder>();
        string? ended = null;
        int read = 0, written = 0;
        await foreach (var part in Events(answer, stop))
        {
            int at = Whole(part["index"]);
            switch ((string?)part["type"])
            {
                case "message_start": Count(part["message"]?["usage"]); break;

                case "content_block_start" when part["content_block"] is JsonObject block:
                    blocks[at] = block.DeepClone().AsObject();
                    heard(Words());
                    break;

                case "content_block_delta" when blocks.TryGetValue(at, out var block) && part["delta"] is JsonObject delta:
                    // Kept block by block as they come: the signed thoughts go back exactly as they were.
                    foreach (string piece in new[] { "text", "thinking", "signature" })
                        if ((string?)delta[piece] is { } more) block[piece] = (string?)block[piece] + more;
                    if ((string?)delta["partial_json"] is { } json)
                    {
                        if (!inputs.TryGetValue(at, out var input)) inputs[at] = input = new();
                        input.Append(json);
                    }
                    heard(Words());
                    break;

                case "message_delta":
                    ended = (string?)part["delta"]?["stop_reason"] ?? ended;
                    Count(part["usage"]);
                    break;
            }
        }

        foreach (var (at, input) in inputs)
            if (input.Length > 0) blocks[at]["input"] = SceneTools.Parsed(input.ToString()) ?? [];

        string text = Words() ?? "";
        var calls = blocks.Where(b => (string?)b.Value["type"] == "tool_use").Select(b => new AiCall((string?)b.Value["id"] ?? "", (string?)b.Value["name"] ?? "",
            inputs.TryGetValue(b.Key, out var asked) && asked.Length > 0 ? asked.ToString() : b.Value["input"]?.ToJsonString() ?? "{}")).ToList();
        if (ended == "refusal" && text.Length == 0) throw new AiException("Claude declined to answer this.");
        return new AiAnswer(text, calls, ended is "max_tokens" or "model_context_window_exceeded", read, written,
            new JsonArray(blocks.Values.Where(b => (string?)b["type"] != "text" || ((string?)b["text"])?.Trim().Length > 0).Select(b => (JsonNode?)b).ToArray()));

        string? Words() => string.Join("\n\n", blocks.Values.Where(b => (string?)b["type"] == "text").Select(b => ((string?)b["text"])?.Trim()).Where(t => t?.Length > 0)) is { Length: > 0 } said ? said : null;

        // Told again as it goes on, each time in full.
        void Count(JsonNode? usage)
        {
            read = Math.Max(read, Whole(usage?["input_tokens"]) + Whole(usage?["cache_read_input_tokens"]) + Whole(usage?["cache_creation_input_tokens"]));
            written = Math.Max(written, Whole(usage?["output_tokens"]));
        }
    }

    /// <summary>The talk, kept in OpenAI's format, in Claude's.</summary>
    internal JsonObject Request(AiModel model, JsonArray messages, JsonArray tools)
    {
        string system = "";
        var talk = new JsonArray();
        JsonArray? results = null; // the answers to one round of calls go in one message

        foreach (var message in messages.OfType<JsonObject>())
        {
            string role = (string?)message["role"] ?? "";
            if (role == "system") { system = (string?)message["content"] ?? ""; continue; }

            if (role == "tool")
            {
                if (results is null) talk.Add(new JsonObject { ["role"] = "user", ["content"] = results = [] });
                results.Add(new JsonObject
                {
                    ["type"] = "tool_result", ["tool_use_id"] = (string?)message["tool_call_id"],
                    ["content"] = new JsonArray(Text((string?)message["content"] ?? "")),
                });
                continue;
            }

            if (role == "user" && message["content"] is JsonArray shown && results is not null)
            {
                // What a tool drew belongs in its answer here, and words after the answers are advised against.
                foreach (var picture in shown.OfType<JsonObject>().Select(Picture).OfType<JsonObject>()) results[^1]!["content"]!.AsArray().Add(picture);
                continue;
            }

            results = null;
            var content = role == "assistant" ? Said(message, model)
                : message["content"] is JsonArray parts ? new JsonArray(parts.OfType<JsonObject>().Select(p => (JsonNode?)(Picture(p) ?? Text((string?)p["text"] ?? ""))).ToArray())
                : new JsonArray(Text((string?)message["content"] ?? ""));
            if (content.Count > 0) talk.Add(new JsonObject { ["role"] = role, ["content"] = content });
        }

        return new JsonObject
        {
            ["model"] = model.Id,
            ["max_tokens"] = model.MostOut > 0 ? Math.Min(model.MostOut, MostWritten) : MostWritten,
            ["stream"] = true,
            // The tools and the instructions, the same in every question, and then the talk as it grows.
            ["system"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = system, ["cache_control"] = new JsonObject { ["type"] = "ephemeral" } }),
            ["cache_control"] = new JsonObject { ["type"] = "ephemeral" },
            ["tools"] = new JsonArray(tools.Select(t =>
            {
                var takes = t!["function"]!["parameters"]!.DeepClone();
                HostedAi.Plainly(takes, fewer: false);
                return (JsonNode?)new JsonObject { ["name"] = (string?)t["function"]!["name"], ["description"] = (string?)t["function"]!["description"], ["input_schema"] = takes };
            }).ToArray()),
            ["messages"] = talk,
        };
    }

    /// <summary>What Claude said before: as it sent it, or from the words and the calls when it was another model.</summary>
    private JsonArray Said(JsonObject message, AiModel model)
    {
        if (IsMine(message, model) && message[OwnKey] is JsonArray { Count: > 0 } own) return own.DeepClone().AsArray();

        var content = new JsonArray();
        if (((string?)message["content"])?.Trim() is { Length: > 0 } text) content.Add(Text(text));
        foreach (var call in (message["tool_calls"] as JsonArray)?.OfType<JsonObject>() ?? [])
            content.Add(new JsonObject
            {
                ["type"] = "tool_use", ["id"] = (string?)call["id"], ["name"] = (string?)call["function"]?["name"],
                ["input"] = SceneTools.Parsed((string?)call["function"]?["arguments"] ?? "") ?? [],
            });
        return content;
    }

    /// <summary>An empty text is refused.</summary>
    private static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text.Trim().Length > 0 ? text : "(nothing)" };

    private static JsonObject? Picture(JsonObject part)
    {
        if ((string?)part["image_url"]?["url"] is not { } url || !url.StartsWith("data:", StringComparison.Ordinal)) return null;
        int semicolon = url.IndexOf(';'), comma = url.IndexOf(',');
        return new JsonObject
        {
            ["type"] = "image",
            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = url[5..semicolon], ["data"] = url[(comma + 1)..] },
        };
    }
}
