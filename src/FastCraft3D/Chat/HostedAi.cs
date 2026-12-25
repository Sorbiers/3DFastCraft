using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FastCraft3D.Chat;

/// <summary>Who answers in the chat. The names are kept in the settings file, so they stay as they are.</summary>
public enum AiProvider { LmStudio, OpenAi, Gemini, Claude, Other }

/// <summary>A service on the internet, reached with the person's own key and paid for by them.</summary>
internal abstract class HostedServer(string address, string? key) :
    // No redirects: they would carry the key on to wherever they pointed.
    AiServer(new SocketsHttpHandler { AllowAutoRedirect = false })
{
    /// <summary>With the version at its end and no stroke after it.</summary>
    protected string Address { get; } = address;
    protected string? Key { get; } = key;

    public override bool IsHere => false;
    public override bool IsPaid => !IsHere && !string.IsNullOrEmpty(Key);
    public override string Place => Address;
    public override string NoModels => $"{Name} lists no model that can work in the chat.";
    public override string NoneChosen => "Choose a model in the list. The larger ones do better with the tools, and cost more.";
    protected override string Silent => $"{Name} cannot be reached. Check the internet connection.";

    /// <summary>What is wrong with how it is set up, before anything is sent; null when nothing is.</summary>
    public virtual string? Unready => string.IsNullOrEmpty(Key) ? $"{Name} needs a key of yours. Add it in Settings, AI." : null;

    protected override void Sign(HttpRequestMessage message)
    {
        if (Unready is { } wrong) throw new AiException(wrong);
        if (!string.IsNullOrEmpty(Key)) Sign(message, Key);
    }

    protected virtual void Sign(HttpRequestMessage message, string key) => message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

    protected override string? Refused(HttpStatusCode status, string said) => status switch
    {
        // Not in its own words, some of which quote the key.
        HttpStatusCode.Unauthorized => $"{Name} does not accept the key. Check it in Settings, AI.",
        HttpStatusCode.TooManyRequests => $"{Name} will not answer more just now: too much was asked in a short time, or the key has no credit left. It says: {said}",
        _ => null,
    };

    /// <summary>Whatever it says, never with the key in it.</summary>
    protected override string Said(JsonNode error) => string.IsNullOrEmpty(Key) ? base.Said(error) : base.Said(error).Replace(Key, "***");
}

/// <summary>Google's Gemini, and whatever else takes OpenAI's chat format at an address the person gives. OpenAI itself is <see cref="OpenAiResponses"/>.</summary>
internal partial class HostedAi : HostedServer
{
    private readonly AiProvider provider;

    private protected HostedAi(AiProvider provider, string address, string? key) : base(address, key) => this.provider = provider;

    public static HostedAi OpenAi(string? key, string address = "https://api.openai.com/v1") => new OpenAiResponses(key, address);
    public static HostedAi Gemini(string? key, string address = "https://generativelanguage.googleapis.com/v1beta/openai") => new(AiProvider.Gemini, address, key);
    public static HostedAi Other(string? address, string? key) => new(AiProvider.Other, Tidied(address), key);

    public override string Name => provider switch
    {
        AiProvider.OpenAi => "OpenAI",
        AiProvider.Gemini => "Gemini",
        _ => Uri.TryCreate(Address, UriKind.Absolute, out var uri) ? uri.Host : "The other service",
    };

    /// <summary>Ollama and its like, at an address on this computer.</summary>
    public override bool IsHere => provider == AiProvider.Other && Uri.TryCreate(Address, UriKind.Absolute, out var uri) && uri.IsLoopback;

    protected override string ChatUrl => Address + "/chat/completions";
    protected override string Silent => provider == AiProvider.Other ? $"Nothing answers at {Address}. Check the address in Settings, AI." : base.Silent;

