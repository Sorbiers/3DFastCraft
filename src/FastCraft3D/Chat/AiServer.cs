using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>A language model somebody has: LM Studio on its disk, or a company behind a key.</summary>
/// <param name="Key">What it is asked for by.</param>
/// <param name="Vision">Whether it takes pictures.</param>
/// <param name="Tools">Whether it was trained to use tools.</param>
/// <param name="Most">The longest context it can have, in tokens; nought when not told.</param>
/// <param name="LoadedAs">In LM Studio, what to ask it by while it is loaded; null while it is not.</param>
/// <param name="Context">The context it has now; nought when not told.</param>
/// <param name="Hosted">On somebody else's computer, where there is nothing to load.</param>
/// <param name="MostOut">The longest answer it may give, in tokens; nought when not told.</param>
internal sealed record AiModel(string Key, string Name, bool Vision, bool Tools, int Most, string? LoadedAs, int Context, bool Hosted = false, int MostOut = 0)
{
    public bool IsLoaded => LoadedAs is not null;
    public string Id => LoadedAs ?? Key;

    /// <summary>As the list shows it.</summary>
    public string Label => Name + (IsLoaded ? " - loaded" : "") + (Tools ? "" : " (not made for tools)");
}

/// <summary>One call of a tool, as the model asked for it.</summary>
internal sealed record AiCall(string Id, string Name, string Arguments);

/// <param name="CutShort">It ran out of context, or of the length it may answer with.</param>
/// <param name="Read">Tokens it was given, those it had kept from before among them.</param>
/// <param name="Written">Tokens it answered with, its thinking among them.</param>
/// <param name="Own">
/// What the service sent beside words and calls and wants back as it was with the next question: Claude's
/// and Gemini's signed thoughts. Nothing here reads it.
/// </param>
internal sealed record AiAnswer(string Text, IReadOnlyList<AiCall> Calls, bool CutShort, int Read = 0, int Written = 0, JsonNode? Own = null);

/// <summary>What went wrong with an AI service, in words for the person at the window.</summary>
internal sealed class AiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Somewhere a model answers. What is common to them is here, and that is most of it: nearly all take
/// OpenAI's chat format, LM Studio and Google among them.
/// </summary>
internal abstract class AiServer(HttpMessageHandler handler) : IDisposable
{
    /// <summary>Where a message keeps <see cref="AiAnswer.Own"/>, and whose it is. Never sent as it stands.</summary>
    public const string OwnKey = "_own", OwnerKey = "_owner";

    // No timeout of its own: a large model on a slow computer reads the question for minutes.
    private readonly HttpClient http = new(handler) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>What it is called to the person.</summary>
    public abstract string Name { get; }

    /// <summary>Whether it runs on this computer, and what is said to it stays here.</summary>
    public abstract bool IsHere { get; }

    /// <summary>Whether the person pays by the token.</summary>
    public virtual bool IsPaid => false;

    /// <summary>Who and where: another is somebody else, to be told nothing of what was said before.</summary>
    public abstract string Place { get; }

    /// <summary>What to do when no model has been chosen.</summary>
    public abstract string NoneChosen { get; }

    public abstract string NoModels { get; }

    protected abstract string ChatUrl { get; }

    public abstract Task<IReadOnlyList<AiModel>> Models(CancellationToken stop = default);

    /// <summary>The model ready to be asked, with room for the tools: loaded, where there is anything to load.</summary>
    /// <param name="needed">The tokens the instructions, the tools and an answer take.</param>
    /// <param name="wanted">The context to load it with.</param>
    public virtual Task<AiModel> Ready(AiModel model, int needed, int wanted, Action<string> doing, CancellationToken stop) =>
        model.Context == 0 || model.Context >= needed ? Task.FromResult(model)
            : throw new AiException($"{model.Name} takes {model.Context:N0} tokens at most, and the tools need about {needed:N0}. Choose another model.");

    /// <summary>What goes on every request: the key.</summary>
    protected virtual void Sign(HttpRequestMessage message) { }

    /// <summary>What it says when it cannot be reached at all.</summary>
    protected abstract string Silent { get; }

    /// <summary>What is said for an answer that is a refusal, when there are better words for it than its own.</summary>
    protected virtual string? Refused(HttpStatusCode status, string said) => null;

    /// <summary>The tools as this service takes them.</summary>
    protected virtual JsonArray Tools(JsonArray tools) => tools.DeepClone().AsArray();

    /// <summary>Asks, and hears the answer as it is written.</summary>
    /// <param name="heard">Given all the text so far each time more comes; null while the model is still thinking.</param>
    public virtual async Task<AiAnswer> Ask(AiModel model, JsonArray messages, JsonArray tools, Action<string?> heard, CancellationToken stop)
    {
        var body = new JsonObject
        {
            ["model"] = model.Id, ["messages"] = Mine(messages, model), ["tools"] = Tools(tools),
            ["stream"] = true, ["stream_options"] = new JsonObject { ["include_usage"] = true },
        };
        using var answer = await Send(HttpMethod.Post, ChatUrl, body, stop, stop);
        var text = new StringBuilder();
        var calls = new List<Piece>();
        string? ended = null;
        int read = 0, written = 0;
        await foreach (var part in Events(answer, stop))
        {
            if (part["usage"] is JsonObject usage) (read, written) = (Whole(usage["prompt_tokens"]), Whole(usage["completion_tokens"]));
            if ((part["choices"] as JsonArray)?.FirstOrDefault() is not JsonObject choice) continue;

            ended = (string?)choice["finish_reason"] ?? ended;
            if (choice["delta"] is not JsonObject delta) continue;
            if ((string?)delta["content"] is { Length: > 0 } more) text.Append(more);
            heard(text.Length > 0 ? Spoken(text.ToString()) : null);

            foreach (var piece in (delta["tool_calls"] as JsonArray)?.OfType<JsonObject>() ?? []) Add(calls, piece);
        }

        var asked = calls.Where(c => c.Name.Length > 0).ToList();
        return new AiAnswer(Spoken(text.ToString()) ?? "",
            asked.Select(c => new AiCall(c.Id.Length > 0 ? c.Id : $"call_{Guid.NewGuid():N}", c.Name.ToString(), c.Arguments.ToString())).ToList(),
            ended == "length", read, written,
            asked.Any(c => c.Beside.Count > 0) ? new JsonArray(asked.Select(c => (JsonNode?)c.Beside).ToArray()) : null);
    }

