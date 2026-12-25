using System.Globalization;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace FastCraft3D.Io;

/// <summary>A slicer on this computer.</summary>
public sealed record Slicer(string Name, string Path);

/// <summary>A program as Windows lists it among those installed; any of it may be missing.</summary>
public sealed record InstalledProgram(string Name, string? Icon, string? Folder);

/// <summary>
/// The slicers installed here.
///
/// Known by the name of the program file and not by where it is: Cura and Creality Print have the
/// version in the folder's name, Prusa's is in a folder of the maker's in one version and not in
/// another, and anybody may have installed to another drive.
/// </summary>
public static class Slicers
{
    /// <summary>The program file's name in small letters alone, so that a hyphen more or less is no matter.</summary>
    private static readonly (string File, string Name)[] Known =
    [
        ("bambustudio", "Bambu Studio"), ("orcaslicer", "OrcaSlicer"), ("prusaslicer", "PrusaSlicer"),
        ("ultimakercura", "Cura"), ("cura", "Cura"), ("crealityprint", "Creality Print"),
        ("anycubicslicernext", "Anycubic Slicer Next"), ("anycubicslicer", "Anycubic Slicer"),
        ("elegooslicer", "ElegooSlicer"), ("superslicer", "SuperSlicer")
    ];

    /// <summary>What the folder of one, or its name in Windows' list, has in it.</summary>
    private static readonly string[] Makers = ["bambu", "orca", "prusa", "cura", "creality", "anycubic", "elegoo", "superslicer"];

    /// <summary>Looked for each time it is asked: one may have been installed or updated since.</summary>
    public static IReadOnlyList<Slicer> Installed() => Find(Programs(),
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
    ]);

    /// <param name="programs">What Windows lists as installed.</param>
    /// <param name="roots">Folders programs are put in, looked into two deep and only where a slicer's maker is named.</param>
    internal static IReadOnlyList<Slicer> Find(IEnumerable<InstalledProgram> programs, IEnumerable<string> roots)
    {
        var folders = new List<string?>();
        foreach (var program in programs.Where(p => IsMakers(p.Name)))
        {
            folders.Add(program.Folder?.Trim().Trim('"'));
            // "C:\...\program.exe",0 - the number is which of the file's icons.
            string? icon = program.Icon is { } text && text.LastIndexOf(',') is > 2 and var comma ? text[..comma] : program.Icon;
            folders.Add(Quietly(() => Path.GetDirectoryName(icon?.Trim().Trim('"'))));
        }
        foreach (string root in roots.Where(r => !string.IsNullOrEmpty(r)))
            foreach (string maker in Under(root).Where(f => IsMakers(Path.GetFileName(f))))
            {
                folders.Add(maker);
                folders.AddRange(Under(maker));
            }

        var found = new List<(int Rank, Slicer Slicer)>();
        foreach (string folder in folders.OfType<string>().Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (string file in Quietly(() => Directory.Exists(folder) ? Directory.GetFiles(folder, "*.exe") : null) ?? [])
            {
                int rank = Array.FindIndex(Known, k => k.File == Letters(Path.GetFileNameWithoutExtension(file)));
                string path = Path.GetFullPath(file);
                if (rank >= 0 && !found.Any(f => string.Equals(f.Slicer.Path, path, StringComparison.OrdinalIgnoreCase)))
                    found.Add((rank, new Slicer(Known[rank].Name, path)));
            }

        // Two versions side by side are told apart by the folder, the later one first.
        return found.OrderBy(f => Array.FindIndex(Known, k => k.Name == f.Slicer.Name)).ThenByDescending(f => f.Slicer.Path, NaturalOrder)
            .Select(f => found.Count(o => o.Slicer.Name == f.Slicer.Name) == 1 ? f.Slicer
                : f.Slicer with { Name = $"{f.Slicer.Name} ({Path.GetFileName(Path.GetDirectoryName(f.Slicer.Path))})" })
            .ToList();
    }

    /// <summary>What to call a program: a slicer's own name when it is one of those known, else the file's.</summary>
    public static string NameOf(string path)
    {
        string file = Path.GetFileNameWithoutExtension(path);
        return Known.FirstOrDefault(k => k.File == Letters(file)).Name ?? file;
    }

    /// <summary>5.10 after 5.9, which the letters alone would have the other way round.</summary>
    private static readonly IComparer<string> NaturalOrder = Comparer<string>.Create((a, b) =>
        string.CompareOrdinal(Padded(a), Padded(b)));

    private static string Padded(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), @"\d+", m => m.Value.PadLeft(8, '0'));

    private static string Letters(string text) => string.Concat(text.ToLowerInvariant().Where(char.IsAsciiLetterLower));

    private static bool IsMakers(string? name) => name is not null && Makers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> Under(string folder) =>
        Quietly(() => Directory.Exists(folder) ? Directory.GetDirectories(folder) : null) ?? [];

    /// <summary>A folder that may not be read, or a path that is none, is one with nothing in it.</summary>
    private static T? Quietly<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Windows' own list of installed programs, for the machine and for this user. Only read.</summary>
    private static List<InstalledProgram> Programs()
    {
        const string list = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        var programs = new List<InstalledProgram>();
        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
                     (RegistryHive.CurrentUser, RegistryView.Default)
                 })
        {
            using var root = Quietly(() => RegistryKey.OpenBaseKey(hive, view));
            using var all = Quietly(() => root?.OpenSubKey(list));
            foreach (string name in Quietly(() => all?.GetSubKeyNames()) ?? [])
            {
                using var one = Quietly(() => all!.OpenSubKey(name));
                if (Quietly(() => one?.GetValue("DisplayName") as string) is { } shown)
                    programs.Add(new InstalledProgram(shown, one!.GetValue("DisplayIcon") as string, one.GetValue("InstallLocation") as string));
            }
        }
        return programs;
    }
}

