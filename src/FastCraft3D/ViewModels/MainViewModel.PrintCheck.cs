using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;

namespace FastCraft3D.ViewModels;

/// <summary>One line of the Print check panel.</summary>
/// <param name="Fix">What its button says; empty when there is nothing one press would do.</param>
public sealed record PrintRow(string Title, string Said, PrintState State, string Fix, string FixTip, ICommand DoFix, ICommand Select, bool HasParts)
{
    public bool HasFix => Fix.Length > 0;
    public string Mark => State == PrintState.Good ? "\u2713" : "!";
    public string Colour => ColourOf(State);

    /// <summary>For a screen reader, which sees neither the mark nor its colour.</summary>
    public string Spoken => $"{Title}: {State switch { PrintState.Good => "good", PrintState.Look => "worth a look", _ => "to be put right" }}. {Said}";

    public static string ColourOf(PrintState state) =>
        View.Theme.IsDark
            ? state switch { PrintState.Good => "#FF6CC57C", PrintState.Look => "#FFF0B050", _ => "#FFF28B82" }
            : state switch { PrintState.Good => "#FF2E8B3D", PrintState.Look => "#FFB86E00", _ => "#FFC8321F" };
}

/// <summary>
/// The Print check panel. It stands nothing down, like Overhangs, and stays open while what it found
/// is put right: each change to the plate has it look again.
/// </summary>
public sealed partial class MainViewModel
{
    private bool isPrintCheckOpen;
    private bool isPrintChecking;
    private string printVerdict = "";
    private string printVerdictColour = PrintRow.ColourOf(PrintState.Good);
    private PrintState printVerdictState = PrintState.Good;
    private IReadOnlyList<PrintRow> printRows = [];
    private PrintCheck? printCheck;
    private CancellationTokenSource? printCheckWork;
    private ICommand? closePrintCheck;

    public bool IsPrintCheckOpen
    {
        get => isPrintCheckOpen;
        set
        {
            if (isPrintCheckOpen == value) return;
            Set(ref isPrintCheckOpen, value);
            if (value)
            {
                _ = CheckPrint(TimeSpan.Zero);
                return;
            }
            printCheckWork?.Cancel();
            ShowPrintCheck(null, "", PrintState.Good);
        }
    }

    public ICommand ClosePrintCheckCommand => closePrintCheck ??= RelayCommand.Simple(() => IsPrintCheckOpen = false);

    /// <summary>What it comes to, over the lines.</summary>
    public string PrintVerdict { get => printVerdict; private set => Set(ref printVerdict, value); }

    public string PrintVerdictColour { get => printVerdictColour; private set => Set(ref printVerdictColour, value); }

    /// <summary>Whether it is looking again, and what is shown is from before the last change.</summary>
    public bool IsPrintChecking { get => isPrintChecking; private set => Set(ref isPrintChecking, value); }

    public IReadOnlyList<PrintRow> PrintRows { get => printRows; private set => Set(ref printRows, value); }

    private void WirePrintCheck()
    {
        Undo.Changed += PrintCheckAgain;
        Scene.Objects.CollectionChanged += (_, _) => PrintCheckAgain();
        PropertyChanged += (_, e) =>
        {
            // AnyHidden is raised whenever something is hidden, shown, locked or unlocked, changed or not.
            if (e.PropertyName is nameof(PlateWidth) or nameof(PlateDepth) or nameof(PlateHeight) or nameof(OverhangAngle) or nameof(OverhangBridge) or nameof(IgnoreSmallOverhangs) or nameof(Printer) or nameof(AnyHidden) or nameof(Unit))
                PrintCheckAgain();
            else if (e.PropertyName is nameof(ShowOverhangs) && printCheck is { } known) PrintRows = RowsOf(known);
        };
    }

    private void PrintCheckAgain()
    {
        if (isPrintCheckOpen) _ = CheckPrint(TimeSpan.FromMilliseconds(250));
    }

    /// <param name="after">How long to wait first: a command raises several changes, and only the last is worth looking at.</param>
    internal async Task CheckPrint(TimeSpan after)
    {
        printCheckWork?.Cancel();
        var work = printCheckWork = new CancellationTokenSource();
        var stop = work.Token;
        IsPrintChecking = true;
        try
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, stop);

            var parts = Scene.Shown.Select(PrintPart.Of).ToList();
            int hidden = Scene.Objects.Count - parts.Count;
            var printer = new Vector3(plateWidth, plateDepth, plateHeight);
            float angle = overhangAngle, bridge = overhangBridge, line = OverhangLine;
            var measure = unit;

