using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Model;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>The window with a picture of every plate, and showing one of them by itself.</summary>
public partial class MainViewModel
{
    private ICommand? plates;

    public ICommand PlatesCommand => plates ??= Track(RelayCommand.Simple(ShowPlates, () => Scene.Objects.Count > 0 && NothingInHand));

    private void ShowPlates()
    {
        var dialog = new PlatesDialog(PlateOverview.Of(Scene.Objects, new Vector3(PlateWidth, PlateDepth, PlateHeight)),
            new Vector3(PlateWidth, PlateDepth, PlateHeight), ListPlate, InUnit) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true) return;

        if (dialog.Chosen is { } plate) ShowOnlyPlate(plate);
        else if (dialog.WantsAll) ShowEveryPlate();
    }

    /// <summary>
    /// One plate by itself: in the view, and in the list, so that what is added while it is shown goes
    /// onto it.
    /// </summary>
    internal void ShowOnlyPlate(int plate)
    {
        // Let go of, since what is picked is what gets framed, and it may be on another plate.
        Scene.ClearSelection();
        RefreshSelection();
        listPlate = plate;
        listFilament = null;
        ListFilterChanged();
        ShowOnlyListed();
        ZoomExtentsRequested?.Invoke();
        Status = $"Showing plate {plate} - Plates on the Print tab shows them all again";
    }

    internal void ShowEveryPlate()
    {
        Scene.ClearSelection();
        RefreshSelection();
        ClearListFilter();
        ShowAll();
        ZoomExtentsRequested?.Invoke();
        Status = "Showing every plate";
    }
}
