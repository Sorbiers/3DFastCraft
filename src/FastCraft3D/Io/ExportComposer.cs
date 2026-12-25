using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.Io;

/// <summary>
/// Turns a selection of scene objects into what each file format expects.
///
/// Kept separate from the view model so the rules that decide what actually lands in an
/// exported file are reachable without opening a save dialog, and can be tested directly.
/// </summary>
public static class ExportComposer
{
    /// <summary>Whether any of these files is the open project, however its path is written.</summary>
    public static bool WouldReplace(string? project, IEnumerable<string> files) =>
        project is not null && files.Any(f =>
            string.Equals(Path.GetFullPath(f), Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase));

    /// <summary>What the given options will actually write out.</summary>
    public static List<SceneObject> Subjects(Scene scene, ExportOptions options)
    {
        if (!options.SelectedOnly) return scene.Shown.ToList();

        var selection = scene.Selection;
        // Asking for the selection when there is none would silently export an empty file.
        return selection.Count > 0 ? selection.ToList() : scene.Shown.ToList();
    }

    /// <summary>
    /// A file for each plate in use, named from the one chosen: "house.3mf" gives "house - plate 1.3mf"
    /// and on. Choosing one of those again names them the same, not "house - plate 1 - plate 1".
    /// </summary>
    public static List<(int Plate, string Path, List<SceneObject> Objects)> ByPlate(IEnumerable<SceneObject> objects, string chosen)
    {
        return objects.GroupBy(o => o.Plate).OrderBy(g => g.Key)
            .Select(g => (g.Key, PlateFile(chosen, g.Key), g.ToList()))
            .ToList();
    }

    /// <summary>The name one plate's file gets beside the one chosen.</summary>
    public static string PlateFile(string chosen, int plate)
    {
        string stem = Regex.Replace(Path.GetFileNameWithoutExtension(chosen), @"\s*-\s*plate \d+$", "", RegexOptions.IgnoreCase);
        return Path.Combine(Path.GetDirectoryName(chosen) ?? "", $"{stem} - plate {plate}{Path.GetExtension(chosen)}");
    }

    /// <summary>
    /// How far one plate's parts have to be moved to lie in the middle of the plate: not at all while they are
    /// on it, so what was put somewhere on purpose stays there. Plates after the first stand beside it on the
    /// screen, and a file of the third had its parts half a metre off the printer.
    /// </summary>
    public static Vector3 OntoPlate(IReadOnlyList<SceneObject> objects, float width, float depth)
    {
        var bounds = objects.Select(o => o.WorldBounds).Aggregate(Bounds.Empty, (a, b) => a.Union(b));
        if (bounds.IsEmpty || bounds.Min.X >= -width / 2 - 0.05f && bounds.Max.X <= width / 2 + 0.05f && bounds.Min.Y >= -depth / 2 - 0.05f && bounds.Max.Y <= depth / 2 + 0.05f)
            return Vector3.Zero;
        return new Vector3(-bounds.Center.X, -bounds.Center.Y, 0);
    }

    /// <summary>
    /// STL has no concept of separate objects, so everything is baked to world space and
    /// concatenated into one triangle soup.
    ///
    /// Deliberately not welded across objects. Each object is already a closed shell, and
    /// merging their vertices would fuse two solids that merely touch - the shared faces
    /// would become interior walls shared by four triangles, which reads as non-manifold and
    /// is not what either solid meant. Slicers expect overlapping shells and union them.
    /// </summary>
    public static Mesh MergeForStl(IEnumerable<SceneObject> objects, bool dropToPlate = false, Vector3 by = default)
    {
        var meshes = objects.Select(o => o.ToWorldMesh()).ToList();
        var merged = Mesh.Combine(meshes);
        if (by != default) merged = MeshTransform.Transformed(merged, Matrix4x4.CreateTranslation(by));
        return dropToPlate ? MeshTransform.AlignedToPlate(merged) : merged;
    }

    /// <summary>OBJ keeps objects named and separate, so no merging happens.</summary>
    public static List<ObjObject> ComposeForObj(IEnumerable<SceneObject> objects, bool dropToPlate = false, Vector3 by = default)
    {
        var parts = objects
            .Select(o => (o.Name, Mesh: by == default ? o.ToWorldMesh() : MeshTransform.Transformed(o.ToWorldMesh(), Matrix4x4.CreateTranslation(by)), o.Colour, o.Filament))
            .ToList();

        if (dropToPlate)
        {
            // One shared offset, so the parts keep their positions relative to each other
            // instead of each being dropped onto the plate independently.
            float lift = PlateLift(parts.Select(p => p.Mesh));
            if (lift != 0f)
            {
                var shift = Matrix4x4.CreateTranslation(0, 0, lift);
                parts = parts
                    .Select(p => (p.Name, Mesh: MeshTransform.Transformed(p.Mesh, shift), p.Colour, p.Filament))
                    .ToList();
            }
        }

        return parts.Select(p => new ObjObject(p.Name, p.Mesh, p.Colour, p.Filament)).ToList();
    }

    /// <summary>How far everything must move up (or down) to rest on the build plate.</summary>
    public static float PlateLift(IEnumerable<Mesh> meshes)
    {
        var bounds = Bounds.Empty;
        foreach (var mesh in meshes)
            bounds = bounds.Union(mesh.ComputeBounds());
        return bounds.IsEmpty ? 0f : -bounds.Min.Z;
    }
}
