using System.Windows.Threading;

namespace FastCraft3D.ViewModels;

/// <summary>
/// The status bar's messages said again in the corner of the view, where they are seen: what was done, in green for
/// five seconds, and what the tool in hand is waiting for, in blue for as long as it is.
///
/// Nothing is said here that the status bar does not say. Which of the two a message is comes from what is going on
/// when it is set - a step was just taken, a tool is out - so that the couple of hundred places that set one do
/// not each have to know. What went wrong is neither: that has had its own place over the view since before these.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan ConfirmationStays = TimeSpan.FromSeconds(5), LooseGuideStays = TimeSpan.FromSeconds(8);

    /// <summary>What is done without a step to undo: files, the clipboard, the collection.</summary>
    private static readonly string[] DoneWords =
        ["Saved ", "Opened ", "Exported ", "Copied ", "Kept version ", "Loaded ", "Recording to ", "Stopped recording", "New scene"];

    /// <summary>How a message begins that asks for something, for the tools that leave the plate free and so are never in hand.</summary>
    private static readonly string[] GuideWords = ["Click ", "Drag ", "Point at ", "Slide ", "Pick ", "Press ", "Hold "];

    private bool showConfirmations = true, showGuides = true;
    private string confirmation = "", guide = "";
    private DispatcherTimer? confirmationTimer, guideTimer;

    /// <summary>How many messages there have been, and which of them was the running reading of a drag.</summary>
    private int said, saidLive = -1;
    private long saidAt;

    /// <summary>A step was taken and what there is to say of it is still to come.</summary>
    private bool stepping;

    /// <summary>Whether what was done is said again over the view. An option in Settings.</summary>
    public bool ShowConfirmations
    {
        get => showConfirmations;
        set
        {
            if (showConfirmations == value) return;
            Set(ref showConfirmations, value);
            if (!value) Confirmation = "";
            SettingsChanged?.Invoke();
        }
    }

    /// <summary>Whether what a tool asks for is said again over the view. An option in Settings.</summary>
    public bool ShowGuides
    {
        get => showGuides;
        set
        {
            if (showGuides == value) return;
            Set(ref showGuides, value);
            Guide = value && IsToolInHand && !IsWarning(status) ? status : "";
            SettingsChanged?.Invoke();
        }
    }

    public string Confirmation
    {
        get => confirmation;
        private set
        {
            Set(ref confirmation, value);
            Raise(nameof(HasConfirmation));
        }
    }

    public bool HasConfirmation => confirmation.Length > 0;

    public string Guide
    {
        get => guide;
        private set
        {
            Set(ref guide, value);
            Raise(nameof(HasGuide));
        }
    }

    public bool HasGuide => guide.Length > 0;

    /// <summary>The status while something is being dragged: it changes with every move of the pointer, and is worth confirming only once let go.</summary>
    public string LiveStatus
    {
        set
        {
            saidLive = said + 1;
            Status = value;
        }
    }

    private void WireMessages() => Undo.Stepped += label =>
    {
        // A session being written out goes through every step there is. Not asked here whether to show them: what is
        // said of a step is no guide either way.
        if (stepping || sessionPaused) return;

        stepping = true;
        int before = said;
        bool live = saidLive == said;

        // Once whatever took the step has said what it did, which most do just after taking it. One that says nothing
        // is called what Undo calls it.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            stepping = false;
            string what = said > before || live ? status : label;
            saidLive = -1;
            if (what.Length > 0 && !IsWarning(what)) Confirm(what);
        });
    };

    /// <summary>Every message the status bar is given comes by here.</summary>
    private void SayAgain(string message)
    {
        said++;
        saidAt = Environment.TickCount64;
        if (string.IsNullOrEmpty(message) || IsWarning(message) || said == saidLive) return;

        if (DoneWords.Any(w => message.StartsWith(w, StringComparison.Ordinal)) || message.Contains("your collection", StringComparison.Ordinal)) Confirm(message);
        else if (stepping || isBusy) return;
        else if (IsToolInHand) Guiding(message, null);
        else if (GuideWords.Any(w => message.StartsWith(w, StringComparison.Ordinal))) Guiding(message, LooseGuideStays);
    }

    /// <summary>A tool was taken up or put down.</summary>
    private void ToolTakenUpOrPutDown()
    {
        if (!IsToolInHand)
        {
            Guiding("", null);
            return;
        }

        // Some say what they want before they are out and some after. What was said this moment is the tool's.
        if (guide.Length == 0 && Environment.TickCount64 - saidAt < 100 && status.Length > 0 && !stepping && !isBusy && !IsWarning(status)) Guiding(status, null);
        else guideTimer?.Stop();
    }

    private void Confirm(string message)
    {
        if (!showConfirmations) return;
        Confirmation = message;
        Start(ref confirmationTimer, ConfirmationStays, () => Confirmation = "");
    }

    /// <param name="stays">How long; null for as long as the tool is out.</param>
    private void Guiding(string message, TimeSpan? stays)
    {
        guideTimer?.Stop();
        Guide = showGuides ? message : "";
        if (stays is { } time && HasGuide) Start(ref guideTimer, time, () => Guide = "");
    }

    /// <summary>From the start again each time, so a message is up for its whole time however soon it follows another.</summary>
    private static void Start(ref DispatcherTimer? timer, TimeSpan after, Action then)
    {
        timer?.Stop();
        var next = timer = new DispatcherTimer { Interval = after };
        next.Tick += (_, _) =>
        {
            next.Stop();
            then();
        };
        next.Start();
    }
}
