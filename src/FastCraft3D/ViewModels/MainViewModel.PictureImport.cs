using System.IO;
using System.Windows;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>A picture brought in by Import or dropped on the window: made a solid here, or handed to the tool it is wanted for.</summary>
public sealed partial class MainViewModel
{
    private PictureImportOptions lastPictureImport = PictureImportOptions.Default;

    /// <summary>
    /// A file dropped while Sketch or Emboss is open goes to it: a picture under the sketch or to be stamped, a
    /// drawing into the sketch or to be stamped. False when there is no such tool open, or the file is nothing to it.
    /// </summary>
    internal bool TakeInOpenTool(IReadOnlyList<string> files)
    {
        if (files.Count != 1 || IsBusy) return false;
        string file = files[0];
        bool picture = PictureReader.Reads(file), drawing = Path.GetExtension(file).Equals(".svg", StringComparison.OrdinalIgnoreCase);
        if (!picture && !drawing) return false;

        if (isSketchMode)
        {
            if (picture) LoadSketchPicture(file);
            else LoadSketchDrawing(file);
            return true;
        }
        if (!isEmbossMode) return false;
        LoadDrawing(file);
        return true;
    }

    /// <param name="next">What is to be done once the import is over, when the picture is wanted for something else.</param>
    private List<SceneObject> ImportPicture(string path, Func<string, string> naming, out Action? next)
    {
        next = null;
        PictureReader.Shown picture;
        using (new Hourglass()) picture = PictureReader.Show(path);

        var dialog = new PictureImportDialog(picture, lastPictureImport) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true) return [];

        switch (dialog.Use)
        {
            case PictureUse.Sketch:
                next = () => { BeginSketch(sketchTool); LoadSketchPicture(path); };
                return [];
            case PictureUse.Lithophane:
                next = () => _ = InsertLithophane([path]);
                return [];
            case PictureUse.House:
                next = () => InsertHousePlan(path);
                return [];
        }

        if (dialog.Result is not { } options) return [];
        lastPictureImport = options;
        using (new Hourglass())
            return SolidsOf(path, dialog.Shapes, options, naming) ?? throw new InvalidOperationException("The picture would not join its base. Try another width, or a thicker line.");
    }

    internal List<SceneObject>? SolidsOf(string path, IReadOnlyList<Geometry.Engraving.TextShape> shapes, PictureImportOptions options, Func<string, string> naming)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (PictureImport.Build(shapes, options) is not { } solids) return null;

        // One color for all of it: apart, they are still one picture until somebody says otherwise. A base of its own
        // is there to be told from what stands on it.
        var colour = NextAutomaticColour();
        return solids.Select(s => new SceneObject(naming(s.IsBase ? $"{name} base" : name), s.Mesh) { Colour = s.IsBase ? NextAutomaticColour() : colour }.Centred()).ToList();
    }
}
