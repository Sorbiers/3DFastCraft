using System.Collections.ObjectModel;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Assemblies: parts kept together under a heading in the objects list. See <see cref="Assembly"/>.
/// </summary>
public sealed partial class MainViewModel
{
    private ICommand? assemble, reassemble, updateAssembly, ungroupAssembly, leaveAssembly, putInto;
    private ICommand? setAssemblyColour, pickAssemblyColour, foldAssembly, foldAll, hideAssembly, lockAssembly;

    /// <summary>
    /// What the objects list shows: loose objects, and each assembly as a heading with its parts
    /// under it, all in the order the parts are on the plate. Built here rather than bound to the
    /// scene's objects because a heading is not an object, and a folded one hides its parts.
    /// </summary>
    public ObservableCollection<object> ListRows { get; } = new();

    /// <summary>Around a rebuild of <see cref="ListRows"/>, so the list does not hear a row going as a click.</summary>
    public event Action? RowsRebuilding;

    public event Action? RowsRebuilt;

    /// <summary>
    /// From one object up. An assembly of one is still a name in the list and a place to go back
    /// to, and the start of one that more parts will join: with an assembly picked by its name and
    /// more selected beside it, the rest are added to it.
    /// </summary>
    public ICommand AssembleCommand => assemble ??= RelayCommand.Simple(Assemble, () => Scene.Selection.Count > 0);

    public ICommand ReassembleCommand => reassemble ??= RelayCommand.Simple(Reassemble, () => SelectedAssembly is not null);

    public ICommand UpdateAssemblyCommand => updateAssembly ??= RelayCommand.Simple(UpdateAssembly, () => SelectedAssembly is not null);

    /// <summary>The selected parts out of their assemblies, standing where they are. An assembly left with nothing is gone from the list.</summary>
    public ICommand LeaveAssemblyCommand => leaveAssembly ??= RelayCommand.Simple(LeaveAssembly, () => Scene.Selection.Any(o => o.Assembly is not null));

    /// <summary>The selection into an assembly that is there already, given as the parameter: from the menu on the list.</summary>
    public ICommand PutIntoAssemblyCommand => putInto ??= new RelayCommand(p => { if (p is Assembly a && AssembliesToPutInto.Contains(a)) PutInto(a); });

    /// <summary>Those the selection can go into: not one it is all in already, nor one that would then stand in itself.</summary>
    public IReadOnlyList<Assembly> AssembliesToPutInto
    {
        get
        {
            var selection = Scene.Selection;
            var (whole, loose) = AssemblyTools.Units(Scene, selection);
            return Scene.Assemblies.Where(a => !whole.Any(a.IsWithin)
                && (whole.Any(w => w.Parent != a) || loose.Any(o => o.Assembly != a))).ToList();
        }
    }

    public ICommand UngroupAssemblyCommand => ungroupAssembly ??= RelayCommand.Simple(UngroupAssemblies, () => Scene.Assemblies.Any(a => a.IsSelected));

    /// <summary>A swatch's colour, or nothing for none.</summary>
    public ICommand SetAssemblyColourCommand => setAssemblyColour ??= new RelayCommand(SetAssemblyColour, _ => SelectedAssembly is not null);

    public ICommand PickAssemblyColourCommand => pickAssemblyColour ??= RelayCommand.Simple(PickAssemblyColour, () => SelectedAssembly is not null);

    /// <summary>The arrow on a heading. Takes the assembly, since it works on any heading, selected or not.</summary>
    public ICommand FoldAssemblyCommand => foldAssembly ??= new RelayCommand(p =>
    {
        if (p is not Assembly a) return;
        a.IsExpanded = !a.IsExpanded;
        RebuildListRows();
    });

    /// <summary>"Open" or "Close": every assembly at once, from the buttons over the list.</summary>
    public ICommand FoldAllAssembliesCommand => foldAll ??= new RelayCommand(p =>
    {
        bool open = Equals(p, "Open");
        foreach (var a in Scene.Assemblies) a.IsExpanded = open;
        RebuildListRows();
    });

    /// <summary>
    /// The eye on a heading: hides every part, or shows them all again once every one is hidden.
    /// One hidden among the rest is hidden along with them rather than shown, so a click always
    /// leaves the whole assembly one way.
    /// </summary>
    public ICommand ToggleAssemblyHiddenCommand => hideAssembly ??= new RelayCommand(p =>
    {
        if (p is not Assembly a) return;
        var members = Scene.MembersOf(a);
        SetHidden(members, !members.All(o => o.IsHidden));
    });

