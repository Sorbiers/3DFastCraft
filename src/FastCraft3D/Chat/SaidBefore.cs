namespace FastCraft3D.Chat;

/// <summary>What was sent, to be gone back through with the arrows as in a terminal, and what was being typed when that began.</summary>
internal sealed class SaidBefore
{
    private readonly List<string> sent = [];
    private int at;
    private string draft = "";

    public void Add(string text)
    {
        // The same again and again is one step back and not five.
        if (sent.Count == 0 || sent[^1] != text) sent.Add(text);
        at = sent.Count;
        draft = "";
    }

    /// <summary>Whether what stands in the box is one of them, untouched: the arrows then go on from it.</summary>
    public bool IsAt(string text) => at < sent.Count && sent[at] == text;

    /// <summary>The one before, or null at the first of them.</summary>
    public string? Earlier(string now)
    {
        if (at == 0) return null;
        if (at == sent.Count) draft = now;
        return sent[--at];
    }

    /// <summary>The one after, and after the last what was being typed; null when nothing has been gone back through.</summary>
    public string? Later()
    {
        if (at >= sent.Count) return null;
        return ++at == sent.Count ? draft : sent[at];
    }
}
