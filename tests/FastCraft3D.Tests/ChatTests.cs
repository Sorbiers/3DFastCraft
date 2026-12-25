using System.Collections.Concurrent;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.Chat;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

/// <summary>The AI chat against a stand-in for LM Studio, which says what each test has it say.</summary>
[Collection("Tool panels")]
public class ChatTests(ITestOutputHelper output)
{
    [Fact]
    public Task WhatAnAnswerDidIsOneStepToUndo() => WithChat(async (chat, studio, model) =>
    {
        studio.Calls(("add_shapes", """{"shapes":[{"shape":"Cube","name":"Base"},{"shape":"Cylinder"}]}"""));
        studio.Calls(("run", """{"command":"selectall"}"""), ("run", """{"command":"duplicate"}"""));
        studio.Says("I made **two** shapes and a copy of each.");

        await chat.Send("Make a cube and a cylinder, twice", null);

        Assert.Equal(4, model.Scene.Objects.Count);
        Assert.Equal("I made **two** shapes and a copy of each.", chat.Lines.Last(l => l.Kind == ChatKind.Model).Text);
        Assert.Equal(["Add 2 shapes", "Select all", "Duplicate"], chat.Lines.Where(l => l.Kind == ChatKind.Step).Select(l => l.Text));
        Assert.Equal("Changed the scene. Ctrl+Z takes it all back.", chat.Lines[^1].Text);
        Assert.False(chat.IsAnswering);

        Assert.Equal("AI chat: Make a cube and a cylinder, twice", Assert.Single(model.Undo.History).Label);
        model.Undo.Undo();
        Assert.Empty(model.Scene.Objects);
        model.Undo.Redo();
        Assert.Equal(4, model.Scene.Objects.Count);

        // What came of a tool goes back to the model with the call it answers.
        var second = studio.Asked[1]["messages"]!.AsArray();
        Assert.Equal("tool", (string?)second[^1]!["role"]);
        Assert.Equal((string?)second[^2]!["tool_calls"]![0]!["id"], (string?)second[^1]!["tool_call_id"]);
        Assert.Contains("created", (string?)second[^1]!["content"]);
    });

    /// <summary>A step of the person's on top of the model's cannot be stepped over, and must not go with them.</summary>
    [Fact]
    public Task WhatThePersonDidMeanwhileIsNotJoinedWithTheAnswer() => WithChat(async (chat, studio, model) =>
    {
        studio.Calls(("run", """{"command":"insert","argument":"Cube"}"""));
        studio.Before(() => model.Undo.Execute(new AddObjectsCommand("Mine", [new SceneObject("Mine", Primitives.Box(5, 5, 5))])));
        studio.Calls(("run", """{"command":"insert","argument":"Cone"}"""));
        studio.Says("Done.");

        await chat.Send("A cube and a cone", null);

        Assert.Equal(3, model.Undo.History.Count);
        Assert.Equal("Mine", model.Undo.History[1].Label);
        Assert.StartsWith("Changed the scene in 2 steps.", chat.Lines[^1].Text);
    });

    [Fact]
    public Task TheModelUndoesItsOwnStepsAndNeverThePersons() => WithChat(async (chat, studio, model) =>
    {
        model.Undo.Execute(new AddObjectsCommand("Mine", [new SceneObject("Mine", Primitives.Box(5, 5, 5))]));

        studio.Calls(("run", """{"command":"undo"}"""));
        studio.Says("That is yours.");
        await chat.Send("Undo", null);
        Assert.Single(model.Scene.Objects);
        Assert.True(chat.Lines.Single(l => l.Kind == ChatKind.Step).Failed);

        // Its own of an answer before, made one with the rest of it, it may.
        studio.Calls(("run", """{"command":"insert","argument":"Cube"}"""), ("run", """{"command":"insert","argument":"Cone"}"""));
        studio.Says("Two.");
        await chat.Send("Two shapes", null);
        Assert.Equal(3, model.Scene.Objects.Count);
        studio.Calls(("run", """{"command":"undo"}"""));
        studio.Says("Undone.");
        await chat.Send("Take that back", null);
        Assert.Equal("Mine", Assert.Single(model.Scene.Objects).Name);
    });

