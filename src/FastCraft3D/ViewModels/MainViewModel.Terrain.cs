using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using Microsoft.Win32;

namespace FastCraft3D.ViewModels;

/// <summary>Ground from a LiDAR survey: a .las or .laz file imported as a solid to print. See <see cref="Terrain"/>.</summary>
public partial class MainViewModel
{
    /// <summary>The last terrain's settings, so the next tile of the same survey comes out to match.</summary>
    private TerrainOptions lastTerrain = TerrainOptions.Default;

    /// <summary>The Library's entry: asks for the file, then goes on as Import does.</summary>
    private void ChooseTerrain()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "LiDAR point cloud (*.las;*.laz)|*.las;*.laz|All files (*.*)|*.*",
            Title = "Terrain from a point cloud"
        };
        if (dialog.ShowDialog() != true) return;
        UsedFromLibrary("terrain.lidar");
        ImportFiles(dialog.FileNames);
    }

    /// <summary>
    /// A survey made solid: asks for its size and which points to take, then builds it. Nothing
    /// when it is cancelled, or when no point is of the kind asked for - that said why.
    /// </summary>
    private List<SceneObject> ImportTerrain(string path, Func<string, string> naming)
    {
        LasSurvey survey;
        using (new Hourglass()) survey = LasFile.Survey(path);

        var dialog = new TerrainImportDialog(survey, lastTerrain, (PlateWidth, PlateDepth), CurrentPrinter.XyClearance) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true || dialog.Result is not { } options) return [];
        lastTerrain = options;

        HeightGrid? grid;
        using (new Hourglass()) grid = Terrain.Grid(LasFile.Points(path), survey.Bounds, options);

        if (grid is null)
        {
            Prompt.Show(
                $"{Path.GetFileName(path)} has no points of that kind, so there is no ground to make from them.\n\n"
                + "Choose Everything to take all its points.",
                "Terrain from a point cloud", MessageBoxButton.OK, MessageBoxImage.Information);
            return [];
        }

        string name = naming(Path.GetFileNameWithoutExtension(path));
        if (!options.Separate && options.Tile is null)
            return [new SceneObject(name, Terrain.Build(grid, options)) { Colour = NextAutomaticColour() }.Centred()];

        TerrainSet set;
        using (new Hourglass()) set = TerrainParts.Build(grid, options);
        return Laid(set, name, options.Separate);
    }

    /// <summary>
    /// The parts of a survey as objects: each kind in its color and filament, each tile on a plate of
    /// its own, standing as they go together with a little air at the seams to tell them by. The keys lie
    /// in front, on the plates after the last.
    ///
    /// In tiles, each kind is an assembly: all the plants are hidden, or the water picked, by one name. As
    /// one assembly, thirty-six tiles of a valley were a list of 126 parts with nothing to tell them apart by.
    /// </summary>
    internal List<SceneObject> Laid(TerrainSet set, string name, bool separate)
    {
        const float air = 3f;
        bool tiled = set.Columns * set.Rows > 1;
        // As few filaments as there are kinds in it, the ground's the first.
        var kinds = set.Parts.Select(p => p.Matter).Distinct().Order().ToList();
        var plain = separate ? default : NextAutomaticColour();

        SceneObject Made(string called, Mesh mesh, Vector3 colour, int filament, int plate, Vector3 shift)
        {
            var o = new SceneObject(called, mesh) { Colour = colour, Filament = filament, Plate = plate }.Centred();
            o.Position += shift;
            return o;
        }

        var made = set.Parts.Select(p =>
        {
            string tile = tiled ? $" {(char)('A' + p.Column % 26)}{p.Row + 1}" : "";
            var (word, colour) = TerrainWords.Of(p.Matter);
            return Made(name + tile + (separate ? $" {word.ToLowerInvariant()}" : ""), p.Mesh, separate ? colour : plain,
                separate ? kinds.IndexOf(p.Matter) + 1 : 1, p.Row * set.Columns + p.Column + 1,
                new Vector3((p.Column - (set.Columns - 1) / 2f) * air, (p.Row - (set.Rows - 1) / 2f) * air, 0));
        }).ToList();

        // Before the keys: those are for all of it, and stay by themselves.
        if (tiled && separate)
            foreach (var kind in kinds)
                AssembleNew($"{name} {TerrainWords.Of(kind).Name.ToLowerInvariant()}", made.Where((_, i) => set.Parts[i].Matter == kind).ToList());
        else if (tiled) AssembleNew(name, made);

        if (set.Keys.Count > 0)
        {
            float front = made.Min(o => o.WorldBounds.Min.Y), left = made.Min(o => o.WorldBounds.Min.X);

            // As many as go on a plate, and the rest on the next: in one strip, the keys of a large landscape
            // were half a metre long.
            var each = set.Keys.Select(k => k.ComputeBounds().Size).Aggregate(Vector3.Max) + new Vector3(4, 4, 0);
            int across = Math.Max(1, (int)((PlateWidth - 10) / each.X)), deep = Math.Max(1, (int)((PlateDepth - 10) / each.Y));
            var plates = set.Keys.Chunk(across * deep).ToList();
            for (int n = 0; n < plates.Count; n++)
            {
                var keys = Mesh.Combine(plates[n].Select((k, i) =>
                {
                    var box = k.ComputeBounds();
                    return MeshTransform.Transformed(k, Matrix4x4.CreateTranslation(i % across * each.X - box.Min.X, -(i / across) * each.Y - box.Max.Y, -box.Min.Z));
                }).ToList());
                made.Add(Made($"{name} keys{(plates.Count > 1 ? $" {n + 1}" : "")}", keys, separate ? TerrainWords.Of(TerrainMatter.Ground).Colour : plain, 1,
                    set.Columns * set.Rows + 1 + n, new Vector3(left + n * (PlateWidth + 10), front - 10, 0)));
            }
        }

        if (!tiled) AssembleNew(name, made);
        if (tiled) terrainNote = $". {set.Columns} x {set.Rows} tiles, each on a plate of its own: Export offers One file per plate";
        return made;
    }

    /// <summary>Said after what was imported: where the tiles went.</summary>
    private string terrainNote = "";

    /// <summary>
    /// The wait cursor while a survey is read: gigabytes take a while, and the window has no
    /// frame to say so in between the dialog closing and the ground arriving.
    /// </summary>
    private sealed class Hourglass : IDisposable
    {
        private readonly Cursor? before = Mouse.OverrideCursor;

        public Hourglass()
        {
            if (Application.Current is not null) Mouse.OverrideCursor = Cursors.Wait;
        }

        public void Dispose()
        {
            if (Application.Current is not null) Mouse.OverrideCursor = before;
        }
    }
}
