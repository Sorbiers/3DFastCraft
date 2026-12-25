using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>A language model LM Studio has on its disk.</summary>
/// <param name="Key">What it is loaded by.</param>
/// <param name="Vision">Whether it takes pictures.</param>
/// <param name="Tools">Whether it was trained to use tools.</param>
/// <param name="Most">The longest context it can be loaded with, in tokens; nought when not told.</param>
/// <param name="LoadedAs">What to ask it by while it is loaded; null while it is not.</param>
/// <param name="Context">The context it is loaded with; nought when it is not, or not told.</param>
internal sealed record LmModel(string Key, string Name, bool Vision, bool Tools, int Most, string? LoadedAs, int Context)
{
    public bool IsLoaded => LoadedAs is not null;

    /// <summary>As the list shows it.</summary>
    public string Label => Name + (IsLoaded ? " - loaded" : "") + (Tools ? "" : " (not made for tools)");
}

/// <summary>One call of a tool, as the model asked for it.</summary>
internal sealed record LmCall(string Id, string Name, string Arguments);

/// <param name="CutShort">It ran out of context, or of the length it may answer with.</param>
internal sealed record LmAnswer(string Text, IReadOnlyList<LmCall> Calls, bool CutShort);

/// <summary>What went wrong with LM Studio, in words for the person at the window.</summary>
internal sealed class LmStudioException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// LM Studio's local server: which models there are, loading one, and answers as they are written.
///
/// Its own list of models rather than the OpenAI-like one beside it, which names them and nothing
/// more: whether a model is loaded, with how long a context, and whether it sees pictures decide
/// what can be asked of it.
/// </summary>
internal sealed class LmStudio : IDisposable
{
    /// <summary>By number, as LM Studio shows it: "localhost" is tried as IPv6 first, where nothing listens, and that costs a wait on every connection.</summary>
    public const string DefaultAddress = "http://127.0.0.1:1234";

    // No timeout of its own: a large model on a slow computer reads the question for minutes.
    private readonly HttpClient http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public LmStudio(string? address) => Address = Tidied(address);

    public string Address { get; }

