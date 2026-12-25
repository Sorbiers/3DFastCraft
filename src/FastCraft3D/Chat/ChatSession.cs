using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using FastCraft3D.Mcp;

namespace FastCraft3D.Chat;

internal enum ChatKind { Person, Model, Step, Note, Fault }

/// <summary>One thing in the chat: what somebody said, or a step the model took.</summary>
internal sealed class ChatLine(ChatKind kind, string text = "") : INotifyPropertyChanged
{
    private string text = text;
    private string? detail;
    private bool running, failed;

    public ChatKind Kind { get; } = kind;
    public string Text { get => text; set => Set(ref text, value); }

    /// <summary>For a step: what was asked for and what came back.</summary>
    public string? Detail { get => detail; set => Set(ref detail, value); }

    public bool Running { get => running; set => Set(ref running, value); }
    public bool Failed { get => failed; set => Set(ref failed, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }
}

/// <summary>
/// A talk with a model in LM Studio about the scene in the window. The model may use the tools: each
/// round it says something, or asks for tools, is given what came of them, and goes on until it has
/// said all it has to. What it changed is then one step to undo.
///
/// Made and used on the window's thread. Kept in memory only: it is about the scene as it stood.
/// </summary>
internal sealed class ChatSession(Func<LmStudio> connect, Func<Task<SceneTools>> open) : INotifyPropertyChanged, IAsyncDisposable
{
    /// <summary>Rounds of tools in one answer. A model that has lost its way goes round for ever.</summary>
    internal const int MostRounds = 30;

    /// <summary>What a model is loaded with when the chat loads it.</summary>
    internal const int WantedContext = 16384;

    /// <summary>Left free for the talk and the answer, over and above what the tools take to describe.</summary>
    private const int Room = 3000;

    private const string Manner = """
        You are the assistant in the side panel of 3DFastCraft, a 3D modelling app for 3D printing. The person sees
        the same scene in the window and watches each step you take. Answer in the person's language, briefly and in
        plain words: they are a hobbyist, not a CAD expert.

        - Asked a question, answer it and change nothing. Asked for a change, make it with the tools; do not only
          describe how.
        - "This", "it" or "the part" means what is SELECTED. If it is not clear which part is meant, ask.
        - Never say something is done unless a tool answered that it was. If it was refused, say why.
        - Do only what was asked. When done, say in a sentence or two what changed.
        - You cannot save, open, import or export files: the person does that with the app's own buttons.
        - All you change in one answer is undone by one Ctrl+Z.

        How the app and its tools work follows. Only the tools you were given exist here, whatever it names.


        """;

    private readonly List<JsonObject> said = [];
    private SceneTools? tools;
    private CancellationTokenSource? stopping;
    private bool answering;
    private string? doing;

    public ObservableCollection<ChatLine> Lines { get; } = [];

    /// <summary>Whether a tool's panel is open in the window, which a model would press buttons in as if it were its own.</summary>
    public Func<bool> ToolIsOpen { get; init; } = () => false;

    private bool leftOpen;

    public bool IsAnswering { get => answering; private set => Set(ref answering, value); }

