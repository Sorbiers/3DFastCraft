using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>Shape... on the Insert tab: a panel of ready-made shapes, and putting one on the plate.</summary>
public sealed partial class MainViewModel
{
    private ICommand? openShapes;

    public ICommand OpenShapesCommand => openShapes ??= Track(RelayCommand.Simple(OpenShapes));

    private void OpenShapes()
    {
        if (openPanel is ShapesPanel) return;
        // The Library lists things in the same place and holds nothing either, so one makes way for the other.
        if (openPanel is { HoldsScene: false } other) other.Close();

        var panel = new ShapesPanel(Collection);
        panel.Closed += (_, _) => { if (openPanel == panel) ShowPanel(null); };
        panel.LibraryWanted += () =>
        {
            panel.Close();
            OpenLibraryCommand.Execute(null);
        };
        panel.Chosen += shape =>
        {
            // Put away, so that the numbers of what was inserted are there to change. Through the command, so the
            // repeat key puts down another.
            panel.Close();
            InsertCommand.Execute(shape);
        };
        panel.KeptChosen += file =>
        {
            panel.Close();
            InsertKept(file);
        };
        panel.RemoveWanted += file =>
        {
            string name = ShapeCollection.NameOf(file);
            try
            {
                Collection.Remove(file);
                Status = $"{name} is out of your collection and in the Recycle Bin";
            }
            catch (Exception ex)
            {
                Status = $"{name} could not be removed: {ex.Message}";
            }
            panel.ListKept();
        };
        ShowPanel(panel);
    }

    // --- The collection ----------------------------------------------------------------------------

    private ICommand? addToCollection;

    /// <summary>Where the shapes somebody puts by are kept. A test has one of its own.</summary>
    internal ShapeCollection Collection { get; init; } = ShapeCollection.Shared;

    /// <summary>Puts the selection by as one shape, for any project.</summary>
    public ICommand AddToCollectionCommand => addToCollection ??= RelayCommand.Simple(AddToCollection, () => Scene.Selection.Count > 0);

    private void AddToCollection()
    {
        var parts = Scene.Selection.ToList();
        if (parts.Count == 0) return;

        string name = parts[0].Name;
        if (parts.Count > 1) name = SelectedAssembly?.Name ?? $"{name} + {parts.Count - 1}";
        try
        {
            string kept = Collection.Add(name, parts);
            Status = $"{kept} is in your collection: Insert, Shape...";
        }
        catch (Exception ex)
        {
            Status = $"{name} could not be added to your collection: {ex.Message}";
        }
    }

    private void InsertKept(string file)
    {
        string title = ShapeCollection.NameOf(file);
        List<SceneObject> kept;
        try
        {
            kept = ShapeCollection.Read(file);
        }
        catch (Exception ex)
        {
            Status = $"{title} could not be opened: {ex.Message}";
            return;
        }
        if (kept.Count == 0)
        {
            Status = $"There is nothing in {title}";
            return;
        }

        // Clear of what is on the plate, all of it moved by as much, and standing on the plate however high it was.
        var reach = BedPlacement.Reach(kept);
        var taken = Scene.Objects.Where(x => !x.IsHidden).Select(x => x.WorldBounds).ToList();
        var clear = BedPlacement.Clear(new Vector2(reach.Size.X, reach.Size.Y), taken, PlateWidth, PlateDepth);
        var shift = new Vector3(clear.X - reach.Center.X, clear.Y - reach.Center.Y, -reach.Min.Z);

        var name = Namer();
        var made = new Dictionary<Assembly, Assembly>();
        var parts = kept.Select(source =>
        {
            var o = source.Clone();
            o.Name = name(source.Name);
            if (source.Assembly is { } held)
            {
                o.Assembly = TwinOf(held, held.Top, made);
                o.HomePosition = source.HomePosition + shift;
                o.HomeRotation = source.HomeRotation;
            }
            o.Position += shift;
            // The plate it was on is of the project it came from.
            o.Plate = 1;
            o.IsLocked = false;
            return o;
        }).ToList();

        Undo.Execute(Added($"Insert {title}", parts));
        foreach (var assembly in made.Values.Where(a => a.Parent is null)) assembly.IsSelected = true;
        RefreshSelection();
        Status = $"Inserted {title}";
    }

    private void InsertReady(ReadyShape shape)
    {
        string name = ReadyShapes.Name(shape);
        Mesh mesh;
        try
        {
            mesh = ReadyShapes.Create(shape);
        }
        catch (InvalidOperationException)
        {
            Status = $"The {name.ToLowerInvariant()} could not be made on this PC";
            return;
        }

        var o = new SceneObject(Scene.UniqueName(name), mesh) { Colour = NextAutomaticColour() }.Centred();
        var box = o.WorldBounds;
        var taken = Scene.Objects.Where(x => !x.IsHidden).Select(x => x.WorldBounds).ToList();
        var clear = BedPlacement.Clear(new Vector2(box.Size.X, box.Size.Y), taken, PlateWidth, PlateDepth);
        o.Position += new Vector3(clear.X - box.Center.X, clear.Y - box.Center.Y, -box.Min.Z);

        Undo.Execute(Added($"Insert {name}", [o]));
        RefreshSelection();
        Status = $"Inserted {name}";
    }
}
