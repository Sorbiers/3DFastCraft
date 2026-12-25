using System.Collections.Concurrent;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FastCraft3D.Chat;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The companies that can answer in the chat, each against a stand-in that says what theirs do: no key is real, and nothing leaves the computer.</summary>
[Collection("Tool panels")]
public class AiProviderTests
{
    private const string Key = "sk-test-0123456789";

    // --- OpenAI --------------------------------------------------------------------------------

    [Fact]
    public Task OpenAisListIsNarrowedToWhatCanWorkHereAndTheTokensAreTold() => WithChat(s => HostedAi.OpenAi(Key, s.Address + "/v1"), async (chat, service, model) =>
    {
        service.Lists("""
            {"data":[{"id":"gpt-9","created":5},{"id":"gpt-9-2026-10-01","created":5},{"id":"gpt-9-audio","created":6},{"id":"text-embedding-3","created":9},
                     {"id":"gpt-3.5-turbo","created":1},{"id":"o7-mini","created":7},{"id":"gpt-8-2025-01-01","created":2},{"id":"whisper-1","created":3}]}
            """);
        Assert.Equal(["o7-mini", "gpt-9", "gpt-8-2025-01-01"], (await chat.Models()).Select(m => m.Label));

        // Nothing is picked for somebody who pays for it.
        await chat.Send("Hello", null);
        Assert.StartsWith("Choose a model", chat.Lines[^1].Text);
        Assert.Empty(service.Asked);

        const string thought = """{"id":"rs_1","type":"reasoning","summary":[],"encrypted_content":"DARK"}""";
        const string remark = """{"id":"msg_1","type":"message","role":"assistant","status":"completed","phase":"commentary","content":[{"type":"output_text","text":"I will add one.","annotations":[]}]}""";
        const string call = """{"id":"fc_1","type":"function_call","status":"completed","call_id":"c1","name":"run","arguments":"{\"command\":\"insert\",\"argument\":\"Cube\"}"}""";
        service.Streams("""{"type":"response.created","response":{"status":"in_progress"}}""",
            """{"type":"response.output_item.added","output_index":0,"item":{"id":"rs_1","type":"reasoning","summary":[]}}""",
            """{"type":"response.output_item.done","output_index":0,"item":"""+thought+"}",
            """{"type":"response.output_item.added","output_index":1,"item":{"id":"msg_1","type":"message","content":[]}}""",
            """{"type":"response.output_text.delta","output_index":1,"delta":"I will "}""",
            """{"type":"response.output_text.delta","output_index":1,"delta":"add one."}""",
            """{"type":"response.output_item.done","output_index":1,"item":"""+remark+"}",
            """{"type":"response.function_call_arguments.delta","output_index":2,"delta":"{"}""",
            """{"type":"response.output_item.done","output_index":2,"item":"""+call+"}",
            """{"type":"response.completed","response":{"status":"completed","output":[],"usage":{"input_tokens":5000,"output_tokens":40}}}""");
        Says(service, "A cube.", 6000, 10);
        await chat.Send("A cube", "gpt-9");

        Assert.Single(model.Scene.Objects);
        Assert.Equal(["I will add one.", "A cube."], chat.Lines.Where(l => l.Kind == ChatKind.Model).Select(l => l.Text));
        Assert.Equal($"{11000:N0} tokens read and 50 written, billed to your key.", chat.Lines[^1].Text);
        Assert.All(service.Headers, h => Assert.Equal("Bearer " + Key, h["Authorization"]));
        Assert.Equal("/v1/responses", service.Paths[^1]);

        var first = service.Asked[0];
        Assert.Equal(("gpt-9", false, true), ((string?)first["model"], (bool)first["store"]!, (bool)first["stream"]!));
        Assert.Contains("3DFastCraft", (string?)first["instructions"]);
        Assert.StartsWith("A cube", (string?)Assert.Single(first["input"]!.AsArray())!["content"]);
        Assert.All(first["tools"]!.AsArray(), t => Assert.Equal(("function", false, "object"), ((string?)t!["type"], (bool)t["strict"]!, (string?)t["parameters"]!["type"])));

        // What it thought, said and asked for, just as it came, and then what came of it.
        var second = service.Asked[1]["input"]!.AsArray();
        Assert.All(new[] { thought, remark, call }.Zip(second.Skip(1)), p => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(p.First), p.Second), p.Second!.ToJsonString()));
        Assert.Equal(("function_call_output", "c1"), ((string?)second[4]!["type"], (string?)second[4]!["call_id"]));
        Assert.Equal(5, second.Count);

