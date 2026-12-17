using System.IO;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using Microsoft.Win32;

namespace FastCraft3D.ViewModels;

/// <summary>Ground from a LiDAR survey: a .las file imported as a solid to print. See <see cref="Terrain"/>.</summary>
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
        if (dialog.ShowDialog() == true) ImportFiles(dialog.FileNames);
    }

    /// <summary>
    /// A survey made solid: asks for its size and which points to take, then builds it. Nothing
    /// when it is cancelled, or when no point is of the kind asked for - that said why.
    /// </summary>
    private List<SceneObject> ImportTerrain(string path, Func<string, string> naming)
    {
        LasSurvey survey;
        using (new Hourglass()) survey = LasFile.Survey(path);

        var dialog = new TerrainImportDialog(survey, lastTerrain) { Owner = Application.Current?.MainWindow };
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

        return [new SceneObject(naming(Path.GetFileNameWithoutExtension(path)), Terrain.Build(grid, options))
        {
            Colour = NextAutomaticColour()
        }.Centred()];
    }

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