    [Fact]
    public Task TheModelIsToldHowTheSceneStandsAndGivenNoToolForFiles() => WithChat(async (chat, studio, model) =>
    {
        var part = new SceneObject("Bracket", Primitives.Box(30, 20, 10)) { IsSelected = true };
        model.Scene.Objects.Add(part);
        model.RefreshSelection();
        studio.Says("It is a box.");

        await chat.Send("What is this?", null);

        var asked = studio.Asked.Single();
        string question = (string)asked["messages"]!.AsArray()[^1]!["content"]!;
        Assert.StartsWith("What is this?", question);
        Assert.Contains("\"Bracket\" size [30,20,10]", question);
        Assert.Contains("SELECTED", question);

        var tools = asked["tools"]!.AsArray().Select(t => (string)t!["function"]!["name"]!).ToList();
        output.WriteLine($"{tools.Count} tools: {string.Join(", ", tools)}; {asked["tools"]!.ToJsonString().Length} letters, instructions {ChatSession.Instructions.Length}");
        Assert.Contains("use_tool", tools);
        Assert.DoesNotContain("save_file", tools);
        Assert.DoesNotContain("import_model", tools);
        Assert.DoesNotContain("open_scene", tools);
        // This one does not see, so it is not offered a look.
        Assert.DoesNotContain("view", tools);
        Assert.Empty(model.Undo.History);
        Assert.Equal(ChatKind.Model, chat.Lines[^1].Kind);

        studio.Calls(("make", """{"part":"box.lidded","file":"C:\\anything.stl"}"""), ("save_file", """{"path":"C:\\anything.stl"}"""));
        studio.Says("I cannot.");
        await chat.Send("Save it", null);
        Assert.All(chat.Lines.Where(l => l.Kind == ChatKind.Step), l => Assert.True(l.Failed));
    });

    [Fact]
    public Task WhatAModelLooksAtIsShownToOneThatSees() => WithChat(async (chat, studio, model) =>
    {
        studio.Vision = true;
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(30, 20, 10)));
        model.RefreshSelection();
        studio.Calls(("view", "{}"));
        studio.Calls(("get_scene", "{}"));
        studio.Says("A box.");

        await chat.Send("Look at it", null);

