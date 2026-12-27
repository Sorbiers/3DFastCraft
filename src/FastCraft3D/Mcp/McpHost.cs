using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastCraft3D.Mcp;

/// <summary>
/// 3DFastCraft.exe --mcp: the app with no window, as a tool for an AI model. The model's client
/// starts it and talks to it over standard input and output, so there is no port, no password
/// and nothing for anybody else on the network to reach.
///
/// --mcp-http[=port] is for clients that cannot start a program and only take an address -
/// ChatGPT's connectors among them, which reach it through a tunnel. It listens on this computer
/// only, at a path with a secret in it: those connectors offer OAuth or nothing, and a secret
/// path is what "nothing" can still carry.
///
/// It works in scenes as the web interface's do - each on a thread of its own, saved among the
/// web projects - and asks of them what a browser would, so it can do what a browser can and is
/// refused what a browser would be. A sketch first did the same from Python over the web
/// interface's WebSocket; that needed Python, three packages and the app running with --web.
/// </summary>
internal static class McpHost
{
    public const int DefaultPort = 8765;

    /// <summary>Whether the arguments ask for either kind of MCP server.</summary>
    public static bool Wanted(IReadOnlyList<string> args) =>
        args.Any(a => a.Equals("--mcp", StringComparison.OrdinalIgnoreCase) || IsHttp(a));

    private static bool IsHttp(string a) =>
        a.Equals("--mcp-http", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--mcp-http=", StringComparison.OrdinalIgnoreCase);

    private static string? Value(IReadOnlyList<string> args, string name) =>
        args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..] is { Length: > 0 } v ? v : null;

    /// <summary>
    /// MCP clients start a server with only a handful of the environment's variables - the Python
    /// SDK's list has SYSTEMROOT but not WINDIR - and WPF finds the system's fonts by WINDIR: without
    /// it the first use of a FrameworkElement died in a type initializer with "Invalid URI".
    ///
    /// Called by the app before anything of WPF's is touched. Done in <see cref="Start"/> it came too
    /// late once the title bars were dressed for the dark theme, and the client waited for ever.
    /// </summary>
    public static void FindWindows()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINDIR")))
            Environment.SetEnvironmentVariable("WINDIR", Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    public static void Start(Application app, IReadOnlyList<string> args)
    {
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        string folder = Value(args, "--mcp-folder") is { } given ? Path.GetFullPath(given) : WebProjects.DefaultFolder;

        Func<Task> serve = () => Serve(folder);
        if (args.FirstOrDefault(IsHttp) is { } http)
        {
            int port = http.Contains('=') ? int.Parse(http[(http.IndexOf('=') + 1)..]) : DefaultPort;
            serve = () => ServeHttp(folder, port, Value(args, "--mcp-token") ?? SavedToken(folder));
        }

        _ = Task.Run(async () =>
        {
            int code = 0;
            try { await serve(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                code = 1;
            }
            await app.Dispatcher.InvokeAsync(() => app.Shutdown(code));
        });
    }

    /// <summary>Until the client hangs up.</summary>
    private static async Task Serve(string folder)
    {
        await using var tools = new McpTools(folder);
        var options = new McpServerOptions
        {
            ServerInfo = Info,
            ServerInstructions = McpTools.Instructions,
            ToolCollection = [.. tools.All()],
        };
        options.Filters.Request.CallToolFilters.Add(tools.Arguments());
        await using var server = McpServer.Create(new StdioServerTransport("3dfastcraft"), options);
        await server.RunAsync();
    }

    private static Implementation Info => new() { Name = "3dfastcraft", Version = MainViewModel.Version };

    /// <summary>Until Ctrl+C. Every client shares the one scene, one call at a time, as the tools already queue.</summary>
    private static async Task ServeHttp(string folder, int port, string token)
    {
        // The exe is a windows program, so a console it was started from shows nothing of it
        // unless it joins that console - and then Ctrl+C there reaches it too.
        AttachConsole(-1);

        await using var tools = new McpTools(folder);
        await using var web = Http(tools, port, token);
        await web.StartAsync();
        Console.WriteLine($"3DFastCraft MCP at http://localhost:{port}/{token}/mcp");
        Console.WriteLine("Give a tunnel's https address with that path to the client. Ctrl+C stops it.");
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            _ = web.StopAsync();
        };
        await web.WaitForShutdownAsync();
    }

    /// <summary>The tools served over HTTP on this computer only, at a path with the secret in it.</summary>
    internal static WebApplication Http(McpTools tools, int port, string token)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(port));
        builder.Services.AddMcpServer(o =>
            {
                o.ServerInfo = Info;
                o.ServerInstructions = McpTools.Instructions;
                o.Filters.Request.CallToolFilters.Add(tools.Arguments());
            })
            // Stateless: nothing here asks the client anything back, and a tunnel that drops a
            // session then costs nothing.
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools(tools.All());
        var web = builder.Build();
        web.MapMcp("/" + token + "/mcp");
        return web;
    }

    /// <summary>
    /// Kept in the projects folder, so the address given to a client stays the same from one run
    /// to the next - a connector has to be set up again when it changes.
    /// </summary>
    internal static string SavedToken(string folder)
    {
        string file = Path.Combine(folder, "mcp-token.txt");
        if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: >= 16 } kept) return kept;
        string made = WebOptions.Token(16);
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, made);
        return made;
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
