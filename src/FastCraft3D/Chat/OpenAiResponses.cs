using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>
/// OpenAI by its Responses API, and not by the chat format it gave the rest of the world: its newer
/// models refuse tools there unless they do without thinking, and some of them cannot.
///
/// Nothing is kept at OpenAI's end - "store" is off - so the whole talk goes with every question, with
/// what the model thought, encrypted, just as it came.
/// </summary>
internal sealed class OpenAiResponses(string? key, string address) : HostedAi(AiProvider.OpenAi, address, key)
{
    protected override string ChatUrl => Address + "/responses";

    public override async Task<AiAnswer> Ask(AiModel model, JsonArray messages, JsonArray tools, Action<string?> heard, CancellationToken stop)
    {
        using var answer = await Send(HttpMethod.Post, ChatUrl, Request(model, messages, tools), stop, stop);

        var items = new SortedDictionary<int, JsonObject>();
        var text = new StringBuilder();
        JsonObject? whole = null;
        await foreach (var part in Events(answer, stop))
        {
            switch ((string?)part["type"])
            {
                case "response.output_item.added":
                    // One message and then another: remarks on the way, and the answer.
                    if ((string?)part["item"]?["type"] == "message" && text.Length > 0) text.Append("\n\n");
                    heard(Spoken(text.ToString()));
                    break;

                case "response.output_text.delta" or "response.refusal.delta":
                    text.Append((string?)part["delta"]);
                    heard(Spoken(text.ToString()));
                    break;

                case "response.output_item.done" when part["item"] is JsonObject item:
                    items[Whole(part["output_index"])] = item.DeepClone().AsObject();
                    break;

                case "response.completed" or "response.incomplete":
                    whole = part["response"] as JsonObject;
                    break;

                case "response.failed":
                    throw new AiException($"{Name} says: {(part["response"]?["error"] is { } error ? Said(error) : "the answer failed.")}");

                case "error":
                    throw new AiException($"{Name} says: {Said(part)}");
            }
        }
        if (whole is null) throw new AiException($"{Name} broke off in the middle of the answer.");

        var made = items.Count > 0 ? items.Values.ToList() : (whole["output"] as JsonArray)?.OfType<JsonObject>().Select(o => o.DeepClone().AsObject()).ToList() ?? [];
        string words = string.Join("\n\n", made.Where(i => (string?)i["type"] == "message").Select(i =>
            string.Concat((i["content"] as JsonArray)?.Select(c => (string?)c!["text"] ?? (string?)c["refusal"]) ?? []).Trim()).Where(t => t.Length > 0));
        return new AiAnswer(words.Length > 0 ? words : text.ToString().Trim(),
            made.Where(i => (string?)i["type"] == "function_call")
                .Select(i => new AiCall((string?)i["call_id"] ?? "", (string?)i["name"] ?? "", (string?)i["arguments"] ?? "")).ToList(),
            (string?)whole["status"] == "incomplete",
            Whole(whole["usage"]?["input_tokens"]), Whole(whole["usage"]?["output_tokens"]),
            new JsonArray(made.Select(i => (JsonNode?)i).ToArray()));
    }

    /// <summary>The talk, kept in the chat format, as this one has it: a list of things said, thought, asked for and done.</summary>
    internal JsonObject Request(AiModel model, JsonArray messages, JsonArray tools)
    {
        string instructions = "";
        var talk = new JsonArray();
        foreach (var message in messages.OfType<JsonObject>())
        {
            string words = message["content"] is JsonValue said ? (string?)said ?? "" : "";
            switch ((string?)message["role"])
            {
                case "system": instructions = words; break;

                case "tool":
                    talk.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = (string?)message["tool_call_id"], ["output"] = words });
                    break;

                case "assistant" when IsMine(message, model) && message[OwnKey] is JsonArray { Count: > 0 } own:
                    foreach (var item in own) talk.Add(item?.DeepClone());
                    break;

                case "assistant":
                    if (words.Trim().Length > 0) talk.Add(new JsonObject { ["role"] = "assistant", ["content"] = words });
                    foreach (var call in (message["tool_calls"] as JsonArray)?.OfType<JsonObject>() ?? [])
                        talk.Add(new JsonObject
                        {
                            ["type"] = "function_call", ["call_id"] = (string?)call["id"],
                            ["name"] = (string?)call["function"]?["name"], ["arguments"] = (string?)call["function"]?["arguments"],
                        });
                    break;

                case "user":
                    talk.Add(new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = message["content"] is not JsonArray parts ? words : new JsonArray(parts.OfType<JsonObject>().Select(p => (JsonNode?)(
                            (string?)p["image_url"]?["url"] is { } url ? new JsonObject { ["type"] = "input_image", ["image_url"] = url }
                                : new JsonObject { ["type"] = "input_text", ["text"] = (string?)p["text"] ?? "" })).ToArray()),
                    });
                    break;
            }
        }

        return new JsonObject
        {
            ["model"] = model.Id,
            ["instructions"] = instructions,
            ["input"] = talk,
            // Not strict, and said so: left out, it is tried, and there every setting must be given each time.
            ["tools"] = new JsonArray(Tools(tools).Select(t => (JsonNode?)new JsonObject
            {
                ["type"] = "function", ["name"] = (string?)t!["function"]!["name"], ["description"] = (string?)t["function"]!["description"],
                ["parameters"] = t["function"]!["parameters"]!.DeepClone(), ["strict"] = false,
            }).ToArray()),
            ["stream"] = true,
            ["store"] = false,
            ["include"] = new JsonArray("reasoning.encrypted_content"),
        };
    }
}