    /// <summary>What it is at now: loading, reading, thinking. Null when there is nothing to say.</summary>
    public string? Doing { get => doing; private set => Set(ref doing, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }

    public async Task<IReadOnlyList<LmModel>> Models()
    {
        using var studio = connect();
        return await studio.Models();
    }

    /// <summary>Which of them is used: the one chosen while there is one, or else the first that is loaded.</summary>
    internal static LmModel? Pick(IReadOnlyList<LmModel> models, string? chosen) =>
        models.FirstOrDefault(m => m.Key == chosen) ?? models.FirstOrDefault(m => m.IsLoaded);

    public void Stop()
    {
        if (stopping is not { IsCancellationRequested: false } running) return;
        Doing = "Stopping...";
        running.Cancel();
    }

    public void StartAgain()
    {
        if (IsAnswering) return;
        said.Clear();
        Lines.Clear();
        leftOpen = false;
    }

    /// <summary>Says something to the model and waits for all it does about it. Never throws: what goes wrong is a line in the chat.</summary>
    /// <param name="chosen">The model asked for by its key, or null for the one that is loaded.</param>
    public async Task Send(string text, string? chosen)
    {
        text = text.Trim();
        if (IsAnswering || text.Length == 0) return;

        Lines.Add(new(ChatKind.Person, text));
        if (ToolIsOpen() && !leftOpen)
        {
            Lines.Add(new(ChatKind.Note, "A tool is open. Apply or cancel it first, then ask again."));
            return;
        }

        IsAnswering = true;
        using var stop = stopping = new CancellationTokenSource();
        int from = said.Count;
        bool begun = false;
        try
        {
            using var studio = connect();
            Doing = "Connecting to LM Studio...";
            tools ??= await open();
            var model = await Ready(studio, chosen, stop.Token);
            said.Add(new JsonObject { ["role"] = "user", ["content"] = text });
            await tools.BeginAnswer();
            begun = true;
            await Answer(studio, model, stop.Token);
        }
        catch (OperationCanceledException) { Lines.Add(new(ChatKind.Note, "Stopped.")); }
        catch (LmStudioException ex) { Lines.Add(new(ChatKind.Fault, ex.Message)); }
        catch (Exception ex) { Lines.Add(new(ChatKind.Fault, "Something went wrong: " + ex.GetBaseException().Message)); }
        finally
        {
            foreach (var line in Lines.Where(l => l.Running)) line.Running = false;
            Finish(from);
            if (begun) await Close(text);
            leftOpen = ToolIsOpen();
            stopping = null;
            Doing = null;
            IsAnswering = false;
        }
    }

    /// <summary>
    /// The chosen model, loaded, with room for the tools. LM Studio loads a model with 4096 tokens
    /// unless told otherwise, and one given more than fits loses the start of it - the instructions -
    /// without a word, so that is refused here with what to do about it.
    /// </summary>
    private async Task<LmModel> Ready(LmStudio studio, string? chosen, CancellationToken stop)
    {
        var models = await studio.Models(stop);
        if (models.Count == 0) throw new LmStudioException("LM Studio has no language model yet. Download one there first.");
        var model = Pick(models, chosen) ?? throw new LmStudioException("No model is loaded in LM Studio. Choose one in the list above, and it is loaded for you.");

        int needed = Tokens(Instructions.Length + tools!.Described(model.Vision).ToJsonString().Length) + Room;
        if (!model.IsLoaded)
        {
            if (model.Most > 0 && model.Most < needed)
                throw new LmStudioException($"{model.Name} takes {model.Most:N0} tokens at most, and the tools need about {needed:N0}. Choose another model.");
            Doing = $"Loading {model.Name}. This can take a minute...";
            await studio.Load(model.Key, model.Most > 0 ? Math.Min(model.Most, WantedContext) : WantedContext, stop);
            model = (await studio.Models(stop)).FirstOrDefault(m => m.Key == model.Key && m.IsLoaded)
                    ?? throw new LmStudioException($"LM Studio did not load {model.Name}.");
        }

        return model.Context == 0 || model.Context >= needed ? model : throw new LmStudioException(
            $"{model.Name} is loaded with a context of {model.Context:N0} tokens, and the tools need about {needed:N0}. " +
            $"Eject it in LM Studio and ask again: the chat then loads it with {WantedContext:N0}.");
    }

    internal static string Instructions => Manner + McpTools.Instructions;

    /// <summary>Near enough, and rather over than under: a token of English or JSON is three to four letters.</summary>
    private static int Tokens(int letters) => (int)(letters / 3.5);

    private async Task Answer(LmStudio studio, LmModel model, CancellationToken stop)
    {
        var described = tools!.Described(model.Vision);
        int room = Tokens(0) + (int)(((model.Context > 0 ? model.Context : WantedContext) - 1500) * 3.5) - Instructions.Length - described.ToJsonString().Length;
        string standing = await tools.Standing();
        var seen = new List<(string Type, string Data)>();

        for (int round = 0; round < MostRounds; round++)
        {
            stop.ThrowIfCancellationRequested();
            var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = Instructions });
            foreach (var message in Fitted(said, standing, room)) messages.Add(message);
            if (seen.Count > 0)
            {
                // A tool's answer can only be words, so what it drew is shown as if the person did.
                var shown = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "This is what view drew." });
                foreach (var (type, data) in seen)
                    shown.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{type};base64,{data}" } });
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = shown });
                seen.Clear();
            }

            var question = new JsonObject { ["model"] = model.LoadedAs, ["messages"] = messages, ["tools"] = described.DeepClone() };
            var answer = await Hear(studio, question, stop);

            var kept = new JsonObject { ["role"] = "assistant", ["content"] = answer.Text };
            if (answer.Calls.Count > 0)
                kept["tool_calls"] = new JsonArray(answer.Calls.Select(c => (JsonNode?)new JsonObject
                {
                    ["id"] = c.Id,
                    ["type"] = "function",
                    // Sent back as it came, broken JSON made LM Studio refuse the whole talk from then on.
                    ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = SceneTools.Parsed(c.Arguments) is { } good ? good.ToJsonString() : "{}" },
                }).ToArray());
            said.Add(kept);

            if (answer.Calls.Count == 0)
            {
                if (answer.CutShort) Lines.Add(new(ChatKind.Note, "The answer was cut short: the model ran out of room. New chat gives it more."));
                else if (answer.Text.Length == 0) Lines.Add(new(ChatKind.Note, "The model said nothing. Ask again in other words, or try another model."));
                return;
            }

            foreach (var call in answer.Calls)
            {
                // Between tools and never in the middle of one: what is begun in the scene is finished there.
                stop.ThrowIfCancellationRequested();
                var line = new ChatLine(ChatKind.Step, ToolWords.Of(call.Name, call.Arguments)) { Running = true };
                Lines.Add(line);
                Doing = line.Text + "...";

                var came = await tools.Call(call.Name, call.Arguments);
                line.Running = false;
                line.Failed = came.Failed;
                line.Detail = $"{call.Name} {Short(call.Arguments, 600)}{Environment.NewLine}{Environment.NewLine}{Short(came.Text, 1200)}";
                said.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = came.Text });
                if (model.Vision) seen.AddRange(came.Pictures);
            }
        }

        Lines.Add(new(ChatKind.Note, $"Stopped after {MostRounds} rounds of steps. Say \"go on\" to let it continue."));
    }

    /// <summary>The model's words as they come, shown a few times a second: a line for every token kept the window busy drawing text.</summary>
    private async Task<LmAnswer> Hear(LmStudio studio, JsonObject question, CancellationToken stop)
    {
        Doing = "Reading...";
        ChatLine? line = null;
        string? latest = null;
        bool heard = false;

        void Show()
        {
            if (stop.IsCancellationRequested) return;
            if (Volatile.Read(ref latest) is not { } text)
            {
                if (Volatile.Read(ref heard)) Doing = "Thinking...";
                return;
            }
            Doing = "Writing...";
            if (line is null) Lines.Add(line = new(ChatKind.Model));
            line.Text = text;
        }

        var asking = Task.Run(() => studio.Ask(question, text =>
        {
            Volatile.Write(ref latest, text);
            Volatile.Write(ref heard, true);
        }, stop), CancellationToken.None);
        while (await Task.WhenAny(asking, Task.Delay(100, CancellationToken.None)) != asking) Show();

        try
        {
            var answer = await asking;
            latest = answer.Text.Length > 0 ? answer.Text : null;
            return answer;
        }
        finally { Show(); }
    }

    /// <summary>
    /// The talk as the model is given it: how the scene stands with the last thing the person said,
    /// earlier answers' tool results cut down, and the oldest questions left out when it is still too long.
    /// </summary>
    /// <param name="room">In letters.</param>
    internal static List<JsonObject> Fitted(IReadOnlyList<JsonObject> said, string standing, int room)
    {
        var all = said.Select(m => m.DeepClone().AsObject()).ToList();
        int last = all.FindLastIndex(m => (string?)m["role"] == "user");
        if (last < 0) return all;
        all[last]["content"] = $"{(string?)all[last]["content"]}\n\n[{standing}]";

        // The scene has changed since, and what was found out then is mostly no longer so.
        for (int i = 0; i < last; i++)
            if ((string?)all[i]["role"] == "tool") all[i]["content"] = Short((string)all[i]["content"]!, 200);

        int Size() => all.Sum(m => m.ToJsonString().Length);
        while (last > 0 && Size() > room)
        {
            int next = all.FindIndex(1, m => (string?)m["role"] == "user");
            all.RemoveRange(0, next);
            last -= next;
        }

        // One long answer: its first results go before the later ones, which it is working from.
        for (int i = last + 1; i < all.Count - 3 && Size() > room; i++)
            if ((string?)all[i]["role"] == "tool") all[i]["content"] = Short((string)all[i]["content"]!, 200);
        return all;
    }

    private static string Short(string text, int most) => text.Length <= most ? text : text[..most] + "...";

    /// <summary>
    /// Leaves the talk in a state that can go on: a call that was never answered - stopped, or broken
    /// off - is refused by the server in every request after it.
    /// </summary>
    private void Finish(int from)
    {
        var answered = said.Skip(from).Where(m => (string?)m["role"] == "tool").Select(m => (string?)m["tool_call_id"]).ToHashSet();
        if (said.Skip(from).LastOrDefault(m => m["tool_calls"] is not null)?["tool_calls"] is not JsonArray calls) return;
        foreach (var call in calls)
            if ((string?)call!["id"] is { } id && !answered.Contains(id))
                said.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = "Not done: the person stopped it." });
    }

    /// <summary>Makes what the answer did one step, and says how to take it back.</summary>
    private async Task Close(string asked)
    {
        string label = "AI chat: " + Short(asked.ReplaceLineEndings(" "), 40);
        try
        {
            var (count, one) = await tools!.EndAnswer(label);
            if (count == 0) return;
            Lines.Add(new(ChatKind.Note, one
                ? "Changed the scene. Ctrl+Z takes it all back."
                : $"Changed the scene in {count} steps. You worked in it meanwhile, so Ctrl+Z takes them back one at a time."));
        }
        catch (Exception ex) { Lines.Add(new(ChatKind.Fault, "The steps could not be made one: " + ex.GetBaseException().Message)); }
    }

    public async ValueTask DisposeAsync()
    {
        stopping?.Cancel();
        if (tools is { } open) await open.DisposeAsync();
        tools = null;
    }
}