    public override string? Unready
    {
        get
        {
            if (provider != AiProvider.Other) return base.Unready;
            if (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                return "Give the address of the service in Settings, AI.";
            return uri.Scheme == "http" && !uri.IsLoopback && !string.IsNullOrEmpty(Key)
                ? "The key would be sent unencrypted to an http address. Use an https one, or forget the key in Settings, AI." : null;
        }
    }

    /// <summary>An address as people give one. With nothing after the host, the version nearly all of them have.</summary>
    internal static string Tidied(string? address)
    {
        string text = (address ?? "").Trim().TrimEnd('/');
        foreach (string end in new[] { "/chat/completions", "/models" })
            if (text.EndsWith(end, StringComparison.OrdinalIgnoreCase)) text = text[..^end.Length];
        if (text.Length == 0) return "";
        if (!text.Contains("://", StringComparison.Ordinal))
            text = (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || char.IsAsciiDigit(text[0]) ? "http://" : "https://") + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.AbsolutePath == "/" ? text.TrimEnd('/') + "/v1" : text;
    }

    [GeneratedRegex(@"-\d{4}-\d{2}-\d{2}$")]
    private static partial Regex Dated();

    // Their lists name every model they have, and say of none what it is for.
    private static readonly string[] NotForTalk =
        ["audio", "realtime", "transcribe", "tts", "image", "embedding", "instruct", "search", "moderation", "live", "robotics", "computer-use", "translate"];

    public override async Task<IReadOnlyList<AiModel>> Models(CancellationToken stop = default)
    {
        if ((await Get(Address + "/models", stop) as JsonObject)?["data"] is not JsonArray list)
            throw new AiException($"{Name} did not answer with a list of models. Check the address in Settings, AI.");

        var all = list.OfType<JsonObject>().Select(m => (Id: Bare((string?)m["id"] ?? ""), Told: m)).Where(m => m.Id.Length > 0).ToList();
        if (provider == AiProvider.Other)
            return all.Where(m => m.Told["supported_parameters"] is not JsonArray takes || Has(takes, "tools"))
                .Select(m => new AiModel(m.Id, (string?)m.Told["name"] ?? m.Id, m.Told["architecture"]?["input_modalities"] is JsonArray sees && Has(sees, "image"),
                    true, 0, null, Whole(m.Told["context_length"]), Hosted: true))
                .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var ids = all.Select(m => m.Id).ToHashSet();
        return all.Where(m => provider == AiProvider.Gemini ? m.Id.StartsWith("gemini", StringComparison.Ordinal) : Talks().IsMatch(m.Id))
            .Where(m => !NotForTalk.Any(m.Id.Contains))
            // The same model again by the day it came out.
            .Where(m => !(Dated().IsMatch(m.Id) && ids.Contains(Dated().Replace(m.Id, ""))))
            .OrderByDescending(m => Whole(m.Told["created"])).ThenByDescending(m => m.Id, StringComparer.Ordinal)
            .Select(m => new AiModel(m.Id, m.Id, true, true, 0, null, 0, Hosted: true)).ToList();

        static string Bare(string id) => id.StartsWith("models/", StringComparison.Ordinal) ? id["models/".Length..] : id;
        static bool Has(JsonArray list, string word) => list.Any(v => (string?)v == word);
    }

    // The 3.5s neither see pictures nor keep to so many tools.
    [GeneratedRegex(@"^(gpt-(?!3)|chatgpt-|o\d)")]
    private static partial Regex Talks();

    protected override JsonArray Tools(JsonArray tools)
    {
        var plain = base.Tools(tools);
        foreach (var tool in plain) Plainly(tool!["function"]!["parameters"], provider == AiProvider.Gemini);
        return plain;
    }

    /// <summary>
    /// A schema with nothing in it that is only for a program: what may be null is what may be left
    /// out, which "required" says already. Google's reads fewer of the words than the others do.
    /// </summary>
    internal static void Plainly(JsonNode? schema, bool fewer)
    {
        if (schema is JsonArray list)
        {
            foreach (var one in list) Plainly(one, fewer);
            return;
        }
        if (schema is not JsonObject o) return;

        if (o["type"] is JsonArray kinds && kinds.FirstOrDefault(k => (string?)k != "null") is { } kind) o["type"] = (string?)kind;
        // Not the names of the settings themselves, which stand one level further in.
        foreach (string word in fewer ? new[] { "$schema", "default", "title", "additionalProperties" } : ["$schema", "default"])
            if (o[word] is not JsonObject { Count: > 0 } || word == "additionalProperties") o.Remove(word);
        foreach (var (name, value) in o.ToList())
            if (name == "properties" && value is JsonObject settings) foreach (var (_, setting) in settings) Plainly(setting, fewer);
            else if (name is "items" or "anyOf" or "oneOf" or "allOf" or "additionalProperties") Plainly(value, fewer);
    }
}