    /// <summary>Whether it runs on this computer, and what is said to it stays here.</summary>
    public bool IsHere => Uri.TryCreate(Address, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>An address as people give one: without the http, or with the /v1 other programs want.</summary>
    internal static string Tidied(string? address)
    {
        string text = (address ?? "").Trim().TrimEnd('/');
        if (text.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) text = text[..^3].TrimEnd('/');
        if (text.Length == 0) return DefaultAddress;
        return text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
    }

    public async Task<IReadOnlyList<LmModel>> Models(CancellationToken stop = default)
    {
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(TimeSpan.FromSeconds(8));
        using var answer = await Send(HttpMethod.Get, "/api/v1/models", null, soon.Token, stop);
        var told = Read(await answer.Content.ReadAsStringAsync(stop));

        // An LM Studio from before this list answers "unexpected endpoint", and calls that a success.
        if (told?["models"] is not JsonArray models)
            throw new LmStudioException($"What answers at {Address} is not LM Studio 0.4 or newer. Update LM Studio, or check the address in Settings, AI.");

        return models.OfType<JsonObject>().Where(m => (string?)m["type"] == "llm").Select(m =>
        {
            var able = m["capabilities"] as JsonObject;
            var loaded = (m["loaded_instances"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
            string key = (string?)m["key"] ?? "";
            return new LmModel(key, (string?)m["display_name"] ?? key,
                (bool?)able?["vision"] ?? false, (bool?)able?["trained_for_tool_use"] ?? false,
                Whole(m["max_context_length"]), (string?)loaded?["id"], Whole(loaded?["config"]?["context_length"]));
        }).OrderByDescending(m => m.IsLoaded).ThenByDescending(m => m.Tools).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Loads a model. With a context asked for: left to LM Studio it is 4096, less than the tools take to describe.</summary>
    public async Task Load(string key, int context, CancellationToken stop)
    {
        using var answer = await Send(HttpMethod.Post, "/api/v1/models/load",
            new JsonObject { ["model"] = key, ["context_length"] = context }, stop, stop);
    }

    /// <summary>Asks, and hears the answer as it is written.</summary>
    /// <param name="heard">Given all the text so far each time more comes; null while the model is still thinking.</param>
    public async Task<LmAnswer> Ask(JsonObject question, Action<string?> heard, CancellationToken stop)
    {
        question["stream"] = true;
        using var answer = await Send(HttpMethod.Post, "/v1/chat/completions", question, stop, stop);
        using var lines = new StreamReader(await answer.Content.ReadAsStreamAsync(stop));

        var text = new StringBuilder();
        var calls = new List<(string Id, StringBuilder Name, StringBuilder Arguments)>();
        string? ended = null;
        try
        {
            while (await lines.ReadLineAsync(stop) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string data = line[5..].Trim();
                if (data == "[DONE]") break;
                if (Read(data) is not JsonObject part) continue;
                if (part["error"] is { } error) throw new LmStudioException("LM Studio says: " + Said(error));
                if ((part["choices"] as JsonArray)?.FirstOrDefault() is not JsonObject choice) continue;

                ended = (string?)choice["finish_reason"] ?? ended;
                if (choice["delta"] is not JsonObject delta) continue;
                if ((string?)delta["content"] is { Length: > 0 } more)
                {
                    text.Append(more);
                    heard(Spoken(text.ToString()));
                }
                else heard(text.Length > 0 ? Spoken(text.ToString()) : null);

                foreach (var piece in (delta["tool_calls"] as JsonArray)?.OfType<JsonObject>() ?? [])
                {
                    // The name and the arguments come in pieces, told apart by their number.
                    int at = piece["index"] is { } index ? (int)index : calls.Count;
                    while (calls.Count <= at) calls.Add(("", new(), new()));
                    if ((string?)piece["id"] is { Length: > 0 } id) calls[at] = calls[at] with { Id = id };
                    calls[at].Name.Append((string?)piece["function"]?["name"]);
                    calls[at].Arguments.Append((string?)piece["function"]?["arguments"]);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException && !stop.IsCancellationRequested)
        {
            throw new LmStudioException("LM Studio broke off in the middle of the answer. Perhaps the model was unloaded.", ex);
        }

        return new LmAnswer(Spoken(text.ToString()) ?? "",
            calls.Where(c => c.Name.Length > 0)
                .Select((c, i) => new LmCall(c.Id.Length > 0 ? c.Id : $"call_{Guid.NewGuid():N}", c.Name.ToString(), c.Arguments.ToString())).ToList(),
            ended == "length");
    }

    /// <summary>
    /// The answer without what the model said to itself first, which LM Studio leaves in the text of
    /// models it does not know to split. Null while there is nothing else yet.
    /// </summary>
    internal static string? Spoken(string text)
    {
        string from = text.TrimStart();
        if (from.StartsWith("<think>", StringComparison.Ordinal))
        {
            int end = from.IndexOf("</think>", StringComparison.Ordinal);
            if (end < 0) return null;
            from = from[(end + "</think>".Length)..];
        }
        return from.Trim() is { Length: > 0 } said ? said : null;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, JsonObject? body, CancellationToken wait, CancellationToken stop)
    {
        HttpResponseMessage answer;
        try
        {
            using var message = new HttpRequestMessage(method, Address + path);
            if (body is not null) message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            answer = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, wait);
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException or NotSupportedException
                                   || ex is OperationCanceledException && !stop.IsCancellationRequested)
        {
            throw new LmStudioException($"LM Studio does not answer at {Address}. Open LM Studio, go to Developer and start its server.", ex);
        }

        if (answer.IsSuccessStatusCode) return answer;
        using (answer)
        {
            if (answer.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new LmStudioException("LM Studio asks for a key, which the chat has no way to give. Turn off \"Require authentication\" in its server settings.");
            string told = await answer.Content.ReadAsStringAsync(stop);
            throw new LmStudioException($"LM Studio says: {(Read(told)?["error"] is { } error ? Said(error) : told.Length > 0 ? told : answer.ReasonPhrase)}");
        }
    }

    private static string Said(JsonNode error)
    {
        string text = error is JsonObject { } o && o["message"] is { } message ? message.ToString() : error.ToString();
        return text.Length > 400 ? text[..400] + "..." : text;
    }

    private static JsonNode? Read(string json)
    {
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static int Whole(JsonNode? number) => number?.GetValueKind() == JsonValueKind.Number ? (int)(double)number : 0;

    public void Dispose() => http.Dispose();
}
