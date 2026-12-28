using System.IO;
using FastCraft3D.Model;

namespace FastCraft3D.Io;

/// <summary>
/// The shapes somebody has put by to use again: a folder of ordinary project files, one to a shape. A part
/// comes out of it as it went in - its name, its color, an assembly's parts each its own, the settings of one
/// from the Library.
///
/// In Documents and not with the app's settings, because these are people's own work: the settings go when the
/// app is uninstalled, and are hidden away where nobody would think to back them up.
/// </summary>
public sealed class ShapeCollection(string folder, Action<string>? discard = null)
{
    public static ShapeCollection Shared { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "3DFastCraft collection"));

    public string Folder => folder;

    /// <summary>The files kept, by name.</summary>
    public IReadOnlyList<string> Files()
    {
        try
        {
            return !Directory.Exists(folder) ? []
                : [.. Directory.EnumerateFiles(folder, "*" + SceneSerializer.Extension).OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static string NameOf(string file) => Path.GetFileNameWithoutExtension(file);

    /// <summary>
    /// Keeps the parts as one shape and returns what it is called: <paramref name="name"/>, with a number after it
    /// when there is one of that name already. Nothing kept is ever written over.
    /// </summary>
    public string Add(string name, IReadOnlyList<SceneObject> parts)
    {
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        // Windows drops a dot or a space at the end of a file's name, and the file would not be found under it again.
        name = name.Trim().TrimEnd('.', ' ');
        if (name.Length == 0) name = "Shape";
        if (name.Length > 80) name = name[..80].TrimEnd();

        Directory.CreateDirectory(folder);
        string PathOf(string n) => Path.Combine(folder, n + SceneSerializer.Extension);
        string free = name;
        for (int n = 2; File.Exists(PathOf(free)); n++) free = $"{name} {n}";

        var scene = new Scene();
        foreach (var part in SceneSerializer.FromBytes(SceneSerializer.ToBytes(parts))) scene.Objects.Add(part);
        SceneSerializer.Save(PathOf(free), scene);
        return free;
    }

    public static List<SceneObject> Read(string file) => SceneSerializer.Load(file);

    public static byte[]? Picture(string file)
    {
        try { return SceneSerializer.ReadThumbnail(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>To the Recycle Bin, so that it can be had back.</summary>
    public void Remove(string file) => (discard ?? Web.RecycleBin.Send)(file);
}
