using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;

namespace FastCraft3D.ViewModels;

/// <summary>How what was asked for went: done, not done with nothing the worse for it, or gone wrong.</summary>
public enum SayingKind { Done, Warning, Error }

/// <summary>One message over the view, until its time is up or it is closed.</summary>
public sealed class Saying(string text, SayingKind kind, Action<Saying> close)
{
    public string Text { get; } = text;
    public SayingKind Kind { get; } = kind;
    public ICommand CloseCommand => RelayCommand.Simple(() => close(this));

    internal DispatcherTimer? Timer { get; set; }
}

/// <summary>
/// The status bar's messages said again in the corner of the view, where they are seen. What came of something stands
/// there for ten seconds, one under another: green when it was done, orange when it was not and nothing is the worse
/// for it, red when it went wrong. What the tool in hand is waiting for is in blue above them, for as long as it is.
///
/// Nothing is said here that the status bar does not say. Which of them a message is comes from its words and from what is
/// going on when it is set - a step was just taken, a tool is out - so that the three hundred places that set one do
/// not each have to know.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan SayingStays = TimeSpan.FromSeconds(10), LooseGuideStays = TimeSpan.FromSeconds(8);

    /// <summary>More than this at once is a wall over the plate; the oldest goes.</summary>
    private const int MostSayings = 5;

    /// <summary>Words that say something broke, and those that say something was left alone. Of a message with both, nothing changed is what counts.</summary>
    private static readonly string[] ErrorWords = ["failed", "could not"];

    private static readonly string[] WarningWords =
        ["nothing was", "cannot", "can't", "would not", "no room", "is not a", "not closed", "too small", "too big", "too short", "is locked", "are locked",
         "came apart", "still in ", "do not touch", "not quite", "unprintable", "came out empty", "removed everything", "changed nothing", "not there any more",
         "was not ", "already as lean", "no geometry", "no filled shape", "not one of the walls", "there is nothing", "far apart"];

    private static readonly string[] WarningStarts = ["Nothing ", "Not ", "Left the face", "Left as it was", "No "];

    /// <summary>Begin or read like a refusal, and are none.</summary>
    private static readonly string[] NoWarnings = ["Nothing needs repairing", "No recent projects"];

    /// <summary>Whether a message says something was not done, and how badly; null for any other.</summary>
    internal static SayingKind? KindOf(string? message)
    {
        if (string.IsNullOrEmpty(message) || NoWarnings.Any(w => message.StartsWith(w, StringComparison.Ordinal))) return null;

        bool Has(string word) => message.Contains(word, StringComparison.OrdinalIgnoreCase);
        bool unchanged = Has("nothing was ") || Has("left as it was");
        if (!unchanged && ErrorWords.Any(Has)) return SayingKind.Error;
        return unchanged || ErrorWords.Any(Has) || WarningWords.Any(Has) || WarningStarts.Any(w => message.StartsWith(w, StringComparison.Ordinal)) ? SayingKind.Warning : null;
    }

    private static bool IsWarning(string? message) => KindOf(message) is not null;

    /// <summary>What is done without a step to undo: files, the clipboard, the collection.</summary>
    private static readonly string[] DoneWords =
        ["Saved ", "Opened ", "Exported ", "Copied ", "Kept version ", "Loaded ", "Recording to ", "Stopped recording", "New scene", "Nothing needs repairing"];

    /// <summary>How a message begins that asks for something, for the tools that leave the plate free and so are never in hand.</summary>
    private static readonly string[] GuideWords = ["Click ", "Drag ", "Point at ", "Slide ", "Pick ", "Press ", "Hold "];

    private bool showConfirmations = true, showGuides = true;
    private string guide = "";
    private DispatcherTimer? guideTimer;
    private bool wasInHand;

    /// <summary>How many messages there have been, and which of them was the running reading of a drag.</summary>
    private int said, saidLive = -1;
    private long saidAt;

    /// <summary>A step was taken and what there is to say of it is still to come.</summary>
    private bool stepping;

    /// <summary>Whether what was done is said again over the view. An option in Settings; what was not done always is.</summary>
    public bool ShowConfirmations
    {
        get => showConfirmations;
        set
        {
            if (showConfirmations == value) return;
            Set(ref showConfirmations, value);
            if (!value) foreach (var one in Sayings.Where(s => s.Kind == SayingKind.Done).ToList()) Close(one);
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

    /// <summary>What came of the last things asked for, the latest at the bottom.</summary>
    public ObservableCollection<Saying> Sayings { get; } = [];

    /// <summary>The latest of them that was not done, for the browser, which shows it its own way.</summary>
    public string Notice => Sayings.LastOrDefault(s => s.Kind != SayingKind.Done)?.Text ?? "";

    public bool HasNotice => Notice.Length > 0;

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
            if (what.Length > 0 && !IsWarning(what)) Tell(what, SayingKind.Done);
        });
    };

    /// <summary>Every message the status bar is given comes by here.</summary>
    private void SayAgain(string message)
    {
        said++;
        saidAt = Environment.TickCount64;
        if (string.IsNullOrEmpty(message) || said == saidLive) return;
        if (KindOf(message) is { } kind)
        {
            Tell(message, kind);
            return;
        }

        if (DoneWords.Any(w => message.StartsWith(w, StringComparison.Ordinal)) || message.Contains("your collection", StringComparison.Ordinal)) Tell(message, SayingKind.Done);
        else if (stepping || isBusy) return;
        else if (IsToolInHand) Guiding(message, null);
        else if (GuideWords.Any(w => message.StartsWith(w, StringComparison.Ordinal))) Guiding(message, LooseGuideStays);
    }

    /// <summary>A tool was taken up or put down.</summary>
    private void ToolTakenUpOrPutDown()
    {
        // Another tool, another matter: what came of the last one goes.
        if (IsToolInHand && !wasInHand) foreach (var one in Sayings.ToList()) Close(one);
        wasInHand = IsToolInHand;

        if (!IsToolInHand)
        {
            Guiding("", null);
            return;
        }

        // Some say what they want before they are out and some after. What was said this moment is the tool's.
        if (guide.Length == 0 && Environment.TickCount64 - saidAt < 100 && status.Length > 0 && !stepping && !isBusy && !IsWarning(status)) Guiding(status, null);
        else guideTimer?.Stop();
    }

    /// <summary>Puts a message up, under those already there. The same again only starts its time over.</summary>
    private void Tell(string message, SayingKind kind)
    {
        if (kind == SayingKind.Done && !showConfirmations) return;

        if (Sayings.FirstOrDefault(s => s.Text == message && s.Kind == kind) is { } again) Close(again);
        while (Sayings.Count >= MostSayings) Close(Sayings[0]);

        var saying = new Saying(message, kind, Close);
        saying.Timer = new DispatcherTimer { Interval = SayingStays };
        saying.Timer.Tick += (_, _) => Close(saying);
        saying.Timer.Start();
        Sayings.Add(saying);
        Raise(nameof(Notice));
        Raise(nameof(HasNotice));
    }

    private void Close(Saying saying)
    {
        saying.Timer?.Stop();
        if (!Sayings.Remove(saying)) return;
        Raise(nameof(Notice));
        Raise(nameof(HasNotice));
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
