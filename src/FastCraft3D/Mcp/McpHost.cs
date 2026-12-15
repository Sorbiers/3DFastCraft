using System.IO;
using System.Windows;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastCraft3D.Mcp;

/// <summary>
/// 3DFastCraft.exe --mcp: the app with no window, as a tool for an AI model. The model's client
/// starts it and talks to it over standard input and output, so there is no port, no password
/// and nothing for anybody else on the network to reach.
///
/// It works in scenes as the web interface's do - each on a thread of its own, saved among the
/// web projects - and asks of them what a browser would, so it can do what a browser can and is
/// refused what a browser would be. A sketch first did the same from Python over the web
/// interface's WebSocket; that needed Python, three packages and the app running with --web.
/// </summary>
internal static class McpHost
{
    public static void Start(Application app, IReadOnlyList<string> args)
    {
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // MCP clients start a server with only a handful of the environment's variables - the
        // Python SDK's list has SYSTEMROOT but not WINDIR - and WPF finds the system's fonts by
        // WINDIR: without it the first drawing with text died in FontFamily's type initializer
        // with "Invalid URI".
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINDIR")))
            Environment.SetEnvironmentVariable("WINDIR", Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        string folder = args.FirstOrDefault(a => a.StartsWith("--mcp-folder=", StringComparison.OrdinalIgnoreCase))?["--mcp-folder=".Length..]
            is { Length: > 0 } given ? Path.GetFullPath(given) : WebProjects.DefaultFolder;

        _ = Task.Run(async () =>
        {
            int code = 0;
            try { await Serve(folder); }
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
            ServerInfo = new Implementation { Name = "3dfastcraft", Version = MainViewModel.Version },
            ServerInstructions = McpTools.Instructions,
            ToolCollection = [.. tools.All()],
        };
        await using var server = McpServer.Create(new StdioServerTransport("3dfastcraft"), options);
        await server.RunAsync();
    }
}
