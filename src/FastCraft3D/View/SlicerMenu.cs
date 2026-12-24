using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FastCraft3D.ViewModels;

namespace FastCraft3D.View;

/// <summary>The menu by Open in slicer: which one, and only what is selected. Built as it opens, for what is installed then.</summary>
internal static class SlicerMenu
{
    public static void Open(MainViewModel model, FrameworkElement under)
    {
        var menu = new ContextMenu { PlacementTarget = under, Placement = PlacementMode.Bottom };

        var slicers = model.SlicersToOffer();
        foreach (var slicer in slicers)
        {
            var item = new MenuItem
            {
                // Not as a string, in which an underscore is a shortcut key.
                Header = new TextBlock { Text = slicer.Name },
                ToolTip = slicer.Path,
                IsChecked = string.Equals(slicer.Path, model.SlicerPath, StringComparison.OrdinalIgnoreCase),
                IsEnabled = model.OpenInSlicerCommand.CanExecute(null)
            };
            item.Click += (_, _) => _ = model.OpenInSlicer(selectedOnly: false, slicer);
            menu.Items.Add(item);
        }
        if (slicers.Count == 0) menu.Items.Add(new MenuItem { Header = "No slicer was found here", IsEnabled = false });

        var another = new MenuItem { Header = "Choose another program...", IsEnabled = model.OpenInSlicerCommand.CanExecute(null) };
        another.Click += (_, _) =>
        {
            if (model.PickSlicer() is { } picked) _ = model.OpenInSlicer(selectedOnly: false, picked);
        };
        menu.Items.Add(another);

        menu.Items.Add(new Separator());
        var selected = new MenuItem
        {
            Header = "Selected only",
            ToolTip = "Open only what is selected",
            IsEnabled = model.OpenInSlicerCommand.CanExecute(null) && model.Scene.Selection.Count > 0
        };
        selected.Click += (_, _) => _ = model.OpenInSlicer(selectedOnly: true);
        menu.Items.Add(selected);

        menu.IsOpen = true;
    }
}
