using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FastCraft3D.Chat;
using FastCraft3D.Mcp;
using FastCraft3D.ViewModels;
using FastCraft3D.Web;

namespace FastCraft3D.View;

/// <summary>The AI chat beside the side panel: a talk with a model that can work in the scene.</summary>
public partial class ChatPanel : UserControl, IAsyncDisposable
{
    private readonly MainViewModel model;
    private readonly ChatSession chat;
    private readonly Action openSettings;
    private readonly SaidBefore before = new();
    private bool filling, atEnd = true;
    private int listing;

    /// <param name="openSettings">Shows the Settings window at its AI page.</param>
    public ChatPanel(MainViewModel model, Action openSettings)
    {
        this.model = model;
        this.openSettings = openSettings;
        InitializeComponent();
        DataContext = model;

        chat = new ChatSession(model.ConnectAi,
            () => SceneTools.Open(WebProjects.DefaultFolder, WindowMcp.Scene(model))) { ToolIsOpen = () => model.IsToolInHand };
        Talk.ItemsSource = chat.Lines;
        chat.PropertyChanged += OnChat;
        chat.Lines.CollectionChanged += (_, _) => ShowState();
        model.PropertyChanged += OnModelChanged;
        using (var server = model.ConnectAi()) answers = server.Place;
        ShowState();
    }

    internal ChatSession Chat => chat;

    /// <summary>Called each time the panel is opened: LM Studio may have been started, or a model loaded, since.</summary>
    public async void Opened()
    {
        Box.Focus();
        await List();
    }

    /// <summary>The models there are, the one in use picked. What stands in the way of it is said above the talk.</summary>
    internal async Task List()
    {
        // One company's list may still be on its way when another is picked.
        int asked = ++listing;
        IReadOnlyList<AiModel> models = [];
        string? wrong = null;
        using var server = model.ConnectAi();
        try
        {
            models = await server.Models();
            if (models.Count == 0) wrong = server.NoModels;
        }
        catch (AiException ex) { wrong = ex.Message; }
        if (asked != listing) return;

        filling = true;
        ModelList.ItemsSource = models;
        ModelList.SelectedItem = ChatSession.Pick(models, model.ChatModel);
        filling = false;
        Say(wrong ?? (ModelList.SelectedItem is null ? server.NoneChosen : null));
    }

    /// <summary>Where the talk so far has gone.</summary>
    private string answers;

    private void OnSettings(object sender, RoutedEventArgs e) => openSettings();

    private void Say(string? trouble)
    {
        TroubleText.Text = trouble ?? "";
        Trouble.Visibility = trouble is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Another company, address or key: other models, and nothing said before is for them.
        if (e.PropertyName != nameof(MainViewModel.HasChatKey)) return;
        using (var server = model.ConnectAi())
            if (server.Place != answers)
            {
                answers = server.Place;
                chat.Forget($"{server.Name} answers from here on, and has not been told what was said before.");
            }
        ModelList.ItemsSource = null;
        ShowState();
        if (model.IsChatOpen) _ = List();
    }

    private void OnModel(object sender, SelectionChangedEventArgs e)
    {
        if (filling || ModelList.SelectedItem is not AiModel picked) return;
        model.ChatModel = picked.Key;
        Say(null);
    }

    private async void OnModelsOpened(object? sender, EventArgs e) => await List();

    private async void OnTryAgain(object sender, RoutedEventArgs e) => await List();

    private void OnChat(object? sender, PropertyChangedEventArgs e) => ShowState();

    private void ShowState()
    {
        bool answering = chat.IsAnswering;
        SendButton.Content = answering ? "Stop" : "Send";
        SendButton.IsEnabled = answering || Box.Text.Trim().Length > 0;
        NewButton.IsEnabled = !answering && chat.Lines.Count > 0;
        ModelList.IsEnabled = ProviderList.IsEnabled = !answering;
        DoingText.Text = chat.Doing ?? "";
        DoingText.Visibility = chat.Doing is null ? Visibility.Collapsed : Visibility.Visible;
        Welcome.Visibility = chat.Lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        using var server = model.ConnectAi();
        WelcomeText.Text = "Ask about the model on the plate, or say what to change. You see each step, and one Ctrl+Z takes back everything one answer changed."
            + Environment.NewLine + Environment.NewLine
            + (server.IsHere ? $"{server.Name} runs on this computer, so nothing you say or make leaves it."
                : server is LmStudio lm ? $"LM Studio runs at {lm.Address}, so what you say and how the scene stands is sent there."
                : $"What you say is sent to {server.Name}, with what the model needs to see of your scene: names, sizes and places, and pictures of it."
                  + (server.IsPaid ? " Every answer uses tokens, billed to your key." : ""));
    }

    private void OnBoxChanged(object sender, TextChangedEventArgs e)
    {
        BoxHint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowState();
    }

    private async void OnBoxKey(object sender, KeyEventArgs e)
    {
        // The box has the keyboard after a question, and its own Ctrl+Z there would only bring the
        // words back, while the chat has just said that it takes back the answer.
        if (e.Key is Key.Z && Keyboard.Modifiers is ModifierKeys.Control && Box.Text.Length == 0)
        {
            e.Handled = true;
            if (!chat.IsAnswering && model.UndoCommand.CanExecute(null)) model.UndoCommand.Execute(null);
            return;
        }

        // From an empty box, or from one of them: in words being typed the arrows go between the lines.
        if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers is ModifierKeys.None && (Box.Text.Length == 0 || before.IsAt(Box.Text)))
        {
            GoBack(e.Key is Key.Up);
            e.Handled = true;
            return;
        }

        if (e.Key is not Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        if (!chat.IsAnswering) await Send();
    }

    /// <summary>Puts what was sent before in the box, one further back or one on.</summary>
    internal void GoBack(bool earlier)
    {
        if ((earlier ? before.Earlier(Box.Text) : before.Later()) is not { } text) return;
        Box.Text = text;
        Box.CaretIndex = text.Length;
    }

    private async void OnSend(object sender, RoutedEventArgs e)
    {
        if (chat.IsAnswering) chat.Stop();
        else await Send();
    }

    internal async Task Send()
    {
        string text = Box.Text;
        if (text.Trim().Length == 0) return;
        before.Add(text.Trim());
        Box.Clear();
        atEnd = true;
        bool wasTrouble = Trouble.Visibility == Visibility.Visible;
        await chat.Send(text, model.ChatModel);
        // One loaded for it says so in the list now; and what stood in the way may be gone.
        if (wasTrouble || ModelList.SelectedItem is not (AiModel { IsLoaded: true } or AiModel { Hosted: true })) await List();
    }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        // Put in the box rather than sent: it is an example of what to say, and may want changing.
        Box.Text = (string)((Button)sender).Content;
        Box.CaretIndex = Box.Text.Length;
        Box.Focus();
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        chat.StartAgain();
        ShowState();
        Box.Focus();
    }

    private void OnClose(object sender, RoutedEventArgs e) => model.IsChatOpen = false;

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChatLine line) return;
        // Another process can hold the clipboard open, and Windows answers that by throwing.
        try { Clipboard.SetText(line.Text); }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>Keeps to the end as more is written, unless somebody has scrolled up to read.</summary>
    private void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) atEnd = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 4;
        else if (atEnd) Scroller.ScrollToEnd();
    }

    public async ValueTask DisposeAsync()
    {
        model.PropertyChanged -= OnModelChanged;
        await chat.DisposeAsync();
    }
}
