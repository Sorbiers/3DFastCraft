using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using Microsoft.Win32;

namespace FastCraft3D.ViewModels;

/// <summary>
/// Open in slicer: what is on the plate, as a 3MF of its own, handed to the slicer in one step.
/// The project's file is not what is handed over. It would be the slicer's to save over, and it
/// has the hidden parts and every plate in it.
/// </summary>
public sealed partial class MainViewModel
{
    private string? slicerPath;
    private ICommand? openInSlicer;

    // What reaches outside the app, so that a test can stand in for the computer.
    internal Func<IReadOnlyList<Slicer>> FindSlicers { get; set; } = Slicers.Installed;
    internal Action<string, string>? StartSlicer { get; set; }
    internal Func<string, string, IReadOnlyList<string>, int, int?> Choose { get; set; } = ChoiceDialog.Ask;
    internal string SlicerFolder { get; set; } = SlicerCopies.DefaultFolder;

    /// <summary>The slicer last opened, remembered between sessions.</summary>
    public string? SlicerPath
    {
        get => slicerPath;
        private set
        {
            if (slicerPath == value) return;
            slicerPath = value;
            SettingsChanged?.Invoke();
        }
    }

    public ICommand OpenInSlicerCommand => openInSlicer ??= AsyncRelayCommand.Simple(
        () => OpenInSlicer(selectedOnly: false), () => Scene.Objects.Count > 0 && !LeavesTheComputerAlone && !IsBusy);

    /// <summary>Those found, and the one in use when it is none of them: a program chosen by hand.</summary>
    public IReadOnlyList<Slicer> SlicersToOffer()
    {
        var found = FindSlicers();
        return slicerPath is null || !File.Exists(slicerPath) || found.Any(s => IsAt(s, slicerPath))
            ? found
            : [.. found, new Slicer(Slicers.NameOf(slicerPath), slicerPath)];
    }

    /// <summary>The slicer to open from now on, chosen in Settings without opening it.</summary>
    public void UseSlicer(Slicer slicer) => SlicerPath = slicer.Path;

