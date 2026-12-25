using System.IO;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;
using Microsoft.AspNetCore.Builder;

namespace FastCraft3D.Mcp;

/// <summary>
/// File > AI link: the MCP tools working in the scene open in the app's window, so every step a
/// model takes shows there as it is taken and the person can step in. With --mcp the model works
/// with no window, in a scene of its own, and what it made is seen only once it is opened
/// afterwards.
///
/// Over HTTP on this computer only, at a path with the same secret --mcp-http keeps: a client
/// cannot start a program that is already running, so it is given an address instead. On a port
/// of its own above --mcp-http's, so the two can run side by side.
/// </summary>
internal sealed class WindowMcp : IAsyncDisposable
{
    public const int FirstPort = McpHost.DefaultPort + 1;

    private readonly WebApplication web;
    private readonly McpTools tools;

    private WindowMcp(WebApplication web, McpTools tools, string address)
    {
        this.web = web;
        this.tools = tools;
        Address = address;
    }

    /// <summary>What a client is given: http://localhost:port/secret/mcp.</summary>
    public string Address { get; }

    /// <summary>Starts it on the first free port from <see cref="FirstPort"/>. Called on the window's thread.</summary>
    public static async Task<WindowMcp> Start(MainViewModel window)
    {
        string folder = WebProjects.DefaultFolder;
        string token = McpHost.SavedToken(folder);
        var scene = Scene(window);

        for (int port = FirstPort; ; port++)
        {
            var tools = new McpTools(folder, scene);
            var web = McpHost.Http(tools, port, token);
            try
            {
                // Off the window's thread: Kestrel waits for itself while starting.
                await Task.Run(() => web.StartAsync());
                return new WindowMcp(web, tools, $"http://localhost:{port}/{token}/mcp");
            }
            // Kestrel says a port is taken with an IOException round an AddressInUseException.
            catch (Exception ex) when (ex is IOException or InvalidOperationException && port < FirstPort + 20)
            {
                // Taken - by --mcp-http, or another copy of the app sharing its window too.
                await web.DisposeAsync();
                await tools.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// The window's scene, for the models that work in it: those connected here and the chat's. Called on the window's thread.
    /// </summary>
    internal static WebSession Scene(MainViewModel window)
    {
        // Made once and kept: it listens to the window's model, and one made at every start
        // would go on listening after the sharing it was made for had stopped.
        if (!ReferenceEquals(sharedFor, window))
        {
            // Here, on the window's thread, which the scene's own work then runs on.
            shared = WebSession.OfTheWindow(window, new WebProjects(WebProjects.DefaultFolder));
            sharedFor = window;
        }
        return shared!;
    }

    private static WebSession? shared;
    private static MainViewModel? sharedFor;

    public async ValueTask DisposeAsync()
    {
        await web.StopAsync();
        await web.DisposeAsync();
        await tools.DisposeAsync();
    }
}