    private sealed class Piece
    {
        public string Id = "";
        public readonly StringBuilder Name = new(), Arguments = new();

        /// <summary>What the service put on the call that is none of the format's.</summary>
        public readonly JsonObject Beside = [];
    }

    /// <summary>The name and the arguments of a call come in pieces, told apart by their number - or whole and all numbered nought.</summary>
    private static void Add(List<Piece> calls, JsonObject piece)
    {
        string id = (string?)piece["id"] ?? "";
        int at = piece["index"] is JsonValue index ? Whole(index) : calls.Count;
        if (at < calls.Count && id.Length > 0 && calls[at].Id.Length > 0 && calls[at].Id != id) at = calls.Count;
        while (calls.Count <= at) calls.Add(new());

        var call = calls[at];
        if (id.Length > 0) call.Id = id;
        call.Name.Append((string?)piece["function"]?["name"]);
        call.Arguments.Append((string?)piece["function"]?["arguments"]);
        foreach (var (name, value) in piece)
            if (name is not ("index" or "id" or "type" or "function") && value is not null) call.Beside[name] = value.DeepClone();
    }

    /// <summary>The talk as it is sent, with what this service sent itself put back where it was and what others did left out.</summary>
    private JsonArray Mine(JsonArray messages, AiModel model)
    {
        var sent = new JsonArray();
        foreach (var message in messages.OfType<JsonObject>())
        {
            var one = message.DeepClone().AsObject();
            var own = IsMine(one, model) ? one[OwnKey] as JsonArray : null;
            if (own is not null && one["tool_calls"] is JsonArray calls)
                for (int i = 0; i < Math.Min(own.Count, calls.Count); i++)
                    foreach (var (name, value) in own[i] as JsonObject ?? []) calls[i]![name] = value?.DeepClone();
            one.Remove(OwnKey);
            one.Remove(OwnerKey);
            sent.Add(one);
        }
        return sent;
    }

    /// <summary>Signed for one model, and refused from another.</summary>
    protected bool IsMine(JsonObject message, AiModel model) => (string?)message[OwnerKey] == Owner(model);

    public string Owner(AiModel model) => $"{Name}|{model.Key}";

    /// <summary>
    /// The answer without what the model said to itself first, which some servers leave in the text of
    /// models they do not know to split. Null while there is nothing else yet.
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

    /// <summary>What is sent as it is written, a JSON object at a time.</summary>
    protected async IAsyncEnumerable<JsonObject> Events(HttpResponseMessage answer, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken stop)
    {
        using var lines = new StreamReader(await answer.Content.ReadAsStreamAsync(stop));
        while (true)
        {
            string? line;
            try { line = await lines.ReadLineAsync(stop); }
            catch (Exception ex) when (ex is IOException or HttpRequestException && !stop.IsCancellationRequested)
            {
                throw new AiException($"{Name} broke off in the middle of the answer.", ex);
            }
            if (line is null) yield break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]") yield break;
            if (Parsed(data) is not JsonObject part) continue;
            if (part["error"] is { } error) throw new AiException($"{Name} says: {Said(error)}");
            yield return part;
        }
    }

    protected async Task<JsonNode?> Get(string url, CancellationToken stop)
    {
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(TimeSpan.FromSeconds(IsHere ? 8 : 20));
        using var answer = await Send(HttpMethod.Get, url, null, soon.Token, stop);
        return Parsed(await answer.Content.ReadAsStringAsync(stop));
    }

    /// <param name="wait">How long to wait for it to begin answering.</param>
    protected async Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonObject? body, CancellationToken wait, CancellationToken stop)
    {
        HttpResponseMessage answer;
        try
        {
            using var message = new HttpRequestMessage(method, url);
            Sign(message);
            if (body is not null) message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            answer = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, wait);
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException or NotSupportedException or FormatException
                                   || ex is OperationCanceledException && !stop.IsCancellationRequested)
        {
            throw new AiException(Silent, ex);
        }

        if (answer.IsSuccessStatusCode) return answer;
        using (answer)
        {
            string told = await answer.Content.ReadAsStringAsync(stop);
            var read = Parsed(told);
            // Google wraps it in a list.
            if (read is JsonArray { Count: > 0 } list) read = list[0];
            string said = (read as JsonObject)?["error"] is { } error ? Said(error) : told.Length is > 0 and < 400 ? told : answer.ReasonPhrase ?? "";
            throw new AiException(Refused(answer.StatusCode, said) ?? $"{Name} says: {said}");
        }
    }

    protected virtual string Said(JsonNode error)
    {
        string text = error is JsonObject o && o["message"] is { } message ? message.ToString() : error.ToString();
        return text.Length > 400 ? text[..400] + "..." : text;
    }

    protected static JsonNode? Parsed(string json)
    {
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    protected static int Whole(JsonNode? number) => number?.GetValueKind() == JsonValueKind.Number ? (int)Math.Min((double)number, int.MaxValue) : 0;

    public void Dispose() => http.Dispose();
}
