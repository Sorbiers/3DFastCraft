using System.Globalization;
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
using FastCraft3D.Geometry.Drawings;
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
    /// <summary>What deleting does. The recycle bin, but for the tests, which have no business in anybody's.</summary>
    public Action<string>? Discard { get; init; }

    public const int DefaultPort = 8420;

    /// <summary>The password is all that stands between the network and the scenes, so it cannot be a short one.</summary>
    public const int ShortestKey = 8;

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
        string? given = Value("--web-password") ?? Value("--web-key");
        bool tooShort = given?.Length < ShortestKey;
        string key = given is null || tooShort ? Password() : given;
        string? folder = Value("--web-folder") is { Length: > 0 } where ? Path.GetFullPath(where) : null;
        return new WebOptions(port, key, !args.Contains("--web-no-browser", StringComparer.OrdinalIgnoreCase), folder, tooShort);
    }

    /// <summary>One made up, to be read off one screen and typed at another: no letter in it is taken for another.</summary>
    private static string Password() => string.Join('-', Enumerable.Range(0, 3)
        .Select(_ => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 4)));

    internal static string Token(int bytes) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));
}

/// <summary>
/// The web interface: a server any number of browsers on the network connect to.
///
/// Kestrel rather than HttpListener, which needs an administrator to listen to anything but this
/// computer, and which is Windows' own - this has to be the same code on Linux later.
///
/// Everything but the page that asks for the password wants it. Once given, a cookie stands for it.
/// It was part of the link at first, where it stayed in the browser's history and in every message
/// the link was sent in.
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
        projects = new WebProjects(options.Folder ?? WebProjects.DefaultFolder, options.Discard);

        // The scene in the app's own window is a session like any other, under a name only those
        // given its link know.
        var shown = WebSession.OfTheWindow(window, projects);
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
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            // A computer that fell asleep or off the network says nothing, and was taken for somebody still at work.
            KeepAliveTimeout = TimeSpan.FromSeconds(20)
        });
        app.Use(Guard);
        app.MapPost("/api/login", (RequestDelegate)SignIn);
        app.MapGet("/api/scenes", (RequestDelegate)ListScenes);
        app.MapPost("/api/session", (RequestDelegate)Open);
        app.MapGet("/api/projects", (RequestDelegate)ListProjects);
        app.MapPost("/api/folder", (RequestDelegate)MakeFolder);
        app.MapPost("/api/delete", (RequestDelegate)Delete);
        app.MapGet("/api/picture/{**name}", (RequestDelegate)SendPicture);
        app.MapGet("/api/library/{id}", (RequestDelegate)SendLibraryPicture);
        app.MapGet("/api/shape/{id}", (RequestDelegate)SendShapePicture);
        app.MapGet("/api/mesh/{session}/{mesh}", (RequestDelegate)SendMesh);
        app.MapPost("/api/import/{session}", (RequestDelegate)Import);
        app.MapPost("/api/offer/{session}", (RequestDelegate)Offer);
        app.MapGet("/api/export/{session}/{file}", (RequestDelegate)Export);
        app.MapGet("/api/blueprint/{session}", (RequestDelegate)SendBlueprint);
        app.MapGet("/api/scene/{session}", (RequestDelegate)(http => { Find(http); return Task.CompletedTask; }));
        app.MapGet("/api/live/{session}", (RequestDelegate)Live);
        app.MapGet("/api/languages", (RequestDelegate)ListLanguages);
        app.MapGet("/api/language/{code}", (RequestDelegate)SendLanguage);
        app.MapGet("/{**path}", (RequestDelegate)SendPage);
    }

    /// <summary>The parts of the Library a browser can ask for.</summary>
    public static IReadOnlyList<string> LibraryIds { get; } = WebSession.Library.Select(g => g.Id).ToList();

    private string Cookie => $"fc3d-{options.Port}";

    /// <summary>What the cookie holds: made from the password, so a sign-in outlives a restart with the same one, without being it.</summary>
    private string Pass => pass ??= Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Key), "3DFastCraft web"u8));
    private string? pass;

    public string Password => options.Key;

    public string Folder => Path.GetFullPath(options.Folder ?? WebProjects.DefaultFolder);

    /// <summary>For the browser this app opens itself, which has no need to ask: good once, and not for long.</summary>
    private readonly string ticket = WebOptions.Token(16);
    private readonly DateTime ticketUntil = DateTime.UtcNow.AddMinutes(5);
    private int ticketUsed;

    public string OwnLink => WindowLink() + "&t=" + ticket;

    /// <summary>Wrong passwords from an address, and when it may try again.</summary>
    private readonly ConcurrentDictionary<IPAddress, (int Wrong, DateTime Again)> tries = new();

    /// <summary>A link to the scene in the app's window.</summary>
    public string WindowLink(string address = "localhost") => Link(address, windowSession);

    /// <summary>A link to the list of projects, to begin or go on with a scene of one's own.</summary>
    public string ProjectsLink(string address = "localhost") => Link(address);

    private string Link(string address, string? session = null) =>
        $"http://{address}:{options.Port}/" + (session is null ? "" : $"?s={session}");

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
            // blob: for the Blueprint's pages, which are fetched and then shown and printed.
            "default-src 'self'; img-src 'self' data: blob:; frame-ancestors 'none'; base-uri 'none'";

        // Another site's page can reach this address from a browser that has the cookie. SameSite
        // keeps the cookie from going with it; this is for the live connection and older browsers.
        if (http.Request.Headers.Origin is { Count: > 0 } from
            && !(Uri.TryCreate(from[0], UriKind.Absolute, out var origin) && origin.Authority == http.Request.Host.Value))
        {
            await Refuse(http, StatusCodes.Status403Forbidden);
            return;
        }

        bool signedIn = Same(http.Request.Cookies[Cookie], Pass);
        if (!signedIn && DateTime.UtcNow < ticketUntil && Same(http.Request.Query["t"], ticket) && Interlocked.Exchange(ref ticketUsed, 1) == 0)
        {
            GivePass(http);
            signedIn = true;
        }

        string path = http.Request.Path.Value ?? "/";
        if (!signedIn && path is not ("/api/login" or "/app.css" or "/icon.svg" or "/login.js" or "/lang.js" or "/api/languages") && !path.StartsWith("/api/language/", StringComparison.Ordinal))
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            headers.CacheControl = "no-store";
            if (path != "/" || !HttpMethods.IsGet(http.Request.Method)) return;
            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.Body.WriteAsync(Site["login.html"]);
            return;
        }

        await next(http);
    }

    private void GivePass(HttpContext http) => http.Response.Cookies.Append(Cookie, Pass,
        new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromDays(90) });

    private static bool Same(string? given, string wanted) =>
        given is { Length: > 0 }
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(wanted));

    /// <summary>
    /// Takes the password. After five wrong ones an address waits half a minute for each more, which
    /// leaves guessing at a short one no hope.
    /// </summary>
    private async Task SignIn(HttpContext http)
    {
        var from = http.Connection.RemoteIpAddress ?? IPAddress.None;
        if (tries.TryGetValue(from, out var before) && before.Again > DateTime.UtcNow)
        {
            await Refuse(http, StatusCodes.Status429TooManyRequests,
                $"Too many wrong passwords. Try again in {Math.Ceiling((before.Again - DateTime.UtcNow).TotalSeconds):0} seconds.");
            return;
        }

        var bytes = new byte[1024];
        int length = await http.Request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
        if (!Same(Encoding.UTF8.GetString(bytes, 0, length).Trim(), options.Key))
        {
            if (tries.Count > 1000) tries.Clear();
            tries.AddOrUpdate(from, (1, DateTime.MinValue),
                (_, was) => (was.Wrong + 1, was.Wrong + 1 >= 5 ? DateTime.UtcNow.AddSeconds(30) : DateTime.MinValue));
            await Refuse(http, StatusCodes.Status403Forbidden, "That is not the password.");
            return;
        }
        tries.TryRemove(from, out _);
        GivePass(http);
    }

    /// <summary>The scenes open here, to go back to one without having its address.</summary>
    private Task ListScenes(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        return http.Response.WriteAsJsonAsync(sessions.Values
            .Select(s => (Session: s, s.Now))
            // One nobody is in and nothing is on is only waiting to be closed.
            .Where(s => s.Session.OfWindow || s.Now.People.Count > 0 || s.Now.Parts > 0)
            .OrderByDescending(s => s.Session.OfWindow).ThenBy(s => s.Session.Project, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new { id = s.Session.Id, project = s.Session.Project, window = s.Session.OfWindow, parts = s.Now.Parts, people = s.Now.People.Select(p => p.Name) }));
    }

    private async Task Open(HttpContext http)
    {
        await opening.WaitAsync();
        try
        {
            // Two scenes on one project would save over each other, so the second to open it joins the first.
            string? project = http.Request.Query["project"], model = http.Request.Query["model"];
            string inside = (string?)http.Request.Query["folder"] ?? "";
            if (model is not null && projects.ModelAt(model) is null || !projects.HasFolder(inside))
            {
                await Refuse(http, StatusCodes.Status404NotFound, "That is not there any more.");
                return;
            }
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
            try { session = await WebSession.New(projects, project, model is null ? inside : WebProjects.FolderOf(model), model); }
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
        string inside = (string?)http.Request.Query["folder"] ?? "";
        if (!projects.HasFolder(inside)) return Refuse(http, StatusCodes.Status404NotFound, "That folder is not there any more.");

        var here = projects.List(inside);
        return http.Response.WriteAsJsonAsync(new
        {
            folder = inside,
            folders = here.Folders,
            projects = here.Projects.Select(p => new { name = p.Name, saved = p.Saved, open = open.Contains(p.Name) }),
            models = here.Models.Select(m => new { name = m.Name, saved = m.Saved, size = m.Size })
        });
    }

    private Task MakeFolder(HttpContext http)
    {
        string name = (string?)http.Request.Query["name"] ?? "";
        try
        {
            if (projects.MakeFolder(name)) return Task.CompletedTask;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(http, StatusCodes.Status422UnprocessableEntity, "The folder could not be made. " + ex.Message);
        }
        return Refuse(http, StatusCodes.Status422UnprocessableEntity, "A folder's name is up to 80 letters, without / \\ : * ? \" < > |");
    }

    /// <summary>
    /// To the recycle bin. Not while somebody else is working on it: the scene would save itself again
    /// the moment it changed. Whoever asks may be in it themselves - that is where most deleting is
    /// done from - and then it is closed under them.
    /// </summary>
    private async Task Delete(HttpContext http)
    {
        string name = (string?)http.Request.Query["name"] ?? "", kind = (string?)http.Request.Query["kind"] ?? "";
        bool IsIt(WebSession s) => s.Project is { } p && kind switch
        {
            "project" => p.Equals(name, StringComparison.OrdinalIgnoreCase),
            "folder" => p.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

        await opening.WaitAsync();
        try
        {
            var open = sessions.Where(s => IsIt(s.Value)).ToList();
            string? asking = http.Request.Query["client"];
            var others = open.SelectMany(s => s.Value.Now.People).Where(p => p.Id != asking).Select(p => p.Name).Distinct().ToList();
            if (others.Count > 0)
            {
                await Refuse(http, StatusCodes.Status409Conflict,
                    $"{string.Join(", ", others)} {(others.Count == 1 ? "has" : "have")} it open. It can be deleted once that page is closed.");
                return;
            }
            foreach (var (id, session) in open)
                if (sessions.TryRemove(id, out _)) await session.Close();

            if (!projects.Discard(name, kind)) await Refuse(http, StatusCodes.Status404NotFound, "That is not there any more.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Refuse(http, StatusCodes.Status422UnprocessableEntity, "It could not be deleted. " + ex.Message);
        }
        finally { opening.Release(); }
    }

    /// <summary>A part of the Library, drawn the first time anybody looks.</summary>
    private static async Task SendLibraryPicture(HttpContext http)
    {
        var part = WebSession.Library.FirstOrDefault(g => g.Id == (string?)http.Request.RouteValues["id"]);
        if (part is null || await Task.Run(() => Generators.LibraryPictures.Shared.Get(part)) is not { } picture)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }
        http.Response.ContentType = "image/png";
        http.Response.Headers.CacheControl = "private, max-age=86400";
        await http.Response.Body.WriteAsync(picture);
    }

    /// <summary>One of the ready-made shapes, drawn the first time anybody looks.</summary>
    private static async Task SendShapePicture(HttpContext http)
    {
        if (Geometry.ReadyShapes.Find((string?)http.Request.RouteValues["id"]) is not { } shape
            || await Task.Run(() => View.ShapePictures.Png(shape)) is not { } picture)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }
        http.Response.ContentType = "image/png";
        http.Response.Headers.CacheControl = "private, max-age=86400";
        await http.Response.Body.WriteAsync(picture);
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

        // Only the last part of the name, and only what is read without asking: a drawing, a picture or a survey
        // opens a dialog about its size, which would come up on the server's screen. STEP is read by a
        // program of its own after this has answered, by when the file is gone.
        string name = Path.GetFileName((string?)http.Request.Query["name"] ?? "");
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        if (!IncomingFiles.Understood(name) || PictureReader.Reads(name)
            || Path.GetExtension(name).ToLowerInvariant() is ".svg" or ".las" or ".laz" or ".step" or ".stp")
        {
            await Refuse(http, StatusCodes.Status415UnsupportedMediaType, "Only STL, OBJ, 3MF, GLB and PLY files can be added here.");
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

    /// <summary>A picture or a drawing for the tool that asked for one.</summary>
    private async Task Offer(HttpContext http)
    {
        if (Find(http) is not { } session) return;

        string name = Path.GetFileName((string?)http.Request.Query["name"] ?? "");
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        if (!name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && !PictureReader.Reads(name))
        {
            await Refuse(http, StatusCodes.Status415UnsupportedMediaType, "Only pictures and SVG drawings can be used here.");
            return;
        }

        // A folder each, so two of one name are still two.
        string path = Path.Combine(session.Desk, Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var file = File.Create(path)) await http.Request.Body.CopyToAsync(file, http.RequestAborted);
        await session.Offer(path);
    }

    private async Task Export(HttpContext http)
    {
        if (Find(http) is not { } session) return;

        string file = (string)http.Request.RouteValues["file"]!;
        if (await session.Export(Path.GetExtension(file).ToLowerInvariant(), http.Request.Query["selected"]) is not { } bytes)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }

        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = "attachment";
        http.Response.ContentType = "application/octet-stream";
        await http.Response.Body.WriteAsync(bytes);
    }

    /// <summary>A page of the Blueprint, with how many there are and what it says about itself alongside.</summary>
    /// <summary>What to write on an ESKD sheet, as JSON by the names of its places. What cannot be read is left off the sheet.</summary>
    private static Dictionary<SheetField, string> SheetTexts(string? json)
    {
        var texts = new Dictionary<SheetField, string>();
        if (json is not { Length: > 0 and < 6000 }) return texts;
        try
        {
            foreach (var (name, text) in JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [])
                if (Enum.TryParse<SheetField>(name, out var field) && Enum.IsDefined(field) && text is not null)
                    texts[field] = text[..Math.Min(text.Length, field == SheetField.Notes ? 1200 : 80)];
        }
        catch (JsonException) { }
        return texts;
    }

    private async Task SendBlueprint(HttpContext http)
    {
        if (Find(http) is not { } session) return;

        var q = http.Request.Query;
        bool On(string name) => q[name] == "1";
        int Whole(string name, int otherwise) => int.TryParse(q[name], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : otherwise;
        var ask = new WebBlueprint(On("parts"), (q["title"].ToString() ?? "").Trim() is var t && t.Length > 120 ? t[..120] : t,
            Whole("paper", 0), On("landscape"), On("third"), On("hidden"), On("dims"), On("every"), On("iso"), On("fill"), On("small"), On("overlaps"),
            q["scale"].ToString(), Whole("page", 0), Whole("dpi", 96), q["language"],
            On("eskd"), SheetTexts(q["texts"]));

        if (await session.Blueprint(q["client"], ask) is not { } drawn)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }
        http.Response.Headers.CacheControl = "no-store";
        // Headers are Latin-1 only, and a title may be in any language.
        http.Response.Headers["X-Pages"] = drawn.Pages.ToString(CultureInfo.InvariantCulture);
        http.Response.Headers["X-Summary"] = Uri.EscapeDataString(drawn.Summary);
        http.Response.Headers["X-Title"] = Uri.EscapeDataString(drawn.Title);
        http.Response.ContentType = "image/png";
        await http.Response.Body.WriteAsync(drawn.Png);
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
            try { await session.Leave(client); }
            catch (OperationCanceledException) { /* the scene was closed under it */ }
            client.Finish();
            await ending.CancelAsync();
            try { await sending; }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        }
    }

    // Both to anybody: the page that asks for the password is to be read as well, and there is nothing in them of whoever runs this.
    private static Task ListLanguages(HttpContext http) =>
        http.Response.WriteAsJsonAsync(Phrases.All().Select(l => new { code = l.Code, name = l.Name }));

    private static async Task SendLanguage(HttpContext http)
    {
        if (http.Request.RouteValues["code"] is not string { Length: < 12 } code || Phrases.Read(code) is not { } read)
        {
            await Refuse(http, StatusCodes.Status404NotFound);
            return;
        }
        http.Response.Headers.CacheControl = "no-cache";
        await http.Response.WriteAsJsonAsync(new { language = read.Name, phrases = read.Phrases });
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
