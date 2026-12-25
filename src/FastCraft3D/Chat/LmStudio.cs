using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>
/// LM Studio's local server: which models there are, loading one, and answers as they are written.
///
/// Its own list of models rather than the OpenAI-like one beside it, which names them and nothing
/// more: whether a model is loaded, with how long a context, and whether it sees pictures decide
/// what can be asked of it.
/// </summary>
internal sealed class LmStudio(string? address) : AiServer(new SocketsHttpHandler { UseProxy = false })
{
    /// <summary>By number, as LM Studio shows it: "localhost" is tried as IPv6 first, where nothing listens, and that costs a wait on every connection.</summary>
    public const string DefaultAddress = "http://127.0.0.1:1234";

    public string Address { get; } = Tidied(address);

    public override string Name => "LM Studio";
    public override bool IsHere => Uri.TryCreate(Address, UriKind.Absolute, out var uri) && uri.IsLoopback;
    public override string Place => Address;
    public override string NoModels => "LM Studio has no language model yet. Download one there first.";
    public override string NoneChosen => "No model is loaded in LM Studio. Choose one in the list, and it is loaded with your first question.";
    protected override string ChatUrl => Address + "/v1/chat/completions";
    protected override string Silent => $"LM Studio does not answer at {Address}. Open LM Studio, go to Developer and start its server.";

    protected override string? Refused(HttpStatusCode status, string said) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
        ? "LM Studio asks for a key, which the chat has no way to give. Turn off \"Require authentication\" in its server settings." : null;

    /// <summary>An address as people give one: without the http, or with the /v1 other programs want.</summary>
    internal static string Tidied(string? address)
    {
        string text = (address ?? "").Trim().TrimEnd('/');
        if (text.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) text = text[..^3].TrimEnd('/');
        if (text.Length == 0) return DefaultAddress;
        return text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
    }

    public override async Task<IReadOnlyList<AiModel>> Models(CancellationToken stop = default)
    {
        // An LM Studio from before this list answers "unexpected endpoint", and calls that a success.
        if ((await Get(Address + "/api/v1/models", stop) as JsonObject)?["models"] is not JsonArray models)
            throw new AiException($"What answers at {Address} is not LM Studio 0.4 or newer. Update LM Studio, or check the address in Settings, AI.");

        return models.OfType<JsonObject>().Where(m => (string?)m["type"] == "llm").Select(m =>
        {
            var able = m["capabilities"] as JsonObject;
            var loaded = (m["loaded_instances"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
            string key = (string?)m["key"] ?? "";
            return new AiModel(key, (string?)m["display_name"] ?? key,
                (bool?)able?["vision"] ?? false, (bool?)able?["trained_for_tool_use"] ?? false,
                Whole(m["max_context_length"]), (string?)loaded?["id"], Whole(loaded?["config"]?["context_length"]));
        }).OrderByDescending(m => m.IsLoaded).ThenByDescending(m => m.Tools).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// LM Studio loads a model with 4096 tokens unless told otherwise, and one given more than fits
    /// loses the start of it - the instructions - without a word, so that is refused here with what to
    /// do about it.
    /// </summary>
    public override async Task<AiModel> Ready(AiModel model, int needed, int wanted, Action<string> doing, CancellationToken stop)
    {
        if (!model.IsLoaded)
        {
            if (model.Most > 0 && model.Most < needed)
                throw new AiException($"{model.Name} takes {model.Most:N0} tokens at most, and the tools need about {needed:N0}. Choose another model.");
            doing($"Loading {model.Name}. This can take a minute...");
            using (await Send(HttpMethod.Post, Address + "/api/v1/models/load",
                       new JsonObject { ["model"] = model.Key, ["context_length"] = model.Most > 0 ? Math.Min(model.Most, wanted) : wanted }, stop, stop)) { }
            model = (await Models(stop)).FirstOrDefault(m => m.Key == model.Key && m.IsLoaded)
                    ?? throw new AiException($"LM Studio did not load {model.Name}.");
        }

        return model.Context == 0 || model.Context >= needed ? model : throw new AiException(
            $"{model.Name} is loaded with a context of {model.Context:N0} tokens, and the tools need about {needed:N0}. " +
            $"Eject it in LM Studio and ask again: the chat then loads it with {wanted:N0}.");
    }
}