/// <summary>
/// The files given to a slicer. Each in a folder of its own, never written over: a slicer's Save
/// saves over the file it was opened with, and the next Open in slicer would have wiped out what
/// was set there. For the same reason one that has been changed since is never deleted.
/// </summary>
public static class SlicerCopies
{
    private const string Stamp = "yyyyMMdd-HHmmss-fff";

    /// <summary>How long one is kept that nobody has saved over.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    /// <summary>
    /// Among what the app keeps for itself, so that Uninstall takes these away too. In the Store edition
    /// not under AppData as such, where the slicer might not see them: <see cref="Packaged.SharedFolder"/>.
    /// </summary>
    public static string DefaultFolder { get; } = FolderFor(Packaged.SharedFolder);

    internal static string FolderFor(string? shared) => Path.Combine(
        shared ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3DFastCraft"), "slicer");

    /// <summary>Has a file of this name written in a new folder, and says where it is.</summary>
    public static string Write(string folder, string name, DateTime utc, Action<string> write)
    {
        string own = Path.Combine(folder, utc.ToString(Stamp, CultureInfo.InvariantCulture));
        Directory.CreateDirectory(own);
        string path = Path.Combine(own, name);
        write(path);

        // The folder's name says when it was written; the file saying anything else has been saved over.
        File.SetLastWriteTimeUtc(path, utc);
        return path;
    }

    /// <summary>Deletes those that have been there a week and are still as they were written.</summary>
    public static void CleanUp(string folder, DateTime utc)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string own in Directory.GetDirectories(folder))
            {
                if (!DateTime.TryParseExact(Path.GetFileName(own), Stamp, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var written) || utc - written < Kept) continue;
                if (Directory.GetFileSystemEntries(own) is not [var only] || !File.Exists(only)) continue;
                if ((File.GetLastWriteTimeUtc(only) - written).Duration() > TimeSpan.FromSeconds(3)) continue;

                File.Delete(only);
                Directory.Delete(own);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still open in the slicer, most likely. It goes another time.
        }
    }
}
