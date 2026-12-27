using System.Numerics;

namespace FastCraft3D.Model.Commands;

public interface IUndoableCommand
{
    string Label { get; }
    void Apply(Scene scene);
    void Revert(Scene scene);

    /// <summary>
    /// Roughly how much memory this step is holding on to, for the history's budget.
    ///
    /// Nought for the ones that only remember numbers - a move, a colour. The ones that hold
    /// geometry say so: a mould of a three hundred thousand triangle scan comes out as two parts
    /// of about twenty-six megabytes, measured, and nothing was ever letting them go.
    ///
    /// Deliberately rough, and deliberately over rather than under: a mesh held by both the scene
    /// and a step is counted twice, which errs towards keeping less history rather than more.
    /// </summary>
    long Bytes => 0;
}

/// <summary>What a set of objects costs to keep, near enough for a budget.</summary>
internal static class Weight
{
    public static long Of(IEnumerable<SceneObject> objects) => objects.Sum(o =>
        (long)o.Mesh.Positions.Count * 12 + (long)o.Mesh.Indices.Count * 4);
}

/// <summary>
/// Undo/redo for every mutation in the app.
///
/// Wired in from the start rather than retrofitted: once operations mutate state directly it
/// becomes very hard to reconstruct the inverse, especially for booleans that replace meshes
/// wholesale.
/// </summary>
public sealed class UndoStack
{
    /// <summary>
    /// How much geometry the history may hold before the oldest steps are let go.
    ///
    /// A budget rather than a count, because the steps are not the same size: a move remembers
    /// nothing but numbers and a mould remembers fifty megabytes. This is thousands of ordinary
    /// edits or about twenty moulds, and it works out which without being told. What it replaces
    /// is no limit at all, which on a long session of heavy work only ever went one way.
    /// </summary>
    public const long Budget = 1L << 30;

    private readonly List<IUndoableCommand> done = new();

    /// <summary>
    /// Each with what was selected when it was undone, for Redo to bring back too. A command selects what
    /// it adds, while the tool that ran it may have gone on to select something else - the parts in a
    /// sprue's frame and not the frame alone - and an export of the selection after a redo was another file.
    /// </summary>
    private readonly Stack<Undone> undone = new();

    private sealed record Undone(IUndoableCommand Step, IReadOnlyList<SceneObject> Picked, IReadOnlyList<Assembly> Assemblies);

    private readonly Scene scene;
    private long held;

    public UndoStack(Scene scene) => this.scene = scene;

    public event Action? Changed;

    /// <summary>
    /// Raised when a step has been let go to stay inside the budget - which is the moment undo
    /// stops being able to get you all the way back, and so the moment to say so.
    /// </summary>
    public event Action? Trimmed;

    /// <summary>
    /// Raised just before a new step is applied - not on Undo or Redo, which only ever revisit a
    /// step already announced once. Recording wants this as the moment for a "before" shot of
    /// whatever a tool's panel was showing right before its Apply button committed it.
    /// </summary>
    public event Action? Executing;

    /// <summary>Raised just after a new step is applied and pushed, with the step itself.</summary>
    public event Action<IUndoableCommand>? Executed;

    /// <summary>
    /// Raised after anything that moves the plate along the history - a new step, an undo, a redo -
    /// with what to call it. The session kept in a project's .3dfp takes the plate down at each.
    /// </summary>
    public event Action<string>? Stepped;

    public bool CanUndo => done.Count > 0;
    public bool CanRedo => undone.Count > 0;
    public string? NextUndoLabel => done.Count > 0 ? done[^1].Label : null;
    public string? NextRedoLabel => undone.Count > 0 ? undone.Peek().Step.Label : null;

    /// <summary>
    /// How much geometry the next undo or redo will put back or take away - a guide to how long it
    /// will take, which nought, a move or a colour, does not.
    /// </summary>
    public long NextUndoBytes => done.Count > 0 ? done[^1].Bytes : 0;

    public long NextRedoBytes => undone.Count > 0 ? undone.Peek().Step.Bytes : 0;

    /// <summary>How much the history is holding, for anything that wants to show it.</summary>
    public long Held => held;

    /// <summary>
    /// Every step currently applied, oldest first - what got the scene from empty to where it is
    /// now. Exposed read-only so a session export can walk it without being able to disturb it.
    /// </summary>
    public IReadOnlyList<IUndoableCommand> History => done;

    public void Execute(IUndoableCommand command)
    {
        Executing?.Invoke();
        command.Apply(scene);

        done.Add(command);
        held += command.Bytes;

        foreach (var dropped in undone) held -= dropped.Step.Bytes;
        undone.Clear();

        Fit();
        Changed?.Invoke();
        Executed?.Invoke(command);
        Stepped?.Invoke(command.Label);
    }

