using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using FastCraft3D.Chat;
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
        ShowAi();
    }

    /// <summary>Where the AI page stands among the others.</summary>
    internal const int AiPage = 4;

    private void OnProvider(object sender, SelectionChangedEventArgs e) => ShowAi();

    /// <summary>Only what the chosen one wants: LM Studio an address, a company a key, another service both.</summary>
    private void ShowAi()
    {
        var provider = model.ChatProvider;
        Show(LmStudioRow, provider == AiProvider.LmStudio);
        Show(OtherRow, provider == AiProvider.Other);
        Show(KeyRow, provider != AiProvider.LmStudio);

        ProviderRow.Hint = provider switch
        {
            AiProvider.LmStudio => "Who answers in AI chat, on the File tab. LM Studio is free, and nothing leaves this computer.",
            AiProvider.Other => "Who answers in AI chat, on the File tab. What you say and what the model looks at in the scene go to the address below.",
            _ => "Who answers in AI chat, on the File tab. What you say and what the model looks at in the scene go to this company, which bills you for it.",
        };

        KeyBox.Clear();
        SayKey();
        string? page = provider switch
        {
            AiProvider.OpenAi => "https://platform.openai.com/api-keys",
            AiProvider.Gemini => "https://aistudio.google.com/apikey",
            AiProvider.Claude => "https://platform.claude.com/settings/keys",
            _ => null,
        };
        KeyLink.NavigateUri = page is null ? null : new Uri(page);
        Show(KeyLinkText, page is not null);

        static void Show(UIElement what, bool shown) => what.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The key is never shown again, only that there is one.</summary>
    private void SayKey()
    {
        bool typed = KeyBox.Password.Trim().Length > 0;
        KeyRow.Hint = (model.HasChatKey ? "There is one. " : model.ChatProvider == AiProvider.Other ? "Only if the service wants one. " : "Made on the company's own site; a ChatGPT or Claude subscription is not one. ")
                      + "Kept encrypted, for you on this computer only.";
        KeyButton.Content = typed || !model.HasChatKey ? "Save" : "Forget";
        KeyButton.IsEnabled = typed || model.HasChatKey;
    }

    private void OnKeyTyped(object sender, RoutedEventArgs e) => SayKey();

    private void OnKey(object sender, RoutedEventArgs e)
    {
        try { model.KeepChatKey(KeyBox.Password.Trim() is { Length: > 0 } key ? key : null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            KeyRow.Hint = $"The key could not be kept: {ex.Message}";
            return;
        }
        KeyBox.Clear();
        SayKey();
    }

    /// <summary>Another address has another key, or none.</summary>
    private void OnOtherLeft(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(SayKey);

    private void OnGetKey(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception) { }
        e.Handled = true;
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
        foreach (var box in new[] { PlateWidthBox, PlateDepthBox, PlateHeightBox, ChatAddressBox, ChatOtherBox })
            if (box.IsKeyboardFocused) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }
}
