using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FastCraft3D.Io;

/// <summary>
/// Whether this is the edition from the Microsoft Store, which Windows installs as a package, or the
/// one exe that can live anywhere. They are the same app; what differs is what Windows does itself for
/// a package - the .3dfp type, taking everything away again - and where files are really kept.
/// </summary>
public static class Packaged
{
    /// <summary>
    /// Not just "is there a package": a program can be started inside another's, as an AI client from
    /// the Store may start this app, and would then be taken for the Store edition of itself.
    /// </summary>
    public static bool IsStoreEdition { get; } = IsInside(Environment.ProcessPath, PackagePath());

    /// <summary>
    /// A folder other programs can read. What a package writes under AppData is put aside by Windows in
    /// a folder of the package's, and only the package is shown it where it was written: a slicer handed
    /// such a path may find nothing there. Null in the exe, which has no such folder and needs none.
    /// </summary>
    public static string? SharedFolder { get; } = IsStoreEdition ? OwnFolder() : null;

    internal static bool IsInside(string? exe, string? package)
    {
        if (string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(package)) return false;
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(package)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(exe).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    private static string? OwnFolder()
    {
        try { return Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    private static string? PackagePath()
    {
        int length = 0;
        if (GetCurrentPackagePath(ref length, null) != InsufficientBuffer) return null;
        var path = new StringBuilder(length);
        return GetCurrentPackagePath(ref length, path) == 0 ? path.ToString() : null;
    }

    private const int InsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackagePath(ref int length, StringBuilder? path);
}
