using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>What the feedback is about, and what goes with it. It opens a page in the browser; nothing is sent from here.</summary>
public partial class FeedbackDialog : Window
{
    private readonly string windows = Feedback.WindowsName(Environment.OSVersion.Version);
    private readonly string mode;

    /// <param name="mode">Beginner, Classic or Advanced.</param>
    /// <param name="aboutCrash">Opened to report a crash, so its details are ticked already.</param>
    public FeedbackDialog(string mode, bool aboutCrash = false)
    {
        this.mode = mode;
        InitializeComponent();

        string? crash = Feedback.LastCrash(Feedback.CrashLog, DateTime.UtcNow, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        CrashText.Text = crash ?? "";
        WithCrash.IsChecked = aboutCrash && crash is not null;

        // For a problem alone: nobody has an idea about a crash.
        void ShowCrash() => CrashPart.Visibility = crash is not null && Problem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Problem.Checked += (_, _) => ShowCrash();
        Problem.Unchecked += (_, _) => ShowCrash();
        ShowCrash();

        AddedLine.Text = $"The page opens in your browser with this filled in: version {ViewModels.MainViewModel.Version}, "
                         + $"Windows {windows}, {mode} mode. Nothing is sent until you press Send there, and your model is not attached.";
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        bool crash = CrashPart.IsVisible && WithCrash.IsChecked == true;
        if (crash)
        {
            // Another program can hold the clipboard; the page is still worth opening without it.
            try { Clipboard.SetText(CrashText.Text); }
            catch (System.Runtime.InteropServices.COMException) { crash = false; }
        }

        var kind = Idea.IsChecked == true ? FeedbackKind.Idea : Question.IsChecked == true ? FeedbackKind.Question : FeedbackKind.Problem;
        Open(Feedback.Address(kind, ViewModels.MainViewModel.Version, windows, mode, crash));
        DialogResult = true;
    }

    private void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        Open(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    // UseShellExecute, or .NET tries to run the address as a program and throws.
    private static void Open(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
}
