using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FastCraft3D.Io;
using FastCraft3D.ViewModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace FastCraft3D.Web;

/// <summary>What the command line asked of the web interface. See docs/plan-web-ui.md.</summary>
public sealed record WebOptions(int Port, string Key, bool OpenBrowser, string? Folder = null,
    bool KeyTooShort = false)
{
    public const int DefaultPort = 8420;

    /// <summary>The key is all that stands between the network and the scenes, so it cannot be a short one.</summary>
    public const int ShortestKey = 12;

    /// <summary>
    /// Null unless --web is there: without it nothing listens, and the app is as it always was.
    ///
    /// The key is new each time unless one is given, so a link handed out stops working when the
    /// app is closed.
    /// </summary>
    public static WebOptions? From(IReadOnlyList<string> args)
    {
        if (!args.Contains("--web", StringComparer.OrdinalIgnoreCase)) return null;

        string? Value(string name) => args
            .FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..];

        int port = int.TryParse(Value("--web-port"), out int asked) && asked is > 0 and < 65536 ? asked : DefaultPort;
        string? given = Value("--web-key");
        bool tooShort = given?.Length < ShortestKey;
        string key = given is null || tooShort ? Token(16) : given;
        string? folder = Value("--web-folder") is { Length: > 0 } where ? Path.GetFullPath(where) : null;
        return new WebOptions(port, key, !args.Contains("--web-no-browser", StringComparer.OrdinalIgnoreCase), folder, tooShort);
    }

    internal static string Token(int bytes) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));
}

/// <summary>
/// The web interface: a server any number of browsers on the network connect to.
///
/// Kestrel rather than HttpListener, which needs an administrator to listen to anything but this
/// computer, and which is Windows' own - this has to be the same code on Linux later.
///
/// Everything asks for the key. It comes in the link, and is kept in a cookie from then on.
/// </summary>
public sealed class WebServer : IAsyncDisposable
{
    /// <summary>Scenes open at once. Each has a thread and an undo history of its own.</summary>
    private const int MostSessions = 16;

    private const long MostUpload = 200L * 1024 * 1024;

    private static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(15);

    /// <summary>The site travels inside the exe, so it stays one file.</summary>
    private static readonly Dictionary<string, byte[]> Site = ReadSite();

    private readonly WebOptions options;
    private readonly ConcurrentDictionary<string, WebSession> sessions = new();
    private readonly SemaphoreSlim opening = new(1, 1);
    private readonly CancellationTokenSource stopping = new();
    private readonly WebApplication app;
    private readonly WebProjects projects;
    private readonly string windowSession;

