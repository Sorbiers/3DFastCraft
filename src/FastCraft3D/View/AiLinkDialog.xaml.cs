using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FastCraft3D.View;

/// <summary>Where an AI model reaches the scene in this window, to copy into its client - and the way to stop it.</summary>
public partial class AiLinkDialog : Window
{
    private readonly Func<Task<string>> start;
    private readonly Func<Task> stop;

    /// <param name="address">Where it is reached while sharing is on, or null while it is off.</param>
    /// <param name="start">Starts sharing and gives the address.</param>
    /// <param name="stop">Stops it.</param>
    public AiLinkDialog(string? address, Func<Task<string>> start, Func<Task> stop)
    {
        this.start = start;
        this.stop = stop;
        InitializeComponent();
        ShowState(address);
    }

    /// <summary>
    /// Off or on, said in so many words, with the one button that changes it. Clicking AI link used
    /// to start sharing there and then, and the dialog that came up looked the same either way, so
    /// it was not plain whether a model could get in or not.
    /// </summary>
    private void ShowState(string? address)
    {
        bool on = address is not null;
        StateText.Text = on
            ? "Sharing is on: an AI model given the address below works in this window."
            : "Sharing is off: no AI model can reach this window. Start sharing to get the address.";
        StateBox.Background = new SolidColorBrush(on ? Color.FromRgb(0xE6, 0xF4, 0xEA) : Color.FromRgb(0xEF, 0xF1, 0xF4));
        StateBox.BorderBrush = new SolidColorBrush(on ? Color.FromRgb(0xA8, 0xD5, 0xB5) : Color.FromRgb(0xDD, 0xE0, 0xE4));
        SharingButton.Content = on ? "Stop sharing" : "Start sharing";
        Details.IsEnabled = on;
        Details.Opacity = on ? 1 : 0.45;

        string shown = address ?? "http://localhost:8766/.../mcp";
        AddressText.Text = shown;
        JsonText.Text = string.Join(Environment.NewLine,
            "{",
            "  \"mcpServers\": {",
            "    \"3dfastcraft-window\": {",
            $"      \"url\": \"{shown}\"",
            "    }",
            "  }",
            "}");
        CommandText.Text = $"claude mcp add --transport http 3dfastcraft-window {shown}";
        sharing = on;
    }

    private bool sharing;

    private async void OnSharing(object sender, RoutedEventArgs e)
    {
        SharingButton.IsEnabled = false;
        try
        {
            if (sharing)
            {
                await stop();
                ShowState(null);
            }
            else ShowState(await start());
        }
        catch (Exception ex)
        {
            StateText.Text = "AI models could not be let in: " + ex.GetBaseException().Message;
        }
        finally { SharingButton.IsEnabled = true; }
    }

    private void OnFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;

        // Another process can hold the clipboard open, and Windows answers that by throwing.
        try
        {
            Clipboard.SetText(((TextBox)button.Tag).Text);
            button.Content = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            button.Content = "Clipboard busy";
        }
    }
}