    /// <summary>The lock on a heading, the same way.</summary>
    public ICommand ToggleAssemblyLockedCommand => lockAssembly ??= new RelayCommand(p =>
    {
        if (p is not Assembly a) return;
        var members = Scene.MembersOf(a);
        SetLocked(members, !members.All(o => o.IsLocked));
    });

    /// <summary>Whether there is an assembly to open or fold.</summary>
    public bool HasAssemblies => Scene.Objects.Any(o => o.Assembly is not null);

    /// <summary>
    /// A tool's several new parts made an assembly of their own, at home where they stand: a mold's
    /// pieces, a split part's halves and pins, two parts connected and their pins. Called before
    /// they reach the plate, so undoing the tool takes the assembly with them.
    ///
    /// Only for parts that came from nothing in an assembly. What is made from parts that were in
    /// one joins that one instead, as it always has - see AssemblyTools.Carry.
    /// </summary>
    private void AssembleNew(string name, IReadOnlyList<SceneObject> parts, IEnumerable<SceneObject>? from = null)
    {
        if (parts.Count < 2 || parts.Any(p => p.Assembly is not null) || (from?.Any(o => o.Assembly is not null) ?? false)) return;

        var assembly = new Assembly(Scene.UniqueAssemblyName(name));
        foreach (var o in parts) Membership.AtHome(assembly, o).ApplyTo(o);
    }

    /// <summary>The one assembly picked by its name, for the panel. Null for none, or for more than one.</summary>
    public Assembly? SelectedAssembly
    {
        get
        {
            var picked = Scene.Assemblies.Where(a => a.IsSelected).Take(2).ToList();
            return picked.Count == 1 ? picked[0] : null;
        }
    }

    /// <summary>
    /// The selected assembly's name. Through here rather than bound to it, so a rename counts as a
    /// change to the project and an empty box leaves the name as it was.
    /// </summary>
    public string AssemblyName
    {
        get => SelectedAssembly?.Name ?? "";
        set
        {
            if (SelectedAssembly is not { } a || string.IsNullOrWhiteSpace(value) || a.Name == value.Trim()) return;

            a.Name = value.Trim();
            IsDirty = true;
            Raise(nameof(AssemblyName));
        }
    }

    private void WireAssemblies()
    {
        // Ahead of everything else that hears the objects change, so the rows are there by the
        // time the selection is pushed into them.
        Scene.Objects.CollectionChanged += (_, _) => RebuildListRows();
        Scene.AssembliesChanged += () =>
        {
            RebuildListRows();
            RefreshSelection();
        };
    }

    /// <summary>
    /// Brings <see cref="ListRows"/> into line with the scene by removing, inserting and moving
    /// rows rather than starting again. Clearing it and filling it back up threw the list back to
    /// the top and lost its selection every time anything was added. Rows that are gone are taken
    /// out first, so a part deleted from the top of a long list is one removal and not every row
    /// below it moved up one at a time.
    /// </summary>
    private void RebuildListRows()
    {
        var wanted = new List<object>();
        var counts = new Dictionary<Assembly, int>();

        // What stands directly in each assembly, and in none, in the order of the first part of it.
        var outside = new List<object>();
        var inside = new Dictionary<Assembly, List<object>>();
        foreach (var o in Scene.Objects)
        {
            foreach (var a in o.Assembly?.Outward ?? []) counts[a] = counts.GetValueOrDefault(a) + 1;

            // Filtered out, it is not listed; an assembly is, from the first of its parts that is.
            if (!Listed(o)) continue;

            object item = o;
            var around = o.Assembly;
            while (around is not null)
            {
                bool known = inside.TryGetValue(around, out var there);
                if (!known) inside[around] = there = [];
                there!.Add(item);
                if (known) break;
                (item, around) = (around, around.Parent);
            }
            if (around is null) outside.Add(item);
        }

        void Lay(List<object> items, int depth)
        {
            foreach (var item in items)
            {
                wanted.Add(item);
                if (item is SceneObject o) o.Depth = depth;
                if (item is not Assembly a) continue;
                a.Depth = depth;
                a.MemberCount = counts[a];
                if (a.IsExpanded) Lay(inside[a], depth + 1);
            }
        }
        Lay(outside, 0);

        Raise(nameof(HasAssemblies));
        if (IsListFiltered) Raise(nameof(ListFilterSummary));
        if (ListRows.SequenceEqual(wanted)) return;

        RowsRebuilding?.Invoke();
        try
        {
            var keep = new HashSet<object>(wanted);
            for (int i = ListRows.Count - 1; i >= 0; i--)
                if (!keep.Contains(ListRows[i])) ListRows.RemoveAt(i);

            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < ListRows.Count && ReferenceEquals(ListRows[i], wanted[i])) continue;

                int at = -1;
                for (int j = i + 1; j < ListRows.Count; j++)
                {
                    if (!ReferenceEquals(ListRows[j], wanted[i])) continue;
                    at = j;
                    break;
                }

                if (at >= 0) ListRows.Move(at, i);
                else ListRows.Insert(i, wanted[i]);
            }

