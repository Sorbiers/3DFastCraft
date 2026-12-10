using System.IO;

namespace FastCraft3D.Io;

/// <summary>
/// "3DFastCraft.exe --uninstall": takes away everything the app has left on the machine, so that
/// deleting the exe afterwards leaves nothing behind. There is no installer to do it, because the
/// app is one exe that can live anywhere.
///
/// That is the settings, the recent and pinned lists, the window position, saved recipes, the
/// Library's memory and pictures, recovery copies and the crash log - all of it in the two
/// 3DFastCraft folders under AppData - and the .3dfp registration under HKCU. Projects and models
/// the user saved are theirs and are never touched.
/// </summary>
public static class Uninstall
{
    public const string Argument = "--uninstall";

    public static bool Asked(IReadOnlyList<string> args) =>
        args.Any(a => a.Equals(Argument, StringComparison.OrdinalIgnoreCase)
                      || a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));

    /// <summary>--yes: no question and no report, for a script.</summary>
    public static bool Quiet(IReadOnlyList<string> args) =>
        args.Any(a => a.Equals("--yes", StringComparison.OrdinalIgnoreCase)
                      || a.Equals("/yes", StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> Folders { get; } =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3DFastCraft"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3DFastCraft"),
    ];

    /// <summary>Removes it all; returns what could not be removed, empty when everything went.</summary>
    public static IReadOnlyList<string> Run()
    {
        var failed = new List<string>();
        foreach (string folder in Folders)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Usually another copy of the app still running and holding a file open.
                failed.Add($"{folder}: {e.Message}");
            }
        }

        if (!ShellRegistration.UnregisterProjectFile()) failed.Add("the .3dfp file association in the registry");
        return failed;
    }
}
