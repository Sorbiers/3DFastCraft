using System.IO;
using FastCraft3D.Io;
using FastCraft3D.Model;

namespace FastCraft3D.Web;

internal sealed record WebProject(string Name, DateTime Saved);

/// <summary>
/// The folder the web interface keeps its projects in, each an ordinary project file the app opens too.
///
/// Browsers name projects and never paths, and a name that is not a plain file name is nobody's.
/// </summary>
internal sealed class WebProjects(string folder)
{
    private const int LongestName = 80;

    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    // Scenes save on threads of their own, and choosing a free name and taking it is one thing.
    private readonly Lock gate = new();

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "3DFastCraft web projects");

    public string Folder => folder;

    /// <summary>The name as it will be kept, or null when it cannot be a file's.</summary>
    public static string? Clean(string? name)
    {
        name = name?.Trim().TrimEnd('.').TrimEnd();
        if (string.IsNullOrEmpty(name) || name.Length > LongestName || name.StartsWith('.')) return null;

        // The worst of Windows' and Linux's rules on both, so a folder can be taken from one to the other.
        if (name.Any(c => c < ' ' || "<>:\"/\\|?*".Contains(c))) return null;
        return Reserved.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase) ? null : name;
    }

    private string PathOf(string name) => Path.Combine(folder, name + SceneSerializer.Extension);

    /// <summary>The newest first.</summary>
    public IReadOnlyList<WebProject> List() => !Directory.Exists(folder)
        ? []
        : new DirectoryInfo(folder).EnumerateFiles("*" + SceneSerializer.Extension)
            .Select(file => (File: file, Name: Path.GetFileNameWithoutExtension(file.Name)))
            .Where(f => Clean(f.Name) == f.Name)
            .OrderByDescending(f => f.File.LastWriteTimeUtc)
            .Select(f => new WebProject(f.Name, f.File.LastWriteTimeUtc))
            .ToList();

    public bool Has(string name) => Clean(name) == name && File.Exists(PathOf(name));

    public byte[]? Picture(string name) => Has(name) ? SceneSerializer.ReadThumbnail(PathOf(name)) : null;

    public List<SceneObject> Load(string name, out ProjectSettings? settings) => SceneSerializer.Load(PathOf(name), out settings);

    /// <summary>When the file was last written, to tell whether somebody else has been at it since. Null when there is none.</summary>
    public DateTime? Written(string name) => File.Exists(PathOf(name)) ? File.GetLastWriteTimeUtc(PathOf(name)) : null;

    /// <summary>The name, or the first free one like it.</summary>
    public string Free(string name)
    {
        if (!File.Exists(PathOf(name))) return name;
        for (int i = 2; ; i++)
            if (!File.Exists(PathOf($"{name} {i}"))) return $"{name} {i}";
    }

    /// <summary>
    /// Writes the scene under <paramref name="name"/>, or under another like it when the file there
    /// is not the one this scene last wrote or opened: somebody has saved over it in the app, and
    /// their work is not to be written over in turn. Returns the name it went under.
    /// </summary>
    public string Save(string name, Scene scene, ProjectSettings settings, DateTime? known)
    {
        lock (gate)
        {
            Directory.CreateDirectory(folder);
            string from = PathOf(name);
            bool ours = Written(name) == known;
            if (!ours) name = Free(name);

            // The versions the file holds stay in it, and the .3dfp it is kept with, if the app made one.
            SceneSerializer.Save(PathOf(name), scene, settings, versionsFrom: from,
                projectFile: ours ? SceneSerializer.ReadProjectFileId(from) : null);
            return name;
        }
    }

    /// <summary>False when there is already a project of that name.</summary>
    public bool Rename(string from, string to)
    {
        lock (gate)
        {
            // Only the case of it changed is the same file on Windows, and free to be taken.
            if (File.Exists(PathOf(to)) && !from.Equals(to, StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(PathOf(from))) File.Move(PathOf(from), PathOf(to));
            return true;
        }
    }
}
