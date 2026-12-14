using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Model;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// The project's filaments: a colour and a name for each number a part can be printed in, the
/// list the Filament box picks from, and a view that draws every part in its filament's colour.
/// </summary>
public partial class MainViewModel
{
    // The same sixteen rows for the life of the window, changed in place. The Filament box picks
    // from them, and a list swapped for a new one would take the box's pick with it - and write
    // the empty pick back to the selection on the way.
    private readonly FilamentChoice[] filamentChoices =
        Enumerable.Range(1, SceneObject.MostFilaments).Select(n => new FilamentChoice(n)).ToArray();

    private bool showFilamentColours;
    private ICommand? editFilaments;

    public IReadOnlyList<FilamentChoice> FilamentChoices => filamentChoices;

    public ICommand EditFilamentsCommand => editFilaments ??= Track(RelayCommand.Simple(EditFilaments, () => NothingInHand));

    /// <summary>
    /// Every part drawn in the colour of the filament that prints it rather than its own. The
    /// colour a part is given is for telling it from the next while it is modelled, and says
    /// nothing about the spool it will come off.
    /// </summary>
    public bool ShowFilamentColours
    {
        get => showFilamentColours;
        set
        {
            if (showFilamentColours == value) return;
            showFilamentColours = value;
            Raise(nameof(ShowFilamentColours));
            RefreshTints();
        }
    }

    /// <summary>The table as the project keeps it, or null while every row is still blank.</summary>
    private IReadOnlyList<FilamentSlot>? KeptFilaments =>
        filamentChoices.Any(c => !c.Slot.IsBlank) ? filamentChoices.Select(c => c.Slot).ToList() : null;

    /// <summary>The project's table, or blank rows for a project without one.</summary>
    private void SetFilaments(IReadOnlyList<FilamentSlot>? slots)
    {
        for (int i = 0; i < filamentChoices.Length; i++)
            filamentChoices[i].Slot = slots is not null && i < slots.Count ? slots[i] : FilamentSlot.Blank;
        RefreshTints();
    }

    private void EditFilaments()
    {
        var dialog = new FilamentsDialog(filamentChoices.Select(c => c.Slot).ToList())
        {
            Owner = Application.Current?.MainWindow
        };
        if (dialog.ShowDialog() == true && dialog.Result is { } saved) KeepFilaments(saved);
    }

    /// <summary>The project's table as somebody has filled it in, here or in a browser.</summary>
    public void KeepFilaments(IReadOnlyList<FilamentSlot> saved)
    {
        if (saved.SequenceEqual(filamentChoices.Select(c => c.Slot))) return;

        SetFilaments(saved);
        IsDirty = true;
        Status = projectPath is not null
            ? "Filaments changed - save the project to keep them"
            : "Filaments changed - they are kept when the project is saved";
    }

    /// <summary>
    /// What each part is drawn in for now: its filament's colour while that view is on, its
    /// assembly's while the assembly is picked by its name, and otherwise its own.
    /// </summary>
    private void RefreshTints()
    {
        foreach (var o in Scene.Objects)
        {
            Vector3? tint = showFilamentColours ? filamentChoices[o.Filament - 1].Slot.Colour
                : o.Assembly is { IsSelected: true, Colour: { } colour } ? colour
                : null;
            if (o.Tint != tint) o.Tint = tint;
        }
    }
}

/// <summary>One row of the Filament box: a number, and the colour and name the project gives it.</summary>
public sealed class FilamentChoice(int number) : INotifyPropertyChanged
{
    private FilamentSlot slot = FilamentSlot.Blank;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Number { get; } = number;

    public FilamentSlot Slot
    {
        get => slot;
        set
        {
            if (slot == value) return;
            slot = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Slot)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Colour)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public Vector3 Colour => slot.Colour;

    public string Name => slot.Name;
}