    public void Undo()
    {
        if (done.Count == 0) return;

        var command = done[^1];
        done.RemoveAt(done.Count - 1);

        var was = new Undone(command, scene.SelectionInPickOrder, [.. scene.Assemblies.Where(a => a.IsSelected)]);
        command.Revert(scene);
        undone.Push(was);
        Changed?.Invoke();
        Stepped?.Invoke("Undo " + command.Label);
    }

    public void Redo()
    {
        if (undone.Count == 0) return;

        var (command, picked, assemblies) = undone.Pop();
        command.Apply(scene);
        done.Add(command);

        scene.ClearSelection();
        foreach (var o in picked)
            if (scene.Objects.Contains(o)) o.IsSelected = true;
        foreach (var a in scene.Assemblies) a.IsSelected = assemblies.Contains(a);
        Changed?.Invoke();
        Stepped?.Invoke("Redo " + command.Label);
    }

    /// <summary>
    /// Makes these steps one, so a single undo takes them all back - an answer of the chat's, which may
    /// have been twenty. Only when they are the last there are, one on another: a step of somebody
    /// else's among them cannot be stepped over, and taking it back with them would lose their work.
    /// </summary>
    /// <returns>Whether those still in the history are now one step.</returns>
    public bool Join(IReadOnlySet<IUndoableCommand> steps, string label)
    {
        int from = done.Count;
        while (from > 0 && steps.Contains(done[from - 1])) from--;
        if (done.Take(from).Any(steps.Contains)) return false;

        var own = done.GetRange(from, done.Count - from);
        if (own.Count < 2) return true;
        done.RemoveRange(from, own.Count);
        done.Add(new CompoundCommand(label, own));
        Changed?.Invoke();
        return true;
    }

    /// <summary>Where the history stands, to come back to with <see cref="BackTo"/>.</summary>
    public sealed class Place
    {
        internal int Done { get; init; }
        internal IUndoableCommand? Last { get; init; }
        internal IReadOnlyList<object> Undone { get; init; } = [];
    }

    public Place Here() => new() { Done = done.Count, Last = done.LastOrDefault(), Undone = [.. undone] };

    /// <summary>
    /// Once what was done since has been undone: forgets it, and puts back what there was to redo before.
    /// A batch that failed left its first step to be redone, in place of the person's own.
    /// </summary>
    public void BackTo(Place place)
    {
        if (done.Count != place.Done || !ReferenceEquals(done.LastOrDefault(), place.Last)) return;

        foreach (var step in undone) held -= step.Step.Bytes;
        undone.Clear();
        foreach (var step in place.Undone.Cast<Undone>().Reverse())
        {
            undone.Push(step);
            held += step.Step.Bytes;
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        done.Clear();
        undone.Clear();
        held = 0;
        Changed?.Invoke();
    }

    /// <summary>
    /// Lets the oldest steps go until the history is back inside its budget.
    ///
    /// Never the last one. Whatever was just done has to be undoable however big it is - being
    /// unable to take back the operation you are looking at is worse than any amount of memory.
    /// </summary>
    private void Fit()
    {
        bool lost = false;

        while (done.Count > 1 && held > Budget)
        {
            held -= done[0].Bytes;
            done.RemoveAt(0);
            lost = true;
        }

        if (lost) Trimmed?.Invoke();
    }
}

public sealed class AddObjectsCommand(string label, IReadOnlyList<SceneObject> objects) : IUndoableCommand
{
    public string Label { get; } = label;

    public long Bytes => Weight.Of(objects);

    public void Apply(Scene scene)
    {
        scene.ClearSelection();
        foreach (var o in objects)
        {
            scene.Objects.Add(o);
            o.IsSelected = true;
        }
    }

    public void Revert(Scene scene)
    {
        foreach (var o in objects)
            scene.Objects.Remove(o);
    }
}

public sealed class DeleteObjectsCommand(IReadOnlyList<SceneObject> objects) : IUndoableCommand
{
    private readonly List<(SceneObject Object, int Index)> removed = new();

    public string Label => objects.Count == 1 ? "Delete object" : $"Delete {objects.Count} objects";

    public long Bytes => Weight.Of(objects);

    public void Apply(Scene scene)
    {
        // Every index is resolved against the untouched list first. Looking them up while
        // removing would read positions from an already-shifted list, and undo would then
        // reinsert the objects in the wrong order.
        removed.Clear();
        foreach (var o in objects)
        {
            int index = scene.Objects.IndexOf(o);
            if (index >= 0) removed.Add((o, index));
        }

        foreach (var (o, _) in removed.OrderByDescending(r => r.Index))
            scene.Objects.Remove(o);
    }

