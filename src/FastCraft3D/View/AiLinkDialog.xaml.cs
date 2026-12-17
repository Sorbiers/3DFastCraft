using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FastCraft3D.View;

/// <summary>Where an AI model reaches the scene in this window, to copy into its client - and the way to stop it.</summary>
public partial class AiLinkDialog : Window
{
    public AiLinkDialog(string address)
    {
        InitializeComponent();
        AddressText.Text = address;
        JsonText.Text = string.Join(Environment.NewLine,
            "{",
            "  \"mcpServers\": {",
            "    \"3dfastcraft-window\": {",
            $"      \"url\": \"{address}\"",
            "    }",
            "  }",
            "}");
        CommandText.Text = $"claude mcp add --transport http 3dfastcraft-window {address}";
    }

    /// <summary>Whether sharing was asked to stop.</summary>
    public bool StopAsked { get; private set; }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        StopAsked = true;
        Close();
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
