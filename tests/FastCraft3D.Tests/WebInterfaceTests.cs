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
                try { made.SetResult(await WebServer.Start(new WebOptions(at, Key, false, mine), new MainViewModel())); }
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

    private sealed class Browser : IAsyncDisposable
    {
        private readonly ClientWebSocket socket = new();
        private int sent;
        public JsonElement State { get; private set; }

        public static async Task<Browser> Open(string host, string session)
        {
            var browser = new Browser();
            browser.socket.Options.SetRequestHeader("Cookie", $"fc3d-{host.Split(':')[1]}={Key}");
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
                if (message.RootElement.GetProperty("t").GetString() != "state") continue;
                State = message.RootElement.Clone();
                if (State.GetProperty("done").GetInt32() >= sent && seen(State)) return;
            }
        }

        public async Task Ask(string json, Func<JsonElement, bool>? seen = null)
        {
            string whole = $"{{\"n\":{++sent},{json}}}";
            await socket.SendAsync(Encoding.UTF8.GetBytes(whole), WebSocketMessageType.Text, true, Soon());
            await Until(seen ?? (_ => true));
        }

        public JsonElement[] Objects => State.GetProperty("objects").EnumerateArray().ToArray();
        public string[] Picks => State.GetProperty("picks").EnumerateArray().Select(p => p.GetString()!).ToArray();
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
        if (withKey) http.DefaultRequestHeaders.Add("Cookie", $"fc3d-{host.Split(':')[1]}={Key}");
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

        var tooShort = WebOptions.From(["--web", "--web-key=123456789"])!;
        Assert.NotEqual("123456789", tooShort.Key);
        Assert.True(tooShort.KeyTooShort);

        Assert.False(WebOptions.From(["--web"])!.KeyTooShort);
    }

    [Fact]
    public Task NobodyGetsInWithoutTheKeyOrFromAnotherSite() => WithServer(async host =>
    {
        using var stranger = Client(host, withKey: false);
        foreach (string path in new[] { "/", "/app.js", "/?k=wrong", "/api/export/x/scene.stl" })
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync("/api/session", null)).StatusCode);

        var let = await stranger.GetAsync($"/?k={Key}");
        Assert.Equal(HttpStatusCode.OK, let.StatusCode);
        Assert.Contains("httponly", let.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);

        using var friend = Client(host);
        friend.DefaultRequestHeaders.Add("Origin", "http://elsewhere.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsync("/api/session", null)).StatusCode);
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
    });
}
