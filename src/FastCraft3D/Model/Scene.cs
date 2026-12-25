using System.Collections.ObjectModel;
using FastCraft3D.Geometry;

namespace FastCraft3D.Model;

public sealed class Scene
{
    /// <summary>Build plate edge length in millimetres, matching a common desktop printer bed.</summary>
    public const float PlateSize = 200f;

    /// <summary>How tall a part the printer takes, by default: a cube with the bed.</summary>
    public const float PrintHeight = 200f;

    public ObservableCollection<SceneObject> Objects { get; } = new();

    public Scene()
    {
        // An object's history is found by its id, so no two on the plate share one - the same
        // project's parts brought in twice would. The one arriving takes a new id. Undo puts back
        // the very object that left, never on the plate twice, so it keeps its own.
        Objects.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is null) return;
            foreach (SceneObject o in e.NewItems)
                if (Objects.Any(other => other != o && other.Id == o.Id)) o.Id = Guid.NewGuid();
        };
    }

    /// <summary>
    /// Raised when parts join or leave an assembly. Adding and removing objects is already
    /// announced by <see cref="Objects"/>; this is for the changes that leave the list as it was.
    /// </summary>
    public event Action? AssembliesChanged;

    public void NotifyAssembliesChanged() => AssembliesChanged?.Invoke();

    /// <summary>
    /// The assemblies with a part on the plate, in the order their first parts are listed and each
    /// before those that stand in it. Worked
    /// out from the parts each time, because that is where membership is kept - an assembly whose
    /// parts have all been deleted is simply not here, and is back when the delete is undone.
    /// </summary>
    public IReadOnlyList<Assembly> Assemblies =>
        Objects.SelectMany(o => o.Assembly?.Outward.Reverse() ?? []).Distinct().ToList();

    /// <summary>The parts of an assembly that are on the plate, those of the assemblies in it among them, in list order.</summary>
    public IReadOnlyList<SceneObject> MembersOf(Assembly assembly) =>
        Objects.Where(o => o.IsIn(assembly)).ToList();

    /// <summary>
    /// Selects every part of an assembly as one pick, and marks the assembly itself selected.
    /// Hidden and locked parts stay out of it, as they stay out of every selection.
    /// </summary>
    public void SelectAssembly(Assembly assembly)
    {
        var members = MembersOf(assembly);
        SceneObject.PickTogether(members);
        assembly.IsSelected = members.Any(o => o.IsSelected);
    }

    /// <summary>
    /// Picks an object in the viewport: with the rest of its assembly if it is in one, as one pick,
    /// or alone otherwise. Of several one in another, the outermost: the ones inside are picked by
    /// their headings in the list. A part on its own is picked by its row there, or with Alt held.
    /// </summary>
    public void SelectWithMates(SceneObject target)
    {
        if (target.Assembly?.Top is { } assembly) SelectAssembly(assembly);
        else target.IsSelected = true;
    }

    /// <summary>Lets go of an object and, if it is in an assembly, of the rest of it, which goes dark in the list.</summary>
    public void ReleaseWithMates(SceneObject target)
    {
        if (target.Assembly?.Top is { } assembly)
        {
            foreach (var o in MembersOf(assembly))
            {
                o.IsSelected = false;
                foreach (var a in o.Assembly!.Outward) a.IsSelected = false;
            }
        }
        else
        {
            target.IsSelected = false;
        }
    }

    /// <summary>Whether the selection is exactly one assembly's parts and nothing else.</summary>
    public bool IsOnlyItsAssembly(SceneObject target) =>
        target.Assembly?.Top is { } assembly
        && IsWhollySelected(assembly)
        && Selection.All(o => o.IsIn(assembly));

    /// <summary>Whether every part of it that can be selected is, which an assembly needs to stay selected.</summary>
    public bool IsWhollySelected(Assembly assembly)
    {
        var reachable = MembersOf(assembly).Where(o => o.CanBeSelected).ToList();
        return reachable.Count > 0 && reachable.All(o => o.IsSelected);
    }

    /// <summary>
    /// The selection as the picks that made it, oldest first: one object each, except an assembly
    /// picked by its name, which is all its parts at once.
    ///
    /// For Align, which moves an assembly as one block so its parts keep their places relative to
    /// each other, and for Subtract, which cuts with every part of an assembly picked last. Parts
    /// that shared a pick but have since left the assembly count one by one again.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<SceneObject>> SelectionInPicks =>
        Objects.Where(o => o.IsSelected)
            .GroupBy(o => o.Assembly is null ? (object)o : (o.PickedAt, o.Assembly.Top))
            .OrderBy(g => g.First().PickedAt)
            .Select(g => (IReadOnlyList<SceneObject>)g.ToList())
            .ToList();

    /// <summary>
    /// The last pick, and what was picked before it: the cutter and what it cuts. With the whole
    /// selection one pick - an assembly on its own - the last object is the last pick, as it is
    /// without assemblies.
    /// </summary>
    public (IReadOnlyList<SceneObject> Earlier, IReadOnlyList<SceneObject> Last) SplitLastPick()
    {
        var picks = SelectionInPicks;
        if (picks.Count >= 2) return (picks.Take(picks.Count - 1).SelectMany(p => p).ToList(), picks[^1]);

        var picked = SelectionInPickOrder;
        if (picked.Count == 0) return ([], []);
        return (picked.Take(picked.Count - 1).ToList(), [picked[^1]]);
    }

    /// <summary>An assembly name nothing else on the plate has.</summary>
    public string UniqueAssemblyName(string baseName, IEnumerable<string>? alsoTaken = null)
    {
        var taken = new HashSet<string>(Assemblies.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        if (alsoTaken is not null) taken.UnionWith(alsoTaken);
        if (!taken.Contains(baseName)) return baseName;

        return Numbered(baseName, taken);
    }

    public IReadOnlyList<SceneObject> Selection =>
        Objects.Where(o => o.IsSelected).ToList();

    /// <summary>Everything not hidden: what "everything" means to Export and Drawing.</summary>
    public IReadOnlyList<SceneObject> Shown =>
        Objects.Where(o => !o.IsHidden).ToList();

    /// <summary>Everything a tool may change when nothing is selected: neither hidden nor locked.</summary>
    public IReadOnlyList<SceneObject> Workable =>
        Objects.Where(o => o.CanBeSelected).ToList();

    /// <summary>
    /// The same objects in the order they were picked, oldest first.
    ///
    /// Only the tools where the order carries meaning use this - a boolean, where the first is
    /// the one kept and the rest are applied to it. Everything else wants the list order, which
    /// is stable and matches what is on screen.
    /// </summary>
    public IReadOnlyList<SceneObject> SelectionInPickOrder =>
        Objects.Where(o => o.IsSelected).OrderBy(o => o.PickedAt).ToList();

    public Bounds ComputeBounds()
    {
        var bounds = Bounds.Empty;
        foreach (var o in Objects)
            bounds = bounds.Union(o.WorldBounds);
        return bounds;
    }

    /// <summary>
    /// The bounds of what is actually on screen - a boolean's consumed history stays in Objects,
    /// hidden but not gone, so a stale gear rack from three operations ago does not drag Zoom to
    /// fit out to a size nothing visible occupies.
    /// </summary>
    public Bounds ComputeShownBounds()
    {
        var bounds = Bounds.Empty;
        foreach (var o in Shown)
            bounds = bounds.Union(o.WorldBounds);
        return bounds;
    }

    public void SelectOnly(SceneObject? target)
    {
        foreach (var o in Objects)
            o.IsSelected = ReferenceEquals(o, target);
    }

    public void ClearSelection()
    {
        foreach (var o in Objects)
            o.IsSelected = false;
    }

    /// <summary>
    /// Gives a new object a name that collides with nothing already in the scene.
    ///
    /// <paramref name="alsoTaken"/> is for an operation that makes several objects at once. This
    /// only knows what is on the plate, and Repeat asks for every name before any of the copies
    /// joins it - so a twelve-tread spiral stair came out as twelve treads all called "Tread 2".
    /// </summary>
    public string UniqueName(string baseName, IEnumerable<string>? alsoTaken = null)
    {
        var taken = new HashSet<string>(Objects.Select(o => o.Name), StringComparer.OrdinalIgnoreCase);
        if (alsoTaken is not null) taken.UnionWith(alsoTaken);

        if (!taken.Contains(baseName)) return baseName;

        return Numbered(baseName, taken);
    }

    /// <summary>
    /// The first free name counting on from <paramref name="baseName"/>. A copy of "Cube 2" is
    /// "Cube 3", not "Cube 2 2": a model duplicating a battlement forty times ended with
    /// "Cube 2 2 2 2 2 2 ...". The number is only taken for a counter when the name it counts is in
    /// use too - "Cube", or another "Cube 5" - so "Gear 20", a gear's own name, still gets "Gear 20 2".
    /// </summary>
    private static string Numbered(string baseName, HashSet<string> taken)
    {
        string stem = baseName;
        int first = 2;
        var counted = System.Text.RegularExpressions.Regex.Match(baseName, @"^(.*\S) (\d+)$");
        if (counted.Success && int.TryParse(counted.Groups[2].Value, out int n))
        {
            string named = counted.Groups[1].Value;
            bool counting = taken.Contains(named) || taken.Any(other =>
                !other.Equals(baseName, StringComparison.OrdinalIgnoreCase)
                && other.StartsWith(named + " ", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(other[(named.Length + 1)..], out _));
            if (counting)
            {
                stem = named;
                first = n + 1;
            }
        }

        for (int i = first; ; i++)
        {
            string candidate = $"{stem} {i}";
            if (!taken.Contains(candidate)) return candidate;
        }
    }
}
