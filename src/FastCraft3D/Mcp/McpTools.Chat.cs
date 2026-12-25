using FastCraft3D.Web;
using ModelContextProtocol;

namespace FastCraft3D.Mcp;

/// <summary>What the chat in the app's window needs besides the tools: an answer's steps kept count of, to be undone as one.</summary>
internal sealed partial class McpTools
{
    /// <summary>What is done from now on belongs to one answer.</summary>
    public Task BeginAnswer() => Alone(async () => await session!.BeginAnswer(client!));

    /// <summary>The answer is over: its steps made one, if nobody else's came between them.</summary>
    public Task<WebSession.AnswerSteps> EndAnswer(string label) => Alone(() => session!.EndAnswer(client!, label));

    /// <summary>Whether the next step to undo is this one's own rather than the person's.</summary>
    public Task<bool> OwnStepIsNext() => Alone(() => session!.OwnStepIsNext(client!));

    private async Task<T> Alone<T>(Func<Task<T>> work)
    {
        await gate.WaitAsync();
        try
        {
            await Ensure();
            return await work();
        }
        finally { gate.Release(); }
    }
}