    /// <summary>A program chosen by hand, or null.</summary>
    public Slicer? PickSlicer()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose the program to open models with",
            Filter = "Programs (*.exe)|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        return dialog.ShowDialog() == true ? new Slicer(Slicers.NameOf(dialog.FileName), dialog.FileName) : null;
    }

    private static bool IsAt(Slicer slicer, string path) => string.Equals(slicer.Path, path, StringComparison.OrdinalIgnoreCase);

    /// <param name="with">The slicer to use from now on; none for the one last used, or to ask.</param>
    public async Task OpenInSlicer(bool selectedOnly, Slicer? with = null)
    {
        if (IsBusy) return;

        var subjects = selectedOnly ? Scene.Selection.ToList() : Scene.Shown.ToList();
        if (subjects.Count == 0)
        {
            Status = selectedOnly ? "Nothing is selected to open in the slicer" : "Everything is hidden - there is nothing to open in the slicer";
            return;
        }

        if ((with ?? SlicerToUse()) is not { } slicer) return;
        if (WhichPlate(subjects, slicer) is not var (chosen, plate)) return;
        subjects = chosen;

        try
        {
            if (!await MayGo(subjects, slicer)) return;

            string name = SuggestedName() + (plate is null ? "" : $" - plate {plate}") + ".3mf";
            StartWork($"Opening in {slicer.Name}");
            try
            {
                var parts = ExportComposer.ComposeForObj(subjects, by: plate is null ? default : ExportComposer.OntoPlate(subjects, PlateWidth, PlateDepth));
                var standing = subjects.Select(PrintPart.Of).ToList();
                string whole = SuggestedName();
                string folder = SlicerFolder;
                string file = await Task.Run(() =>
                {
                    SlicerCopies.CleanUp(folder, DateTime.UtcNow);
                    var blocks = Touching.Blocks(standing);
                    var named = blocks.Select(b => (NameOf(b, blocks.Count == 1), (IReadOnlyList<int>)b)).ToList();
                    return SlicerCopies.Write(folder, name, DateTime.UtcNow, path => ThreeMf.Write(path, parts, blocks: named));

                    // The assembly's name when it is one; the project's when it is all there is; or its largest part's.
                    string NameOf(List<int> block, bool all) =>
                        standing[block[0]].Assembly is { } assembly && block.All(i => standing[i].Assembly == assembly) ? assembly.Name
                        : all ? whole
                        : standing[block.MaxBy(i => standing[i].Health.VolumeCm3)].Name;
                });
                (StartSlicer ?? Start)(slicer.Path, file);
            }
            finally
            {
                EndWork();
            }

            SlicerPath = slicer.Path;
            Status = $"Opened {(subjects.Count == 1 ? subjects[0].Name : $"{subjects.Count} objects")} in {slicer.Name}";
        }
        catch (Exception ex)
        {
            Status = $"Could not open it in {slicer.Name}";
            Prompt.Show($"It could not be opened in {slicer.Name}.\n\n{ex.Message}", "Open in slicer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Start(string program, string file)
    {
        if (LeavesTheComputerAlone) throw new InvalidOperationException("Nothing is started on this computer from here.");

        var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program) ?? "" };
        start.ArgumentList.Add(file);
        using var _ = Process.Start(start);
    }

    /// <summary>The one last used while it is still there, the only one there is, or the one asked for.</summary>
    private Slicer? SlicerToUse()
    {
        // Gone when it was updated into a folder of another name, as Cura is.
        if (slicerPath is not null && File.Exists(slicerPath)) return new Slicer(Slicers.NameOf(slicerPath), slicerPath);

        var found = FindSlicers();
        if (found.Count == 1) return found[0];
        if (found.Count > 1)
            return Choose("Open in slicer", "Which slicer do you use? It is remembered, and the arrow beside the button changes it.",
                found.Select(s => s.Name).ToList(), 0) is { } picked ? found[picked] : null;

        return Prompt.Show("No slicer was found on this computer. Do you want to show where yours is?", "Open in slicer",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes ? PickSlicer() : null;
    }

    /// <summary>
    /// One plate of several. A slicer takes a 3MF that is not its own as geometry for the plate it
    /// has open, so all of them at once would land on top of each other.
    /// </summary>
    /// <returns>What to open and the plate's number, none for all of it; null when the question was put away.</returns>
    private (List<SceneObject> Objects, int? Plate)? WhichPlate(List<SceneObject> subjects, Slicer slicer)
    {
        var plates = subjects.GroupBy(o => o.Plate).OrderBy(g => g.Key).ToList();
        if (plates.Count < 2) return (subjects, null);

        var choices = plates.Select(p => $"Plate {p.Key} - {(p.Count() == 1 ? "1 object" : $"{p.Count()} objects")}")
            .Append($"All of them together - {subjects.Count} objects").ToList();
        int preset = Math.Max(0, plates.FindIndex(p => p.Key == ListPlate));
        if (Choose("Open in slicer", $"The parts are on {plates.Count} plates, and {slicer.Name} takes them one at a time. Which one?",
                choices, preset) is not { } picked) return null;

        return picked < plates.Count ? (plates[picked].ToList(), plates[picked].Key) : (subjects, null);
    }

    /// <summary>What would spoil the print is said before it goes. Overhangs are not: the slicer supports those.</summary>
    private async Task<bool> MayGo(List<SceneObject> subjects, Slicer slicer)
    {
        var parts = subjects.Select(PrintPart.Of).ToList();
        var printer = new Vector3(plateWidth, plateDepth, plateHeight);
        float angle = overhangAngle, bridge = overhangBridge, line = OverhangLine;
        var measure = unit;

        PrintCheck found;
        var stop = StartWork("Checking it will print");
        try
        {
            found = await Task.Run(() => PrintCheck.Of(parts, printer, angle, mm => $"{measure.From(mm):0.##} {measure.Label}", stop, bridge, line), stop);
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped - nothing was opened";
            return false;
        }
        finally
        {
            EndWork();
        }

        var wrong = found.Answers.Where(a => a.State == PrintState.Bad).Select(a => a.Said).ToList();
        if (wrong.Count == 0) return true;

        if (Prompt.Show($"{string.Join("\n\n", wrong)}\n\nOpen it in {slicer.Name} anyway?", "This may not print",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) return true;

        Status = "Not opened - Print check, on the Print tab, shows what to put right";
        return false;
    }
}