        string sent = string.Join("\n", service.Asked.Select(a => a.ToJsonString()));
        Assert.DoesNotContain("\"null\"", sent);
        Assert.DoesNotContain("\"default\":", sent);
        Assert.DoesNotContain(AiServer.OwnKey, sent);
        Assert.Contains("\"additionalProperties\"", sent); // which says that settings are words by name
        Assert.DoesNotContain("reasoning_effort", sent); // refused by some, whatever it is
    });

    [Fact]
    public Task WhatOpenAiLooksAtIsShownToItAndWhatGoesWrongIsSaid() => WithChat(s => HostedAi.OpenAi(Key, s.Address + "/v1"), async (chat, service, model) =>
    {
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(30, 20, 10)));
        model.RefreshSelection();
        service.Lists("""{"data":[{"id":"gpt-9","created":5}]}""");
        service.Streams("""{"type":"response.output_item.done","output_index":0,"item":{"type":"function_call","call_id":"c1","name":"view","arguments":"{}"}}""",
            """{"type":"response.completed","response":{"status":"completed"}}""");
        Says(service, "A box.", 1, 1);
        await chat.Send("Look at it", "gpt-9");
        var shown = service.Asked[1]["input"]!.AsArray()[^1]!;
        Assert.Equal(["input_text", "input_image"], shown["content"]!.AsArray().Select(p => (string?)p!["type"]));
        Assert.StartsWith("data:image/png;base64,iVBOR", (string?)shown["content"]![1]!["image_url"]);

        service.Streams("""{"type":"response.failed","response":{"status":"failed","error":{"code":"server_error","message":"It fell over."}}}""");
        await chat.Send("Hello", "gpt-9");
        Assert.Equal("OpenAI says: It fell over.", chat.Lines[^1].Text);

        service.Streams("""{"type":"error","code":"x","message":"No."}""");
        await chat.Send("Hello", "gpt-9");
        Assert.Equal("OpenAI says: No.", chat.Lines[^1].Text);

        service.Streams("""{"type":"response.output_text.delta","delta":"I was just"}""");
        await chat.Send("Hello", "gpt-9");
        Assert.Equal("OpenAI broke off in the middle of the answer.", chat.Lines[^1].Text);

        service.Streams("""{"type":"response.output_item.done","output_index":0,"item":{"type":"message","content":[{"type":"output_text","text":"Half an"}]}}""",
            """{"type":"response.incomplete","response":{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"}}}""");
        await chat.Send("Hello", "gpt-9");
        Assert.Contains(chat.Lines, l => l.Text.StartsWith("The answer was cut short"));
    });

    /// <summary>One message of OpenAI's, with its bill.</summary>
    private static void Says(Service service, string text, int read, int written) => service.Streams(
        """{"type":"response.output_item.done","output_index":0,"item":{"id":"msg_9","type":"message","role":"assistant","content":[{"type":"output_text","text":"TEXT"}]}}""".Replace("TEXT", text),
        """{"type":"response.completed","response":{"status":"completed","usage":{"input_tokens":IN,"output_tokens":OUT}}}""".Replace("IN", $"{read}").Replace("OUT", $"{written}"));

    // --- Gemini --------------------------------------------------------------------------------

    /// <summary>Google's wants its signed thoughts back on the call they came on, or refuses the next question.</summary>
    [Fact]
    public Task WhatGeminiPutsOnACallGoesBackOnItAndNowhereElse() => WithChat(s => HostedAi.Gemini(Key, s.Address + "/v1beta/openai"), async (chat, service, model) =>
    {
        service.Lists("""{"data":[{"id":"models/gemini-9-pro"},{"id":"models/gemini-9-pro-image"},{"id":"models/embedding-1"}]}""");
        Assert.Equal(["gemini-9-pro"], (await chat.Models()).Select(m => m.Key));

        // Two whole calls, both numbered nought.
        service.Streams("""{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"a","type":"function","extra_content":{"google":{"thought_signature":"SIGNED=="}},"function":{"name":"run","arguments":"{\"command\":\"insert\",\"argument\":\"Cube\"}"}}]}}]}""",
            """{"choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"b","type":"function","function":{"name":"run","arguments":"{\"command\":\"insert\",\"argument\":\"Cone\"}"}}]},"finish_reason":"tool_calls"}]}""");
        service.Streams("""{"choices":[{"index":0,"delta":{"content":"Two."},"finish_reason":"stop"}]}""");
        await chat.Send("Two shapes", "gemini-9-pro");

        Assert.Equal(2, model.Scene.Objects.Count);
        var back = service.Asked[1]["messages"]!.AsArray().Single(m => (string?)m!["role"] == "assistant")!["tool_calls"]!.AsArray();
        Assert.Equal("SIGNED==", (string?)back[0]!["extra_content"]!["google"]!["thought_signature"]);
        Assert.Null(back[1]!["extra_content"]);
        Assert.Equal(["a", "b"], service.Asked[1]["messages"]!.AsArray().Where(m => (string?)m!["role"] == "tool").Select(m => (string?)m!["tool_call_id"]));
        Assert.DoesNotContain("\"additionalProperties\"", service.Asked[0].ToJsonString());
    });

    [Fact]
    public Task AnErrorWrappedInAListIsReadAndTheKeyIsNeverInWhatIsShown() => WithChat(s => HostedAi.Gemini(Key, s.Address + "/v1beta/openai"), async (chat, service, model) =>
    {
        service.Lists("""{"data":[{"id":"gemini-9-pro"}]}""");
        service.Refuses(400, """[{"error":{"code":400,"message":"Key KEY may not use this model."}}]""".Replace("KEY", Key));
        await chat.Send("Hello", "gemini-9-pro");
        Assert.Equal("Gemini says: Key *** may not use this model.", chat.Lines[^1].Text);

        service.Refuses(401, """{"error":{"message":"Incorrect API key provided: KEY"}}""".Replace("KEY", Key));
        await chat.Send("Hello", "gemini-9-pro");
        Assert.Equal("Gemini does not accept the key. Check it in Settings, AI.", chat.Lines[^1].Text);

        service.Refuses(429, """{"error":{"message":"Quota exceeded."}}""");
        await chat.Send("Hello", "gemini-9-pro");
        Assert.Contains("no credit left. It says: Quota exceeded.", chat.Lines[^1].Text);
    });

    // --- Claude --------------------------------------------------------------------------------

    [Fact]
    public Task ClaudeIsSpokenToInItsOwnFormatAndGetsItsThoughtsBackUnchanged() => WithChat(s => new ClaudeAi(Key, s.Address + "/v1"), async (chat, service, model) =>
    {
        service.Lists("""{"data":[{"type":"model","id":"claude-nine","display_name":"Claude Nine","max_input_tokens":1000000,"max_tokens":8000,"capabilities":{"image_input":{"supported":true}}}],"has_more":false}""");
        Assert.Equal("Claude Nine", Assert.Single(await chat.Models()).Label);

        service.Streams("""{"type":"message_start","message":{"usage":{"input_tokens":100,"cache_creation_input_tokens":4000,"cache_read_input_tokens":0,"output_tokens":1}}}""",
            """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"SIG"}}""",
            """{"type":"content_block_stop","index":0}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"redacted_thinking","data":"DARK"}}""",
            """{"type":"ping"}""",
            """{"type":"content_block_start","index":2,"content_block":{"type":"text","text":""}}""",
            """{"type":"content_block_delta","index":2,"delta":{"type":"text_delta","text":"Two "}}""",
            """{"type":"content_block_delta","index":2,"delta":{"type":"text_delta","text":"shapes."}}""",
            """{"type":"content_block_start","index":3,"content_block":{"type":"tool_use","id":"t1","name":"run","input":{}}}""",
            """{"type":"content_block_delta","index":3,"delta":{"type":"input_json_delta","partial_json":""}}""",
            """{"type":"content_block_delta","index":3,"delta":{"type":"input_json_delta","partial_json":"{\"command\":\"insert\","}}""",
            """{"type":"content_block_delta","index":3,"delta":{"type":"input_json_delta","partial_json":"\"argument\":\"Cube\"}"}}""",
            """{"type":"content_block_start","index":4,"content_block":{"type":"tool_use","id":"t2","name":"view","input":{}}}""",
            """{"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":90}}""",
            """{"type":"message_stop"}""");
        service.Streams("""{"type":"message_start","message":{"usage":{"input_tokens":50,"cache_read_input_tokens":4100,"output_tokens":1}}}""",
            """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"There."}}""",
            """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":5}}""");
        await chat.Send("Make a cube and look at it", "claude-nine");

        Assert.Single(model.Scene.Objects);
        Assert.Equal(["Two shapes.", "There."], chat.Lines.Where(l => l.Kind == ChatKind.Model).Select(l => l.Text));
        Assert.Equal($"{8250:N0} tokens read and 95 written, billed to your key.", chat.Lines[^1].Text);
        Assert.All(service.Headers, h => Assert.Equal((Key, "2026-10-21", ""), (h["x-api-key"], h["anthropic-version"], h["Authorization"])));

        var first = service.Asked[0];
        Assert.Equal(8000, (int)first["max_tokens"]!);
        Assert.Equal("ephemeral", (string?)first["system"]![0]!["cache_control"]!["type"]);
        Assert.Contains("3DFastCraft", (string?)first["system"]![0]!["text"]);
        Assert.All(first["tools"]!.AsArray(), t => Assert.Equal("object", (string?)t!["input_schema"]!["type"]));
        Assert.Equal("user", (string?)Assert.Single(first["messages"]!.AsArray())!["role"]);

        // The question, what Claude said just as it said it, and all the answers in one message, the picture in its own.
        var second = service.Asked[1]["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user"], second.Select(m => (string?)m!["role"]));
        var said = second[1]!["content"]!.AsArray();
        Assert.Equal(["thinking", "redacted_thinking", "text", "tool_use", "tool_use"], said.Select(b => (string?)b!["type"]));
        Assert.Equal("""{"type":"thinking","thinking":"","signature":"SIG"}""", said[0]!.ToJsonString());
        Assert.Equal("DARK", (string?)said[1]!["data"]);
        Assert.Equal("Cube", (string?)said[3]!["input"]!["argument"]);
        Assert.Equal("{}", said[4]!["input"]!.ToJsonString());
        var results = second[2]!["content"]!.AsArray();
        Assert.Equal(["t1", "t2"], results.Select(r => (string?)r!["tool_use_id"]));
        Assert.All(results, r => Assert.Equal("tool_result", (string?)r!["type"]));
        Assert.Equal("image/png", (string?)results[1]!["content"]!.AsArray()[^1]!["source"]!["media_type"]);
        Assert.StartsWith("iVBOR", (string?)results[1]!["content"]!.AsArray()[^1]!["source"]!["data"]);
    });

    /// <summary>Thoughts are signed for the model that had them.</summary>
    [Fact]
    public void WhatAnotherModelThoughtIsLeftOutAndWhatItDidIsKept()
    {
        using var claude = new ClaudeAi(Key);
        AiModel nine = new("claude-nine", "Nine", true, true, 0, null, 0, true), ten = nine with { Key = "claude-ten" };
        var talk = new JsonArray(
            new JsonObject { ["role"] = "system", ["content"] = "Be brief." },
            new JsonObject { ["role"] = "user", ["content"] = "A cube" },
            new JsonObject
            {
                ["role"] = "assistant", ["content"] = "",
                ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "t1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "run", ["arguments"] = """{"command":"insert"}""" } }),
                [AiServer.OwnKey] = new JsonArray(new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "SIG" }), [AiServer.OwnerKey] = claude.Owner(nine),
            },
            new JsonObject { ["role"] = "tool", ["tool_call_id"] = "t1", ["content"] = "" });

        Assert.Equal("thinking", (string?)claude.Request(nine, talk, [])["messages"]![1]!["content"]![0]!["type"]);
        var other = claude.Request(ten, talk, []);
        Assert.Equal("""[{"type":"tool_use","id":"t1","name":"run","input":{"command":"insert"}}]""", other["messages"]![1]!["content"]!.ToJsonString());
        // An empty text is refused.
        Assert.Equal("(nothing)", (string?)other["messages"]![2]!["content"]![0]!["content"]![0]!["text"]);
    }

    [Fact]
    public Task WhatGoesWrongWithClaudeIsSaid() => WithChat(s => new ClaudeAi(Key, s.Address + "/v1"), async (chat, service, model) =>
    {
        service.Lists("""{"data":[{"id":"claude-nine"}]}""");
        service.Refuses(529, """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""");
        await chat.Send("Hello", "claude-nine");
        Assert.StartsWith("Claude is overloaded", chat.Lines[^1].Text);

        service.Streams("""{"type":"error","error":{"type":"api_error","message":"Something broke."}}""");
        await chat.Send("Hello", "claude-nine");
        Assert.Equal("Claude says: Something broke.", chat.Lines[^1].Text);

        service.Streams("""{"type":"message_delta","delta":{"stop_reason":"refusal"},"usage":{"output_tokens":1}}""");
        await chat.Send("Hello", "claude-nine");
        Assert.Contains(chat.Lines, l => l.Text == "Claude declined to answer this.");
    });

    // --- Another address, and the key -----------------------------------------------------------

    [Fact]
    public Task AnotherServiceNeedsNoKeyAndItsListSaysWhatItsModelsCanDo() => WithChat(s => HostedAi.Other(s.Address, null), async (chat, service, model) =>
    {
        service.Lists("""
            {"data":[{"id":"x/plain","name":"Plain","context_length":32000,"supported_parameters":["temperature"]},
                     {"id":"x/able","name":"Able","context_length":64000,"supported_parameters":["tools"],"architecture":{"input_modalities":["text","image"]}},
                     {"id":"local:7b"}]}
            """);
        var models = await chat.Models();
        Assert.Equal([("Able", true, 64000), ("local:7b", false, 0)], models.Select(m => (m.Name, m.Vision, m.Context)));

        service.Streams("""{"choices":[{"index":0,"delta":{"content":"Hello."},"finish_reason":"stop"}],"usage":{"prompt_tokens":9,"completion_tokens":1}}""");
        await chat.Send("Hello", "local:7b");
        Assert.Equal("Hello.", chat.Lines[^1].Text); // on this computer, and nothing about a bill
        Assert.All(service.Headers, h => Assert.Equal("", h["Authorization"]));
    });

    [Fact]
    public async Task AKeyGoesNeitherWhereARedirectPointsNorOutUnencrypted()
    {
        await using var service = await Service.Start();
        using var moved = HostedAi.Other(service.Address + "/moved", Key);
        await Assert.ThrowsAsync<AiException>(() => moved.Models());
        Assert.Equal(["/moved/models"], service.Paths);

        using var open = HostedAi.Other("http://192.0.2.1/v1", Key);
        Assert.Contains("unencrypted", (await Assert.ThrowsAsync<AiException>(() => open.Models())).Message);
        using var none = HostedAi.OpenAi(null);
        Assert.Contains("needs a key", (await Assert.ThrowsAsync<AiException>(() => none.Models())).Message);
    }

    [Theory]
    [InlineData("openrouter.ai/api/v1/", "https://openrouter.ai/api/v1")]
    [InlineData("https://example.com", "https://example.com/v1")]
    [InlineData("localhost:11434", "http://localhost:11434/v1")]
    [InlineData("192.168.1.5:8000/v1", "http://192.168.1.5:8000/v1")]
    [InlineData("https://example.com/v1/chat/completions", "https://example.com/v1")]
    [InlineData("  ", "")]
    public void AnAddressIsTakenAsPeopleGiveIt(string typed, string meant) => Assert.Equal(meant, HostedAi.Tidied(typed));

    [Fact]
    public Task AKeyIsKeptEncryptedByItselfAndForTheAddressItWasGivenFor() => OnWindow((model, folder) =>
    {
        string file = Path.Combine(folder, "ai-keys.json");
        model.SelectedAiProvider = model.AiProviders.Single(p => p.Provider == AiProvider.OpenAi);
        Assert.False(model.HasChatKey);
        model.KeepChatKey("  " + Key + " ");
        model.ChatModel = "gpt-9";
        Assert.True(model.HasChatKey);
        Assert.Equal(Key, model.Keys.Find("OpenAi"));
        Assert.DoesNotContain(Key, File.ReadAllText(file));

        // Not in the settings, which people are asked to send in.
        string settings = JsonSerializer.Serialize(model.Remembered);
        Assert.DoesNotContain(Key, settings);
        var next = new MainViewModel { Keys = new AiKeys(file) };
        next.ApplySettings(JsonSerializer.Deserialize<RememberedSettings>(settings));
        Assert.Equal((AiProvider.OpenAi, "gpt-9", true), (next.ChatProvider, next.ChatModel, next.HasChatKey));

        // Each has a model and a key of its own, and another address none of the last one's.
        model.SelectedAiProvider = model.AiProviders.Single(p => p.Provider == AiProvider.Other);
        model.ChatOtherAddress = "one.example";
        Assert.Null(model.ChatModel);
        model.KeepChatKey("one's");
        model.ChatOtherAddress = "two.example";
        Assert.False(model.HasChatKey);
        model.ChatOtherAddress = "one.example";
        Assert.True(model.HasChatKey);
        model.KeepChatKey(null);
        Assert.False(model.HasChatKey);

        // A file from another computer, or a broken one, is no key and no crash.
        File.WriteAllText(file, """{"OpenAi":"AAAA"}""");
        Assert.Null(model.Keys.Find("OpenAi"));
        File.WriteAllText(file, "{");
        Assert.False(model.Keys.Has("OpenAi"));
        return Task.CompletedTask;
    });

    // --- Going from one to another ---------------------------------------------------------------

    /// <summary>What was said to a model on this computer is not to go to a company because another was picked from a list.</summary>
    [Fact]
    public async Task ANewServiceIsToldNothingOfWhatWasSaidBeforeEvenInTheMiddleOfAnAnswer()
    {
        await using var other = await Service.Start();
        bool switched = false;
        await WithChat(s => HostedAi.Other(switched ? other.Address : s.Address, null), async (chat, service, model) =>
        {
            service.Lists("""{"data":[{"id":"m"}]}""");
            other.Lists("""{"data":[{"id":"m"}]}""");
            service.Streams("""{"choices":[{"index":0,"delta":{"content":"Hello."},"finish_reason":"stop"}]}""");
            await chat.Send("My secret part", "m");

            service.Hangs("""{"choices":[{"index":0,"delta":{"content":"I am"}}]}""");
            var answering = chat.Send("Another secret", "m");
            for (int i = 0; i < 400 && chat.Lines[^1].Kind != ChatKind.Model; i++) await Task.Delay(25);
            switched = true;
            chat.Forget("Somebody else answers now.");
            await answering.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Somebody else answers now.", chat.Lines[^1].Text);

            other.Streams("""{"choices":[{"index":0,"delta":{"content":"Good day."},"finish_reason":"stop"}]}""");
            await chat.Send("Who are you?", "m");
            Assert.Equal("Good day.", chat.Lines[^1].Text);
            Assert.DoesNotContain("secret", Assert.Single(other.Asked).ToJsonString());
        });
    }

    [Fact]
    public Task ThePanelSaysWhereWhatIsSaidGoesAndWhatIsMissing() => OnWindow(async (model, folder) =>
    {
        bool asked = false;
        var panel = new ChatPanel(model, () => asked = true);
        var window = Shown(panel, 346, 700);
        try
        {
            string Text(string name) => ((TextBlock)panel.FindName(name)).Text;
            Assert.Contains("nothing you say or make leaves it", Text("WelcomeText"));

            model.SelectedAiProvider = model.AiProviders.Single(p => p.Provider == AiProvider.Claude);
            await panel.List();
            Assert.Contains("is sent to Claude", Text("WelcomeText"));
            Assert.Contains("Claude needs a key of yours", Text("TroubleText"));
            Picture(panel, "chat-claude");

            var settings = All<Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ChatSettings");
            settings.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(asked);
        }
        finally
        {
            window.Close();
            await panel.DisposeAsync();
        }
    });

    [Fact]
    public Task SettingsAsksForWhatTheChosenOneWantsAndNeverShowsAKeyAgain() => OnWindow((model, folder) =>
    {
        var dialog = new SettingsDialog(model, () => false, _ => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = -6000 };
        dialog.Show();
        try
        {
            dialog.Pages.SelectedIndex = SettingsDialog.AiPage;
            Assert.Equal("AI", (string)((TabItem)dialog.Pages.SelectedItem).Header);
            string[] Rows()
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                return [.. All<SettingRow>(dialog.Pages).Where(r => r.IsVisible).Select(r => r.Title)];
            }
            void Choose(AiProvider provider) => model.SelectedAiProvider = model.AiProviders.Single(p => p.Provider == provider);

            Assert.Equal(["AI chat", "LM Studio address", "AI link"], Rows());
            Choose(AiProvider.Other);
            Assert.Equal(["AI chat", "Address", "Key", "AI link"], Rows());
            Choose(AiProvider.OpenAi);
            Assert.Equal(["AI chat", "Key", "AI link"], Rows());

            var button = (Button)dialog.FindName("KeyButton");
            var box = (PasswordBox)dialog.FindName("KeyBox");
            Assert.False(button.IsEnabled);
            box.Password = Key;
            Assert.Equal((true, "Save"), (button.IsEnabled, (string)button.Content));
            Picture((FrameworkElement)dialog.Content, "settings-ai-key");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(model.HasChatKey);
            Assert.Equal(("", "Forget"), (box.Password, (string)button.Content));
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(model.HasChatKey);
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    // --- The stand-in ----------------------------------------------------------------------------

    private static Window Shown(FrameworkElement what, double width, double height)
    {
        var window = new Window { Content = what, Width = width, Height = height, Left = -6000, Top = -6000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        return window;
    }

    private static void Picture(FrameworkElement what, string name)
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        var drawn = new DrawingVisual();
        using (var context = drawn.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF8)), null, new Rect(what.RenderSize));
            context.DrawRectangle(new VisualBrush(what), null, new Rect(what.RenderSize));
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)what.ActualWidth, (int)what.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var to = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(to);
    }

    private static IEnumerable<T> All<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var inner in All<T>(child)) yield return inner;
        }
    }

    private static async Task WithChat(Func<Service, AiServer> connect, Func<ChatSession, Service, MainViewModel, Task> test)
    {
        await using var service = await Service.Start();
        await OnWindow(async (model, folder) =>
        {
            var scene = WebSession.OfTheWindow(model, new WebProjects(folder));
            await using var chat = new ChatSession(() => connect(service), () => SceneTools.Open(folder, scene));
            await test(chat, service, model);
        });
    }

    /// <summary>On a thread with a dispatcher, as the window's is, with a folder of its own for the keys.</summary>
    private static async Task OnWindow(Func<MainViewModel, string, Task> test)
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-ai-").FullName;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var model = new MainViewModel { LeavesTheComputerAlone = true, Keys = new AiKeys(Path.Combine(folder, "ai-keys.json")) };
            async void Run()
            {
                try { await test(model, folder); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
                finally { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(Run);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Task.Run(thread.Join);
        Directory.Delete(folder, recursive: true);
        error?.Throw();
    }

    private sealed class Service : IAsyncDisposable
    {
        private readonly ConcurrentQueue<Func<HttpContext, Task>> answers = new();
        private WebApplication web = null!;
        private string list = """{"data":[]}""";

        public string Address { get; private set; } = "";
        public List<JsonObject> Asked { get; } = [];
        public List<string> Paths { get; } = [];
        public List<Dictionary<string, string>> Headers { get; } = [];

        public void Lists(string json) => list = json;

        public void Streams(params string[] events) => answers.Enqueue(async http =>
        {
            http.Response.ContentType = "text/event-stream";
            foreach (string e in events)
            {
                await http.Response.WriteAsync($"event: x\ndata: {e}\n\n");
                await http.Response.Body.FlushAsync();
            }
            await http.Response.WriteAsync("data: [DONE]\n\n");
        });

        public void Hangs(string after) => answers.Enqueue(async http =>
        {
            await http.Response.WriteAsync($"data: {after}\n\n");
            await http.Response.Body.FlushAsync();
            try { await Task.Delay(Timeout.Infinite, http.RequestAborted); } catch (OperationCanceledException) { }
        });

        public void Refuses(int status, string json) => answers.Enqueue(async http =>
        {
            http.Response.StatusCode = status;
            await http.Response.WriteAsync(json);
        });

        public static async Task<Service> Start()
        {
            var service = new Service();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0));
            var web = service.web = builder.Build();
            web.Run(async http =>
            {
                string path = http.Request.Path;
                service.Paths.Add(path);
                service.Headers.Add(new[] { "Authorization", "x-api-key", "anthropic-version" }.ToDictionary(h => h, h => http.Request.Headers[h].ToString()));
                if (path.StartsWith("/moved")) http.Response.Redirect("/v1/models");
                else if (http.Request.Method == "GET") await http.Response.WriteAsync(service.list);
                else
                {
                    service.Asked.Add((await JsonNode.ParseAsync(http.Request.Body))!.AsObject());
                    if (service.answers.TryDequeue(out var answer)) await answer(http);
                    else await http.Response.WriteAsync("data: {\"error\":{\"message\":\"the test had nothing more to say\"}}\n\n");
                }
            });
            await web.StartAsync();
            service.Address = web.Urls.Single();
            return service;
        }

        public async ValueTask DisposeAsync()
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await web.StopAsync(soon.Token);
            await web.DisposeAsync();
        }
    }
}
