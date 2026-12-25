using System.IO;
using FastCraft3D.Io;
using FastCraft3D.Model;

namespace FastCraft3D.Web;

/// <param name="Name">The folders it is in and what it is called, with / between: "Castle/Tower".</param>
internal sealed record WebProject(string Name, DateTime Saved);

/// <summary>A model in the folder that is not a project. Opened, it starts one.</summary>
internal sealed record WebModel(string Name, DateTime Saved, long Size);

internal sealed record WebFolder(IReadOnlyList<string> Folders, IReadOnlyList<WebProject> Projects, IReadOnlyList<WebModel> Models);

/// <summary>
/// The folder the web interface works in, and the folders in it. Each project is an ordinary
/// project file the app opens too.
///
/// Browsers give names and never paths. A name may have folders in front of it, and each part has to
/// be a plain file name - which leaves no way to say "the folder above", or another drive.
/// </summary>
internal sealed class WebProjects(string folder, Action<string>? discard = null)
{
    private const int LongestName = 80;
    private const int DeepestFolder = 8;

    private static readonly string[] Models = [".stl", ".obj"];

    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    // Scenes save on threads of their own, and choosing a free name and taking it is one thing.
    private readonly Lock gate = new();

    /// <summary>
    /// "web" beside the app, which is one file to be kept anywhere and carried about: its projects
    /// go with it. In Documents where the app's own folder cannot be written in, as under Program Files.
    /// </summary>
    public static string DefaultFolder => defaultFolder.Value;

    private static readonly Lazy<string> defaultFolder = new(() =>
    {
        // A package's own folder goes with every update, whether or not it can be written in.
        if (Packaged.IsStoreEdition) return InDocuments;

        string beside = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "web");
        try
        {
            Directory.CreateDirectory(beside);
            string probe = Path.Combine(beside, $".{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return beside;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return InDocuments;
        }
    });

    private static string InDocuments =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "3DFastCraft web projects");

    /// <summary>The name as it will be kept, or null when it cannot be a file's. One name, with no folders.</summary>
    public static string? Clean(string? name)
    {
        name = name?.Trim().TrimEnd('.').TrimEnd();
        if (string.IsNullOrEmpty(name) || name.Length > LongestName || name.StartsWith('.')) return null;

        // The worst of Windows' and Linux's rules on both, so a folder can be taken from one to the other.
        if (name.Any(c => c < ' ' || "<>:\"/\\|?*".Contains(c))) return null;
        return Reserved.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase) ? null : name;
    }

    /// <summary>Whether a name with folders in front of it is one that could be here.</summary>
    private static bool IsPlain(string? name)
    {
        var parts = name?.Split('/');
        return parts is { Length: > 0 and <= DeepestFolder } && parts.All(part => Clean(part) == part);
    }

    /// <summary>The folder a name is in, or nothing for the first one.</summary>
    public static string FolderOf(string name) => name.LastIndexOf('/') is >= 0 and int at ? name[..at] : "";

    public static string TitleOf(string name) => name[(name.LastIndexOf('/') + 1)..];

    public static string In(string inside, string title) => inside.Length == 0 ? title : $"{inside}/{title}";

    private string Reach(string name) => Path.Combine([folder, .. name.Split('/')]);

    private string PathOf(string name) => Reach(name) + SceneSerializer.Extension;

    public bool HasFolder(string inside) => inside.Length == 0 || IsPlain(inside) && Directory.Exists(Reach(inside));

    /// <summary>What is in a folder, the newest first.</summary>
    public WebFolder List(string inside = "")
    {
        var here = new DirectoryInfo(inside.Length == 0 ? folder : Reach(inside));
        if (!here.Exists) return new([], [], []);

        var files = here.EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        return new(
            here.EnumerateDirectories().Where(d => Clean(d.Name) == d.Name && !d.Attributes.HasFlag(FileAttributes.Hidden))
                .Select(d => In(inside, d.Name)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(),
            files.Where(f => f.Extension.Equals(SceneSerializer.Extension, StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: f, Name: Path.GetFileNameWithoutExtension(f.Name)))
                .Where(f => Clean(f.Name) == f.Name)
                .Select(f => new WebProject(In(inside, f.Name), f.File.LastWriteTimeUtc)).ToList(),
            files.Where(f => IsModel(f.Name) && Clean(f.Name) == f.Name)
                .Select(f => new WebModel(In(inside, f.Name), f.LastWriteTimeUtc, f.Length)).ToList());
    }

    private static bool IsModel(string name) => Models.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a model is, or null when there is none of that name.</summary>
    public string? ModelAt(string name) =>
        IsPlain(name) && IsModel(name) && File.Exists(Reach(name)) ? Reach(name) : null;

    public bool Has(string name) => IsPlain(name) && File.Exists(PathOf(name));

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
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name))!);
            string from = PathOf(name);
            bool ours = Written(name) == known;
            if (!ours) name = Free(name);

            // The versions the file holds stay in it, and the .3dfp it is kept with, if the app made one.
            SceneSerializer.Save(PathOf(name), scene, settings, versionsFrom: from,
                projectFile: ours ? SceneSerializer.ReadProjectFileId(from) : null);
            return name;
        }
    }

    /// <summary>The file for a new project of this name, in the first folder.</summary>
    /// <summary>Where a project is kept, whether or not it has been written yet.</summary>
    public string PathFor(string name) => PathOf(name);

    public string FileFor(string title)
    {
        Directory.CreateDirectory(folder);
        return PathOf(title);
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

    /// <summary>False when the name cannot be a folder's. One that is there already is as good as made.</summary>
    public bool MakeFolder(string name)
    {
        if (!IsPlain(name) || !HasFolder(FolderOf(name)) && FolderOf(name).Length > 0) return false;
        Directory.CreateDirectory(Reach(name));
        return true;
    }

    /// <summary>Puts a project, a model or a whole folder in the recycle bin. False when it is not there.</summary>
    public bool Discard(string name, string kind)
    {
        if (!IsPlain(name)) return false;
        string? path = kind switch
        {
            "project" when File.Exists(PathOf(name)) => PathOf(name),
            "model" => ModelAt(name),
            "folder" when Directory.Exists(Reach(name)) => Reach(name),
            _ => null
        };
        if (path is null) return false;
        lock (gate) (discard ?? RecycleBin.Send)(path);
        return true;
    }
}