    private WebServer(WebOptions options, MainViewModel window)
    {
        this.options = options;
        projects = new WebProjects(options.Folder ?? WebProjects.DefaultFolder);

        // The scene in the app's own window is a session like any other, under a name only those
        // given its link know.
        var shown = WebSession.OfTheWindow(window);
        windowSession = shown.Id;
        sessions[shown.Id] = shown;

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(options.Port);
            k.Limits.MaxRequestBodySize = MostUpload;
            k.AddServerHeader = false;
        });

        app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Use(Guard);
        app.MapPost("/api/session", (RequestDelegate)Open);
        app.MapGet("/api/projects", (RequestDelegate)ListProjects);
        app.MapGet("/api/picture/{name}", (RequestDelegate)SendPicture);
        app.MapGet("/api/mesh/{session}/{mesh}", (RequestDelegate)SendMesh);
        app.MapPost("/api/import/{session}", (RequestDelegate)Import);
        app.MapGet("/api/export/{session}/{file}", (RequestDelegate)Export);
        app.MapGet("/api/scene/{session}", (RequestDelegate)(http => { Find(http); return Task.CompletedTask; }));
        app.MapGet("/api/live/{session}", (RequestDelegate)Live);
        app.MapGet("/{**path}", (RequestDelegate)SendPage);
    }

    private string Cookie => $"fc3d-{options.Port}";

    /// <summary>A link to the scene in the app's window.</summary>
    public string WindowLink(string address = "localhost") => Link(address, windowSession);

    /// <summary>A link to the list of projects, to begin or go on with a scene of one's own.</summary>
    public string ProjectsLink(string address = "localhost") => Link(address);

    // The key can be anything that was typed, and an & or a # in it would end it early.
    private string Link(string address, string? session = null) =>
        $"http://{address}:{options.Port}/?k={Uri.EscapeDataString(options.Key)}" + (session is null ? "" : $"&s={session}");

    public static async Task<WebServer> Start(WebOptions options, MainViewModel window)
    {
        var server = new WebServer(options, window);

        // Off the window's thread: Kestrel waits for itself while starting, and the window's
        // thread is what it would be waiting for.
        await Task.Run(() => server.app.StartAsync());
        _ = Task.Run(server.CloseIdle);
        return server;
    }

    /// <summary>
    /// Saves every scene and stops, holding the window's thread while it does: the app ends when its
    /// window has closed, and whatever was still being written then would not be.
    /// </summary>
    public void Stop()
    {
        Task.WaitAll([.. sessions.Values.Select(s => s.Close())], TimeSpan.FromSeconds(30));
        _ = Task.Run(async () => await DisposeAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await Task.WhenAll(sessions.Values.Select(s => s.Close()));
        await stopping.CancelAsync();
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await app.StopAsync(patience.Token); }
        catch (OperationCanceledException) { /* a browser that would not let go is let go of with the app */ }
    }

    private static Task Refuse(HttpContext http, int status, string? why = null)
    {
        http.Response.StatusCode = status;
        return why is null ? Task.CompletedTask : http.Response.WriteAsync(why);
    }

    private async Task Guard(HttpContext http, RequestDelegate next)
    {
        var headers = http.Response.Headers;
        headers["X-Frame-Options"] = "DENY";
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'";

        bool brought = Matches(http.Request.Query["k"]);
        if (!brought && !Matches(http.Request.Cookies[Cookie]))
        {
            await Refuse(http, StatusCodes.Status403Forbidden,
                "This link is missing its key, or the key is from an earlier run. Ask for a new link.");
            return;
        }

        // Another site's page can reach this address from a browser that has the cookie. SameSite
        // keeps the cookie from going with it; this is for the live connection and older browsers.
        if (http.Request.Headers.Origin is { Count: > 0 } from
            && !(Uri.TryCreate(from[0], UriKind.Absolute, out var origin) && origin.Authority == http.Request.Host.Value))
        {
            await Refuse(http, StatusCodes.Status403Forbidden);
            return;
        }

        // Set on the page itself, not on a redirect: a link followed from a message is a visit
        // from elsewhere, and a Strict cookie is not sent back across the redirect.
        if (brought)
            http.Response.Cookies.Append(Cookie, options.Key,
                new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });

        await next(http);
    }

    private bool Matches(string? given) =>
        given is { Length: > 0 }
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(options.Key));

    private async Task Open(HttpContext http)
    {
        await opening.WaitAsync();
        try
        {
            // Two scenes on one project would save over each other, so the second to open it joins the first.
            string? project = http.Request.Query["project"];
            if (project is not null)
            {
                if (sessions.Values.FirstOrDefault(s => project.Equals(s.Project, StringComparison.OrdinalIgnoreCase)) is { } open)
                {
                    await http.Response.WriteAsJsonAsync(new { id = open.Id });
                    return;
                }
                if (!projects.Has(project))
                {
                    await Refuse(http, StatusCodes.Status404NotFound, "That project is not there any more.");
                    return;
                }
            }

            if (sessions.Count >= MostSessions)
            {
                await Refuse(http, StatusCodes.Status503ServiceUnavailable, "Too many scenes are open on this server. Try again later.");
                return;
            }

            WebSession session;
            try { session = await WebSession.New(projects, project); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                await Refuse(http, StatusCodes.Status422UnprocessableEntity, "That project could not be opened. " + ex.Message);
                return;
            }
            sessions[session.Id] = session;
            await http.Response.WriteAsJsonAsync(new { id = session.Id });
        }
        finally { opening.Release(); }
    }

    private Task ListProjects(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        var open = sessions.Values.Where(s => s.IdleSince is null).Select(s => s.Project).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return http.Response.WriteAsJsonAsync(projects.List().Select(p => new { name = p.Name, saved = p.Saved, open = open.Contains(p.Name) }));
    }

    private async Task SendPicture(HttpContext http)
    {
        if (projects.Picture((string)http.Request.RouteValues["name"]!) is not { } picture)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }
        http.Response.ContentType = "image/png";

        // The page asks with the time it was saved in the address, so a new picture has a new one.
        http.Response.Headers.CacheControl = "private, max-age=86400";
        await http.Response.Body.WriteAsync(picture);
    }

    private WebSession? Find(HttpContext http)
    {
        if (http.Request.RouteValues["session"] is string id && sessions.TryGetValue(id, out var session)) return session;
        http.Response.StatusCode = StatusCodes.Status404NotFound;
        return null;
    }

    private async Task SendMesh(HttpContext http)
    {
        if (Find(http) is not { } session) return;
        if (await session.MeshBytes((string)http.Request.RouteValues["mesh"]!) is not { } bytes)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }

        // A mesh never changes under its name: an edit makes another one.
        http.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        http.Response.ContentType = "application/octet-stream";
        http.Response.ContentLength = bytes.Length;
        await http.Response.Body.WriteAsync(bytes);
    }

    private async Task Import(HttpContext http)
    {
        if (Find(http) is not { } session) return;

        // Only the last part of the name, and only what is read without asking: a drawing opens a
        // dialog about its size, which would come up on the server's screen.
        string name = Path.GetFileName((string?)http.Request.Query["name"] ?? "");
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        if (!IncomingFiles.Understood(name) || name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            await Refuse(http, StatusCodes.Status415UnsupportedMediaType, "Only STL, OBJ and 3MF files can be added here.");
            return;
        }

        string folder = Path.Combine(Path.GetTempPath(), "3DFastCraft-web", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, name);
            await using (var file = File.Create(path)) await http.Request.Body.CopyToAsync(file, http.RequestAborted);
            await session.Import(http.Request.Query["client"], path);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private async Task Export(HttpContext http)
    {
        if (Find(http) is not { } session) return;

        string file = (string)http.Request.RouteValues["file"]!;
        if (await session.Export(Path.GetExtension(file).ToLowerInvariant()) is not { } bytes)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }

        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = "attachment";
        http.Response.ContentType = "application/octet-stream";
        await http.Response.Body.WriteAsync(bytes);
    }

    private async Task Live(HttpContext http)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            await Refuse(http, StatusCodes.Status400BadRequest);
            return;
        }
        if (Find(http) is not { } session) return;

        using var socket = await http.WebSockets.AcceptWebSocketAsync();
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token, http.RequestAborted);
        var client = new WebClient(socket);

        if (!await session.Join(client, Links(session.Id)))
        {
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "This scene is full", CancellationToken.None);
            return;
        }

        var sending = client.Send(ending.Token);
        try
        {
            while (await client.Receive(ending.Token) is { } message) await session.Handle(client, message);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or JsonException)
        {
            // Gone, or not talking sense: either way it is the end of this browser's visit.
        }
        finally
        {
            await session.Leave(client);
            client.Finish();
            await ending.CancelAsync();
            try { await sending; }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        }
    }

    private static async Task SendPage(HttpContext http)
    {
        string path = http.Request.Path.Value is "/" or "" or null ? "index.html" : http.Request.Path.Value.TrimStart('/');
        if (!Site.TryGetValue(path, out var bytes))
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }

        http.Response.Headers.CacheControl = "no-cache";
        http.Response.ContentType = Path.GetExtension(path) switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
        await http.Response.Body.WriteAsync(bytes);
    }

    private static Dictionary<string, byte[]> ReadSite()
    {
        var from = Assembly.GetExecutingAssembly();
        var site = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string name in from.GetManifestResourceNames().Where(n => n.StartsWith("web/", StringComparison.Ordinal)))
        {
            using var stream = from.GetManifestResourceStream(name)!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);

            // The build names a nested file with the separator of the machine it ran on.
            site[name["web/".Length..].Replace('\\', '/')] = memory.ToArray();
        }
        return site;
    }

    /// <summary>The links that reach this scene from the network, the likeliest first.</summary>
    private List<string> Links(string session) => [.. Addresses().Select(a => Link(a, session))];

    /// <summary>This computer's addresses on its networks, the likeliest first.</summary>
    internal static List<string> Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            .Select(a => a.ToString())
            .DefaultIfEmpty("localhost")
            .ToList();

    private async Task CloseIdle()
    {
        using var clock = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await clock.WaitForNextTickAsync(stopping.Token))
                foreach (var (id, session) in sessions)
                    if (!session.OfWindow && session.IdleSince is { } since && DateTime.UtcNow - since > IdleFor
                        && !session.IsUnsaved && sessions.TryRemove(id, out _))
                        _ = session.Close();
        }
        catch (OperationCanceledException) { }
    }
}