            // Away from the window: whether parts rest on each other is measured between their surfaces.
            var found = await Task.Run(() => PrintCheck.Of(parts, printer, angle, mm => $"{measure.From(mm):0.##} {measure.Label}", stop, bridge, line), stop);
            if (stop.IsCancellationRequested) return;

            int wrong = found.Answers.Count(a => a.State == PrintState.Bad);
            string verdict = found.Answers.Count == 0 ? "There is nothing on the plate to check."
                : wrong > 0 ? $"Not ready yet - {(wrong == 1 ? "one thing" : $"{wrong} things")} to put right."
                : found.State == PrintState.Look ? "It will print - see what is marked first."
                : "Ready to print.";
            if (hidden > 0) verdict += hidden == 1 ? " One hidden part is left out." : $" {hidden} hidden parts are left out.";
            ShowPrintCheck(found, verdict, found.State);
        }
        catch (OperationCanceledException) { /* asked again since, or closed */ }
        catch (Exception ex)
        {
            ShowPrintCheck(null, $"This could not be checked: {ex.Message}", PrintState.Bad);
        }
        finally
        {
            if (printCheckWork == work) IsPrintChecking = false;
        }
    }

    private void ShowPrintCheck(PrintCheck? found, string verdict, PrintState state)
    {
        printCheck = found;
        PrintVerdict = verdict;
        printVerdictState = state;
        PrintVerdictColour = PrintRow.ColourOf(state);
        PrintRows = found is null ? [] : RowsOf(found);
    }

    private List<PrintRow> RowsOf(PrintCheck found) => found.Answers.Select(answer =>
    {
        var (title, fix, tip, act) = answer.Concern switch
        {
            PrintConcern.Closed => ("Closed", "Repair", "Mend these parts", (Action)(() => RepairThese(answer.Parts))),
            PrintConcern.OnPlate => ("On the plate", found.Lifts.Count > 0 ? "Drop to plate" : "",
                "Stand them on the plate. Parts that touch, or are an assembly, move together.", () => SetOnPlate(found.Lifts)),
            // One part that is too big, and not only in the wrong place, can be cut to fit.
            PrintConcern.Fits when answer.State == PrintState.Bad && IsAdvancedMode && answer.Parts is [var whole] && whole.WorldBounds.Size is var size
                && SplitToFit.Many(size, new Vector3(plateWidth, plateDepth, plateHeight)) =>
                ("Fits the printer", "Split to fit", "Cut it into pieces that fit, with pins to line them up", () => { if (SelectThese(answer.Parts)) SplitToFitCommand.Execute(null); }),
            PrintConcern.Fits => ("Fits the printer", "Printable area", "Look at the size of the printable area, and set it to your printer's", () => IsGridPanelOpen = true),
            _ => ("Overhangs", showOverhangs ? "" : "Mark them", "Color the faces that lean out too far, and set the angle", () => ShowOverhangs = true),
        };
        bool good = answer.State == PrintState.Good;
        return new PrintRow(title, answer.Said, answer.State, good ? "" : fix, tip,
            RelayCommand.Simple(act, () => NothingInHand), RelayCommand.Simple(() => SelectThese(answer.Parts), () => NothingInHand), answer.Parts.Count > 0);
    }).ToList();

    private bool SelectThese(IReadOnlyList<SceneObject> parts)
    {
        var chosen = parts.Where(o => Scene.Objects.Contains(o) && o.CanBeSelected).ToList();
        if (chosen.Count == 0)
        {
            Status = "They are locked - unlock them to select or change them";
            return false;
        }

        Scene.ClearSelection();
        foreach (var o in chosen) o.IsSelected = true;
        RefreshSelection();
        return true;
    }

    /// <summary>Repair works on the selection - or, with none, on everything, which is not what was pressed.</summary>
    private void RepairThese(IReadOnlyList<SceneObject> parts)
    {
        if (SelectThese(parts)) RepairCommand.Execute(null);
    }

    /// <summary>
    /// Stands what is off the plate on it. Not the Align tab's Drop to plate, which sets each part
    /// down by itself: the roof of a house that is too low would have gone down beside its walls.
    /// </summary>
    private void SetOnPlate(IReadOnlyDictionary<SceneObject, float> lifts)
    {
        var parts = lifts.Keys.Where(Scene.Objects.Contains).ToList();
        var before = parts.Select(TransformState.Capture).ToList();
        foreach (var o in parts) o.Position = o.Position with { Z = o.Position.Z + lifts[o] };

        if (TransformCommand.CreateIfChanged("Drop to plate", parts, before) is { } step) Undo.Execute(step);
        RefreshSelection();
        Status = parts.Count == 1 ? $"{parts[0].Name} stands on the plate" : $"{parts.Count} objects set on the plate";
    }
}
