using System.Windows.Controls;
using System.Windows.Input;
using FastCraft3D.Model;

namespace FastCraft3D.View;

/// <summary>
/// Keeps the object list and the scene's selection in agreement, with the scene as the single
/// source of truth.
///
/// The obvious approach - binding <c>ListBoxItem.IsSelected</c> two-way in an ItemContainerStyle -
/// is quietly broken here. A ListBox generates item containers on a later layout pass, and a
/// freshly generated container starts out unselected because the Selector's own SelectedItems
/// does not know about it yet. With a two-way binding that initial <c>false</c> is pushed back
/// into the model, silently undoing a selection that was made in code. It shows up as an object
/// that highlights when you press the mouse and goes dark when you release, and as a newly
/// inserted shape that never appears selected at all.
///
/// So the binding is gone and the two sides are copied explicitly, one direction at a time,
/// behind a re-entrancy flag so an update never triggers its own mirror image.
///
/// The list can also hold an assembly's heading, above its parts. Picking the heading picks every
/// part as one pick; letting go of the heading on its own - Ctrl+click - lets go of them all.
/// </summary>
public sealed class SelectionListSync : IDisposable
{
    private readonly ListBox list;
    private readonly Scene scene;
    private bool syncing;
    private int holding;
    private object? shownPick;

    public SelectionListSync(ListBox list, Scene scene)
    {
        this.list = list;
        this.scene = scene;
        list.SelectionChanged += OnListSelectionChanged;
    }

    /// <summary>Raised when the user changed the selection by clicking in the list.</summary>
    public event Action? ChangedFromList;

    /// <summary>
    /// Stops listening while the rows are rebuilt, and puts the selection back when they are done.
    ///
    /// Folding an assembly takes its rows out of the list, and the list lets go of a row it no
    /// longer holds - which, heard as a click, let go of the parts themselves. Folding is not
    /// deselecting, and neither is a heading going because its assembly was ungrouped.
    /// </summary>
    public void Hold() => holding++;

    public void Release()
    {
        if (holding > 0 && --holding == 0) PushToList();
    }

    /// <summary>Copies the scene's selection into the list. Safe to call after any model change.</summary>
    public void PushToList()
    {
        if (syncing || holding > 0) return;

        syncing = true;
        try
        {
            // Materialised before the clear: a deferred query would be re-evaluated afterwards,
            // and any future change to how clearing behaves would then silently empty it. Read
            // off the rows rather than the scene, since a folded assembly's parts have none.
            var selected = list.Items.Cast<object>().Where(Chosen).ToList();

            list.SelectedItems.Clear();
            foreach (var item in selected)
                list.SelectedItems.Add(item);
        }
        finally
        {
            syncing = false;
        }

        ScrollToPick();
    }

    /// <summary>
    /// One part, or one assembly, picked in the view is scrolled to in the list, where it may be
    /// far out of sight. Only when the pick changes: this runs after every change to the model,
    /// and moving the part about must not keep pulling the list back to it.
    /// </summary>
    private void ScrollToPick()
    {
        var target = Pick();
        if (ReferenceEquals(target, shownPick)) return;

        shownPick = target;
        if (target is not null) list.ScrollIntoView(target);
    }

    /// <summary>The row standing for the selection: its one part, or its one assembly's heading. Null for none or several.</summary>
    private object? Pick()
    {
        var picked = scene.Selection;
        if (picked.Count == 0) return null;

        object? row = picked[0].PickedAssembly is { } a && picked.All(o => o.IsIn(a)) ? a
            : picked.Count == 1 ? picked[0]
            : null;

        // What stands in a folded assembly has no row of its own; the nearest heading that shows stands for it.
        var around = row is SceneObject o1 ? o1.Assembly : (row as Assembly)?.Parent;
        if (row is not null && !list.Items.Contains(row)) row = around?.Outward.FirstOrDefault(list.Items.Contains);
        return row is not null && list.Items.Contains(row) ? row : null;
    }

    private static bool Chosen(object item) => item switch
    {
        SceneObject o => o.IsSelected,
        // Lit with the one it stands in, as the parts' rows are.
        Assembly a => a.Outward.Any(o => o.IsSelected),
        _ => false
    };

    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (syncing || holding > 0) return;

        syncing = true;
        try
        {
            // One row gone dark and nothing lit: let go of with Ctrl, unless one row is left, which is
            // how a plain click on that one looks too.
            bool lettingGo = e.RemovedItems.Count == 1 && e.AddedItems.Count == 0
                && (list.SelectedItems.Count > 1 || Keyboard.Modifiers.HasFlag(ModifierKeys.Control));

            foreach (var a in e.RemovedItems.OfType<Assembly>())
            {
                a.IsSelected = false;

                // The heading let go of on its own is the whole assembly let go of. Let go of
                // along with other rows, it is a click on something else, and a part whose row is
                // still lit is staying: it may be the one clicked.
                foreach (var o in scene.MembersOf(a))
                    if (lettingGo || !list.SelectedItems.Contains(o)) o.IsSelected = false;
            }

            foreach (var o in e.RemovedItems.OfType<SceneObject>()) o.IsSelected = false;
            foreach (var o in e.AddedItems.OfType<SceneObject>()) o.IsSelected = true;
            foreach (var a in e.AddedItems.OfType<Assembly>()) scene.SelectAssembly(a);

            // A heading lit only with the one round it, clicked by itself, is not news to the list: it
            // was selected there before. All that is told is that the rest was let go of.
            if (!lettingGo)
                foreach (var a in list.SelectedItems.OfType<Assembly>().ToList())
                    if (!Chosen(a)) scene.SelectAssembly(a);

            // Raised inside the guard so the refresh it triggers cannot bounce straight back.
            ChangedFromList?.Invoke();
        }
        finally
        {
            syncing = false;
        }

        // Picked in the list, so already in sight; noted, so picking it again in the view is no change.
        shownPick = Pick();

        // The rows now say something the scene does not: a heading picked, whose parts' rows
        // need lighting up; a part let go of, whose heading has to go dark; a hidden or locked
        // row that refused to be selected and should not stay highlighted.
        if (Disagrees()) PushToList();
    }

    private bool Disagrees()
    {
        var shown = new HashSet<object>(list.SelectedItems.Cast<object>());
        return list.Items.Cast<object>().Any(item => Chosen(item) != shown.Contains(item));
    }

    public void Dispose() => list.SelectionChanged -= OnListSelectionChanged;
}
