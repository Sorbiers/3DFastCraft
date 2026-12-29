using Microsoft.Win32;

namespace FastCraft3D.View;

/// <summary>Asks for a picture or a drawing a tool works from.</summary>
internal static class FilePicker
{
    /// <summary>
    /// Answers in place of the file dialog, for a scene worked on from a browser: the dialog would
    /// come up on the server's screen and show the server's disk. Given the filter and whether
    /// several are wanted. Per thread, as Prompt.Elsewhere is.
    /// </summary>
    [ThreadStatic] internal static Func<string, bool, string[]?>? Elsewhere;

    /// <summary>The files chosen, or null when none were.</summary>
    public static string[]? Ask(string filter, string title, bool several = false)
    {
        if (Elsewhere is { } answer) return answer(filter, several);

        var dialog = new OpenFileDialog { Filter = filter, Title = Lang.Of(title), Multiselect = several };
        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }
}