        Assert.False(chat.Lines.First(l => l.Kind == ChatKind.Step).Failed, chat.Lines.First(l => l.Kind == ChatKind.Step).Detail);
        var shown = studio.Asked[1]["messages"]!.AsArray()[^1]!;
        Assert.StartsWith("data:image/png;base64,iVBOR", (string?)shown["content"]![1]!["image_url"]!["url"]);
        // Once: a picture is a thousand tokens and more in every request it stays in.
        Assert.DoesNotContain("image_url", studio.Asked[2].ToJsonString());
    });

    /// <summary>4096 is what LM Studio loads with unless told otherwise, and the instructions are cut from the front of it without a word.</summary>
    [Fact]
    public Task AModelWithTooLittleRoomForTheToolsIsRefusedWithWhatToDo() => WithChat(async (chat, studio, model) =>
    {
        studio.Context = 4096;
        await chat.Send("Hello", null);
        Assert.Contains("context of 4,096", chat.Lines[^1].Text.Replace('\u00a0', ',').Replace('.', ',').Replace(' ', ' '));
        Assert.Equal(ChatKind.Fault, chat.Lines[^1].Kind);
        Assert.Empty(studio.Asked);

        // Not loaded, the chat loads it, with room.
        studio.Context = 0;
        studio.Says("Hello!");
        await chat.Send("Hello", "test/model");
        Assert.Equal(ChatSession.WantedContext, studio.LoadedWith);
        Assert.Equal("Hello!", chat.Lines[^1].Text);
    });

    [Fact]
    public Task WithNoLmStudioItSaysHowToStartItAndGoesOnOnceThereIsOne() => WithChat(async (chat, studio, model) =>
    {
        string address = model.ChatAddress;
        model.ChatAddress = "http://127.0.0.1:9";
        await chat.Send("Hello", null);
        Assert.Contains("start its server", chat.Lines[^1].Text);
        Assert.False(chat.IsAnswering);

        model.ChatAddress = address;
        studio.Says("Hello!");
        await chat.Send("Hello", null);
        Assert.Equal("Hello!", chat.Lines[^1].Text);
        // The one that was never answered is not said twice.
        Assert.Single(studio.Asked[0]["messages"]!.AsArray(), m => (string?)m!["role"] == "user");
    });

    [Fact]
    public Task StoppedInTheMiddleItKeepsWhatWasDoneAndCanGoOn() => WithChat(async (chat, studio, model) =>
    {
        studio.Calls(("run", """{"command":"insert","argument":"Cube"}"""));
        studio.Hangs("I am about to");
        var answering = chat.Send("A cube", null);
        for (int i = 0; i < 400 && chat.Lines.LastOrDefault()?.Kind != ChatKind.Model; i++) await Task.Delay(25);
        Assert.Equal("I am about to", chat.Lines[^1].Text);
        chat.Stop();
        await answering.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains(chat.Lines, l => l.Text == "Stopped.");
        Assert.Single(model.Scene.Objects);
        Assert.Null(chat.Doing);

        studio.Says("Here I am.");
        await chat.Send("Go on", null);
        Assert.Equal("Here I am.", chat.Lines[^1].Text);
    });

    /// <summary>
    /// As a small model answered "remove the hole": its step written out as text. It was shown as the
    /// answer, and nothing was done. Made, the tool says what is wrong with it and the model goes on.
    /// </summary>
    [Fact]
    public Task AStepWrittenAsTextIsTakenAndNotShown() => WithChat(async (chat, studio, model) =>
    {
        studio.Says("""{"tool": "use_tool", "settings": {"command": "edithole", "argument": ""}, " faces": "[{\"id\": \"ofc21\", \"face\": \"wall\"}]"}""");
        studio.Says("I will add it.\n```json\n{\"name\": \"run\", \"arguments\": {\"command\": \"insert\", \"argument\": \"Cube\"}}\n```");
        studio.Says("A cube.");
        await chat.Send("Remove the hole, and add a cube", null);

        Assert.Equal(["I will add it.", "A cube."], chat.Lines.Where(l => l.Kind == ChatKind.Model).Select(l => l.Text));
        var steps = chat.Lines.Where(l => l.Kind == ChatKind.Step).ToList();
        Assert.Equal([true, false], steps.Select(s => s.Failed));
        Assert.Contains("It needs command", steps[0].Detail);
        Assert.Single(model.Scene.Objects);
        // Told of it as of any call, so that it learns how they are made.
        Assert.Equal("use_tool", (string?)studio.Asked[1]["messages"]!.AsArray()[^2]!["tool_calls"]![0]!["function"]!["name"]);
        Assert.Equal("tool", (string?)studio.Asked[1]["messages"]!.AsArray()[^1]!["role"]);
    });

    [Fact]
    public void WhatWasSentIsGoneBackThroughAndTheDraftIsNotLost()
    {
        var before = new SaidBefore();
        Assert.Null(before.Earlier("draft"));
        foreach (string text in new[] { "one", "two", "two" }) before.Add(text);
        Assert.Equal("two", before.Earlier("draft"));
        Assert.True(before.IsAt("two"));
        Assert.False(before.IsAt("two, changed"));
        Assert.Equal("one", before.Earlier("two"));
        Assert.Null(before.Earlier("one"));
        Assert.Equal("two", before.Later());
        Assert.Equal("draft", before.Later());
        Assert.Null(before.Later());
    }

    [Fact]
    public void OnlyACallOfAToolThereIsIsTakenForOne()
    {
        string[] tools = ["run", "get_scene"];
        string? Names(string text) => SceneTools.Written(text, tools) is var (_, calls) ? string.Join(",", calls.Select(c => c.Name)) : null;

        Assert.Equal("run", Names("""{"name":"run","arguments":"{\"command\":\"undo\"}"}"""));
        Assert.Equal("run,get_scene", Names("""[{"tool":"run","args":{"command":"undo"}},{"function":{"name":"get_scene","arguments":{}}}]"""));
        Assert.Equal("get_scene", Names("<tool_call>\n{\"name\": \"get_scene\", \"arguments\": {}}\n</tool_call>"));
        Assert.Null(Names("""{"name":"Bracket","size":[1,2,3]}"""));
        Assert.Null(Names("It is a box, 20 mm wide."));
        Assert.Null(Names("```\nW x D x H\n```"));
        Assert.Null(Names("""{"name":"run","""));
    }

    /// <summary>What was thought first is not the answer, whichever way it is sent.</summary>
    [Fact]
    public Task WhatAModelSaysToItselfIsNotShown() => WithChat(async (chat, studio, model) =>
    {
        studio.Says("<think>The person wants...</think>\n\nIt is 20 mm.");
        await chat.Send("How wide?", null);
        Assert.Equal("It is 20 mm.", Assert.Single(chat.Lines, l => l.Kind == ChatKind.Model).Text);
        Assert.Null(LmStudio.Spoken("<think>The person wants"));
    });

    [Fact]
    public Task WithAToolOpenTheModelIsKeptFromItsButtons() => WithChat(async (chat, studio, model) =>
    {
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(30, 20, 10)) { IsSelected = true });
        model.RefreshSelection();
        model.BeginMeasureCommand.Execute(null);
        await chat.Send("Make it red", null);
        Assert.StartsWith("A tool is open", chat.Lines[^1].Text);
        Assert.Empty(studio.Asked);
    });

    [Fact]
    public void ArgumentsAreReadTheWaySmallModelsWriteThem()
    {
        var takes = JsonDocument.Parse("""
            {"type":"object","properties":{
              "ids":{"type":"array"}, "size":{"type":["array","null"]}, "value":{"type":"string"}, "plate":{"type":["integer","null"]},
              "hidden":{"type":["boolean","null"]}, "settings":{"type":["object","null"],"additionalProperties":{"type":"string"}}}}
            """).RootElement;
        var given = SceneTools.Parsed("""{"ids":"oa3f9","size":"[1, 2, 3]","value":12.5,"plate":"2","hidden":"true","settings":{"Width":60,"Lid":true,"Name":"A"},}""")!;

        SceneTools.Fit(given, takes);

        Assert.Equal("""{"ids":["oa3f9"],"size":[1, 2, 3],"value":"12.5","plate":2,"hidden":true,"settings":{"Width":"60","Lid":"true","Name":"A"}}""".Replace(", ", ","),
            given.ToJsonString());
        Assert.Null(SceneTools.Parsed("""{"ids": ["""));
        Assert.Empty(SceneTools.Parsed("")!);
    }

    [Fact]
    public void ALongTalkLosesItsOldestQuestionsFirstAndNeverTheLast()
    {
        JsonObject Said(string role, string text) => new() { ["role"] = role, ["content"] = text };
        string big = new('x', 3000);
        List<JsonObject> talk = [Said("user", "one"), Said("tool", big), Said("assistant", big), Said("user", "two"), Said("tool", big), Said("assistant", "ok"), Said("user", "three"), Said("tool", big)];

        var all = ChatSession.Fitted(talk, "S", 100_000);
        Assert.Equal(8, all.Count);
        Assert.InRange(((string)all[1]["content"]!).Length, 1, 210);
        Assert.Equal(3000, ((string)all[7]["content"]!).Length);
        Assert.Contains("[S]", (string?)all[6]["content"]);

        var less = ChatSession.Fitted(talk, "S", 3300);
        Assert.StartsWith("three", (string?)less[0]["content"]);
        Assert.Equal(2, less.Count);
        // What was said itself is as it was.
        Assert.Equal(3000, ((string)talk[1]["content"]!).Length);
    }

    [Fact]
    public void AnAddressIsTakenAsPeopleGiveIt()
    {
        Assert.Equal(LmStudio.DefaultAddress, LmStudio.Tidied("  "));
        Assert.Equal("http://192.168.1.5:1234", LmStudio.Tidied("192.168.1.5:1234/v1/"));
        Assert.True(new LmStudio("localhost:1234").IsHere);
        Assert.False(new LmStudio("192.168.1.5:1234").IsHere);
    }

    [Fact]
    public Task ThePanelListsTheModelsAndShowsTheTalk() => WithStudio(async (studio, model) =>
    {
        var panel = new ChatPanel(model, () => { });
        var window = new Window { Content = panel, Width = 346, Height = 700, Left = -6000, Top = -6000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFB)) };
        window.Show();
        try
        {
            await panel.List();
            var list = (ComboBox)panel.FindName("ModelList");
            Assert.Equal("Test model - loaded", ((AiModel)list.SelectedItem).Label);
            Assert.Equal(2, list.Items.Count);
            // Loaded is not chosen: another loaded tomorrow is taken then.
            Assert.Null(model.ChatModel);
            await Picture(panel, "chat-empty");

            studio.Calls(("library", """{"search":"box"}"""), ("add_shapes", """{"shapes":[{"shape":"Cube"}]}"""), ("nonsense", "{}"));
            studio.Says("I added a **20 mm cube**. You could also:\n\n- round its edges with `Round`\n- make it hollow\n\nShall I?");
            await panel.Chat.Send("Make me a small cube to start from", null);
            var talk = (ItemsControl)panel.FindName("Talk");
            Assert.Equal(panel.Chat.Lines.Count, talk.Items.Count);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)panel.FindName("Welcome")).Visibility);
            await Picture(panel, "chat-talk");

            // Sent from the box, and brought back to it.
            var box = (TextBox)panel.FindName("Box");
            foreach (string said in new[] { "Make it red", "Make it blue" })
            {
                studio.Says("Done.");
                box.Text = said;
                await panel.Send();
                Assert.Equal("", box.Text);
            }
            panel.GoBack(earlier: true);
            Assert.Equal("Make it blue", box.Text);
            panel.GoBack(earlier: true);
            panel.GoBack(earlier: true); // no further than the first
            Assert.Equal("Make it red", box.Text);
            panel.GoBack(earlier: false);
            panel.GoBack(earlier: false);
            Assert.Equal("", box.Text);

            model.ChatAddress = "http://127.0.0.1:9";
            await panel.List();
            Assert.Equal(Visibility.Visible, ((FrameworkElement)panel.FindName("Trouble")).Visibility);
            await Picture(panel, "chat-trouble");
        }
        finally
        {
            window.Close();
            await panel.DisposeAsync();
        }
    });

    [Fact]
    public Task WhatModelsWriteAsMarkdownIsShownAsMeant() => WithStudio((_, _) =>
    {
        var block = new TextBlock();
        ChatText.SetOf(block, "## Sizes\n* **Wide**: `20`\n2 * 3 * 4\n```\na**b**\n```");
        string text = string.Concat(block.Inlines.Select(i => i is LineBreak ? "\n" : new TextRange(i.ContentStart, i.ContentEnd).Text));
        Assert.Equal("Sizes\n\u2022 Wide: 20\n2 * 3 * 4\na**b**", text);
        Assert.Equal(2, block.Inlines.OfType<Bold>().Count());

        // A click on a word of it is a click on that piece of text, which is no visual: it took the app down.
        var box = new TextBox { Tag = "transform" };
        var piece = block.Inlines.OfType<Bold>().First().Inlines.First();
        Assert.Null(MainWindow.FindTextBox(piece));
        Assert.Same(box, MainWindow.FindTextBox(box));
        return Task.CompletedTask;
    });

    // --- The stand-in ----------------------------------------------------------------------------

    private static async Task Picture(FrameworkElement what, string name)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        var drawn = new DrawingVisual();
        using (var context = drawn.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFB)), null, new Rect(what.RenderSize));
            context.DrawRectangle(new VisualBrush(what), null, new Rect(what.RenderSize));
        }
        var bitmap = new RenderTargetBitmap((int)what.ActualWidth, (int)what.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(to);
    }

    private static Task WithChat(Func<ChatSession, Studio, MainViewModel, Task> test) => WithStudio(async (studio, model) =>
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-chat-").FullName;
        var scene = WebSession.OfTheWindow(model, new WebProjects(folder));
        await using (var chat = new ChatSession(() => new LmStudio(model.ChatAddress), () => SceneTools.Open(folder, scene)) { ToolIsOpen = () => model.IsToolInHand })
            await test(chat, studio, model);
        Directory.Delete(folder, recursive: true);
    });

    /// <summary>On a thread with a dispatcher, as the window's is.</summary>
    private static async Task WithStudio(Func<Studio, MainViewModel, Task> test)
    {
        await using var studio = await Studio.Start();
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var model = new MainViewModel { LeavesTheComputerAlone = true };
            model.ChatAddress = studio.Address;
            studio.Window = Dispatcher.CurrentDispatcher;
            async void Run()
            {
                try { await test(studio, model); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
                finally { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(Run);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Task.Run(thread.Join);
        error?.Throw();
    }

    private sealed class Studio : IAsyncDisposable
    {
        private readonly ConcurrentQueue<Func<HttpResponse, CancellationToken, Task>> answers = new();
        private WebApplication web = null!;
        private Action? before;

        public string Address { get; private set; } = "";
        public List<JsonObject> Asked { get; } = [];
        public bool Vision { get; set; }
        public int Context { get; set; } = 32768;
        public int LoadedWith { get; private set; }
        public Dispatcher? Window { get; set; }

        /// <summary>Something done in the window before the next answer comes.</summary>
        public void Before(Action act) => before = act;

        public void Says(string text) => answers.Enqueue(async (to, _) =>
        {
            foreach (var piece in text.Chunk(7)) await Send(to, new JsonObject { ["content"] = new string(piece) });
            await End(to, "stop");
        });

        public void Calls(params (string Name, string Arguments)[] calls)
        {
            var act = before;
            before = null;
            answers.Enqueue(async (to, _) =>
            {
                if (act is not null) await Window!.InvokeAsync(act);
                for (int i = 0; i < calls.Length; i++)
                {
                    var (name, arguments) = calls[i];
                    JsonObject Piece(string? id, string? called, string part) => new()
                    {
                        ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = i, ["id"] = id, ["function"] = new JsonObject { ["name"] = called, ["arguments"] = part } }),
                    };
                    await Send(to, Piece($"c{Guid.NewGuid():N}", name, ""));
                    foreach (var piece in arguments.Chunk(9)) await Send(to, Piece(null, null, new string(piece)));
                }
                await End(to, "tool_calls");
            });
        }

        public void Hangs(string after) => answers.Enqueue(async (to, stop) =>
        {
            await Send(to, new JsonObject { ["content"] = after });
            try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) { }
        });

        private static async Task Send(HttpResponse to, JsonObject delta)
        {
            await to.WriteAsync("data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = null }) }.ToJsonString() + "\n\n");
            await to.Body.FlushAsync();
        }

        private static async Task End(HttpResponse to, string why) =>
            await to.WriteAsync("data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject(), ["finish_reason"] = why }) }.ToJsonString() + "\n\ndata: [DONE]\n\n");

        public static async Task<Studio> Start()
        {
            var studio = new Studio();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0));
            var web = studio.web = builder.Build();

            web.MapGet("/api/v1/models", () => Results.Text(new JsonObject
            {
                ["models"] = new JsonArray(
                    Model("test/other", "Other model", null, false),
                    Model("test/model", "Test model", studio.Context > 0 ? studio.Context : null, studio.Vision),
                    new JsonObject { ["type"] = "embedding", ["key"] = "test/embedding", ["loaded_instances"] = new JsonArray() }),
            }.ToJsonString(), "application/json"));
            web.MapPost("/api/v1/models/load", async (HttpRequest request) =>
            {
                var asked = (await JsonNode.ParseAsync(request.Body))!;
                studio.LoadedWith = studio.Context = (int)asked["context_length"]!;
                return Results.Text("{}", "application/json");
            });
            web.MapPost("/v1/chat/completions", async (HttpContext http) =>
            {
                studio.Asked.Add((await JsonNode.ParseAsync(http.Request.Body))!.AsObject());
                http.Response.ContentType = "text/event-stream";
                if (studio.answers.TryDequeue(out var answer)) await answer(http.Response, http.RequestAborted);
                else await http.Response.WriteAsync("data: {\"error\":{\"message\":\"the test had nothing more to say\"}}\n\n");
            });
            await web.StartAsync();
            studio.Address = web.Urls.Single();
            return studio;

            static JsonObject Model(string key, string name, int? loaded, bool vision) => new()
            {
                ["type"] = "llm", ["key"] = key, ["display_name"] = name, ["max_context_length"] = 131072,
                ["capabilities"] = new JsonObject { ["vision"] = vision, ["trained_for_tool_use"] = key == "test/model" },
                ["loaded_instances"] = loaded is { } context
                    ? new JsonArray(new JsonObject { ["id"] = key, ["config"] = new JsonObject { ["context_length"] = context } }) : new JsonArray(),
            };
        }

        public async ValueTask DisposeAsync()
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await web.StopAsync(soon.Token);
            await web.DisposeAsync();
        }
    }
}
