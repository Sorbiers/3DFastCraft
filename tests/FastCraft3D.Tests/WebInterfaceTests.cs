using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The web interface over a real connection: who gets in, and that scenes and selections stay apart.</summary>
public class WebInterfaceTests
{
    private const string Key = "a-key-for-the-tests";

    /// <summary>The cookie that stands for it.</summary>
    private static readonly string Pass = Convert.ToHexStringLower(
        System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), "3DFastCraft web"u8));

    /// <summary>A server with a window's view model on a thread that pumps, as the app's does.</summary>
    private static async Task WithServer(Func<string, Task> body, string? folder = null)
    {
        // Never the real folder: that one has somebody's projects in it.
        string mine = folder ?? Directory.CreateTempSubdirectory("fc3d-web-").FullName;
        int at;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            at = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var made = new TaskCompletionSource<WebServer>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher? pump = null;
        var window = new Thread(() =>
        {
            pump = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(pump));
            pump.BeginInvoke(async () =>
            {
                try { made.SetResult(await WebServer.Start(new WebOptions(at, Key, false, mine) { Discard = Gone }, new MainViewModel { LeavesTheComputerAlone = true })); }
                catch (Exception ex) { made.SetException(ex); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        window.SetApartmentState(ApartmentState.STA);
        window.Start();

        var server = await made.Task;
        try { await body($"localhost:{at}"); }
        finally
        {
            await server.DisposeAsync();
            pump!.InvokeShutdown();
            if (folder is null) Directory.Delete(mine, recursive: true);
        }
    }

    /// <summary>In place of the recycle bin, which is the real one of whoever runs the tests.</summary>
    private static void Gone(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }

    private sealed class Browser : IAsyncDisposable
    {
        private readonly ClientWebSocket socket = new();
        private int sent;
        public JsonElement State { get; private set; }

        public static async Task<Browser> Open(string host, string session)
        {
            var browser = new Browser();
            browser.socket.Options.SetRequestHeader("Cookie", $"fc3d-{host.Split(':')[1]}={Pass}");
            await browser.socket.ConnectAsync(new Uri($"ws://{host}/api/live/{session}"), Soon());
            await browser.Until(_ => true);
            return browser;
        }

        private static CancellationToken Soon() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

        public async Task Until(Func<JsonElement, bool> seen)
        {
            var soon = Soon();
            var buffer = new byte[1 << 20];
            while (true)
            {
                int length = 0;
                WebSocketReceiveResult got;
                do
                {
                    got = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), soon);
                    length += got.Count;
                } while (!got.EndOfMessage);

                using var message = JsonDocument.Parse(buffer.AsMemory(0, length));
                string kind = message.RootElement.GetProperty("t").GetString()!;
                if (kind == "files") Asked.Add(message.RootElement.GetProperty("accept").GetString()!);
                if (kind == "contact")
                    Reach[message.RootElement.GetProperty("ask").GetInt32()] = message.RootElement.GetProperty("far") is { ValueKind: JsonValueKind.Number } far ? far.GetSingle() : null;
                if (kind == "versions") Versions = message.RootElement.Clone();
                if (kind != "state") continue;
                State = message.RootElement.Clone();
                if (State.GetProperty("done").GetInt32() >= sent && seen(State)) return;
            }
        }

        /// <summary>How far it has been told that something can go, by what it asked as.</summary>
        public Dictionary<int, float?> Reach { get; } = [];

        /// <summary>What it was last told of the versions kept in the project's file.</summary>
        public JsonElement Versions { get; private set; }

        /// <summary>The kinds of file it has been asked for.</summary>
        public List<string> Asked { get; } = [];

        public async Task Ask(string json, Func<JsonElement, bool>? seen = null)
        {
            await Send(json);
            await Until(seen ?? (_ => true));
        }

        /// <summary>Asks without waiting, for what has no answer of its own.</summary>
        public Task Send(string json) => socket.SendAsync(
            Encoding.UTF8.GetBytes($"{{\"n\":{++sent},{json}}}"), WebSocketMessageType.Text, true, Soon());

        public JsonElement[] Objects => State.GetProperty("objects").EnumerateArray().ToArray();
        public string[] Picks => State.GetProperty("picks").EnumerateArray().Select(p => p.GetString()!).ToArray();
        public JsonElement Tool => State.GetProperty("tool");

        /// <summary>The field of the tool in hand that says this.</summary>
        public JsonElement Field(string label) => Tool.GetProperty("fields").EnumerateArray()
            .First(f => f.GetProperty("label").GetString() == label && f.GetProperty("kind").GetString() != "note");

        public Task Set(string label, string value, Func<JsonElement, bool>? seen = null) => Ask($$"""
            "c":"field","id":"{{Field(label).GetProperty("id").GetString()}}","value":"{{value}}"
            """, seen);

        public Task Run(string command, string? argument = null, Func<JsonElement, bool>? seen = null) => Ask(
            $"\"c\":\"run\",\"cmd\":\"{command}\"" + (argument is null ? "" : $",\"arg\":\"{argument}\""), seen);

        public static bool HasTool(JsonElement s) => s.GetProperty("tool").ValueKind != JsonValueKind.Null;
        public static bool IsDone(JsonElement s) => !HasTool(s) && s.GetProperty("busy").ValueKind == JsonValueKind.Null;

        public string Id(int i) => Objects[i].GetProperty("id").GetString()!;

        public async ValueTask DisposeAsync()
        {
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", Soon()); } catch (WebSocketException) { }
            socket.Dispose();
        }
    }

    private static HttpClient Client(string host, bool withKey = true)
    {
        var http = new HttpClient { BaseAddress = new Uri($"http://{host}") };
        if (withKey) http.DefaultRequestHeaders.Add("Cookie", $"fc3d-{host.Split(':')[1]}={Pass}");
        return http;
    }

    private static async Task<string> NewScene(HttpClient http, string? project = null)
    {
        var answer = await http.PostAsync("/api/session" + (project is null ? "" : "?project=" + Uri.EscapeDataString(project)), null);
        answer.EnsureSuccessStatusCode();
        using var read = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        return read.RootElement.GetProperty("id").GetString()!;
    }

    [Fact]
    public void NothingListensUnlessItIsAskedFor()
    {
        Assert.Null(WebOptions.From(["house.stl"]));
        Assert.Equal(9000, WebOptions.From(["--web", "--web-port=9000"])!.Port);
        Assert.NotEqual(WebOptions.From(["--web"])!.Key, WebOptions.From(["--web"])!.Key);
    }

    [Fact]
    public void AKeyTooShortToBeSafeIsReplacedAndSaidToBe()
    {
        var given = WebOptions.From(["--web", "--web-key=123456789abc"])!;
        Assert.Equal("123456789abc", given.Key);
        Assert.False(given.KeyTooShort);

        var tooShort = WebOptions.From(["--web", "--web-password=1234567"])!;
        Assert.NotEqual("1234567", tooShort.Key);
        Assert.True(tooShort.KeyTooShort);

        Assert.False(WebOptions.From(["--web"])!.KeyTooShort);
    }

    [Fact]
    public Task NobodyGetsInWithoutTheKeyOrFromAnotherSite() => WithServer(async host =>
    {
        using var stranger = Client(host, withKey: false);
        foreach (string path in new[] { "/", "/app.js", $"/?k={Key}", "/?t=wrong", "/api/projects", "/api/scenes", "/api/export/x/scene.stl" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync("/api/session", null)).StatusCode);

        // What it gets in place of everything is the page that asks, and nothing of the scene's.
        string asked = await (await stranger.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("type=\"password\"", asked);
        Assert.DoesNotContain("app.js", asked);

        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync("/api/login", new StringContent("wrong"))).StatusCode);
        var let = await stranger.PostAsync("/api/login", new StringContent(Key));
        Assert.Equal(HttpStatusCode.OK, let.StatusCode);
        string cookie = Assert.Single(let.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Key, cookie);

        using var known = Client(host);
        Assert.Equal(HttpStatusCode.OK, (await known.GetAsync("/app.js")).StatusCode);
        var elsewhere = new HttpRequestMessage(HttpMethod.Get, "/app.js");
        elsewhere.Headers.Add("Origin", "http://example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await known.SendAsync(elsewhere)).StatusCode);
    });

    [Fact]
    public Task SomebodyGuessingAtThePasswordIsMadeToWait() => WithServer(async host =>
    {
        using var stranger = Client(host, withKey: false);
        for (int i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync("/api/login", new StringContent("guess" + i))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await stranger.PostAsync("/api/login", new StringContent(Key))).StatusCode);
    });

    [Fact]
    public Task TheScenesOpenAreListedWithWhoIsInThem() => WithServer(async host =>
    {
        using var http = Client(host);
        async Task<JsonElement[]> Scenes() =>
            JsonDocument.Parse(await http.GetStringAsync("/api/scenes")).RootElement.Clone().EnumerateArray().ToArray();

        Assert.True(Assert.Single(await Scenes()).GetProperty("window").GetBoolean());
        string scene = await NewScene(http);
        await using (var one = await Browser.Open(host, scene))
        {
            await one.Ask("""
                "c":"name","name":"Anna"
                """);
            await one.Run("insert", "Cube");
            var listed = (await Scenes()).Single(s => s.GetProperty("id").GetString() == scene);
            Assert.Equal("Anna", Assert.Single(listed.GetProperty("people").EnumerateArray()).GetString());
            Assert.Equal(1, listed.GetProperty("parts").GetInt32());
        }

        // Left, it is still there to come back to, and nobody is counted in it.
        for (int i = 0; i < 50; i++)
        {
            if ((await Scenes()).Single(s => s.GetProperty("id").GetString() == scene).GetProperty("people").GetArrayLength() == 0) return;
            await Task.Delay(50);
        }
        Assert.Fail("Somebody who left is still counted");
    });

    [Fact]
    public Task ASplitPlaneIsTiltedByItsRings() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("split", seen: Browser.HasTool);
        await one.Set("Across", "Z");
        for (int i = 0; i < 2; i++)
            await one.Ask("""
                "c":"field","id":"turn","value":"X 45"
                """);
        var plane = one.State.GetProperty("plane").EnumerateArray().Select(v => MathF.Abs(v.GetSingle())).ToArray();
        Assert.Equal(1f, plane[1], 0.001f);
        Assert.Equal(0f, plane[2], 0.001f);
    });

    [Fact]
    public Task TwoScenesKnowNothingOfEachOther() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await using var two = await Browser.Open(host, await NewScene(http));

        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cube"
            """);
        await two.Ask("""
            "c":"run","cmd":"insert","arg":"Sphere"
            """);

        Assert.Equal("Cube", Assert.Single(one.Objects).GetProperty("name").GetString());
        Assert.Equal("Sphere", Assert.Single(two.Objects).GetProperty("name").GetString());
    });

    [Fact]
    public Task TwoPeopleInOneSceneEachHaveTheirOwnSelection() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await using var two = await Browser.Open(host, scene);

        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cube"
            """);
        await two.Ask("""
            "c":"run","cmd":"insert","arg":"Sphere"
            """);
        await one.Until(s => s.GetProperty("objects").GetArrayLength() == 2);
        Assert.Equal([one.Id(0)], one.Picks);
        Assert.Equal([one.Id(1)], two.Picks);

        // What one asks for is done to what one has selected, though two was the last to click.
        await one.Ask("""
            "c":"run","cmd":"delete"
            """);
        Assert.Equal("Sphere", Assert.Single(one.Objects).GetProperty("name").GetString());
        await two.Until(s => s.GetProperty("objects").GetArrayLength() == 1);
        Assert.Equal([two.Id(0)], two.Picks);
    });

    [Fact]
    public Task OneCutsWhileTheOtherWaitsForTheToolAndTheHoleIsInTheFile() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await using var two = await Browser.Open(host, scene);

        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cube"
            """);
        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cylinder"
            """);
        string cube = one.Id(0), pin = one.Id(1);
        await one.Ask($$"""
            "c":"move","label":"Resize","items":[{"id":"{{pin}}","p":[0,0,10],"r":[0,0,0],"s":[0.5,0.5,3]}]
            """);
        await one.Ask($$"""
            "c":"pick","id":"{{cube}}"
            """);
        await one.Ask($$"""
            "c":"pick","id":"{{pin}}","add":true
            """);
        await one.Ask("""
            "c":"run","cmd":"subtract"
            """);
        Assert.Equal("subtract", one.State.GetProperty("tool").GetProperty("id").GetString());

        await two.Ask("""
            "c":"run","cmd":"insert","arg":"Cone"
            """);
        Assert.Equal(2, two.Objects.Length);
        Assert.Contains("tool open", two.State.GetProperty("held").GetString());

        await one.Ask("""
            "c":"run","cmd":"apply"
            """, s => s.GetProperty("objects").GetArrayLength() == 1 && s.GetProperty("busy").ValueKind == JsonValueKind.Null);
        Assert.True(one.Objects[0].GetProperty("tris").GetInt32() > 12);

        var stl = await http.GetByteArrayAsync($"/api/export/{scene}/scene.stl");
        Assert.Equal(one.Objects[0].GetProperty("tris").GetInt32(), BitConverter.ToInt32(stl, 80));
        var mesh = await http.GetByteArrayAsync($"/api/mesh/{scene}/{one.Objects[0].GetProperty("mesh").GetString()}");
        Assert.Equal(8 + BitConverter.ToInt32(mesh, 0) * 12 + BitConverter.ToInt32(mesh, 4) * 4, mesh.Length);
    });

    [Fact]
    public Task ATextureIsPreviewedAndAppliedFromTheDescriptionOfItsPanel() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cube"
            """);
        await one.Ask("""
            "c":"run","cmd":"texture"
            """);
        await one.Ask("""
            "c":"field","id":"texture","value":"Siding"
            """);
        await one.Ask("""
            "c":"field","id":"pitch","value":"4"
            """);
        await one.Ask("""
            "c":"field","id":"raised","value":"true"
            """);

        var m = one.Objects[0].GetProperty("m").EnumerateArray().Select(v => v.GetSingle()).ToArray();
        await one.Ask($$"""
            "c":"face","id":"{{one.Id(0)}}","point":[{{m[12]}},-10,{{m[14].ToString(System.Globalization.CultureInfo.InvariantCulture)}}],"normal":[0,-1,0]
            """, s => s.GetProperty("preview").ValueKind == JsonValueKind.String);
        Assert.Contains(one.State.GetProperty("tool").GetProperty("fields").EnumerateArray(), f => f.GetProperty("id").GetString() == "slope");

        await one.Ask("""
            "c":"run","cmd":"apply"
            """, s => s.GetProperty("tool").ValueKind == JsonValueKind.Null && s.GetProperty("busy").ValueKind == JsonValueKind.Null);
        Assert.True(one.Objects[0].GetProperty("tris").GetInt32() > 12);
    });

    /// <summary>Saving is not asked for: closing the browser is enough, and so is the server stopping.</summary>
    [Fact]
    public async Task AProjectIsThereAgainAfterTheBrowserAndTheServerHaveGone()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-web-").FullName;
        try
        {
            await WithServer(async host =>
            {
                using var http = Client(host);
                await using var one = await Browser.Open(host, await NewScene(http));
                Assert.NotEmpty(one.State.GetProperty("project").GetString()!);
                await one.Ask("""
                    "c":"run","cmd":"insert","arg":"Cube"
                    """);
                await one.Ask("""
                    "c":"project","name":"My castle"
                    """);
                await one.Ask("""
                    "c":"project","name":"../My castle"
                    """);
                Assert.Equal("My castle", one.State.GetProperty("project").GetString());
                await one.Ask("""
                    "c":"run","cmd":"insert","arg":"Cone"
                    """);
                Assert.False(one.State.GetProperty("saved").GetBoolean());
            }, folder);

            // Still there as an ordinary project, for the app to open.
            Assert.True(FastCraft3D.Io.SceneSerializer.IsProject(Path.Combine(folder, "My castle.3mf")));
            Assert.Equal(2, FastCraft3D.Io.SceneSerializer.Load(Path.Combine(folder, "My castle.3mf")).Count);
            Assert.Single(Directory.GetFiles(folder));

            await WithServer(async host =>
            {
                using var http = Client(host);
                Assert.Contains("\"My castle\"", await http.GetStringAsync("/api/projects"));
                Assert.NotEmpty(await http.GetByteArrayAsync("/api/picture/My%20castle"));

                string scene = await NewScene(http, "My castle");
                await using var one = await Browser.Open(host, scene);
                Assert.Equal(["Cube", "Cone"], one.Objects.Select(o => o.GetProperty("name").GetString()!));
                Assert.True(one.State.GetProperty("saved").GetBoolean());

                // Somebody else opening it joins, so there are never two to save over each other.
                Assert.Equal(scene, await NewScene(http, "my castle"));
                Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/api/session?project=..%2F..%2Fsecret", null)).StatusCode);
            }, folder);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task WorkSavedInTheAppMeanwhileIsNotWrittenOverAndAnEmptiedPlateKeepsTheOld()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-web-").FullName;
        string file = Path.Combine(folder, "House.3mf");
        var theirs = new FastCraft3D.Model.Scene();
        theirs.Objects.Add(new("Theirs", FastCraft3D.Geometry.Primitives.Box(10, 10, 10)));
        FastCraft3D.Io.SceneSerializer.Save(file, theirs);
        try
        {
            await WithServer(async host =>
            {
                using var http = Client(host);
                await using var one = await Browser.Open(host, await NewScene(http, "House"));

                await one.Ask("""
                    "c":"run","cmd":"selectall"
                    """);
                await one.Ask("""
                    "c":"run","cmd":"delete"
                    """);
                await one.Ask("""
                    "c":"save"
                    """);
                Assert.Single(FastCraft3D.Io.SceneSerializer.Load(file));

                theirs.Objects.Add(new("Theirs too", FastCraft3D.Geometry.Primitives.Box(5, 5, 5)));
                FastCraft3D.Io.SceneSerializer.Save(file, theirs);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));

                await one.Ask("""
                    "c":"run","cmd":"insert","arg":"Cube"
                    """);
                await one.Ask("""
                    "c":"save"
                    """, s => s.GetProperty("saved").GetBoolean());
                Assert.Equal("House 2", one.State.GetProperty("project").GetString());
            }, folder);

            Assert.Equal(2, FastCraft3D.Io.SceneSerializer.Load(file).Count);
            Assert.Single(FastCraft3D.Io.SceneSerializer.Load(Path.Combine(folder, "House 2.3mf")));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public Task NonsenseFromABrowserChangesNothing() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await one.Ask("""
            "c":"run","cmd":"insert","arg":"Cube"
            """);
        string before = one.Objects[0].GetProperty("m").ToString(), cube = one.Id(0);

        foreach (string bad in new[]
        {
            "\"c\":\"move\"", "\"c\":\"run\"", "\"c\":\"pick\"", "\"c\":\"nothing\"", "\"c\":\"run\",\"cmd\":\"insert\",\"arg\":\"House\"",
            $"\"c\":\"move\",\"items\":[{{\"id\":\"{cube}\",\"p\":[1e30,0,0],\"r\":[0,0,0],\"s\":[1,1,1]}}]",
            $"\"c\":\"move\",\"items\":[{{\"id\":\"{cube}\",\"p\":[0,0,0],\"r\":[0,0,0],\"s\":[0,1,1]}}]",
            $"\"c\":\"move\",\"items\":[{{\"id\":\"{cube}\",\"p\":[0]}}]",
            "\"c\":\"move\",\"items\":[{\"id\":7}]"
        })
            await one.Ask(bad);

        Assert.Equal(before, Assert.Single(one.Objects).GetProperty("m").ToString());
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await http.PostAsync($"/api/import/{scene}?name=..%2F..%2Fevil.exe", new ByteArrayContent([1]))).StatusCode);
        // Read with a dialog on the server's screen, or by a program that is done after the file is gone.
        foreach (string name in new[] { "survey.laz", "motor.step" })
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync($"/api/import/{scene}?name={name}", new ByteArrayContent([1]))).StatusCode);
    });

    [Fact]
    public Task APanelOfTheAppsIsReadAsDataAndWorkedFromABrowser() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("custom", seen: Browser.HasTool);
        Assert.Equal("Custom shape", one.Tool.GetProperty("title").GetString());

        // What is shown while it is open is on the plate, and gone again when it is cancelled.
        Assert.Single(one.Objects);
        await one.Set("Cancel", "", Browser.IsDone);
        Assert.Empty(one.Objects);

        await one.Run("custom", seen: Browser.HasTool);
        var kinds = one.Field("Shape").GetProperty("choices").EnumerateArray().ToList();
        string cylinder = kinds.First(c => c.GetProperty("label").GetString() == "Cylinder").GetProperty("id").GetString()!;
        await one.Set("Shape", cylinder);
        await one.Set("Width", "30.5");
        await one.Set("Segments", "12");
        Assert.Equal("30.5", one.Field("Width").GetProperty("value").GetString());
        await one.Set("Add", "", Browser.IsDone);

        Assert.Equal("Cylinder", Assert.Single(one.Objects).GetProperty("name").GetString());
        Assert.True(one.Objects[0].GetProperty("tris").GetInt32() <= 48);
        Assert.Equal([one.Id(0)], one.Picks);
    });

    [Fact]
    public Task EveryToolOpensAndIsPutDownAgainWithNothingChanged() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cylinder");
        string cube = one.Id(0);
        string before = string.Join(';', one.Objects.Select(o => o.GetProperty("m").ToString() + o.GetProperty("tris")));

        foreach (string tool in new[] { "simplify", "smooth", "hollow", "split", "extrude", "measure", "emboss", "texture", "cladding", "hole", "text",
            "keyhole", "round", "twist", "taper", "bend", "grow", "stretch", "trim", "fillup", "repeat", "voronoi", "mould", "sprue", "cornertabs", "rebuild", "fuse", "printable", "melt",
            "lay", "bestface", "alignface", "centreface", "distribute", "pivot", "sketch", "splitconnect", "splitfit", "studs", "surface" })
        {
            bool two = tool is "cornertabs" or "sprue" or "distribute";
            await one.Ask(two ? "\"c\":\"run\",\"cmd\":\"selectall\"" : $"\"c\":\"pick\",\"id\":\"{cube}\"");
            try { await one.Run(tool, seen: Browser.HasTool); }
            catch (OperationCanceledException) { Assert.Fail($"{tool} did not open"); }

            // Those that only wait for a click have nothing to set.
            if (tool is not ("lay" or "pivot" or "surface")) Assert.True(one.Tool.GetProperty("fields").GetArrayLength() > 0, tool);
            await one.Run("cancel", seen: Browser.IsDone);
            Assert.Equal(before, string.Join(';', one.Objects.Select(o => o.GetProperty("m").ToString() + o.GetProperty("tris"))));
        }
        Assert.Equal("Insert Cylinder", one.State.GetProperty("undo").GetString());
    });

    [Fact]
    public Task EveryPartOfTheLibraryOpensWithItsSettingsAndOneIsPutOnThePlate() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        var parts = WebServer.LibraryIds;
        Assert.True(parts.Count > 20);

        // This one is made from a picture, which the browser is asked for.
        Assert.Contains("lithophane.picture", parts);
        await one.Run("library", "lithophane.picture");
        await one.Ask("\"c\":\"pick\",\"id\":null", _ => one.Asked.Count > 0);
        foreach (string part in parts.Where(p => p != "lithophane.picture"))
        {
            try { await one.Run("library", part, Browser.HasTool); }
            catch (OperationCanceledException) { Assert.Fail($"{part} did not open"); }
            Assert.True(one.Tool.GetProperty("fields").EnumerateArray().Count(f => f.GetProperty("kind").GetString() is "number" or "choice" or "check") > 0, part);
            await one.Run("cancel", seen: Browser.IsDone);
            Assert.Empty(one.Objects);
        }

        await one.Run("library", parts[0], Browser.HasTool);
        await one.Until(s => s.GetProperty("objects").GetArrayLength() > 0);
        await one.Set("Insert", "", s => Browser.IsDone(s) && s.GetProperty("objects").GetArrayLength() > 0);
        Assert.Contains(one.Objects, o => o.GetProperty("made").GetBoolean());
    });

    [Fact]
    public Task AReadyMadeShapeHasAPictureAndIsPutOnThePlateByItsName() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        var picture = await http.GetAsync("/api/shape/MobiusStrip");
        Assert.Equal("image/png", picture.Content.Headers.ContentType?.MediaType);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await http.GetAsync("/api/shape/Banana")).StatusCode);

        await one.Run("insert", "MobiusStrip");
        Assert.Contains(one.Objects, o => o.GetProperty("name").GetString() == "Möbius strip");
    });

    [Fact]
    public Task ASplitFollowsItsPlaneAndTheTapeReadsBetweenTwoPoints() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        string cube = one.Id(0);
        await one.Run("split", seen: Browser.HasTool);
        Assert.Equal(4, one.State.GetProperty("plane").GetArrayLength());
        await one.Set("Across", "Z");
        await one.Set("At", "5");
        Assert.Equal([0f, 0f, 1f, 5f], one.State.GetProperty("plane").EnumerateArray().Select(v => v.GetSingle()));
        await one.Run("apply", seen: s => Browser.IsDone(s) && s.GetProperty("objects").GetArrayLength() == 2);

        await one.Run("undo", seen: s => s.GetProperty("objects").GetArrayLength() == 1);
        await one.Run("measure", seen: Browser.HasTool);
        foreach (string point in new[] { "[0,0,0]", "[30,40,0]" })
            await one.Ask($$"""
                "c":"face","id":"{{cube}}","point":{{point}},"normal":[0,0,1]
                """);
        Assert.StartsWith("50 mm", one.Tool.GetProperty("summary").GetString());
        Assert.Equal(2, one.State.GetProperty("tapes").EnumerateArray().Last().GetArrayLength());
        await one.Run("cancel", seen: Browser.IsDone);
    });

    [Fact]
    public Task ASplitOffersWhatTheAppsPanelDoesAndCanHideWhatItThrowsAway() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("split", seen: Browser.HasTool);
        var slider = one.Tool.GetProperty("fields").EnumerateArray().First(f => f.GetProperty("kind").GetString() == "slider");
        Assert.True(slider.GetProperty("min").GetDouble() < slider.GetProperty("max").GetDouble());
        Assert.DoesNotContain(one.Tool.GetProperty("fields").EnumerateArray(), f => f.GetProperty("label").GetString() == "Discarded");

        await one.Set("Keep", "Front");
        await one.Set("Discarded", "Hidden");
        Assert.Equal("Hidden", one.State.GetProperty("offcut").GetString());
        await one.Run("cancel", seen: Browser.IsDone);
    });

    [Fact]
    public Task AKeyholeIsShownOnItsFaceAndAPivotWhereItWasSet() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        string cube = one.Id(0);
        await one.Ask($$"""
            "c":"move","label":"Resize","items":[{"id":"{{cube}}","p":[0,0,50],"r":[0,0,0],"s":[5,5,5]}]
            """);
        await one.Run("keyhole", seen: Browser.HasTool);
        await one.Ask($$"""
            "c":"face","id":"{{cube}}","point":[0,-50,50],"normal":[0,-1,0]
            """, s => s.GetProperty("preview").ValueKind == JsonValueKind.String);
        await one.Run("cancel", seen: Browser.IsDone);

        Assert.Equal(JsonValueKind.Null, one.Objects[0].GetProperty("pivot").ValueKind);
        await one.Run("pivot", seen: Browser.HasTool);
        await one.Ask($$"""
            "c":"face","id":"{{cube}}","point":[50,0,100],"normal":[0,0,1]
            """, s => s.GetProperty("objects")[0].GetProperty("pivot").ValueKind == JsonValueKind.Array);
        Assert.Equal([50f, 0f, 100f], one.Objects[0].GetProperty("pivot").EnumerateArray().Select(v => MathF.Round(v.GetSingle(), 3)));
    });

    [Fact]
    public Task AFacePointedAtIsLitAndOneReadIsMarked() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        string cube = one.Id(0);
        await one.Run("surface", seen: Browser.HasTool);
        await one.Ask($$"""
            "c":"hover","id":"{{cube}}","point":[0,0,20],"normal":[0,0,1]
            """, s => s.GetProperty("preview").ValueKind == JsonValueKind.String);
        await one.Ask($$"""
            "c":"face","id":"{{cube}}","point":[0,0,20],"normal":[0,0,1]
            """, s => s.GetProperty("dots").GetArrayLength() == 1);
        await one.Ask("\"c\":\"hover\"");
        await one.Run("cancel", seen: s => Browser.IsDone(s) && s.GetProperty("preview").ValueKind == JsonValueKind.Null);
    });

    [Fact]
    public Task TheSceneSettingsSetThePrintableAreaTheLightAndTheScale() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Ask("\"c\":\"scene\",\"key\":\"width\",\"value\":\"250\"", s => s.GetProperty("plate")[0].GetSingle() == 250);
        await one.Ask("\"c\":\"scene\",\"key\":\"scale\",\"value\":\"87\"", s => s.GetProperty("scene").GetProperty("scale").GetSingle() == 87);
        await one.Ask("\"c\":\"scene\",\"key\":\"ambient\",\"value\":\"0.5\"",
            s => MathF.Abs(s.GetProperty("light").GetProperty("ambient").GetSingle() - 0.5f) < 1e-3f);
        Assert.Equal(JsonValueKind.Null, one.State.GetProperty("scene").GetProperty("preset").ValueKind);

        string preset = one.State.GetProperty("scene").GetProperty("presets")[0].GetString()!;
        await one.Ask($"\"c\":\"scene\",\"key\":\"preset\",\"value\":\"{preset}\"",
            s => s.GetProperty("scene").GetProperty("preset").GetString() == preset);
        await one.Ask("\"c\":\"scene\",\"key\":\"width\",\"value\":\"nonsense\"");
        Assert.Equal(250, one.State.GetProperty("plate")[0].GetSingle());

        await one.Ask("\"c\":\"scene\",\"key\":\"printer\",\"value\":\"Prusa XL\"",
            s => s.GetProperty("scene").GetProperty("printer").GetString() == "Prusa XL" && s.GetProperty("plate")[0].GetSingle() == 360);
        await one.Ask("\"c\":\"scene\",\"key\":\"printer\",\"value\":\"no such\"");
        Assert.Equal("Prusa XL", one.State.GetProperty("scene").GetProperty("printer").GetString());
    });

    [Fact]
    public Task TwoPartsStandingOnEachOtherShowWhereTheirConnectorsGo() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cube");
        for (int i = 0; i < 2; i++)
            await one.Ask($$"""
                "c":"move","label":"Move","items":[{"id":"{{one.Id(i)}}","p":[0,0,{{10 + 20 * i}}],"r":[0,0,0],"s":[1,1,1]}]
                """);
        await one.Run("selectall");
        await one.Run("connect", seen: Browser.HasTool);
        Assert.True(one.State.GetProperty("lines").GetArrayLength() > 0);
        await one.Run("apply", seen: s => Browser.IsDone(s) && s.GetProperty("undo").GetString()!.Contains("onnect"));
    });

    [Fact]
    public Task AnAssemblyInAnotherIsToldOfAndAClickPicksTheOutermost() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cylinder");
        await one.Run("insert", "Cone");
        string cube = one.Id(0), cylinder = one.Id(1), cone = one.Id(2);

        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\"");
        await one.Ask($"\"c\":\"pick\",\"id\":\"{cylinder}\",\"add\":true");
        await one.Run("assemble", seen: s => s.GetProperty("assemblies").GetArrayLength() == 1);
        string inner = one.State.GetProperty("assemblies")[0].GetProperty("id").GetString()!;
        await one.Ask($"\"c\":\"pick\",\"id\":\"{cone}\"");
        await one.Run("assemble", seen: s => s.GetProperty("assemblies").GetArrayLength() == 2);
        await one.Ask($"\"c\":\"pick\",\"id\":null,\"assembly\":\"{inner}\",\"add\":true");
        await one.Run("assemble", seen: s => s.GetProperty("assemblies").GetArrayLength() == 3);

        var outer = one.State.GetProperty("assemblies").EnumerateArray().Single(a => a.GetProperty("within").ValueKind == JsonValueKind.Null);
        string whole = outer.GetProperty("id").GetString()!;
        Assert.Equal(2, one.State.GetProperty("assemblies").EnumerateArray().Count(a => a.GetProperty("within").GetString() == whole));

        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\"");
        Assert.Equal(3, one.Picks.Length);
        await one.Ask($"\"c\":\"pick\",\"id\":null,\"assembly\":\"{inner}\"");
        Assert.Equal(new[] { cube, cylinder }.Order(), one.Picks.Order());
        await one.Run("ungroup", seen: s => s.GetProperty("assemblies").GetArrayLength() == 2);
        Assert.Equal(whole, one.State.GetProperty("objects").EnumerateArray().Single(o => o.GetProperty("id").GetString() == cube).GetProperty("assembly").GetString());
    });

    [Fact]
    public Task AnAssemblyIsPickedWholeOrOnePartAtATimeAndPutBackTogether() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await using var two = await Browser.Open(host, scene);
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cylinder");
        await one.Run("insert", "Cone");
        string cube = one.Id(0), cylinder = one.Id(1), cone = one.Id(2);

        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\"");
        await one.Ask($"\"c\":\"pick\",\"id\":\"{cylinder}\",\"add\":true");
        await one.Run("assemble", seen: s => s.GetProperty("assemblies").GetArrayLength() == 1);
        string assembly = one.State.GetProperty("assemblies")[0].GetProperty("id").GetString()!;
        Assert.Equal(assembly, Assert.Single(Whole(one)));

        // Somebody else picking something does not make it merely two selected parts.
        await two.Ask($"\"c\":\"pick\",\"id\":\"{cone}\"");
        await two.Run("duplicate", seen: s => s.GetProperty("objects").GetArrayLength() == 4);
        await one.Ask($"\"c\":\"assembly\",\"id\":\"{assembly}\",\"name\":\"Tower\"",
            s => s.GetProperty("assemblies")[0].GetProperty("name").GetString() == "Tower");

        // By its row one part comes alone, and is moved; by a click in the view the rest comes with it.
        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\",\"alone\":true");
        Assert.Equal([cube], one.Picks);
        Assert.Empty(Whole(one));
        await one.Ask($$"""
            "c":"move","label":"Move","items":[{"id":"{{cube}}","p":[70,0,10],"r":[0,0,0],"s":[1,1,1]}]
            """);
        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\"");
        Assert.Equal(2, one.Picks.Length);
        await one.Run("reassemble", seen: s => s.GetProperty("undo").GetString() == "Reassemble Tower");
        Assert.NotEqual(70f, one.Objects[0].GetProperty("p")[0].GetSingle());

        await one.Ask($"\"c\":\"pick\",\"id\":\"{cube}\",\"alone\":true");
        await one.Run("leaveassembly", seen: s => s.GetProperty("objects")[0].GetProperty("assembly").ValueKind == JsonValueKind.Null);
        await one.Ask($"\"c\":\"pick\",\"id\":null,\"assembly\":\"{assembly}\"");
        Assert.Equal([cylinder], one.Picks);
        await one.Run("ungroup", seen: s => s.GetProperty("assemblies").GetArrayLength() == 0);
        Assert.Equal(4, one.Objects.Length);

        static string[] Whole(Browser b) => b.State.GetProperty("whole").EnumerateArray().Select(a => a.GetString()!).ToArray();
    });

    [Fact]
    public Task WhatIsHiddenOrLockedIsLetGoOfByEverybodyAndAllOfItComesBack() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await using var two = await Browser.Open(host, scene);
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cylinder");
        string cube = one.Id(0);
        await two.Until(s => s.GetProperty("objects").GetArrayLength() == 2);
        await two.Ask($"\"c\":\"pick\",\"id\":\"{cube}\"");

        await one.Ask($"\"c\":\"pick\",\"id\":\"{one.Id(1)}\"");
        await one.Run("showonly", seen: s => s.GetProperty("objects")[0].GetProperty("hidden").GetBoolean());
        Assert.False(one.Objects[1].GetProperty("hidden").GetBoolean());
        await two.Until(s => s.GetProperty("picks").GetArrayLength() == 0);

        await one.Run("showall", seen: s => !s.GetProperty("objects")[0].GetProperty("hidden").GetBoolean());
        await one.Run("lockall", seen: s => s.GetProperty("objects").EnumerateArray().All(o => o.GetProperty("locked").GetBoolean()));
        Assert.Empty(one.Picks);
        await one.Run("unlockall", seen: s => s.GetProperty("objects").EnumerateArray().All(o => !o.GetProperty("locked").GetBoolean()));
    });

    [Fact]
    public Task PlatesAndFilamentsAreSetAndWhatIsAddedGoesOntoThePlateListed() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("plate", "2", s => s.GetProperty("objects")[0].GetProperty("plate").GetInt32() == 2);
        await one.Run("filament", "3", s => s.GetProperty("objects")[0].GetProperty("filament").GetInt32() == 3);

        string slots = string.Join(',', Enumerable.Range(1, 16).Select(i => i == 3 ? "{\"colour\":\"#FF0000\",\"name\":\"PLA red\"}" : "{\"colour\":\"#FFFFFF\",\"name\":\"\"}"));
        await one.Ask($"\"c\":\"spools\",\"slots\":[{slots}]", s => s.GetProperty("spools")[2].GetProperty("name").GetString() == "PLA red");
        await one.Ask("\"c\":\"view\",\"filaments\":true", s => s.GetProperty("objects")[0].GetProperty("colour").GetString()!.Equals("#FF0000", StringComparison.OrdinalIgnoreCase));

        await one.Run("insert", "Cone");
        Assert.Equal(1, one.Objects[1].GetProperty("plate").GetInt32());
        await one.Ask("\"c\":\"filter\",\"plate\":2");
        await one.Run("insert", "Sphere");
        Assert.Equal(2, one.Objects[2].GetProperty("plate").GetInt32());

        await one.Ask("\"c\":\"showlisted\",\"plate\":2,\"filament\":null", s => s.GetProperty("objects")[1].GetProperty("hidden").GetBoolean());
        Assert.False(one.Objects[0].GetProperty("hidden").GetBoolean());
    });

    [Fact]
    public Task AVersionIsKeptInTheProjectsFileRestoredAndForgotten() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Ask("\"c\":\"versions\",\"op\":\"list\"");
        Assert.False(one.Versions.GetProperty("filed").GetBoolean());

        await one.Run("insert", "Cube");
        await one.Ask("\"c\":\"versions\",\"op\":\"keep\",\"label\":\"Just the cube\"");
        var kept = one.Versions.GetProperty("list");
        Assert.Equal("Just the cube", Assert.Single(kept.EnumerateArray()).GetProperty("label").GetString());

        await one.Run("insert", "Cone", seen: s => s.GetProperty("objects").GetArrayLength() == 2);
        await one.Ask("\"c\":\"versions\",\"op\":\"restore\",\"index\":0", s => s.GetProperty("objects").GetArrayLength() == 1);
        Assert.Equal("Cube", one.Objects[0].GetProperty("name").GetString());

        await one.Ask("\"c\":\"versions\",\"op\":\"forget\",\"index\":0");
        Assert.Empty(one.Versions.GetProperty("list").EnumerateArray());
    });

    [Fact]
    public Task AScriptSelectsExactlyAndSetsAnObjectsSizeAndPlaceByItsId() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cone");
        string cube = one.Id(0), cone = one.Id(1);

        await one.Ask($$"""
            "c":"select","ids":["{{cone}}","{{cube}}"]
            """);
        Assert.Equal([cone, cube], one.Picks);

        await one.Ask($$"""
            "c":"set","id":"{{cube}}","size":[30,20,10],"position":[0,0,5],"name":"Base","colour":"#336699","plate":2
            """);
        var o = one.Objects[0];
        Assert.Equal([-15f, -10f, 0f, 15f, 10f, 10f], o.GetProperty("box").EnumerateArray().Select(v => MathF.Round(v.GetSingle(), 3)));
        Assert.Equal("Base", o.GetProperty("name").GetString());
        Assert.Equal(2, o.GetProperty("plate").GetInt32());
        Assert.Equal("#336699", o.GetProperty("colour").GetString(), ignoreCase: true);
        Assert.Equal([cone, cube], one.Picks);

        await one.Run("undo");
        await one.Ask("\"c\":\"select\",\"ids\":[]");
        Assert.Empty(one.Picks);
    });

    [Fact]
    public Task TheBlueprintIsDrawnAsAPictureOfThePage() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/blueprint/{scene}?dpi=48")).StatusCode);

        await one.Run("insert", "Cube");
        await one.Run("insert", "Cone");
        foreach (string parts in new[] { "0", "1" })
        {
            using var answer = await http.GetAsync($"/api/blueprint/{scene}?dpi=48&landscape=1&dims=1&parts={parts}");
            byte[] png = await answer.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
            Assert.Equal("1", answer.Headers.GetValues("X-Pages").Single());
            Assert.NotEmpty(Uri.UnescapeDataString(answer.Headers.GetValues("X-Summary").Single()));
        }
    });

    [Fact]
    public Task OnlyWhatIsSelectedIsDownloadedWhenAskedForSo() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cone");
        await one.Ask($"\"c\":\"pick\",\"id\":\"{one.Id(0)}\"");
        string me = one.State.GetProperty("people")[0].GetProperty("id").GetString()!;

        static int Parts(string obj) => obj.Split('\n').Count(line => line.StartsWith("o "));
        Assert.Equal(2, Parts(await http.GetStringAsync($"/api/export/{scene}/scene.obj")));
        string alone = await http.GetStringAsync($"/api/export/{scene}/scene.obj?selected={me}");
        Assert.Equal(1, Parts(alone));
        Assert.Contains("o Cube", alone);
        // One file, so it does not name a second that nobody was given.
        Assert.DoesNotContain("mtllib", alone);

        byte[] all = await http.GetByteArrayAsync($"/api/export/{scene}/scene.stl"), cube = await http.GetByteArrayAsync($"/api/export/{scene}/scene.stl?selected={me}");
        Assert.Equal(12u, BitConverter.ToUInt32(cube, 80));
        Assert.True(all.Length > cube.Length);

        await one.Ask("\"c\":\"pick\",\"id\":null");
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/export/{scene}/scene.stl?selected={me}")).StatusCode);
    });

    [Fact]
    public Task TheWindowsSceneHasANameAndIsSavedFromABrowserUnderIt() => WithServer(async host =>
    {
        using var http = Client(host);
        using var scenes = JsonDocument.Parse(await http.GetStringAsync("/api/scenes"));
        string id = scenes.RootElement.EnumerateArray().First(s => s.GetProperty("window").GetBoolean()).GetProperty("id").GetString()!;
        await using var one = await Browser.Open(host, id);
        await one.Run("insert", "Cube");
        Assert.NotEqual("", one.State.GetProperty("window").GetProperty("name").GetString());
        Assert.False(one.State.GetProperty("saved").GetBoolean());

        await one.Ask("\"c\":\"project\",\"name\":\"Garden shed\"", s => s.GetProperty("saved").GetBoolean());
        Assert.Equal("Garden shed", one.State.GetProperty("window").GetProperty("name").GetString());
        Assert.Contains("Garden shed", await http.GetStringAsync("/api/projects"));

        await one.Run("insert", "Cone", s => !s.GetProperty("saved").GetBoolean());
        await one.Ask("\"c\":\"save\"", s => s.GetProperty("saved").GetBoolean());
    });

    [Fact]
    public Task TheBrowserIsToldHowFarAPartMayGoBeforeItMeetsAnother() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("insert", "Cube");
        string cube = one.Id(0);
        for (int i = 0; i < 2; i++)
            await one.Ask($$"""
                "c":"move","label":"Move","items":[{"id":"{{one.Id(i)}}","p":[{{50 * i}},0,10],"r":[0,0,0],"s":[1,1,1]}]
                """);
        Assert.Equal(2, one.State.GetProperty("plate").GetArrayLength());

        // Twenty wide, fifty apart: thirty to go one way, and nothing to meet the other.
        await one.Ask($"\"c\":\"contact\",\"ask\":1,\"ids\":[\"{cube}\"],\"way\":[1,0,0]");
        await one.Ask($"\"c\":\"contact\",\"ask\":2,\"ids\":[\"{cube}\"],\"way\":[-1,0,0]");
        Assert.Equal(30f, one.Reach[1]!.Value, 0.1f);
        Assert.Null(one.Reach[2]);
    });

    [Fact]
    public Task AligningToTheAxesZeroesTheAnglesOfATurnedPart() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Ask($$"""
            "c":"move","label":"Rotate","items":[{"id":"{{one.Id(0)}}","p":[5,6,10],"r":[0,0,30],"s":[1,1,1]}]
            """);
        string mesh = one.Objects[0].GetProperty("mesh").GetString()!;
        await one.Run("toaxes", seen: s => s.GetProperty("undo").GetString() == "Align to axes");
        Assert.Equal([0f, 0f, 0f], one.Objects[0].GetProperty("r").EnumerateArray().Select(v => v.GetSingle()));
        Assert.Equal(5f, one.Objects[0].GetProperty("p")[0].GetSingle(), 0.001f);
        Assert.NotEqual(mesh, one.Objects[0].GetProperty("mesh").GetString());
        Assert.Single(one.Picks);
    });

    [Fact]
    public Task AnOutlineDrawnOnTheTableIsExtruded() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await one.Run("sketch", seen: Browser.HasTool);
        await one.Set("Draw", "Rectangle");
        async Task Click(int x, int y)
        {
            await one.Send($$"""
                "c":"sketch","op":"place","at":[{{x}},{{y}}],"first":false
                """);
        }
        await Click(0, 0);
        await Click(30, 20);
        await one.Set("Height", "7", s => s.GetProperty("sketch").GetProperty("loops").GetArrayLength() == 1);
        await one.Set("Extrude", "", s => Browser.IsDone(s) && s.GetProperty("objects").GetArrayLength() == 1);

        Assert.Equal(12, one.Objects[0].GetProperty("tris").GetInt32());
        Assert.Equal(3.5f, one.Objects[0].GetProperty("p")[2].GetSingle(), 0.001f);
        Assert.Equal([one.Id(0)], one.Picks);
    });

    [Fact]
    public Task APictureAToolAsksForComesFromTheBrowser() => WithServer(async host =>
    {
        using var http = Client(host);
        string scene = await NewScene(http);
        await using var one = await Browser.Open(host, scene);
        await one.Run("insert", "Cube");
        await one.Run("emboss", seen: Browser.HasTool);
        Assert.Contains(one.Tool.GetProperty("fields").EnumerateArray(), f => f.GetProperty("id").GetString() == "text");

        // Nothing sent yet, so nothing happens here but that it is asked for.
        await one.Set("Drawing...", "");
        Assert.Contains(one.Asked, a => a.Contains(".svg") && a.Contains(".png"));

        const string star = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'><path d='M0,0 L10,0 L5,10 Z'/></svg>";
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync($"/api/offer/{scene}?name=evil.exe", new StringContent("x"))).StatusCode);
        (await http.PostAsync($"/api/offer/{scene}?name=..%2Fstar.svg", new StringContent(star))).EnsureSuccessStatusCode();
        await one.Set("Drawing...", "");
        Assert.Contains(one.Tool.GetProperty("fields").EnumerateArray(), f => f.GetProperty("label").GetString() == "star.svg");
        Assert.DoesNotContain(one.Tool.GetProperty("fields").EnumerateArray(), f => f.GetProperty("id").GetString() == "text");
    });

    [Fact]
    public Task WhatIsCopiedStaysInItsOwnScene() => WithServer(async host =>
    {
        using var http = Client(host);
        await using var one = await Browser.Open(host, await NewScene(http));
        await using var two = await Browser.Open(host, await NewScene(http));
        await one.Run("insert", "Cube");
        await one.Run("copy");
        await one.Run("paste");
        Assert.Equal(2, one.Objects.Length);
        await two.Run("paste");
        Assert.Empty(two.Objects);
    });

    [Fact]
    public async Task TheFolderIsBrowsedAddedToAndClearedButNeverLeft()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-web-").FullName;
        Directory.CreateDirectory(Path.Combine(folder, "Castle"));
        FastCraft3D.Io.StlWriter.Write(Path.Combine(folder, "Castle", "tower.stl"), FastCraft3D.Geometry.Primitives.Box(10, 10, 30));
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a model");
        try
        {
            await WithServer(async host =>
            {
                using var http = Client(host);
                async Task<JsonElement> Look(string inside) =>
                    JsonDocument.Parse(await http.GetStringAsync("/api/projects?folder=" + Uri.EscapeDataString(inside))).RootElement.Clone();
                async Task<HttpStatusCode> Post(string path) => (await http.PostAsync(path, null)).StatusCode;

                var top = await Look("");
                Assert.Equal("Castle", Assert.Single(top.GetProperty("folders").EnumerateArray()).GetString());
                Assert.Empty(top.GetProperty("models").EnumerateArray());
                Assert.Equal("Castle/tower.stl", Assert.Single((await Look("Castle")).GetProperty("models").EnumerateArray()).GetProperty("name").GetString());

                // A model opened starts a project beside it.
                var answer = await http.PostAsync("/api/session?model=Castle%2Ftower.stl", null);
                string scene = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
                await using (var one = await Browser.Open(host, scene))
                {
                    Assert.Single(one.Objects);
                    Assert.Equal("Castle/tower", one.State.GetProperty("project").GetString());
                    await one.Ask("""
                        "c":"save"
                        """, s => s.GetProperty("saved").GetBoolean());
                    Assert.True(File.Exists(Path.Combine(folder, "Castle", "tower.3mf")));
                    Assert.Equal(HttpStatusCode.Conflict, await Post("/api/delete?kind=project&name=Castle%2Ftower"));

                    // But whoever is alone in it can, from inside, and it does not come back.
                    string inIt = one.State.GetProperty("people")[0].GetProperty("id").GetString()!;
                    Assert.Equal(HttpStatusCode.OK, await Post($"/api/delete?kind=project&client={inIt}&name=Castle%2Ftower"));
                    Assert.False(File.Exists(Path.Combine(folder, "Castle", "tower.3mf")));
                }

                Assert.Equal(HttpStatusCode.OK, await Post("/api/folder?name=Castle%2FOld"));
                Assert.True(Directory.Exists(Path.Combine(folder, "Castle", "Old")));

                foreach (string outside in new[] { "..", "../x", "Castle/../..", "C:/x", "/x", "Castle//x", "Castle/..", "con" })
                {
                    string name = Uri.EscapeDataString(outside);
                    Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/projects?folder=" + name)).StatusCode);
                    Assert.NotEqual(HttpStatusCode.OK, await Post("/api/folder?name=" + name));
                    Assert.NotEqual(HttpStatusCode.OK, await Post("/api/delete?kind=folder&name=" + name));
                    Assert.NotEqual(HttpStatusCode.OK, await Post("/api/session?folder=" + name));
                }
                Assert.Equal(HttpStatusCode.NotFound, await Post("/api/delete?kind=folder&name="));
                Assert.Equal(HttpStatusCode.NotFound, await Post("/api/delete?kind=model&name=notes.txt"));

                Assert.Equal(HttpStatusCode.OK, await Post("/api/delete?kind=folder&name=Castle"));
                Assert.Equal(["notes.txt"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName));
            }, folder);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The names in the page's file that are pictures for a choice.</summary>
    private static Dictionary<string, string> Drawn(string script) =>
        System.Text.RegularExpressions.Regex.Matches(script, @"^\s*(\w+): '([^']+)'", System.Text.RegularExpressions.RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    /// <summary>
    /// A choice has the app's own picture in the browser too, by its name - on the panels read off the
    /// app's, and on those described by hand - and the page has a drawing by every name it is sent.
    /// </summary>
    [Fact]
    public Task AToolsChoicesComeWithTheirPictures() => WithServer(async host =>
    {
        using var http = Client(host);
        var drawn = Drawn(await http.GetStringAsync("/pictures.js"));
        using (var icons = new StreamReader(typeof(WebInterfaceTests).Assembly.GetManifestResourceStream("View/Icons.xaml")!))
        {
            var app = System.Text.RegularExpressions.Regex.Matches(await icons.ReadToEndAsync(), "x:Key=\"Pic(\\w+)\">([^<]+)<").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
            Assert.Equal(app.OrderBy(p => p.Key), drawn.OrderBy(p => p.Key));
        }

        await using var browser = await Browser.Open(host, await NewScene(http));
        await browser.Run("insert", "Cube", s => s.GetProperty("objects").GetArrayLength() == 1);

        foreach (var (tool, choice, picture) in new[] { ("repeat", "Circle", "Circle CircleLine"), ("round", "Top", "EdgesTop Block"), ("trim", "Z", "AlongZ AlongZLines") })
        {
            await browser.Run(tool, null, Browser.HasTool);
            Assert.Equal(picture, browser.Field(choice).GetProperty("picture").GetString());
            var fields = browser.Tool.GetProperty("fields").EnumerateArray().ToList();
            Assert.All(fields.Where(f => f.GetProperty("kind").GetString() == "radio"), f => Assert.NotNull(f.GetProperty("picture").GetString()));
            Assert.All(fields.Select(f => f.GetProperty("picture").GetString()).OfType<string>().SelectMany(p => p.Split(' ')), name => Assert.Contains(name, drawn.Keys));
            await browser.Run("cancel", null, Browser.IsDone);
        }

        await browser.Run("split", null, Browser.HasTool);
        var kept = browser.Field("Keep").GetProperty("choices").EnumerateArray().Select(c => c.GetProperty("picture").GetString()!).ToList();
        Assert.Equal(["Whole CutZ", "HalfTop HalfTopLines", "HalfBottom HalfBottomLines"], kept);
        await browser.Set("Across", "X");
        kept = browser.Field("Keep").GetProperty("choices").EnumerateArray().Select(c => c.GetProperty("picture").GetString()!).ToList();
        Assert.Equal("Whole CutX", kept[0]);
        Assert.All(kept.SelectMany(p => p.Split(' ')), name => Assert.Contains(name, drawn.Keys));
    });

    /// <summary>For looking at: FC_WEB names a file to write the address in, and the page is served until that file is gone, ten minutes at most.</summary>
    [Fact]
    public Task ServedToBeLookedAt() => Environment.GetEnvironmentVariable("FC_WEB") is not { Length: > 0 } file ? Task.CompletedTask : WithServer(async host =>
    {
        await File.WriteAllTextAsync(file, host);
        for (int i = 0; i < 1200 && File.Exists(file); i++) await Task.Delay(500);
    });
}
