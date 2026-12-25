using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Io;
using FastCraft3D.ViewModels;

namespace FastCraft3D.View;

/// <summary>
/// What the app remembers for whoever uses it, in one place. Each change is taken at once, as the
/// same switches on the View tab take theirs, so it shows in the view behind; there is nothing to
/// accept, only a window to close.
/// </summary>
public partial class SettingsDialog : Window
{
    private readonly MainViewModel model;
    private readonly Func<bool> aiLinkIsOn;
    private readonly Action<Window> openAiLink;
    private bool filling;

    /// <param name="aiLinkIsOn">Whether an AI model can reach the window now.</param>
    /// <param name="openAiLink">Shows the AI link window over this one.</param>
    public SettingsDialog(MainViewModel model, Func<bool> aiLinkIsOn, Action<Window> openAiLink)
    {
        this.model = model;
        this.aiLinkIsOn = aiLinkIsOn;
        this.openAiLink = openAiLink;
        InitializeComponent();
        DataContext = model;

        filling = true;
        NewProjects.SelectedIndex = model.ProjectFileDefault switch { null => 0, true => 1, false => 2 };
        filling = false;
        ListProfiles();
        ListSlicers();
        SayAiLink();
    }

    /// <summary>Whether the test print of the profile was asked for. It opens in the main window, so this one has closed for it.</summary>
    public bool PrintTest { get; private set; }

    private void OnNewProjects(object sender, SelectionChangedEventArgs e)
    {
        if (!filling) model.ProjectFileDefault = NewProjects.SelectedIndex switch { 1 => true, 2 => false, _ => null };
    }

    private void ListProfiles()
    {
        filling = true;
        var profiles = model.LoadPrinterProfiles();
        Profiles.ItemsSource = profiles.All.Select(p => p.Name).ToList();
        Profiles.SelectedItem = profiles.InUse.Name;
        filling = false;
    }

    private void OnProfile(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && Profiles.SelectedItem is string name) model.UsePrinterProfile(name);
    }

    private void OnEditProfiles(object sender, RoutedEventArgs e)
    {
        PrintTest = model.EditPrinterProfiles(this);
        if (PrintTest) Close();
        else ListProfiles();
    }

    private void ListSlicers()
    {
        filling = true;
        var slicers = model.SlicersToOffer();
        SlicerList.ItemsSource = slicers;
        SlicerList.SelectedItem = slicers.FirstOrDefault(s => string.Equals(s.Path, model.SlicerPath, StringComparison.OrdinalIgnoreCase));
        SlicerList.IsEnabled = slicers.Count > 0;
        filling = false;
    }

    private void OnSlicer(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && SlicerList.SelectedItem is Slicer slicer) model.UseSlicer(slicer);
    }

    private void OnBrowseSlicer(object sender, RoutedEventArgs e)
    {
        if (model.PickSlicer() is not { } picked) return;
        model.UseSlicer(picked);
        ListSlicers();
    }

    private void SayAiLink() =>
        AiRow.Hint = (aiLinkIsOn() ? "On: an AI model given the address can work in this window's scene. " : "Off: no AI model can reach this window. ")
                     + "Connect LM Studio, Claude Code, Cursor and others, and watch each step as it is taken.";

    private void OnAiLink(object sender, RoutedEventArgs e)
    {
        openAiLink(this);
        SayAiLink();
    }

    /// <summary>A size or an address typed and not yet left would be lost: Esc closes the window with the box still in hand.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        foreach (var box in new[] { PlateWidthBox, PlateDepthBox, PlateHeightBox, ChatAddressBox })
            if (box.IsKeyboardFocused) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }
}