    public void Revert(Scene scene)
    {
        // Ascending, so each insertion lands at a position the earlier ones have already made room for.
        foreach (var (o, index) in removed.OrderBy(r => r.Index))
            scene.Objects.Insert(Math.Min(index, scene.Objects.Count), o);
    }
}

/// <summary>
/// Swaps one set of objects for another. Booleans and cuts consume their inputs and produce
/// new geometry, so expressing them as a replacement makes undo a single reversible step.
///
/// What it makes takes the place of what it consumed in their assembly, so a part does not drop
/// out of one for having a hole cut in it - see <see cref="AssemblyTools.Carry"/>. A caller that
/// knows which made part replaces which says so in <paramref name="successors"/>; one bringing in
/// parts that already know their assemblies, a restored version, turns it off.
/// </summary>
public sealed class ReplaceObjectsCommand(
    string label,
    IReadOnlyList<SceneObject> removed,
    IReadOnlyList<SceneObject> added,
    IReadOnlyList<(SceneObject From, SceneObject To)>? successors = null,
    bool carryAssemblies = true,
    bool carryFilament = true) : IUndoableCommand
{
    private readonly List<int> removedIndices = new();

    /// <summary>Once, before anything is shown: what a part is printed in is its own from the start, and undo has nothing of it to put back.</summary>
    private readonly bool filamentCarried = carryFilament && carryAssemblies && CarryFilament(removed, added, successors);

    public string Label { get; } = label;

    public long Bytes => Weight.Of(removed) + Weight.Of(added);

    public void Apply(Scene scene)
    {
        // As in DeleteObjectsCommand: resolve all positions against the untouched list, then
        // remove from the back, so undo can restore the original ordering.
        removedIndices.Clear();
        var located = new List<(SceneObject Object, int Index)>();
        foreach (var o in removed)
        {
            int index = scene.Objects.IndexOf(o);
            if (index >= 0) located.Add((o, index));
        }

        foreach (var (o, _) in located.OrderByDescending(r => r.Index))
            scene.Objects.Remove(o);

        removedIndices.AddRange(located.Select(r => r.Index));

        // Before they join the plate, so the list is built with them already in place. A plate
        // brought back whole from a file - not carried - has its own assemblies and its own ids.
        if (carryAssemblies)
        {
            PassIdentity(removed, added, successors);
            AssemblyTools.Carry(removed, added, successors);
        }

        scene.ClearSelection();
        foreach (var o in added)
        {
            scene.Objects.Add(o);
            o.IsSelected = true;
        }
    }

    /// <summary>
    /// What is made of a part is printed in the same filament, on the same plate.
    ///
    /// Here rather than in each tool. Color was copied by every one of them and the filament by a
    /// third: Simplify, Repair, Hollow, Merge and a dozen more put a part back on the first spool, and
    /// nothing on the screen said so. A part a tool has given a filament or a plate keeps it.
    /// </summary>
    private static bool CarryFilament(IReadOnlyList<SceneObject> removed, IReadOnlyList<SceneObject> added,
        IReadOnlyList<(SceneObject From, SceneObject To)>? successors)
    {
        var fresh = added.Where(o => !removed.Contains(o)).ToList();
        if (removed.Count == 0 || fresh.Count == 0) return false;

        // Where the parts it is made of differ, one part takes the first's, as it takes its color.
        T Shared<T>(Func<SceneObject, T> of, T otherwise) where T : struct =>
            fresh.Count == 1 || removed.All(r => of(r).Equals(of(removed[0]))) ? of(removed[0]) : otherwise;
        int filament = Shared(o => o.Filament, 1), plate = Shared(o => o.Plate, 1);
        bool placed = fresh.Any(o => o.Plate > 1);

        foreach (var o in fresh)
        {
            var named = removed.Where(r => r.Name == o.Name).Take(2).ToList();
            var from = successors?.Where(s => s.To == o).Select(s => s.From).FirstOrDefault() ?? (named.Count == 1 ? named[0] : null);
            if (o.Filament == 1) o.Filament = from?.Filament ?? filament;
            if (!placed) o.Plate = from?.Plate ?? plate;
        }
        return true;
    }

    /// <summary>
    /// A part made in place of one other is that part, changed, and takes its id, so its history
    /// runs on through the change: the pairs given, or else a made part with the name of exactly
    /// one consumed part, as assemblies are carried. A part with two successors - a split's
    /// halves - passes it to neither, since no two on the plate share one.
    /// </summary>
    private static void PassIdentity(IReadOnlyList<SceneObject> removed, IReadOnlyList<SceneObject> added,
        IReadOnlyList<(SceneObject From, SceneObject To)>? successors)
    {
        var kept = new HashSet<SceneObject>(removed);
        IEnumerable<(SceneObject From, SceneObject To)> pairs = successors ?? added
            .Select(o => (Named: removed.Where(r => r.Name == o.Name).Take(2).ToList(), To: o))
            .Where(p => p.Named.Count == 1)
            .Select(p => (p.Named[0], p.To));

        foreach (var group in pairs.Where(p => !kept.Contains(p.To)).GroupBy(p => p.From))
            if (group.Count() == 1) group.Single().To.Id = group.Key.Id;
    }

    public void Revert(Scene scene)
    {
        foreach (var o in added)
            scene.Objects.Remove(o);

        var pairs = removed.Zip(removedIndices, (o, i) => (Object: o, Index: i)).OrderBy(p => p.Index);
        scene.ClearSelection();
        foreach (var (o, index) in pairs)
        {
            scene.Objects.Insert(Math.Min(index, scene.Objects.Count), o);
            o.IsSelected = true;
        }
    }
}

/// <summary>
/// Several commands that have to undo as one.
///
/// Written for the circular repeat, which both moves the originals onto the circle and adds the
/// copies: two commands, but one thing happened, and one Ctrl+Z has to take all of it back. Undone
/// in reverse, because the later steps were built on the state the earlier ones left.
/// </summary>
public sealed class CompoundCommand(string label, IReadOnlyList<IUndoableCommand> steps) : IUndoableCommand
{
    public string Label { get; } = label;

