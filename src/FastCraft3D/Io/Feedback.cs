using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace FastCraft3D.Io;

public enum FeedbackKind { Problem, Idea, Question }

/// <summary>
/// Where feedback goes, and what the app adds to it. The app sends nothing: it opens a page in the
/// browser with the version filled in, and whoever writes there sees all of it before it goes.
/// </summary>
public static class Feedback
{
    public const string Page = "https://3dfastcraft.com/feedback/";
    public const string Issues = "https://github.com/Sorbiers/3DFastCraft/issues";
    public const string Discussions = "https://github.com/Sorbiers/3DFastCraft/discussions";

    /// <summary>As many characters as the page takes.</summary>
    private const int LongestDetails = 20000;

    /// <summary>A crash longer ago than this is not what anybody has come to report.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromDays(30);

    /// <summary>Where the app writes a crash down, one over the last.</summary>
    public static string CrashLog { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3DFastCraft", "crash.log");

    /// <summary>
    /// The page with what is known filled in. Only that: an address is kept in the browser's history
    /// and the server's log, so nothing anybody writes, and nothing of a crash, is ever put in one.
    /// </summary>
    public static string Address(FeedbackKind kind, string version, string windows, string mode, bool crash) =>
        $"{Page}?kind={kind.ToString().ToLowerInvariant()}&version={Uri.EscapeDataString(version)}"
        + $"&windows={Uri.EscapeDataString(windows)}&mode={Uri.EscapeDataString(mode)}{(crash ? "&crash=1" : "")}";

    /// <summary>"11 (26300)": Windows 11 still calls itself 10, and only the build says otherwise.</summary>
    public static string WindowsName(Version version) =>
        version.Major == 10 ? $"{(version.Build >= 22000 ? 11 : 10)} ({version.Build})" : version.ToString(2);

    /// <summary>The last crash as it may be shown to others, or null when there was none lately.</summary>
    public static string? LastCrash(string log, DateTime utc, string userFolder)
    {
        try
        {
            return File.Exists(log) && utc - File.GetLastWriteTimeUtc(log) < Recent && File.ReadAllText(log).Trim() is { Length: > 0 } text
                ? WithoutTheUser(text, userFolder)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Paths with whose they are taken out: a folder under Users is as often as not a person's full name.</summary>
    public static string WithoutTheUser(string text, string userFolder)
    {
        if (userFolder.Length > 3) text = text.Replace(userFolder, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        text = Regex.Replace(text, """(?<=[\\/]Users[\\/])[^\\/\r\n:*?"<>|]+""", "...", RegexOptions.IgnoreCase);
        return text.Length <= LongestDetails ? text : text[..LongestDetails];
    }

    /// <summary>
    /// Whether there has been a crash nobody has been asked about, and notes that this one now has
    /// been: once for each, whatever the answer.
    /// </summary>
    public static bool AskAboutCrash(string log, DateTime utc)
    {
        try
        {
            if (!File.Exists(log)) return false;
            var at = File.GetLastWriteTimeUtc(log);
            string mark = log + ".asked", stamp = at.Ticks.ToString(CultureInfo.InvariantCulture);
            if (File.Exists(mark) && File.ReadAllText(mark) == stamp) return false;
            File.WriteAllText(mark, stamp);
            return utc - at < Recent;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