            while (ListRows.Count > wanted.Count) ListRows.RemoveAt(ListRows.Count - 1);
        }
        finally
        {
            RowsRebuilt?.Invoke();
        }
    }

    /// <summary>
    /// Part of every selection refresh: an assembly stays selected only while all of its parts
    /// are, and the parts of a selected one are drawn in its colour.
    /// </summary>
    private void RefreshAssemblies()
    {
        foreach (var a in Scene.Assemblies)
        {
            // Nor by its own name when one round it is picked by its: that one is what was picked.
            if (a.IsSelected && (!Scene.IsWhollySelected(a) || a.Outward.Skip(1).Any(o => o.IsSelected))) a.IsSelected = false;

            var members = Scene.MembersOf(a);
            a.AnyHidden = members.Any(o => o.IsHidden);
            a.AllHidden = members.All(o => o.IsHidden);
            a.AnyLocked = members.Any(o => o.IsLocked);
            a.AllLocked = members.All(o => o.IsLocked);
        }

        RefreshTints();
        foreach (var o in Scene.Objects)
            o.InPickedAssembly = o.IsSelected && o.PickedAssembly is not null;

        Raise(nameof(SelectedAssembly));
        Raise(nameof(AssemblyName));
        Raise(nameof(AssemblyRecipe));
    }

    /// <summary>How the selected assembly's parts were made, when a generator made them: its panel offers Edit settings.</summary>
    public FastCraft3D.Geometry.Recipe? AssemblyRecipe =>
        SelectedAssembly is { } a ? MadeParts(a).Select(o => o.Recipe).FirstOrDefault(r => r is not null) : null;

    /// <summary>The parts a set's settings are asked of: those of this assembly itself. A room with a chest and a door in it is neither.</summary>
    /// <remarks>Nor is a house with doors in it: picked as a whole, its settings were those of whichever door came first.</remarks>
    private IEnumerable<SceneObject> MadeParts(Assembly a)
    {
        var parts = Scene.Objects.Where(o => o.Assembly == a).ToList();
        var sets = parts.Where(o => o.Recipe is not null).Select(o => o.Recipe!.Set).Distinct().ToList();
        return sets is [not null] || parts.Count == 1 ? parts : [];
    }

    private void Assemble()
    {
        var selection = Scene.Selection.ToList();
        if (selection.Count == 0) return;

        // An assembly picked by its name, with more selected beside it: the rest join it, rather
        // than all of it going into a new one and the old one's name and colour being lost.
        if (SelectedAssembly is { } target)
        {
            var joining = selection.Where(o => !o.IsIn(target)).ToList();
            if (joining.Count == 0)
            {
                Status = $"Everything selected is in {target.Name} already - select more objects to add them to it";
                return;
            }

            PutInto(target, joining);
            return;
        }

        var (whole, loose) = AssemblyTools.Units(Scene, selection);
        if (whole is [var only] && loose.Count == 0)
        {
            Status = $"Everything selected is in {only.Name} already - select more objects or assemblies to put together with it";
            return;
        }

        Undo.Execute(AssemblyTools.Assemble(Scene, selection, out var made));
        Scene.SelectAssembly(made);
        RefreshSelection();
        Status = selection.Count == 1
            ? $"Made {made.Name} from {selection[0].Name} - click its name in the list to select it"
            : $"Made {made.Name} from {Said(whole, loose)} - click its name in the list to select them all";
    }

    /// <summary>What was put together, assemblies by how many there are and not by their parts.</summary>
    private static string Said(IReadOnlyList<Assembly> whole, IReadOnlyList<SceneObject> loose)
    {
        string assemblies = whole.Count == 0 ? "" : whole.Count == 1 ? whole[0].Name : $"{whole.Count} assemblies";
        string objects = loose.Count == 0 ? "" : loose.Count == 1 ? loose[0].Name : $"{loose.Count} objects";
        return assemblies.Length > 0 && objects.Length > 0 ? $"{assemblies} and {objects}" : assemblies + objects;
    }

    private void PutInto(Assembly target, IReadOnlyList<SceneObject>? objects = null)
    {
        // What is in it already, among others that are not, stays as it is.
        objects ??= Scene.Selection.Where(o => o.Assembly != target).ToList();
        var (whole, loose) = AssemblyTools.Units(Scene, objects);
        whole = whole.Where(a => a.Parent != target).ToList();
        objects = objects.Where(o => loose.Contains(o) || whole.Any(o.IsIn)).ToList();
        if (objects.Count == 0) return;

        Undo.Execute(AssemblyTools.Join(Scene, target, objects));
        // The list opened to where they went, or they would seem to be gone.
        foreach (var a in target.Outward) a.IsExpanded = true;
        RebuildListRows();
        Scene.ClearSelection();
        Scene.SelectAssembly(target);
        RefreshSelection();
        Status = $"Added {Said(whole, loose)} to {target.Name}";
    }

    private void Reassemble()
    {
        if (SelectedAssembly is not { } a) return;

        if (AssemblyTools.Reassemble(Scene, a) is { } command)
        {
            Undo.Execute(command);
            Status = $"Put the parts of {a.Name} back where they were assembled";
        }
        else
        {
            Status = $"{a.Name} is already assembled";
        }

        RefreshSelection();
    }

    private void UpdateAssembly()
    {
        if (SelectedAssembly is not { } a) return;

        Undo.Execute(AssemblyTools.Update(Scene, a));
        RefreshSelection();
        Status = $"{a.Name} now reassembles to where its parts are now";
    }

    /// <summary>
    /// Out by one: a part from the assembly it is in, and one picked by its name that stands in
    /// another out of that one, as it is.
    /// </summary>
    private void LeaveAssembly()
    {
        var whole = Scene.Assemblies.Where(a => a is { IsSelected: true, Parent: not null }).ToList();
        var leaving = Scene.Selection.Where(o => o.Assembly is not null && !whole.Any(o.IsIn)).ToList();
        if (leaving.Count + whole.Count == 0) return;

        var around = whole.Select(a => a.Parent!.Parent).Concat(leaving.Select(o => o.Assembly!.Parent)).Distinct().ToList();
        Undo.Execute(AssemblyTools.Leave(leaving, whole));
        RefreshSelection();
        string who = Said(whole, leaving);
        bool one = whole.Count + leaving.Count == 1;
        Status = around is [{ } now] ? $"{who} {(one ? "is" : "are")} in {now.Name} now"
            : around is [null] ? $"{who} {(one ? "is on its" : "are on their")} own again"
            : $"{who} left the assembly";
    }

    /// <summary>
    /// Every assembly picked by its name taken apart, as one step - from the panel's button, and
    /// from Ungroup, which does this rather than split meshes while an assembly is picked.
    /// </summary>
    private void UngroupAssemblies()
    {
        var picked = Scene.Assemblies.Where(a => a.IsSelected).ToList();
        if (picked.Count == 0) return;

        int count = picked.Sum(a => Scene.MembersOf(a).Count);
        int within = Scene.Assemblies.Count(a => a.Parent is { } p && picked.Contains(p));
        var parent = picked.Count == 1 ? picked[0].Parent : null;
        foreach (var a in picked) a.IsSelected = false;
        Undo.Execute(AssemblyTools.Ungroup(Scene, picked));
        RefreshSelection();
        Status = parent is not null ? $"Ungrouped {picked[0].Name} - what was in it is in {parent.Name} now, where it was"
            : within > 0 ? $"Ungrouped {(picked.Count == 1 ? picked[0].Name : $"{picked.Count} assemblies")} - the assemblies in it stay as they are"
            : picked.Count == 1
            ? $"Ungrouped {picked[0].Name} - its {count} objects are on their own again, where they were"
            : $"Ungrouped {picked.Count} assemblies - their {count} objects are on their own again, where they were";
    }

    private void SetAssemblyColour(object? parameter)
    {
        if (SelectedAssembly is not { } a) return;

        Vector3? colour = TryReadColour(parameter, out var picked) ? picked : null;
        if (a.Colour == colour) return;

        Undo.Execute(new AssemblyColourCommand(a, a.Colour, colour));
        RefreshSelection();
        Status = colour is { } c
            ? $"{a.Name} shows its parts {Palette.ToHex(c)} while selected"
            : $"{a.Name} leaves its parts their own colors";
    }

    private void PickAssemblyColour()
    {
        if (SelectedAssembly is not { } a) return;

        var dialog = new ColourDialog(a.Colour ?? Scene.MembersOf(a).FirstOrDefault()?.Colour ?? Vector3.One)
        {
            Owner = Application.Current?.MainWindow
        };
        if (dialog.ShowDialog() != true || dialog.Result is not { } picked) return;

        SetAssemblyColour(picked);
    }
}
