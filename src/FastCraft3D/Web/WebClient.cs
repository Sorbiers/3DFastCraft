using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using FastCraft3D.Model;

namespace FastCraft3D.Web;

/// <summary>
/// One browser looking at a scene: who it is, and what it has selected. Or no browser at all: a
/// model working through MCP is a client with no socket, and reads what it is told from <see cref="Heard"/>.
/// </summary>
internal sealed class WebClient(WebSocket? socket = null)
{
    private const int MostMessage = 1024 * 1024;

    // Full means the browser has stopped reading. The oldest goes, because every state message is
    // the whole state: the newest says everything the lost ones did.
    private readonly Channel<byte[]> outgoing =
        Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });

    public string Id { get; } = WebOptions.Token(4);
    public string Name { get; set; } = "Guest";
    public string Colour { get; set; } = "#E8813A";

    /// <summary>What this client has selected, oldest first. Its own: nobody else's clicks change it.</summary>
    public List<Guid> Picks { get; set; } = [];

    /// <summary>
    /// The assemblies among them that were picked as a whole. Kept beside the parts, because every
    /// part of one selected is not the same thing: only one picked by its name is taken apart, put
    /// back together or lined up as a block.
    /// </summary>
    public List<Assembly> Assemblies { get; set; } = [];

    /// <summary>The plate its list is narrowed to, onto which what it adds goes, as in the app.</summary>
    public int? ListPlate { get; set; }

    /// <summary>The last request of this client's that has been dealt with, so it knows when its own drag has come back.</summary>
    public int Done { get; set; }

    public void Tell(object message) =>
        outgoing.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(message, WebSession.Json));

    public void Finish() => outgoing.Writer.TryComplete();

    /// <summary>What it has been told, for a client in the same process.</summary>
    public ChannelReader<byte[]> Heard => outgoing.Reader;

    public async Task Send(CancellationToken stop)
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(stop))
            await socket!.SendAsync(message, WebSocketMessageType.Text, true, stop);
    }

    /// <summary>The next message, or null once the browser has gone.</summary>
    public async Task<JsonElement?> Receive(CancellationToken stop)
    {
        using var whole = new MemoryStream();
        var part = new byte[16 * 1024];
        while (true)
        {
            var got = await socket!.ReceiveAsync(part, stop);
            if (got.MessageType == WebSocketMessageType.Close) return null;

            whole.Write(part, 0, got.Count);
            if (whole.Length > MostMessage) return null;
            if (!got.EndOfMessage) continue;

            using var read = JsonDocument.Parse(whole.ToArray());
            return read.RootElement.Clone();
        }
    }
}