    public long Bytes => steps.Sum(step => step.Bytes);

    public void Apply(Scene scene)
    {
        foreach (var step in steps) step.Apply(scene);
    }

    public void Revert(Scene scene)
    {
        for (int i = steps.Count - 1; i >= 0; i--) steps[i].Revert(scene);
    }
}

public readonly record struct TransformState(Vector3 Position, Vector3 Rotation, Vector3 Scale)
{
    public static TransformState Capture(SceneObject o) => new(o.Position, o.Rotation, o.Scale);

    public void ApplyTo(SceneObject o)
    {
        o.Position = Position;
        o.Rotation = Rotation;
        o.Scale = Scale;
    }
}

/// <summary>
/// A position / rotation / size change. Callers capture the "before" state when an edit starts
/// and push a single command when it ends, so one drag or one typed value is one undo step
/// rather than a hundred.
/// </summary>
public sealed class TransformCommand(
    string label,
    IReadOnlyList<SceneObject> objects,
    IReadOnlyList<TransformState> before,
    IReadOnlyList<TransformState> after) : IUndoableCommand
{
    public string Label { get; } = label;

    public void Apply(Scene scene)
    {
        for (int i = 0; i < objects.Count; i++)
            after[i].ApplyTo(objects[i]);
    }

    public void Revert(Scene scene)
    {
        for (int i = 0; i < objects.Count; i++)
            before[i].ApplyTo(objects[i]);
    }

    /// <summary>Null when nothing actually moved, so no-op edits do not clutter the undo stack.</summary>
    public static TransformCommand? CreateIfChanged(
        string label, IReadOnlyList<SceneObject> objects, IReadOnlyList<TransformState> before)
    {
        var after = objects.Select(TransformState.Capture).ToList();
        bool changed = before.Where((state, i) => !state.Equals(after[i])).Any();
        return changed ? new TransformCommand(label, objects, before, after) : null;
    }
}

/// <summary>
/// Moving an object's pivot.
///
/// The geometry slides one way and the position the other, so the object does not move on the
/// plate - only what it is measured and turned about changes. Undone by sliding it back, which
/// is exact: the shift is expressed in whatever the local coordinates are at the time, and
/// reverting restores them before it is used.
/// </summary>
public sealed class PivotCommand(
    string label, SceneObject target, Vector3 shift, bool own, bool wasOwn) : IUndoableCommand
{
    public string Label { get; } = label;

    public void Apply(Scene scene)
    {
        target.CentredOn(shift);
        target.PivotIsOwn = own;
    }

    public void Revert(Scene scene)
    {
        target.CentredOn(-shift);
        target.PivotIsOwn = wasOwn;
    }
}

/// <summary>A new name for a part. A step like any other: without it, Undo after a rename took the part away.</summary>
public sealed class RenameCommand(SceneObject target, string after) : IUndoableCommand
{
    private readonly string before = target.Name;

