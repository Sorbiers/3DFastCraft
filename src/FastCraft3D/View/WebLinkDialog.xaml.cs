using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FastCraft3D.Web;

namespace FastCraft3D.View;

/// <summary>The links that open the web interface from another computer, to copy.</summary>
public partial class WebLinkDialog : Window
{
    private readonly WebServer server;

    public WebLinkDialog(WebServer server)
    {
        this.server = server;
        InitializeComponent();
        PasswordText.Text = server.Password;
        FolderText.Text = server.Folder;

        AddressBox.ItemsSource = WebServer.Addresses();
        AddressBox.SelectedIndex = 0;
        AddressRow.Visibility = AddressBox.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddress(object sender, SelectionChangedEventArgs e)
    {
        if (AddressBox.SelectedItem is not string address) return;
        ProjectsLink.Text = server.ProjectsLink(address);
        SceneLink.Text = server.WindowLink(address);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        // Made with the first project saved, and there may not have been one.
        Directory.CreateDirectory(server.Folder);
        Process.Start(new ProcessStartInfo(server.Folder) { UseShellExecute = true });
    }

    private void OnLinkFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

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