    public string Label => "Rename";

    public void Apply(Scene scene) => target.Name = after;

    public void Revert(Scene scene) => target.Name = before;
}

/// <summary>
/// Which filament prints a selection. Its own step for the same reasons painting is: it is not
/// part of the transform, and setting it on a dozen parts is one thing the user did.
/// </summary>
public sealed class FilamentCommand(
    string label,
    IReadOnlyList<SceneObject> objects,
    IReadOnlyList<int> before,
    int after) : IUndoableCommand
{
    public string Label { get; } = label;

    public void Apply(Scene scene)
    {
        foreach (var o in objects) o.Filament = after;
    }

    public void Revert(Scene scene)
    {
        for (int i = 0; i < objects.Count; i++)
            objects[i].Filament = before[i];
    }

    /// <summary>Null when every object is already on that filament.</summary>
    public static FilamentCommand? CreateIfChanged(
        string label, IReadOnlyList<SceneObject> objects, int filament)
    {
        if (objects.Count == 0) return null;

        var before = objects.Select(o => o.Filament).ToList();
        return before.All(f => f == filament) ? null : new FilamentCommand(label, objects, before, filament);
    }
}

/// <summary>Which plate prints a selection: one step for the lot, as <see cref="FilamentCommand"/> is.</summary>
public sealed class PlateCommand(
    string label,
    IReadOnlyList<SceneObject> objects,
    IReadOnlyList<int> before,
    int after) : IUndoableCommand
{
    public string Label { get; } = label;

    public void Apply(Scene scene)
    {
        foreach (var o in objects) o.Plate = after;
    }

    public void Revert(Scene scene)
    {
        for (int i = 0; i < objects.Count; i++)
            objects[i].Plate = before[i];
    }

    /// <summary>Null when every object is already on that plate.</summary>
    public static PlateCommand? CreateIfChanged(string label, IReadOnlyList<SceneObject> objects, int plate)
    {
        if (objects.Count == 0) return null;

        var before = objects.Select(o => o.Plate).ToList();
        return before.All(p => p == plate) ? null : new PlateCommand(label, objects, before, plate);
    }
}

/// <summary>
/// Painting a selection. Separate from <see cref="TransformCommand"/> because colour is not part
/// of the transform, and because repainting the whole selection has to undo as one step rather
/// than one step per object.
/// </summary>
public sealed class ColourCommand(
    string label,
    IReadOnlyList<SceneObject> objects,
    IReadOnlyList<Vector3> before,
    Vector3 after) : IUndoableCommand
{
    public string Label { get; } = label;

    public void Apply(Scene scene)
    {
        foreach (var o in objects) o.Colour = after;
    }

    public void Revert(Scene scene)
    {
        for (int i = 0; i < objects.Count; i++)
            objects[i].Colour = before[i];
    }

    /// <summary>Null when every object already has that colour, so re-picking it is not an undo step.</summary>
    public static ColourCommand? CreateIfChanged(
        string label, IReadOnlyList<SceneObject> objects, Vector3 colour)
    {
        if (objects.Count == 0) return null;

        var before = objects.Select(o => o.Colour).ToList();
        return before.All(c => c == colour) ? null : new ColourCommand(label, objects, before, colour);
    }
}

/// <summary>
/// The same object given another mesh of the same shape, such as a face laid again.
///
/// The object itself stays, rather than being swapped for a copy as the booleans do: nothing about
/// it but its triangles has changed, so its place in the list, its assembly, its marks and its
/// pivot all carry on. The Mesh setter clears the marks and the pivot because new geometry usually
/// means a new shape; here it does not, so they are put straight back, and the recipe is bound
/// to the new mesh so Edit settings still works.
/// </summary>
public sealed class ReshapeCommand(string label, SceneObject target, Geometry.Mesh before, Geometry.Mesh after) : IUndoableCommand
{
    public string Label { get; } = label;

    public long Bytes => (long)(before.Positions.Count + after.Positions.Count) * 12
                       + (long)(before.Indices.Count + after.Indices.Count) * 4;

    public void Apply(Scene scene) => Swap(after);

    public void Revert(Scene scene) => Swap(before);

    private void Swap(Geometry.Mesh mesh)
    {
        var anchors = target.Anchors.ToList();
        bool ownPivot = target.PivotIsOwn;
        var recipe = target.Recipe;

        target.Mesh = mesh;
        target.Anchors = anchors;
        target.PivotIsOwn = ownPivot;
        if (recipe is not null) target.Recipe = recipe;
    }
}
