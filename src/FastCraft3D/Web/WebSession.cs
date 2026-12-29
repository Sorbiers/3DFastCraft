using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Drawings;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;
using FastCraft3D.ViewModels;

namespace FastCraft3D.Web;

/// <summary>A scene in a line, for the list of those that are open.</summary>
internal sealed record WebScene(int Parts, IReadOnlyList<(string Id, string Name)> People);

/// <summary>
/// One scene and the browsers looking at it.
///
/// A scene has a view model of its own on a thread of its own, as each of the tests does: the view
/// model is not safe from two threads, and on one shared thread somebody's heavy texture would hold
/// up everybody. The scene in the app's window is the exception, and runs on the window's thread.
///
/// Each client has its own selection, but the tools work on the scene's one. So a client's is put
/// on the scene just before what it asked for is done, and read back after. In the window's scene
/// there is only the one, because the person at the window would see theirs jump about.
/// </summary>
internal sealed class WebSession
{
    private const int MostClients = 12;

    /// <summary>
    /// How long after the last change a scene is saved, and how long it is put off at most. Nobody
    /// is asked to save: the one this is for closes the lid and goes.
    /// </summary>
    private static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(5), PutOffAtMost = TimeSpan.FromSeconds(60);

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>What a client may ask for by name. Nothing here asks in a window of its own, which would open where nobody is.</summary>
    private static readonly Dictionary<string, Func<MainViewModel, ICommand>> Commands = new()
    {
        ["insert"] = m => m.InsertCommand,
        ["custom"] = m => m.InsertCustomCommand,
        ["sketch"] = m => m.BeginSketchCommand,
        ["splitconnect"] = m => m.BeginSplitWithConnectorsCommand,
        ["connect"] = m => m.BeginConnectCommand,
        ["studs"] = m => m.BeginEngraveCommand,
        ["surface"] = m => m.BeginSurfaceInfoCommand,
        ["text"] = m => m.InsertTextCommand,
        ["copy"] = m => m.CopyCommand,
        ["cut"] = m => m.CutCommand,
        ["paste"] = m => m.PasteCommand,
        ["duplicate"] = m => m.DuplicateCommand,
        ["delete"] = m => m.DeleteCommand,
        ["settle"] = m => m.AlignToPlateCommand,
        ["dropdown"] = m => m.DropDownCommand,
        ["mirror"] = m => m.MirrorCommand,
        ["measure"] = m => m.BeginMeasureCommand,
        ["simplify"] = m => m.SimplifyCommand,
        ["split"] = m => m.BeginSplitCommand,
        ["emboss"] = m => m.BeginEmbossCommand,
        ["extrude"] = m => m.BeginExtrudeCommand,
        ["boolean"] = m => m.BooleanCommand,
        ["subtract"] = m => m.BeginSubtractCommand,
        ["hollow"] = m => m.HollowCommand,
        ["texture"] = m => m.BeginTextureCommand,
        ["cladding"] = m => m.BeginMasonryCommand,
        ["colour"] = m => m.SetColourCommand,
        ["group"] = m => m.GroupCommand,
        ["ungroup"] = m => m.UngroupCommand,
        ["selectall"] = m => m.SelectAllCommand,
        ["deselect"] = m => m.DeselectAllCommand,
        ["invert"] = m => m.InvertSelectionCommand,
        ["undo"] = m => m.UndoCommand,
        ["redo"] = m => m.RedoCommand,
        ["lay"] = m => m.BeginLayCommand,
        ["bestface"] = m => m.BestFaceCommand,
        ["alignface"] = m => m.BeginAlignFaceCommand,
        ["centreface"] = m => m.BeginCentreFaceCommand,
        ["fitbed"] = m => m.FitToBedCommand,
        ["distribute"] = m => m.DistributeOnBedCommand,
        ["align"] = m => m.AlignCommand,
        ["pivot"] = m => m.SetPivotCommand,
        ["pivotcentre"] = m => m.PivotToCentreCommand,
        ["round"] = m => m.RoundCommand,
        ["twist"] = m => m.TwistCommand,
        ["taper"] = m => m.TaperCommand,
        ["bend"] = m => m.BendCommand,
        ["grow"] = m => m.GrowShrinkCommand,
        ["stretch"] = m => m.StretchCommand,
        ["trim"] = m => m.TrimCommand,
        ["fillup"] = m => m.FillUpCommand,
        ["hole"] = m => m.InsertHoleCommand,
        ["edithole"] = m => m.BeginEditHoleCommand,
        ["keyhole"] = m => m.BeginWallMountCommand,
        ["repair"] = m => m.RepairCommand,
        ["rebuild"] = m => m.RebuildCommand,
        ["melt"] = m => m.MeltCommand,
        // What it took the place of, for a model that knows the app from before.
        ["smooth"] = m => m.MeltCommand,
        ["fuse"] = m => m.FuseCommand,
        ["printable"] = m => m.PrintableCommand,
        ["repeat"] = m => m.RepeatCommand,
        ["hull"] = m => m.HullCommand,
        ["mould"] = m => m.MouldCommand,
        ["voronoi"] = m => m.VoronoiCommand,
        ["splitfit"] = m => m.SplitToFitCommand,
        ["sprue"] = m => m.KitSprueCommand,
        ["cornertabs"] = m => m.CornerTabsCommand,
        ["fitcheck"] = m => m.FitCheckCommand,
        ["editpart"] = m => m.EditGeneratedCommand,
        ["toaxes"] = m => m.AlignToAxesCommand,
        ["plate"] = m => m.SetPlateCommand,
        ["filament"] = m => m.SetFilamentCommand,
        ["assemble"] = m => m.AssembleCommand,
        ["leaveassembly"] = m => m.LeaveAssemblyCommand,
        ["reassemble"] = m => m.ReassembleCommand,
        ["updateassembly"] = m => m.UpdateAssemblyCommand,
        ["showall"] = m => m.ShowAllCommand,
        ["hideall"] = m => m.HideAllCommand,
        ["hideselection"] = m => m.HideSelectionCommand,
        ["showonly"] = m => m.ShowOnlySelectionCommand,
        ["swaphidden"] = m => m.SwapHiddenCommand,
        ["lockall"] = m => m.LockAllCommand,
        ["unlockall"] = m => m.UnlockAllCommand,
        ["lockselection"] = m => m.LockSelectionCommand,
        ["swaplocked"] = m => m.SwapLockedCommand
    };

    /// <summary>Those that hide and lock. No step to undo is made, so nothing else says that there is something to save.</summary>
    private static readonly HashSet<string> HideOrLock =
        ["showall", "hideall", "hideselection", "showonly", "swaphidden", "lockall", "unlockall", "lockselection", "swaplocked"];

    /// <remarks>
    /// Without terrain: it is read from a LiDAR file on this PC, gigabytes that a browser or a
    /// model has no way to hand over, so offering it there only led to a refusal. Without the house from a
    /// plan as well: it is a window with a picture to click on, and a browser is shown panels of numbers.
    /// </remarks>
    internal static IReadOnlyList<Generator> Library { get; } = GeneratorRegistry.All
        .Where(g => g.Listed && g is not Generators.Lithophanes.IOpensTool { Tool: "terrain" or "house-plan" }).ToList();

    private static readonly string[] Colours =
        ["#E8813A", "#8E63D6", "#4FC79A", "#D6455C", "#45BFD6", "#E87BA8", "#7ACB4F", "#EFD34D"];

    /// <summary>In every mesh's name, so a browser's copy from an earlier run is never taken for one of this run's.</summary>
    private static readonly string ThisRun = WebOptions.Token(3);
    private static long meshes;

    private readonly MainViewModel model;
    private readonly Dispatcher thread;
    private readonly List<WebClient> clients = [];
    private readonly ConditionalWeakTable<Mesh, string> meshNames = new();
    private readonly ConditionalWeakTable<Assembly, string> assemblyNames = new();
    private int assembliesNamed;
    private readonly Dictionary<string, WeakReference<Mesh>> meshesByName = [];
    private readonly HashSet<SceneObject> watched = [];

    /// <summary>Who has the tool open. Null with one open means it was opened at the app's window.</summary>
    private WebClient? toolOwner;

    /// <summary>Whose work is running, and so whose what it leaves selected will be.</summary>
    private WebClient? worker;

    private Mesh? preview;
    private bool previewStale;
    private bool telling;
    private int joined;

    private readonly WebProjects? projects;
    private readonly DispatcherTimer? saving;

    /// <summary>When the first change not yet saved was made, so that one after another does not put saving off for ever.</summary>
    private DateTime? unsavedSince;

    /// <summary>The file as this scene last left it. Anything else there now is somebody else's.</summary>
    private DateTime? fileWritten;

    private string? saveTrouble;
    private bool closed;

    /// <summary>Pictures and drawings a browser has sent for a tool to work from, not taken yet. They stay on disk while the scene is open.</summary>
    private readonly List<string> offered = [];

    /// <summary>Whose request is being done, to ask for a file if it turns out to want one.</summary>
    private WebClient? asker;

    /// <summary>
    /// Whose request is being done just now, until it has settled. What is done meanwhile by a hand at
    /// the app's window is nobody's here - see <see cref="TakeBack"/>.
    /// </summary>
    private WebClient? doing;
    private int within;
    private Trail? trail;

    /// <summary>Where a tool's panel is opened for a scene that has no window to open it in.</summary>
    private WebPanel.Stage? stage;

    /// <summary>While a panel is open. It changes by itself - a preview finished, a line about the size - and tells nobody.</summary>
    private readonly DispatcherTimer reading = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string lastRead = "";

    private WebSession(MainViewModel model, bool ofWindow, WebProjects? projects = null, string? project = null, string inside = "")
    {
        this.model = model;
        this.projects = projects;
        OfWindow = ofWindow;
        thread = Dispatcher.CurrentDispatcher;

        model.PropertyChanged += OnModelChanged;
        model.SelectionChanged += Changed;
        model.Undo.Changed += () => { Unsaved(); Changed(); };
        model.Undo.Executed += step => { if (trail is { } kept && doing == kept.Client) kept.Steps.Add(step); if (answer is { } said && doing == said.Client) said.Steps.Add(step); };
        model.Undo.Trimmed += () => { if (trail is { Steps: [var first, ..] } kept && !model.Undo.History.Contains(first)) kept.Lost = true; };
        model.Scene.Objects.CollectionChanged += (_, _) => { Watch(); Changed(); };
        Watch();
        reading.Tick += (_, _) => ReadPanel();
        // Neither is a property of the model's: a keyhole moved, a face pointed at.
        model.WallMountChanged += () => { previewStale = true; Changed(); };
        model.SurfaceInfoChanged += () => { previewStale = true; Changed(); };
        model.EditHoleChanged += () => { previewStale = true; Changed(); };

        // A dialog closed with nothing done changes nothing else, so without this the browsers
        // would go on waiting for it.
        if (ofWindow)
        {
            ComponentDispatcher.EnterThreadModal += (_, _) => Changed();
            ComponentDispatcher.LeaveThreadModal += (_, _) => Changed();
        }

        if (projects is null) return;

        saving = new DispatcherTimer { Interval = QuietFor };
        saving.Tick += (_, _) => Save();
        // The bed the app was last used with, until a project says otherwise. The rest of what it
        // remembers is about its own window.
        if (LocalSettings.Load() is { PlateWidth: > 0, PlateDepth: > 0, PlateHeight: > 0 } remembered)
        {
            model.PlateWidth = remembered.PlateWidth;
            model.PlateDepth = remembered.PlateDepth;
            model.PlateHeight = remembered.PlateHeight;
            model.RememberPrinterModel(remembered.PrinterModel);
        }
        if (project is null)
        {
            Project = projects.Free(WebProjects.In(inside, ProjectNames.Suggest()));
            return;
        }

        var objects = projects.Load(project, out var settings);
        if (settings is { } kept) model.ApplySettings(kept);
        foreach (var o in objects) model.Scene.Objects.Add(o);
        model.Undo.Clear();
        model.RefreshSelection();
        Project = project;
        fileWritten = projects.Written(project);
        saving.Stop();
        unsavedSince = null;
    }

    public string Id { get; } = WebOptions.Token(6);
    public bool OfWindow { get; }

    /// <summary>What it is saved as, or will be: a scene has a name before it has a file. Null for the window's, which the app saves.</summary>
    public string? Project { get; private set; }

    public bool IsUnsaved => unsavedSince is not null;

    /// <summary>How it stood last, to be read from any thread.</summary>
    public WebScene Now { get; private set; } = new(0, []);

    private void Count() => Now = new(model.Scene.Objects.Count, clients.Select(c => (c.Id, c.Name)).ToList());

    /// <summary>When the last browser left, or null while there is one.</summary>
    public DateTime? IdleSince { get; private set; } = DateTime.UtcNow;

    /// <param name="shelf">Where it is saved from a browser while it has no file of its own.</param>
    public static WebSession OfTheWindow(MainViewModel window, WebProjects shelf) => new(window, ofWindow: true) { shelf = shelf };

    private WebProjects? shelf;

    /// <summary>A new scene, or a project's. Fails as reading the project does.</summary>
    /// <param name="inside">The folder a new one is to be kept in.</param>
    /// <param name="model">A model in the folder for a new one to start from.</param>
    public static Task<WebSession> New(WebProjects projects, string? project = null, string inside = "", string? model = null)
    {
        var made = new TaskCompletionSource<WebSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            WebSession session;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                session = new WebSession(new MainViewModel { LeavesTheComputerAlone = true }, ofWindow: false, projects, project, inside);
                Prompt.Elsewhere = session.AnswerPrompt;
                ToolPanel.Host = session.HostPanel;
                FilePicker.Elsewhere = session.FilesFor;
                if (model is not null && projects.ModelAt(model) is { } path)
                {
                    session.Project = projects.Free(WebProjects.In(inside, Path.GetFileNameWithoutExtension(path)));
                    session.model.ImportFiles([path]);
                }
            }
            catch (Exception ex)
            {
                made.SetException(ex);
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                return;
            }

            // One scene's fault is not to take the app and everybody else's scene down with it.
            session.thread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                session.TellAll("Something went wrong: " + e.Exception.Message);
                session.Changed();
            };

            made.SetResult(session);
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Web scene" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return made.Task;
    }

    /// <summary>Saves what is unsaved and ends the scene's thread. The window's scene is the app's to keep.</summary>
    public async Task Close()
    {
        if (closed) return;
        closed = true;
        if (OfWindow)
        {
            ClearDesk();
            return;
        }

        // Put down first, and the rest only when its command has come back from waiting on it: what a
        // tool shows while it is open is on the plate as any part is, and would be saved with them.
        await thread.InvokeAsync(PutToolDown).Task.ConfigureAwait(false);
        await thread.InvokeAsync(() =>
        {
            Save();
            stage?.Dispose();
            ClearDesk();
            thread.BeginInvokeShutdown(DispatcherPriority.Send);
        }).Task.ConfigureAwait(false);
    }

    private void ClearDesk()
    {
        try { if (Directory.Exists(Desk)) Directory.Delete(Desk, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for Windows to clear */ }
    }

    // --- The tools' panels -------------------------------------------------------------

    /// <summary>The folder what a browser sends for a tool is kept in.</summary>
    public string Desk { get; } = Path.Combine(Path.GetTempPath(), "3DFastCraft-web", $"desk-{Guid.NewGuid():N}");

    public Task Offer(string path) => On(() => { offered.Add(path); return true; });

    /// <summary>
    /// A tool wants a file. What the browser has sent is taken; when it has sent nothing it is asked to,
    /// the tool is told there is none, and the browser asks for the same thing again once it has.
    /// </summary>
    private string[]? FilesFor(string filter, bool several)
    {
        if (offered.Count > 0)
        {
            var taken = several ? offered.ToArray() : [offered[^1]];
            offered.Clear();
            return taken;
        }
        var kinds = filter.Split('|').Where((_, i) => i % 2 == 1).SelectMany(p => p.Split(';'))
            .Select(p => p.TrimStart('*')).Where(p => p.Length > 1 && !p.Contains('*')).Distinct();
        asker?.Tell(new { t = "files", accept = string.Join(',', kinds), several });
        return null;
    }

    /// <summary>
    /// Does what a client asked with the files it sent to hand. In the window's scene only for what is
    /// done at once: somebody at the window asking for a file is to get the dialog.
    /// </summary>
    private void For(WebClient client, Action work)
    {
        asker = client;
        if (!OfWindow)
        {
            work();
            return;
        }
        FilePicker.Elsewhere = (filter, several) =>
        {
            FilePicker.Elsewhere = null;
            return FilesFor(filter, several);
        };
        try { work(); }
        finally { FilePicker.Elsewhere = null; }
    }

    private void HostPanel(ToolPanel? panel)
    {
        stage ??= new WebPanel.Stage();
        stage.Show(panel);
        model.ShowPanel(panel);
    }

    private void ReadPanel()
    {
        if (model.OpenPanel is not { HoldsScene: true } panel)
        {
            reading.Stop();
            lastRead = "";
            return;
        }
        string now = JsonSerializer.Serialize(WebPanel.Describe(panel), Json);
        if (now == lastRead) return;
        lastRead = now;
        Changed();
    }

    private WebTool? ToolInHand() => model.OpenPanel is { HoldsScene: true } panel ? WebPanel.Describe(panel) : WebTools.InHand(model);

    // --- Saving ----------------------------------------------------------------------

    private void Unsaved()
    {
        if (saving is null) return;
        unsavedSince ??= DateTime.UtcNow;
        saving.Stop();
        if (DateTime.UtcNow - unsavedSince < PutOffAtMost) saving.Start();
        else thread.BeginInvoke(Save, DispatcherPriority.Background);
    }

    /// <summary>Writes the project if anything has changed. Says so once, and goes on trying, when it cannot.</summary>
    private void Save()
    {
        saving?.Stop();
        if (projects is null || Project is null || unsavedSince is null) return;

        // What a tool is showing is on the plate with the parts. It waits until that is gone.
        if (model.PanelHoldsScene)
        {
            if (!closed) saving?.Start();
            return;
        }

        // Cleared by mistake and left, an empty plate would take the place of the work. It is kept
        // when there is something on it again, and undo is there until then.
        if (model.Scene.Objects.Count == 0)
        {
            unsavedSince = null;
            Changed();
            return;
        }

        try
        {
            string name = projects.Save(Project, model.Scene, model.ViewSettings, fileWritten);
            if (name != Project) TellAll($"\"{WebProjects.TitleOf(Project)}\" was changed elsewhere, so this is saved as \"{WebProjects.TitleOf(name)}\".");
            Project = name;
            fileWritten = projects.Written(name);
            unsavedSince = null;
            saveTrouble = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (saveTrouble != ex.Message) TellAll("This could not be saved: " + ex.Message);
            saveTrouble = ex.Message;
            if (!closed) saving?.Start();
        }
        Changed();
    }

    /// <summary>
    /// The scene in the app's window, saved from a browser: into its file, or while it has none under
    /// its name - the one in the window's title, unless another is given - beside the web projects.
    /// The window goes on with that file, as after a Save of its own.
    /// </summary>
    private void SaveWindow(WebClient client, string? wanted)
    {
        if (shelf is null || !MayStart(client)) return;
        if (model.IsToolInHand)
        {
            client.Tell(new { t = "notice", text = "Put the tool down first, and then save." });
            return;
        }
        if (model.HasProjectFile)
        {
            if (wanted is null) Quietly(() => model.SaveWithoutAsking());
            return;
        }

        string? title = WebProjects.Clean(wanted ?? model.ProjectName);
        if (title is null)
        {
            client.Tell(new { t = "notice", text = BadName });
            return;
        }
        if (wanted is null) title = shelf.Free(title);
        else if (shelf.Has(title))
        {
            client.Tell(new { t = "notice", text = $"There is already a project called \"{title}\"." });
            return;
        }
        try
        {
            string file = shelf.FileFor(title);
            Quietly(() => model.SaveWithoutAsking(file));
            if (model.HasProjectFile) client.Tell(new { t = "notice", text = $"Saved as \"{title}\" with the web projects. The app's window goes on with that file." });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            client.Tell(new { t = "notice", text = "This could not be saved: " + ex.Message });
        }
    }

    /// <summary>Does something in the app's window for a browser, which then hears what would have come up there in a box.</summary>
    private void Quietly(Action work)
    {
        var before = Prompt.Elsewhere;
        Prompt.Elsewhere = AnswerPrompt;
        try { work(); }
        finally { Prompt.Elsewhere = before; }
    }

    private const string BadName = "A project's name is up to 80 letters, without / \\ : * ? \" < > |";

    private void Rename(WebClient client, string? wanted)
    {
        if (OfWindow)
        {
            SaveWindow(client, wanted ?? "");
            return;
        }
        if (projects is null || Project is null || wanted?.Trim() == WebProjects.TitleOf(Project)) return;

        if (WebProjects.Clean(wanted) is not { } title)
        {
            client.Tell(new { t = "notice", text = BadName });
            return;
        }
        string name = WebProjects.In(WebProjects.FolderOf(Project), title);
        try
        {
            if (!projects.Rename(Project, name))
            {
                client.Tell(new { t = "notice", text = $"There is already a project called \"{title}\"." });
                return;
            }
            Project = name;
            fileWritten = projects.Written(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            client.Tell(new { t = "notice", text = "It could not be renamed: " + ex.Message });
        }
    }

    /// <summary>
    /// A message box would open on the server's screen, where nobody is. What it says goes to the
    /// clients instead, and a question is answered with whatever changes nothing.
    /// </summary>
    private MessageBoxResult AnswerPrompt(string text, MessageBoxButton buttons)
    {
        TellAll(buttons is MessageBoxButton.OK
            ? text
            : text + Environment.NewLine + Environment.NewLine + "Not done: the web interface cannot ask this yet.");

        return buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel
        };
    }

    private Task<T> On<T>(Func<T> work) => thread.InvokeAsync(work).Task;

    // --- Who is here ---------------------------------------------------------------

    public Task<bool> Join(WebClient client, IReadOnlyList<string> links) => On(() =>
    {
        if (clients.Count >= MostClients) return false;

        client.Name = $"Guest {++joined}";
        client.Colour = Colours[(joined - 1) % Colours.Length];
        clients.Add(client);
        IdleSince = null;
        Count();
        client.Tell(new
        {
            t = "hello",
            me = client.Id,
            links,
            window = OfWindow,
            library = Library.Select(g => new { id = g.Id, title = g.Title, category = g.Category, about = g.Summary }),
            shapes = ReadyShapes.All.Select(s => new { id = s.ToString(), title = ReadyShapes.Name(s), about = ReadyShapes.About(s) }),
            swatches = Palette.Swatches.Select(s => new { name = s.Name, colour = Palette.ToHex(s.Colour) }),
            version = MainViewModel.Version,
            printers = model.PrinterModels
        });
        Changed();
        return true;
    });

    public Task Leave(WebClient client) => On(() =>
    {
        clients.Remove(client);
        Count();
        if (worker == client) worker = null;
        if (trail?.Client == client) trail = null;
        if (toolOwner == client && !model.IsBusy) PutToolDown();
        if (clients.Count == 0)
        {
            IdleSince = DateTime.UtcNow;
            // After a tool just put down has come back from waiting on its panel.
            thread.BeginInvoke(Save);
        }
        Changed();
        return true;
    });

    // --- What they ask for -----------------------------------------------------------

    public Task Handle(WebClient client, JsonElement message) => On(() =>
    {
        Try(() => As(client, () => Do(client, message)));
        return true;
    });

    /// <summary>
    /// Does something as a client's doing. A tool's panel is waited on in here, and by then what is done
    /// is no longer its doing until its next request - Tell sees to that - or the person pressing the
    /// panel's button for it would have their part taken back with the client's.
    /// </summary>
    private void As(WebClient client, Action work)
    {
        doing = client;
        within++;
        try { work(); }
        finally
        {
            // Work that has gone off this thread is still its own; Tell lets go when that is done.
            if (--within == 0 && !AtWork) doing = null;
        }
    }

    // --- Several requests that stand or fall together --------------------------------------------

    /// <summary>What a client has done since it asked for it to be kept track of.</summary>
    private sealed class Trail(WebClient client, UndoStack.Place start)
    {
        public WebClient Client { get; } = client;
        public UndoStack.Place Start { get; } = start;
        public List<Guid> Picks { get; } = [.. client.Picks];
        public List<IUndoableCommand> Steps { get; } = [];

        /// <summary>Names, eyes and locks, which are no steps to undo: as each was, and as it was left.</summary>
        public Dictionary<SceneObject, (Marks Was, Marks Left)> Marked { get; } = [];

        /// <summary>The first of them has gone from the end of the history, which is only so long.</summary>
        public bool Lost { get; set; }
    }

    private readonly record struct Marks(string Name, bool Hidden, bool Locked)
    {
        public static Marks Of(SceneObject o) => new(o.Name, o.IsHidden, o.IsLocked);
    }

    /// <summary>Keeps track of what a client does from now on, to be taken back as one. Says why when it cannot start.</summary>
    public Task<string?> Follow(WebClient client) => On(() =>
    {
        if (Held(client) is { } why) return why;
        if (trail is not null && trail.Client != client) return $"{trail.Client.Name} is in the middle of something that is not to be mixed with.";
        trail = new Trail(client, model.Undo.Here());
        return null;
    });

    public Task Unfollow(WebClient client) => On(() =>
    {
        if (trail?.Client == client) trail = null;
        return true;
    });

    /// <summary>
    /// Takes back all a client has done since <see cref="Follow"/>, or none of it and says why.
    ///
    /// The history is one line, and there may be a person at the window working on it too. A step of
    /// theirs on top of the client's cannot be stepped over, and must not be undone with them, so then
    /// everything stays: half of it gone would be worse than either.
    /// </summary>
    public Task<string?> TakeBack(WebClient client) => On(() =>
    {
        if (trail is not { } kept || kept.Client != client) return "nothing was kept track of";
        if (model.IsBusy) return "it is still running";
        if (model.IsToolInHand) return "a tool is open";
        if (kept.Lost) return "it is more than the history holds";

        var history = model.Undo.History;
        var mine = kept.Steps.ToHashSet<IUndoableCommand>(ReferenceEqualityComparer.Instance);
        // Fewer than were made when somebody has undone some of them already.
        int left = history.Count(mine.Contains);
        if (history.Skip(history.Count - left).FirstOrDefault(step => !mine.Contains(step)) is { } theirs)
            return $"something else was done in the scene since (\"{theirs.Label}\"), and undoing would take that back too";

        for (int i = 0; i < left; i++) model.Undo.Undo();
        model.Undo.BackTo(kept.Start);

        foreach (var (o, (was, set)) in kept.Marked)
        {
            if (!model.Scene.Objects.Contains(o)) continue;
            // Only what still is as the client left it: changed since, it is somebody else's.
            var now = Marks.Of(o);
            if (now.Name == set.Name) o.Name = was.Name;
            if (now.Hidden == set.Hidden && now.Hidden != was.Hidden) model.ToggleHiddenCommand.Execute(o);
            if (now.Locked == set.Locked && now.Locked != was.Locked) model.ToggleLockedCommand.Execute(o);
        }

        model.RefreshSelection();
        if (!OfWindow) client.Picks = [.. kept.Picks];
        DropWhatCannotBePicked();
        trail = new Trail(client, model.Undo.Here());
        Unsaved();
        Changed();
        return null;
    });

    // --- An answer of the chat's -------------------------------------------------------------------

    /// <summary>The steps of an answer. Apart from the trail, which a batch among them begins and ends for itself.</summary>
    private sealed record Told(WebClient Client, HashSet<IUndoableCommand> Steps);

    private Told? answer;

    /// <summary>Every step the chat has taken, those made one included: what it may undo by itself.</summary>
    private readonly HashSet<IUndoableCommand> ownSteps = new(ReferenceEqualityComparer.Instance);

    /// <param name="Count">How many it took that have not been undone.</param>
    /// <param name="One">Whether one undo takes them all back.</param>
    public readonly record struct AnswerSteps(int Count, bool One);

    public Task<bool> BeginAnswer(WebClient client) => On(() =>
    {
        answer = new Told(client, new(ReferenceEqualityComparer.Instance));
        return true;
    });

    /// <summary>Makes what was done since <see cref="BeginAnswer"/> one step, when nobody else's came between.</summary>
    public Task<AnswerSteps> EndAnswer(WebClient client, string label) => On(() =>
    {
        if (answer is not { } told || told.Client != client) return default;
        answer = null;
        int count = model.Undo.History.Count(told.Steps.Contains);
        if (count == 0) return default;

        bool one = model.Undo.Join(told.Steps, label);
        // Those let go of by the history are let go of here too, or their meshes would be kept for ever.
        ownSteps.UnionWith(told.Steps);
        if (one) ownSteps.Add(model.Undo.History[^1]);
        ownSteps.IntersectWith(model.Undo.History);
        return new AnswerSteps(count, one);
    });

    public Task<bool> OwnStepIsNext(WebClient client) => On(() =>
        model.Undo.History is [.., var last] && (ownSteps.Contains(last) || answer?.Client == client && answer.Steps.Contains(last)));

    /// <summary>Notes what a client does to names, eyes and locks, while it is being kept track of.</summary>
    private void Marking(WebClient client, Action work)
    {
        if (trail is not { } kept || kept.Client != client)
        {
            work();
            return;
        }
        var before = model.Scene.Objects.ToDictionary(o => o, Marks.Of);
        work();
        foreach (var (o, was) in before)
        {
            var now = Marks.Of(o);
            if (now != was) kept.Marked[o] = (kept.Marked.TryGetValue(o, out var earlier) ? earlier.Was : was, now);
        }
    }

    /// <summary>Nothing a browser sends is worth a crash, and a half-made request is not worth an answer.</summary>
    private static void Try(Action work)
    {
        try { work(); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException) { }
    }

    private void Do(WebClient client, JsonElement m)
    {
        if (m.TryGetProperty("n", out var number)) client.Done = number.GetInt32();

        // Before the work rather than after it, so whatever happens in there this client hears
        // that its request was dealt with, and stops holding on to its own idea of the result.
        if (Text(m, "c") != "sketch") Changed();

        switch (m.GetProperty("c").GetString())
        {
            case "name":
                string name = (Text(m, "name") ?? "").Trim();
                if (name.Length > 0) client.Name = name.Length > 24 ? name[..24] : name;
                break;
            case "project": Rename(client, Text(m, "name")); break;
            case "save":
                if (OfWindow) SaveWindow(client, null);
                else Save();
                break;
            case "pick": Pick(client, m); break;
            case "select": Select(client, m); break;
            case "set": Marking(client, () => SetObject(client, m)); break;
            case "shapes": AddShapes(client, m); break;
            case "run":
                // Posted, not done here: a command that opens a panel comes back only when the panel
                // closes, and what closes it is the same client's next message.
                string command = Text(m, "cmd") ?? "";
                string? argument = Text(m, "arg");
                bool fresh = m.TryGetProperty("fresh", out var asked) && asked.ValueKind == JsonValueKind.True;
                thread.BeginInvoke(() => Try(() => As(client, () =>
                {
                    model.NextPartFresh = fresh;
                    try { Run(client, command, argument); }
                    finally { model.NextPartFresh = false; }
                })));
                break;
            case "move": Move(client, m); break;
            case "drag": PassOn(client, m); break;
            case "contact": Contact(client, m); break;
            case "object": Edit(client, m); break;
            case "assembly": EditAssembly(client, m); break;
            case "spools": KeepSpools(client, m); break;
            case "filter": client.ListPlate = Number(m, "plate"); break;
            case "showlisted":
                if (!MayStart(client) || model.IsToolInHand) break;
                model.ShowOnly(Number(m, "plate"), Number(m, "filament"));
                Unsaved();
                DropWhatCannotBePicked();
                break;
            case "face": PickFace(client, m); break;
            case "hover": Hover(client, m); break;
            case "versions": Versions(client, m); break;
            case "scene": SetScene(client, Text(m, "key") ?? "", Text(m, "value") ?? ""); break;
            case "view":
                // Filaments are a look of the scene's, as the colour it has them in is the project's.
                model.ShowFilamentColours = m.GetProperty("filaments").GetBoolean();
                break;
            case "field":
                if (toolOwner != client || model.IsBusy) break;
                string field = Text(m, "id") ?? "", value = Text(m, "value") ?? "";
                // A button on a panel can do anything its command can, waiting on another panel among them.
                thread.BeginInvoke(() => Try(() => As(client, () =>
                {
                    // The arrows of a plane say where it is under one name, and Stretch's panel has boxes of its own.
                    if (field == "offset" && model.StretchPlane is not null)
                    {
                        if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float to) && float.IsFinite(to))
                            model.SlideStretchPlane(to);
                    }
                    else For(client, () => WebTools.Set(ToolInHand(), field, value));
                    // A button may have made something, and left it selected.
                    if (!OfWindow && !model.IsToolInHand) Learn(client);
                    Changed();
                })));
                break;
            case "sketch":
                if (toolOwner == client && model.IsSketchMode) Draw(client, m);
                break;
        }
    }

    private static int? Number(JsonElement m, string name) =>
        m.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : null;

    private static string? Text(JsonElement m, string name) =>
        m.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// Whether the app's window is in the middle of something: a dialog is part of a command that
    /// goes on when it closes, with the selection it began with. The start page is not - it comes
    /// up by itself, and held everybody up until somebody went to the computer and closed it - and
    /// nor is the one with the links, which is open just when somebody is trying one.
    /// </summary>
    private bool IsDialogOpen => OfWindow && ComponentDispatcher.IsThreadModal
        && Application.Current?.Windows.OfType<Window>().Any(w => w is StartDialog or WebLinkDialog && w.IsVisible) != true;

    /// <summary>
    /// Whether something goes on after the command for it has returned. An undo of much geometry does as
    /// well as a boolean, without being busy: what was selected was asked before it had begun, and a
    /// client was left with a part selected that was gone, and after a redo with nothing.
    /// </summary>
    private bool AtWork => model.IsBusy || model.IsDeferred;

    /// <summary>Why this client has to wait, or null when it may go ahead.</summary>
    private string? Held(WebClient client)
    {
        if (IsDialogOpen) return "A dialog is open in the app's window. Close it there to go on.";
        if (AtWork) return $"{(model.IsBusy && model.BusyTitle.Length > 0 ? model.BusyTitle : "The last operation")} is still running.";
        if (model.IsToolInHand && toolOwner != client)
            return $"{toolOwner?.Name ?? "The app's window"} has a tool open. Wait until it is closed.";
        return null;
    }

    private bool MayStart(WebClient client)
    {
        if (Held(client) is not { } why) return true;
        client.Tell(new { t = "notice", text = why });
        return false;
    }

    private SceneObject? Find(Guid id) => model.Scene.Objects.FirstOrDefault(o => o.Id == id);

    private SceneObject? Find(JsonElement m) =>
        m.GetProperty("id") is { ValueKind: JsonValueKind.String } text && text.TryGetGuid(out var id) ? Find(id) : null;

    private void Adopt(WebClient client)
    {
        if (OfWindow) return;

        if (model.ListPlate != client.ListPlate) model.FilterPlateCommand.Execute(client.ListPlate);
        ForgetBrokenAssemblies(client);
        var wanted = client.Picks.Select(Find).OfType<SceneObject>().Where(o => o.CanBeSelected).ToList();
        if (model.Scene.SelectionInPickOrder.SequenceEqual(wanted)
            && model.Scene.Assemblies.Where(a => a.IsSelected).ToHashSet().SetEquals(client.Assemblies)) return;

        foreach (var a in model.Scene.Assemblies) a.IsSelected = false;
        model.Scene.ClearSelection();
        foreach (var o in wanted)
        {
            if (o.IsSelected) continue;
            if (o.Assembly?.Outward.LastOrDefault(client.Assemblies.Contains) is { } a) model.Scene.SelectAssembly(a);
            else o.IsSelected = true;
        }
        model.RefreshSelection();
    }

    private void Learn(WebClient client)
    {
        client.Picks = model.Scene.SelectionInPickOrder.Select(o => o.Id).ToList();
        client.Assemblies = model.Scene.Assemblies.Where(a => a.IsSelected).ToList();
    }

    /// <summary>An assembly is picked as a whole only while it is there and every part of it that can be is picked.</summary>
    private void ForgetBrokenAssemblies(WebClient client)
    {
        if (client.Assemblies.Count == 0) return;
        client.Assemblies.RemoveAll(a => PartsOf(a) is var parts && (parts.Count == 0 || !parts.All(o => client.Picks.Contains(o.Id))));
    }

    /// <summary>The parts of an assembly that can be selected: not those hidden or locked.</summary>
    private List<SceneObject> PartsOf(Assembly a) => model.Scene.MembersOf(a).Where(o => o.CanBeSelected).ToList();

    private string NameOf(Assembly a)
    {
        if (!assemblyNames.TryGetValue(a, out string? name)) assemblyNames.Add(a, name = $"a{++assembliesNamed}");
        return name;
    }

    private Assembly? FindAssembly(string? name) =>
        name is null ? null : model.Scene.Assemblies.FirstOrDefault(a => NameOf(a) == name);

    /// <summary>Lets go, for everybody, of what has been hidden, locked or taken away.</summary>
    private void DropWhatCannotBePicked()
    {
        foreach (var c in clients) c.Picks.RemoveAll(id => Find(id) is not { CanBeSelected: true });
    }

    private void Pick(WebClient client, JsonElement m)
    {
        bool add = m.TryGetProperty("add", out var adding) && adding.ValueKind == JsonValueKind.True;
        // One part of an assembly without the rest of it, as its row in the list picks it.
        bool alone = m.TryGetProperty("alone", out var only) && only.ValueKind == JsonValueKind.True;
        var target = Find(m);
        var whole = FindAssembly(Text(m, "assembly")) ?? (alone ? null : target?.Assembly?.Top);

        // Somebody else has the scene's selection in use, so only what is kept for this client changes.
        if (Held(client) is not null)
        {
            if (OfWindow) return;
            if (!add) client.Picks = [];
            var parts = (whole is not null ? PartsOf(whole) : target is { CanBeSelected: true } ? [target] : []).Select(o => o.Id).ToList();
            bool had = parts.All(client.Picks.Contains);
            client.Picks.RemoveAll(parts.Contains);
            if (!had) client.Picks.AddRange(parts);
            if (!had && whole is not null && !client.Assemblies.Contains(whole)) client.Assemblies.Add(whole);
            ForgetBrokenAssemblies(client);
            return;
        }

        Adopt(client);
        if (!add) model.Scene.ClearSelection();
        if (whole is not null)
        {
            // A click on a part lets go of what it is in. One on the heading takes in the rest, when only some were picked.
            if (add && (target?.IsSelected ?? whole.IsSelected)) model.Scene.ReleaseWithMates(target ?? model.Scene.MembersOf(whole)[0]);
            else model.Scene.SelectAssembly(whole);
        }
        else if (target is not null)
        {
            target.IsSelected = !(add && target.IsSelected);
        }
        model.RefreshSelection();
        Learn(client);
    }

    /// <summary>
    /// The selection set to exactly these, in this order - the last of them is the cutter of a
    /// subtraction. For a script: picking toggles and takes in a whole assembly, as a click does.
    /// </summary>
    private void Select(WebClient client, JsonElement m)
    {
        var chosen = m.GetProperty("ids").EnumerateArray()
            .Select(id => id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var guid) ? Find(guid) : null)
            .OfType<SceneObject>().Where(o => o.CanBeSelected).Distinct().ToList();

        if (Held(client) is not null)
        {
            if (OfWindow) return;
            client.Picks = chosen.Select(o => o.Id).ToList();
            client.Assemblies = [];
            return;
        }

        Adopt(client);
        model.Scene.ClearSelection();
        foreach (var o in chosen) o.IsSelected = true;
        model.RefreshSelection();
        Learn(client);
    }

    /// <summary>
    /// What a script sets on one object, by its id, without selecting it: where it is, how it is
    /// turned, its size along its own axes - the Size boxes' - its name, color, plate and filament,
    /// and whether it is hidden or locked. Each change is a step to undo, as the app's boxes make it.
    /// </summary>
    /// <summary>Many shapes at once for a script, sized, placed and turned, in one step to undo; they come back selected.</summary>
    private void AddShapes(WebClient client, JsonElement m)
    {
        if (!MayStart(client)) return;
        if (model.IsToolInHand)
        {
            client.Tell(new { t = "notice", text = "Put the tool down first." });
            return;
        }
        if (!m.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array) return;

        var orders = new List<ShapeOrder>();
        foreach (var s in list.EnumerateArray())
        {
            if (!Enum.TryParse(Text(s, "shape"), true, out PrimitiveKind kind))
            {
                client.Tell(new { t = "notice", text = $"There is no shape \"{Text(s, "shape")}\"." });
                return;
            }
            Vector3? Of(string name, float most) =>
                s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3
                && Vector(s, name) is var at && IsSane(at, most) ? at : null;
            Vector3? colour = Text(s, "colour") is { } hex && Palette.TryFromHex(hex, out var c) ? c : null;
            orders.Add(new ShapeOrder(kind, Of("size", 1e5f), Of("position", 1e5f), Of("rotation", 1e6f), colour, Text(s, "name")));
        }

        Adopt(client);
        model.AddShapes(orders);
        Learn(client);
    }

    private void SetObject(WebClient client, JsonElement m)
    {
        if (!MayStart(client)) return;
        if (model.IsToolInHand)
        {
            client.Tell(new { t = "notice", text = "Put the tool down first." });
            return;
        }
        if (Find(m) is not { } o)
        {
            client.Tell(new { t = "notice", text = "There is no such object." });
            return;
        }

        bool Has(string name, out JsonElement value) => m.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
        bool moves = Has("position", out var position) | Has("rotation", out var rotation) | Has("size", out var size);

        // Locked is locked: its color, name, filament and plate as well as where it is, and all of it or
        // nothing. Unlocking it in the same breath comes first.
        if (o.IsLocked)
        {
            bool opens = Has("locked", out var locked) && !locked.GetBoolean();
            if (!opens && (moves || Has("colour", out _) || Has("name", out _) || Has("plate", out _) || Has("filament", out _)))
            {
                client.Tell(new { t = "notice", text = $"{o.Name} is locked. Unlock it to change it." });
                return;
            }
            if (opens) model.ToggleLockedCommand.Execute(o);
        }
        if (moves)
        {
            var before = TransformState.Capture(o);
            var p = position.ValueKind == JsonValueKind.Array ? Vector(m, "position") : o.Position;
            var r = rotation.ValueKind == JsonValueKind.Array ? Vector(m, "rotation") : o.Rotation;
            var scale = o.Scale;
            if (size.ValueKind == JsonValueKind.Array)
            {
                var wanted = Vector(m, "size");
                var own = Own(o.Mesh).Max - Own(o.Mesh).Min;
                static float To(float now, float mesh, float want) => mesh > 1e-6f && want > 1e-4f ? MathF.CopySign(want / mesh, now) : now;
                scale = new Vector3(To(scale.X, own.X, wanted.X), To(scale.Y, own.Y, wanted.Y), To(scale.Z, own.Z, wanted.Z));
            }
            if (!IsSane(p, 1e5f) || !IsSane(r, 1e6f) || !IsSane(scale, 1e5f)) return;
            new TransformState(p, r, scale).ApplyTo(o);
            string label = size.ValueKind == JsonValueKind.Array ? "Resize" : rotation.ValueKind == JsonValueKind.Array ? "Rotate" : "Move";
            if (TransformCommand.CreateIfChanged(label, [o], [before]) is { } step) model.Undo.Execute(step);
        }

        if (Text(m, "colour") is { } hex && Palette.TryFromHex(hex, out var colour) && ColourCommand.CreateIfChanged("Color", [o], colour) is { } painted)
            model.Undo.Execute(painted);
        if (Number(m, "plate") is int plate && PlateCommand.CreateIfChanged("Plate", [o], Math.Clamp(plate, 1, SceneObject.MostPlates)) is { } placed)
            model.Undo.Execute(placed);
        if (Number(m, "filament") is int filament
            && FilamentCommand.CreateIfChanged("Filament", [o], Math.Clamp(filament, 1, SceneObject.MostFilaments)) is { } spooled)
            model.Undo.Execute(spooled);

        // Name, hidden and locked as the list's row sets them.
        if (m.TryGetProperty("name", out _) || m.TryGetProperty("hidden", out _) || m.TryGetProperty("locked", out _)) Edit(client, m);
        model.RefreshSelection();
    }

    private readonly ConditionalWeakTable<Mesh, StrongBox<Bounds>> ownBounds = new();

    /// <summary>A mesh's own box, worked out once: a big mesh has a great many corners.</summary>
    private Bounds Own(Mesh mesh) => ownBounds.GetValue(mesh, m => new StrongBox<Bounds>(m.ComputeBounds())).Value;

    /// <summary>Where the object reaches in the world, as [min x, y, z, max x, y, z]: its own box's corners through its matrix.</summary>
    private float[] BoxOf(SceneObject o)
    {
        var own = Own(o.Mesh);
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        for (int corner = 0; corner < 8; corner++)
        {
            var at = Vector3.Transform(new Vector3((corner & 1) == 0 ? own.Min.X : own.Max.X,
                (corner & 2) == 0 ? own.Min.Y : own.Max.Y, (corner & 4) == 0 ? own.Min.Z : own.Max.Z), o.Transform);
            low = Vector3.Min(low, at);
            high = Vector3.Max(high, at);
        }
        return [low.X, low.Y, low.Z, high.X, high.Y, high.Z];
    }

    private void Run(WebClient client, string name, string? arg)
    {
        if (name == "abort")
        {
            if (model.AbortCommand.CanExecute(null)) model.AbortCommand.Execute(null);
            return;
        }
        if (!MayStart(client)) return;

        // As in the app's window: with a tool open, only the tool's own buttons are live.
        if (name is "apply" or "cancel" != model.IsToolInHand) return;
        if (name == "cancel")
        {
            PutToolDown();
            return;
        }

        object? parameter = name is "plate" or "filament" ? int.TryParse(arg, out int which) ? which : null : arg;
        ICommand? command;
        if (name == "apply")
        {
            // A panel of the other kind - Repeat, Simplify, Hollow and the rest - has no Apply of
            // the app's to go through, only its own button, and apply did nothing at all there.
            if (!model.ApplyActiveTool() && model.OpenPanel is { } panel && !WebPanel.Accept(panel))
                client.Tell(new { t = "notice", text = "The panel has nothing to apply yet - its button is greyed out. Its own words say what it is waiting for." });
            if (model.IsBusy) worker = client;
            return;
        }
        if (name == "library")
        {
            command = model.InsertGeneratedCommand;
            parameter = Library.FirstOrDefault(g => g.Id == arg);
            if (parameter is null) return;
            // Not made from settings but a tool of the app's, which asks for a picture first.
            if (parameter is Generators.Lithophanes.IOpensTool { Tool: "lithophane" })
            {
                name = "lithophane";
                command = model.InsertLithophaneCommand;
                parameter = null;
            }
        }
        else if (name == "boolean" && !(Enum.TryParse(arg, true, out BooleanOp op) && Enum.IsDefined(op)))
        {
            // The command itself does nothing with a name it does not know, and says nothing.
            client.Tell(new { t = "notice", text = (string.IsNullOrWhiteSpace(arg) ? "boolean needs to be told which" : $"There is no boolean \"{arg}\"")
                + $" - it takes {string.Join(", ", Enum.GetNames<BooleanOp>())}. Nothing was changed." });
            return;
        }
        else if (!Commands.TryGetValue(name, out var found)) return;
        else command = found(model);

        Adopt(client);
        if (!command.CanExecute(parameter))
        {
            if (name is not ("undo" or "redo" or "paste"))
                client.Tell(new { t = "notice", text = Needs(name, model.Scene.Selection.Count) });
            return;
        }

        // Before it begins rather than after: one with a panel does not come back until it is closed.
        toolOwner = client;
        // Only this one asks for a file before its panel opens - see For.
        if (HideOrLock.Contains(name)) Marking(client, () => command.Execute(parameter));
        else if (name == "lithophane" || !OfWindow) For(client, () => command.Execute(parameter));
        else command.Execute(parameter);
        if (!model.IsToolInHand && toolOwner == client) toolOwner = null;
        if (HideOrLock.Contains(name))
        {
            Unsaved();
            DropWhatCannotBePicked();
        }

        // A boolean or a texture goes on after this returns.
        if (AtWork) worker = client;
        else Learn(client);
    }

    private void PutToolDown()
    {
        // More than once for the tape, which first only ends its run of points.
        for (int i = 0; i < 4 && model.IsToolInHand; i++) model.CancelActiveTool();
        toolOwner = null;
    }

    private static Vector3 Vector(JsonElement m, string name)
    {
        var v = m.GetProperty(name);
        return new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    }

    private static bool IsSane(Vector3 v, float most) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
        && MathF.Max(MathF.Abs(v.X), MathF.Max(MathF.Abs(v.Y), MathF.Abs(v.Z))) <= most;

    /// <summary>A drag let go of, or numbers typed: where each object is now, as one undo step.</summary>
    private void Move(WebClient client, JsonElement m)
    {
        if (!MayStart(client) || model.IsToolInHand && !model.PanelHandles) return;

        var objects = new List<SceneObject>();
        var after = new List<TransformState>();
        foreach (var item in m.GetProperty("items").EnumerateArray())
        {
            if (Find(item) is not { IsLocked: false } o || model.PanelHandles && !o.IsSelected) continue;

            var state = new TransformState(Vector(item, "p"), Vector(item, "r"), Vector(item, "s"));
            float thinnest = MathF.Min(MathF.Abs(state.Scale.X), MathF.Min(MathF.Abs(state.Scale.Y), MathF.Abs(state.Scale.Z)));
            if (!IsSane(state.Position, 1e5f) || !IsSane(state.Rotation, 1e6f) || !IsSane(state.Scale, 1e5f) || thinnest < 1e-5f) return;

            objects.Add(o);
            after.Add(state);
        }

        var before = objects.Select(TransformState.Capture).ToList();
        for (int i = 0; i < objects.Count; i++) after[i].ApplyTo(objects[i]);
        if (model.PanelHandles)
        {
            // Only being shown: where it ends up is part of the step the panel makes.
            model.SettleHeldSize();
            return;
        }

        string label = Text(m, "label") is "Rotate" or "Resize" ? Text(m, "label")! : "Move";
        if (TransformCommand.CreateIfChanged(label, objects, before) is { } step) model.Undo.Execute(step);
        model.RefreshSelection();
    }

    /// <summary>
    /// A drag under way, shown to the others as it goes. The scene hears of it only at the end,
    /// because it is one undo step.
    /// </summary>
    private void PassOn(WebClient from, JsonElement m)
    {
        foreach (var client in clients)
            if (client != from) client.Tell(new { t = "drag", items = m.GetProperty("items") });
    }

    /// <summary>
    /// How far some objects can go one way before they meet another: what Stop on contact holds a
    /// drag to. Asked for once for each way gone, and measured from where they stood when the drag
    /// began, which is where they still are here.
    /// </summary>
    private void Contact(WebClient client, JsonElement m)
    {
        var way = Vector(m, "way");
        if (!IsSane(way, 10f) || way.Length() < 1e-3f) return;

        var wanted = m.GetProperty("ids").EnumerateArray().Select(id => id.GetGuid()).ToHashSet();
        var moving = model.Scene.Objects.Where(o => wanted.Contains(o.Id)).Select(o => o.ToWorldMesh()).ToList();
        var others = model.Scene.Objects.Where(o => !wanted.Contains(o.Id) && !o.IsHidden).Select(o => o.ToWorldMesh()).ToList();
        float far = others.Count == 0 ? float.PositiveInfinity : MeshSweep.Distance(moving, others, way);
        client.Tell(new { t = "contact", ask = m.GetProperty("ask").GetInt32(), far = float.IsFinite(far) ? far : (float?)null });
    }

    private void Edit(WebClient client, JsonElement m)
    {
        if (!MayStart(client) || model.IsToolInHand || Find(m) is not { } o) return;

        // Hidden and locked are no steps to undo, so nothing else says that there is something to save.
        Unsaved();
        if (Text(m, "name")?.Trim() is { Length: > 0 and <= 200 } name && name != o.Name)
        {
            if (o.IsLocked) client.Tell(new { t = "notice", text = $"{o.Name} is locked. Unlock it to change it." });
            else model.Rename(o, name);
        }
        if (m.TryGetProperty("hidden", out var hidden) && hidden.GetBoolean() != o.IsHidden) model.ToggleHiddenCommand.Execute(o);
        if (m.TryGetProperty("locked", out var locked) && locked.GetBoolean() != o.IsLocked) model.ToggleLockedCommand.Execute(o);
        DropWhatCannotBePicked();
    }

    /// <summary>The table of filaments: a colour and a name for each of the sixteen.</summary>
    private void KeepSpools(WebClient client, JsonElement m)
    {
        if (!MayStart(client) || model.IsToolInHand) return;

        var slots = m.GetProperty("slots").EnumerateArray().Take(SceneObject.MostFilaments)
            .Select(s => new FilamentSlot(Palette.TryFromHex(Text(s, "colour"), out var colour) ? colour : Vector3.One, string.Concat((Text(s, "name") ?? "").Trim().Take(40))))
            .ToList();
        if (slots.Count != SceneObject.MostFilaments) return;
        model.KeepFilaments(slots);
        Unsaved();
    }

    /// <summary>The same for an assembly's heading: its name, and the eye and the lock for all its parts at once.</summary>
    private void EditAssembly(WebClient client, JsonElement m)
    {
        if (!MayStart(client) || model.IsToolInHand || FindAssembly(Text(m, "id")) is not { } a) return;

        Unsaved();
        Adopt(client);
        if (Text(m, "name")?.Trim() is { Length: > 0 and <= 200 } name)
        {
            // Through the model where it can be: the app's window then knows that its project has changed.
            if (model.SelectedAssembly == a) model.AssemblyName = name;
            else a.Name = name;
        }
        var parts = model.Scene.MembersOf(a);
        if (m.TryGetProperty("hidden", out var hidden) && hidden.GetBoolean() != parts.All(o => o.IsHidden)) model.ToggleAssemblyHiddenCommand.Execute(a);
        if (m.TryGetProperty("locked", out var locked) && locked.GetBoolean() != parts.All(o => o.IsLocked)) model.ToggleAssemblyLockedCommand.Execute(a);
        DropWhatCannotBePicked();
    }

    /// <summary>The pointer over the table while sketching. MainWindow does the same with the mouse.</summary>
    private void Draw(WebClient client, JsonElement m)
    {
        Vector2 at = default;
        if (m.TryGetProperty("at", out var place))
        {
            at = new Vector2(place[0].GetSingle(), place[1].GetSingle());
            if (!IsSane(new Vector3(at, 0), 1e4f)) return;
        }
        int loop = m.TryGetProperty("loop", out var l) ? l.GetInt32() : 0, index = m.TryGetProperty("index", out var i) ? i.GetInt32() : 0;

        switch (Text(m, "op"))
        {
            case "move": model.MoveSketchCursor(at); break;
            case "place": model.PlaceSketchPoint(at, m.GetProperty("first").GetBoolean()); break;
            case "begin": model.BeginSketchStroke(at); break;
            case "finish" when model.CurrentSketch.IsDrawingStroke: model.EndSketchStroke(); break;
            case "end": model.EndSketchLine(); break;
            case "close": model.CloseSketch(); break;
            case "undo": model.UndoSketch(); break;
            // Only a point that is there: the browser may be a step behind.
            case "drag" when model.SketchHandles().Any(h => h.Loop == loop && h.Index == index): model.MoveSketchHandle(loop, index, at); break;
            case "settle" when model.SketchHandles().Any(h => h.Loop == loop && h.Index == index): model.SettleSketchHandle(loop, index, at); break;
        }

        // At once and by itself: the line has to keep up with the hand, and the whole scene need not go with it.
        client.Tell(new { t = "sketch", sketch = WebTools.SketchNow(model) });
    }

    /// <summary>A click on a part with a tool in hand: what MainWindow makes of one, for the tools there are here.</summary>
    private void PickFace(WebClient client, JsonElement m)
    {
        if (toolOwner != client || model.IsBusy || Find(m) is not { } o) return;

        Vector3 point, normal;
        if (Text(m, "side") is { } side)
        {
            if (!Sides.TryGetValue(side, out var way) || FaceFrom(o.Mesh, o.Transform, way) is not { } found)
            {
                client.Tell(new { t = "notice", text = Sides.ContainsKey(side)
                    ? $"No face of {o.Name} looks {side}." : $"There is no side {side}: top, bottom, front, back, left or right." });
                return;
            }
            (point, normal) = found;
        }
        else
        {
            point = Vector(m, "point");
            normal = Vector(m, "normal");
        }
        if (!IsSane(point, 1e5f) || !IsSane(normal, 10f) || normal.Length() < 0.5f) return;
        normal = Vector3.Normalize(normal);

        // Ctrl+click, as in the app's window: a texture carried on round the walls to the next one.
        bool add = m.TryGetProperty("add", out var adding) && adding.ValueKind == JsonValueKind.True;
        if (add && model.IsEmbossMode && model.AddEmbossWall(o, point, normal)) return;

        if (model.IsMeasureMode) model.TakeMeasurePoint(point);
        else if (model.IsPivotMode) model.TakePivot(o, point);
        else if (model.IsLayMode) model.LayOnFace(o, point, normal);
        else if (model.GeneratorFacePick is { } pick) pick(o, point, normal);
        else if (model.IsEmbossMode && model.TakeForTool(o)) model.PickEmbossFace(o, point, normal);
        else if (model.IsWallMountMode && model.TakeForTool(o)) model.PickWallMountFace(o, point, normal);
        else if (model.IsEditHoleMode) model.PickEditHole(o, point, normal);
        else if (model.IsSplitMode) model.PickSplitPlane(o, point, normal);
        else if (model.IsSurfaceInfoMode) model.PickSurfaceInfo(o, point, normal);
        else if (model.IsEngraveMode && model.TakeForTool(o)) model.PickEngraveFace(o, point, normal);
        else if (model.IsAlignFaceMode) model.PickAlignFace(o, point, normal);
        else if (model.IsCentreFaceMode) model.PickCentreFace(o, point, normal);
    }

    /// <summary>The sides a face can be named by. Front is towards the viewer of the Front view, as Library windows and doors face.</summary>
    internal static readonly IReadOnlyDictionary<string, Vector3> Sides = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase)
    {
        ["top"] = Vector3.UnitZ, ["bottom"] = -Vector3.UnitZ, ["front"] = -Vector3.UnitY,
        ["back"] = Vector3.UnitY, ["right"] = Vector3.UnitX, ["left"] = -Vector3.UnitX,
    };

    /// <summary>
    /// The face of an object that looks one way: rays from outside, across that side of its box,
    /// each landing as a click from that side would, and of the faces turned that way the one that
    /// stands out furthest, nearest the middle. The middle alone was not enough - the top of a ring
    /// has a hole there, and the front of a house its door, set back into the wall.
    /// </summary>
    internal static (Vector3 Point, Vector3 Normal)? FaceFrom(Mesh mesh, Matrix4x4 transform, Vector3 side)
    {
        var at = mesh.Positions.Select(p => Vector3.Transform(p, transform)).ToArray();
        if (at.Length == 0 || mesh.TriangleCount == 0) return null;
        var low = at.Aggregate(Vector3.Min);
        var high = at.Aggregate(Vector3.Max);
        var middle = (low + high) / 2;
        var half = (high - low) / 2;

        Vector3 across = MathF.Abs(side.X) > 0.5f ? Vector3.UnitY : Vector3.UnitX;
        Vector3 up = Vector3.Cross(side, across);
        float reachAcross = MathF.Abs(Vector3.Dot(half, across)), reachUp = MathF.Abs(Vector3.Dot(half, up));
        Vector3 start = middle + side * (MathF.Abs(Vector3.Dot(half, side)) + 1);

        const int Steps = 7;
        var tries = new List<(float A, float B)>();
        for (int i = -Steps; i <= Steps; i++)
            for (int j = -Steps; j <= Steps; j++)
                tries.Add((i * 0.95f / Steps, j * 0.95f / Steps));
        (Vector3 Point, Vector3 Normal)? best = null;
        float furthest = float.MinValue;
        foreach (var (a, b) in tries.OrderBy(t => t.A * t.A + t.B * t.B))
        {
            var from = start + across * (a * reachAcross) + up * (b * reachUp);
            if (Nearest(at, mesh.Indices, from, -side) is not { } hit || Vector3.Dot(hit.Normal, side) <= 0.5f) continue;
            // Nearer the middle comes first, so only a face standing out further takes its place.
            float reach = Vector3.Dot(hit.Point, side);
            if (reach > furthest + 0.01f)
            {
                furthest = reach;
                best = hit;
            }
        }
        return best;
    }

    /// <summary>Where a ray first meets the mesh, and which way the triangle it meets looks.</summary>
    private static (Vector3 Point, Vector3 Normal)? Nearest(Vector3[] at, List<int> indices, Vector3 from, Vector3 way)
    {
        float best = float.MaxValue;
        Vector3 normal = default;
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            Vector3 a = at[indices[i]], b = at[indices[i + 1]], c = at[indices[i + 2]];
            Vector3 ab = b - a, ac = c - a;
            Vector3 p = Vector3.Cross(way, ac);
            float det = Vector3.Dot(ab, p);
            if (MathF.Abs(det) < 1e-12f) continue;
            float inv = 1 / det;
            Vector3 s = from - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0 || u > 1) continue;
            Vector3 q = Vector3.Cross(s, ab);
            float v = Vector3.Dot(way, q) * inv;
            if (v < 0 || u + v > 1) continue;
            float t = Vector3.Dot(ac, q) * inv;
            if (t <= 0 || t >= best) continue;
            var n = Vector3.Cross(ab, ac);
            if (n.LengthSquared() < 1e-20f) continue;
            best = t;
            normal = Vector3.Normalize(n);
        }
        return best < float.MaxValue ? (from + way * best, normal) : null;
    }

    /// <summary>
    /// Why a command would not run, as far as the selection goes. "That does not work on what is
    /// selected" left a model that had selected eight parts for a fit check to guess it wanted two.
    /// </summary>
    private static string Needs(string command, int selected)
    {
        string wants = command switch
        {
            "fitcheck" => "exactly two objects - the two whose fit to check",
            "connect" => "exactly two objects",
            "subtract" => "two or more objects, the last being the one taken away",
            "group" or "boolean" => "two or more objects",
            _ => "",
        };
        string now = selected == 0 ? "nothing is selected" : $"{selected} {(selected == 1 ? "is" : "are")} selected";
        return wants.Length > 0
            ? $"That takes {wants}; {now}."
            : $"That does not work on what is selected - {now}.";
    }

    /// <summary>
    /// Where the object stands, when that is not on the plate. A clock whose pendulum hung 3 mm
    /// below the plate was "Watertight - ready to print" until the slicer cut its bottom off.
    /// </summary>
    private string Placed(float[] box)
    {
        var said = new List<string>();
        if (box[2] < -0.01f) said.Add($"{-box[2]:0.##} mm of it is below the plate - run settle to stand it on the plate");
        else if (box[2] > 0.01f) said.Add($"it stands {box[2]:0.##} mm above the plate, in the air - run settle unless it rests on another part");
        if (Math.Max(-box[0], box[3]) > model.PlateWidth / 2f + 0.01f || Math.Max(-box[1], box[4]) > model.PlateDepth / 2f + 0.01f)
            said.Add($"it runs off the {model.PlateWidth:0.#} x {model.PlateDepth:0.#} mm plate");
        return said.Count == 0 ? "" : "; but " + string.Join(", and ", said) + ".";
    }

    /// <summary>What a slicer would want to know of one object: whether it is closed, how much plastic, how big.</summary>
    /// <summary>Of these objects, the ones that are not closed, by id and name: what an import brought in broken.</summary>
    public Task<List<(Guid Id, string Name)>> NotClosed(IReadOnlyCollection<Guid> ids) => On(() =>
        model.Scene.Objects.Where(o => ids.Contains(o.Id) && !o.ToWorldMesh().CheckHealth().IsPrintable)
            .Select(o => (o.Id, o.Name)).ToList());

    public Task<object?> Check(Guid id) => On<object?>(() =>
    {
        if (Find(id) is not { } o) return null;
        // As the object is placed, winding and all: built here by hand it was not turned back for a
        // mirrored part, whose negative scale turns its triangles inside out, and every mirrored
        // part was reported inside-out.
        var world = o.ToWorldMesh();
        var health = world.CheckHealth();
        var box = BoxOf(o);
        return new
        {
            id = o.Id,
            name = o.Name,
            watertight = health.IsPrintable,
            verdict = health.Describe() + Placed(box),
            volumeCm3 = Math.Round(health.VolumeCm3, 3),
            areaMm2 = Math.Round(world.ComputeSurfaceArea(), 1),
            triangles = health.TriangleCount,
            size = new[] { box[3] - box[0], box[4] - box[1], box[5] - box[2] }.Select(v => MathF.Round(v, 3)),
        };
    });

    /// <summary>How two objects stand to each other, as Fit check has it; null when either is not there.</summary>
    public Task<object?> Distance(Guid first, Guid second) => On<object?>(() =>
    {
        if (Find(first) is not { } a || Find(second) is not { } b) return null;
        var fit = Fit.Between(a, b);
        static float[] Point(Vector3 v) => [MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3)];
        return new
        {
            verdict = fit.Describe(a.Name, b.Name),
            gapMm = fit.Overlaps ? 0f : fit.Nearest is { } near ? MathF.Round(near.Distance, 3) : (float?)null,
            from = fit.Nearest is { } n ? Point(n.OnA) : null,
            to = fit.Nearest is { } m ? Point(m.OnB) : null,
            overlap = fit.Overlaps ? Point(fit.Overlap) : null,
            sharedCm3 = Math.Round(fit.SharedMm3 / 1000.0, 4),
        };
    });

    /// <summary>
    /// What an object has on it - flat faces, round ones and holes - as a script has to name them: by
    /// a point and the way they look. Null when it is not there.
    /// </summary>
    /// <param name="most">The most of each to list.</param>
    public async Task<object?> Surfaces(Guid id, int most)
    {
        var part = await On(() => Find(id) is { } o ? (o.Name, World: o.ToWorldMesh()) : ((string Name, Mesh World)?)null);
        if (part is not { } found) return null;

        // Off the scene's thread: a scan of half a million triangles takes a moment to go over.
        var list = await Task.Run(() => SurfaceList.Of(found.World));

        static float R(float v) => MathF.Round(v, 3) + 0f;
        static float[] Point(Vector3 v) => [R(v.X), R(v.Y), R(v.Z)];
        static float[] Size(Vector2 v) => [R(v.X), R(v.Y)];
        static string? Side(Vector3 normal) => Sides.Where(s => Vector3.Dot(s.Value, normal) > 0.9999f).Select(s => s.Key).FirstOrDefault();

        return new
        {
            name = found.Name,
            faces = list.Faces.Take(most).Select(f => new
            {
                side = Side(f.Normal),
                normal = Point(f.Normal),
                middle = Point(f.Middle),
                point = Vector3.Distance(f.On, f.Middle) > 0.001f ? Point(f.On) : null,
                size = Size(f.Size),
                areaMm2 = MathF.Round(f.Area, 1),
            }),
            round = list.Rounds.Take(most).Select(r => new
            {
                diameter = R(r.Diameter),
                length = R(r.Length),
                middle = Point(r.Middle),
                axis = Point(r.Axis),
                hole = r.IsHole ? true : (bool?)null,
                point = Point(r.On),
                normal = Point(r.Normal),
            }),
            holes = list.Holes.Take(most).Select(h => new
            {
                diameter = h.Diameter > 0 ? R(h.Diameter) : (float?)null,
                narrowsTo = h.Bore > 0 ? R(h.Bore) : (float?)null,
                size = h.Diameter > 0 ? null : Size(h.Size),
                depth = R(h.Depth),
                through = h.IsThrough,
                side = Side(h.Normal),
                middle = Point(h.Centre),
                normal = Point(h.Normal),
                wall = new { point = Point(h.On), normal = Point(h.OnNormal) },
            }),
            more = new { faces = Math.Max(0, list.Faces.Count - most), round = Math.Max(0, list.Rounds.Count - most), holes = Math.Max(0, list.Holes.Count - most) },
            notAllLookedAt = list.More,
        };
    }

    // --- Versions kept in the project's file, as File > Save version and Versions do in the app ---

    /// <summary>The file the versions are kept in: the window's project, or this scene's among the web projects once written.</summary>
    private string? VersionFile()
    {
        if (OfWindow) return model.ProjectPath;
        if (projects is null || Project is null) return null;
        string path = projects.PathFor(Project);
        return File.Exists(path) ? path : null;
    }

    private void Versions(WebClient client, JsonElement m)
    {
        string op = Text(m, "op") ?? "list";
        if (op != "list")
        {
            if (!MayStart(client)) return;
            if (model.IsToolInHand)
            {
                client.Tell(new { t = "notice", text = "Put the tool down first." });
                return;
            }
        }

        string? path = VersionFile();
        try
        {
            switch (op)
            {
                case "keep":
                    if (model.Scene.Objects.Count == 0)
                    {
                        client.Tell(new { t = "notice", text = "There is nothing on the plate to keep." });
                        return;
                    }
                    // A version lives in the file, so the scene is saved first if it has none yet or is behind it.
                    if (OfWindow)
                    {
                        if (!model.HasProjectFile) SaveWindow(client, null);
                    }
                    else if (path is null || unsavedSince is not null)
                    {
                        unsavedSince ??= DateTime.UtcNow;
                        Save();
                    }
                    path = VersionFile();
                    if (path is null) return;

                    string label = (Text(m, "label") ?? "").Trim();
                    if (label.Length == 0) label = "Version";
                    if (label.Length > 80) label = label[..80];
                    Quietly(() => model.KeepVersionNamed(path, label));
                    Written();
                    break;
                case "restore" when path is not null && Number(m, "index") is int index:
                    Quietly(() => model.RestoreVersionAt(path, index));
                    Learn(client);
                    break;
                case "forget" when path is not null && Number(m, "index") is int index:
                    model.ForgetVersionAt(path, index);
                    Written();
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentOutOfRangeException)
        {
            client.Tell(new { t = "notice", text = "The versions could not be read or written: " + ex.Message });
        }

        TellVersions(client, VersionFile());
    }

    /// <summary>What this scene wrote itself, so that the next save does not take it for somebody else's.</summary>
    private void Written()
    {
        if (!OfWindow && projects is not null && Project is not null) fileWritten = projects.Written(Project);
    }

    private static void TellVersions(WebClient client, string? path)
    {
        var kept = new List<SceneVersion>();
        try
        {
            if (path is not null) kept = SceneSerializer.ReadVersions(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }

        client.Tell(new
        {
            t = "versions",
            filed = path is not null,
            list = kept.Select(v => new
            {
                label = v.Label,
                saved = v.SavedUtc,
                count = v.ObjectCount,
                picture = v.Thumbnail is { Length: > 0 } png ? "data:image/png;base64," + Convert.ToBase64String(png) : null
            })
        });
    }

    // --- Blueprint: the app's drawing of the views, as a picture for a browser to show and print ---

    /// <summary>The views last drawn, and of what: drawing them again for every tick of an option took seconds.</summary>
    private (string Key, Dictionary<DrawingView, ViewLines> Views, List<DrawingRenderer.PartEntry>? Parts)? drawn;

    /// <summary>A page of the drawing as a PNG, how many pages there are, what the app's window says under it, and its title.</summary>
    public async Task<(byte[] Png, int Pages, string Summary, string Title)?> Blueprint(string? who, WebBlueprint ask)
    {
        var job = await On(() =>
        {
            var picks = clients.FirstOrDefault(c => c.Id == who)?.Picks ?? [];
            var chosen = model.Scene.Shown.Where(o => picks.Contains(o.Id)).ToList();
            var subjects = chosen.Count > 0 ? chosen : model.Scene.Shown.ToList();
            if (subjects.Count == 0) return null;

            string key = string.Join(";", subjects.Select(o => $"{NameOf(o.Mesh)} {string.Join(",", Numbers(o.Transform))}"));
            string title = ask.Title is { Length: > 0 } wanted ? wanted
                : OfWindow ? model.ProjectName
                : chosen.Count == 1 ? chosen[0].Name
                : Project is not null ? WebProjects.TitleOf(Project) : "Untitled";
            return new
            {
                key, title, unit = model.Unit, scale = model.ModelScale,
                meshes = drawn?.Key == key ? null : subjects.Select(o => o.ToWorldMesh()).ToList(),
                names = subjects.Select(o => o.Name).ToList(),
                known = drawn?.Key == key ? drawn : null
            };
        });
        if (job is null) return null;

        // Off the scene's thread: a big plate takes a while, and everybody else in the scene would wait.
        (string Key, Dictionary<DrawingView, ViewLines> Views, List<DrawingRenderer.PartEntry>? Parts) known = job.known
            ?? (job.key, await Task.Run(() => Enum.GetValues<DrawingView>().ToDictionary(v => v, v => ViewDrawing.Build(job.meshes!, v))), null);
        if (ask.Parts && known.Parts is null)
        {
            // Drawn before without the list, the parts are not to hand: they are taken again.
            var meshes = job.meshes ?? await On(() =>
            {
                var picks = clients.FirstOrDefault(c => c.Id == who)?.Picks ?? [];
                var chosen = model.Scene.Shown.Where(o => picks.Contains(o.Id)).ToList();
                return (chosen.Count > 0 ? chosen : model.Scene.Shown.ToList()).Select(o => o.ToWorldMesh()).ToList();
            });
            var list = meshes;
            known.Parts = await Task.Run(() => list.Select((mesh, i) =>
                DrawingWindow.PartEntry(mesh, i < job.names.Count ? job.names[i] : $"Part {i + 1}", job.unit.Label, job.unit.Millimetres, job.scale)).ToList());
        }

        return await On(() =>
        {
            drawn = known;
            var size = DrawingWindow.Papers[Math.Clamp(ask.Paper, 0, DrawingWindow.Papers.Length - 1)];
            bool eskd = ask.Eskd && !ask.Parts;
            if (eskd && !DrawingWindow.IsEskdPaper(size)) size = DrawingWindow.Papers[0];
            var paper = ask.Landscape ? new Vector2(size.Long, size.Short) : new Vector2(size.Short, size.Long);
            var standard = eskd ? DrawingStandard.Eskd : DrawingStandard.Plain;
            paper = DrawingSheet.PaperFor(standard, paper);
            var options = new DrawingOptions
            {
                Standard = standard,
                Texts = ask.Texts ?? new Dictionary<SheetField, string>(),
                Projection = ask.ThirdAngle ? Projection.ThirdAngle : Projection.FirstAngle,
                HiddenLines = ask.Hidden,
                Dimensions = ask.Dimensions,
                AllDimensions = ask.Every,
                Isometric = ask.Isometric,
                FillPage = ask.Fill,
                SmallFigures = ask.HideSmall ? SmallFigures.Hide : SmallFigures.Callout,
                HideOverlaps = ask.HideOverlaps,
                Title = job.title,
                UnitLabel = job.unit.Label,
                UnitMillimetres = job.unit.Millimetres,
                ModelScale = job.scale,
                ScaleFormat = Enum.TryParse<ScaleFormat>(ask.ScaleFormat, out var format) ? format : ScaleFormat.ModelWithReal
            };

            var language = ask.Language is { Length: > 0 and < 12 } code ? Phrases.Load(code) : null;
            System.Windows.Media.Visual page;
            int pages = 1;
            string summary;
            if (ask.Parts)
            {
                var parts = known.Parts!;
                int each = DrawingRenderer.PartsPerPage(paper);
                pages = Math.Max(1, (parts.Count + each - 1) / each);
                page = DrawingRenderer.RenderParts(parts, Math.Clamp(ask.Page, 0, pages - 1), paper, options, DateTime.Now, language);
                summary = $"{parts.Count} object{(parts.Count == 1 ? "" : "s")}, {each} to a page on {size.Name}.";
            }
            else
            {
                var sheet = DrawingSheet.Layout(known.Views, paper, options);
                page = DrawingRenderer.Render(sheet, options, DateTime.Now, language);
                summary = $"Scale {sheet.ScaleText} on {size.Name} - the largest {(options.Settled().FillPage ? "" : "standard ")}scale the views fit at."
                    + (sheet.Scale < 1f / 20f ? " A part this big is small on the page: a bigger sheet draws it larger." : "");
            }

            double dpi = Math.Clamp(ask.Dpi, 48, 300);
            var area = DrawingRenderer.PageSize(paper);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(area.Width * dpi / 96), (int)Math.Round(area.Height * dpi / 96),
                dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(page);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var memory = new MemoryStream();
            encoder.Save(memory);
            return ((byte[], int, string, string)?)(memory.ToArray(), pages, summary, job.title);
        });
    }

    /// <summary>The face under the pointer, for the tool that lights it before it is clicked.</summary>
    private void Hover(WebClient client, JsonElement m)
    {
        if (toolOwner != client || model.IsBusy || !model.IsSurfaceInfoMode) return;
        if (!m.TryGetProperty("id", out _) || Find(m) is not { } o)
        {
            model.HoverSurfaceInfo(null, Vector3.Zero, Vector3.Zero);
            return;
        }
        Vector3 point, normal;
        if (Text(m, "side") is { } side)
        {
            if (!Sides.TryGetValue(side, out var way) || FaceFrom(o.Mesh, o.Transform, way) is not { } found)
            {
                client.Tell(new { t = "notice", text = Sides.ContainsKey(side)
                    ? $"No face of {o.Name} looks {side}." : $"There is no side {side}: top, bottom, front, back, left or right." });
                return;
            }
            (point, normal) = found;
        }
        else
        {
            point = Vector(m, "point");
            normal = Vector(m, "normal");
        }
        if (!IsSane(point, 1e5f) || !IsSane(normal, 10f) || normal.Length() < 0.5f) return;
        model.HoverSurfaceInfo(o, point, Vector3.Normalize(normal));
    }

    /// <summary>
    /// What the app's Scene panel and its scale box set: the printable area and the scale go with the
    /// project, the light with the scene. How the bed is drawn is each browser's own, and never comes here.
    /// </summary>
    private void SetScene(WebClient client, string key, string value)
    {
        if (!MayStart(client)) return;
        switch (key)
        {
            case "preset":
                if (model.LightPresets.FirstOrDefault(p => p.Name == value) is { } preset) model.SelectedLightPreset = preset;
                return;
            case "printer":
                if (!model.PrinterModels.Contains(value)) return;
                model.PrinterModelName = value;
                Unsaved();
                return;
            case "reset": model.ResetLightCommand.Execute(null); return;
            case "follows": model.LightFollowsView = value == "true"; return;
            case "scale":
                model.ModelScaleText = value;
                Unsaved();
                return;
        }
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return;
        switch (key)
        {
            case "width": model.PlateWidth = (float)n; break;
            case "depth": model.PlateDepth = (float)n; break;
            case "height": model.PlateHeight = (float)n; break;
            case "ambient": model.LightAmbient = n; return;
            case "key": model.LightKey = n; return;
            case "fill": model.LightFill = n; return;
            case "shadow": model.LightShadow = n; return;
            case "shine": model.LightShine = n; return;
            case "turn": model.LightTurn = n; return;
            case "up": model.LightHeight = n; return;
            default: return;
        }
        Unsaved();
    }

    /// <summary>Puts a house made from a plan on the plate. False when a tool is open or somebody else holds the scene.</summary>
    internal Task<bool> AddHouse(string? client, FastCraft3D.View.HouseMade house) => On(() =>
    {
        if (clients.FirstOrDefault(c => c.Id == client) is not { } by || !MayStart(by) || model.IsToolInHand) return false;

        As(by, () => model.AddHouse(house));
        Learn(by);
        Changed();
        return true;
    });

    /// <summary>A plan with what was found on it, each opening with its number. Drawn here since it is WPF that draws.</summary>
    internal Task<byte[]> PlanPicture(Generators.Buildings.HousePlan plan, PictureReader.Shown picture) => On(() => FastCraft3D.View.PlanView.Png(plan, picture, 1200));

    internal Task<(float Width, float Depth)> PlateSize() => On(() => (model.PlateWidth, model.PlateDepth));
    internal Task<Generators.Printer> PrinterInUse() => On(() => model.CurrentPrinter);

    public Task Import(string? client, string path) => On(() =>
    {
        if (clients.FirstOrDefault(c => c.Id == client) is not { } by || !MayStart(by) || model.IsToolInHand) return false;

        As(by, () => model.ImportFiles([path]));
        Learn(by);
        Changed();
        return true;
    });

    /// <summary>Everything shown, or one client's selection, as world meshes with their colours: for a picture.</summary>
    public Task<List<(Mesh Mesh, System.Numerics.Vector3 Colour)>> ShownParts(string? who) => On(() =>
    {
        var picks = who is null ? null : clients.FirstOrDefault(c => c.Id == who)?.Picks ?? [];
        var shown = picks is null ? model.Scene.Shown : model.Scene.Shown.Where(o => picks.Contains(o.Id)).ToList();
        return shown.Select(o => (o.ToWorldMesh(), o.Colour)).ToList();
    });

    /// <summary>What a file of these parts would hold, for whoever writes one to say: a slicer is told none of it.</summary>
    /// <param name="who">Whose selection it would be, or null for everything shown.</param>
    /// <param name="oneShell">For a file that knows no parts, an STL, where those that touch run together.</param>
    /// <param name="byPlate">Whether each plate gets a file of its own.</param>
    /// <returns>With whether parts sound by themselves make a file that is not closed, and whether parts of different plates are in one place in it.</returns>
    public Task<(List<int> Plates, List<string> Notes, bool RunTogether, bool Clash)> AboutExport(string? who = null, bool oneShell = false, bool byPlate = false) => On(() =>
    {
        var picks = who is null ? null : clients.FirstOrDefault(c => c.Id == who)?.Picks ?? [];
        var parts = picks is null ? model.Scene.Shown.ToList() : model.Scene.Shown.Where(o => picks.Contains(o.Id)).ToList();
        var notes = new List<string>();

        static string Some(IReadOnlyList<SceneObject> of) => string.Join(", ", of.Take(5).Select(o => o.Name)) + (of.Count > 5 ? $" and {of.Count - 5} more" : "");
        var unsound = parts.Where(o => !o.Health.IsPrintable).ToList();
        if (unsound.Count > 0) notes.Add($"Not ready to print: {Some(unsound)} - check says what is wrong.");
        var sunk = parts.Where(o => o.WorldBounds.Min.Z < -0.01f).ToList();
        if (sunk.Count > 0) notes.Add($"Below the plate, where a slicer cuts it off: {Some(sunk)}, by {-sunk.Min(o => o.WorldBounds.Min.Z):0.##} mm at most. settle stands parts on the plate.");
        int hidden = picks is null ? model.Scene.Objects.Count(o => o.IsHidden) : 0;
        if (hidden > 0) notes.Add($"{hidden} hidden part(s) are not in the file.");

        var plates = parts.Select(o => o.Plate).Distinct().Order().ToList();
        var boxed = parts.Select(o => (Part: o, Box: o.WorldBounds)).ToList();
        bool clashes = false;
        if (plates.Count > 1 && !byPlate)
        {
            // Said by where they are. It used to promise "side by side" of two cubes in the same place.
            var clash = boxed.SelectMany((a, i) => boxed.Skip(i + 1).Where(b => a.Part.Plate != b.Part.Plate && Meet(a.Box, b.Box, -0.01f)).Select(b => (A: a.Part, B: b.Part)))
                .Select(p => ((SceneObject A, SceneObject B)?)p).FirstOrDefault();
            clashes = clash is not null;
            notes.Add($"The parts are on plates {string.Join(", ", plates)}, and this file has them all, where they are in the scene"
                      + (clash is { } c ? $" - and {c.A.Name} and {c.B.Name}, on different plates, are in the same place there" : "")
                      + ": a printer takes one plate at a time. one_file_per_plate writes a file for each.");
        }

        int edges = oneShell ? Joined(boxed, byPlate) : 0;
        if (edges > 0)
            notes.Add($"Parts that touch run together in an STL, which knows no parts: {edges} edge(s) in it belong to two of them, and opened again it reads as not closed. "
                      + "Each part is sound. Save as .3mf to keep them apart, or each part by itself.");
        return (plates, notes, edges > 0, clashes);
    });

    private static bool Meet(Bounds a, Bounds b, float gap) =>
        a.Min.X <= b.Max.X + gap && b.Min.X <= a.Max.X + gap && a.Min.Y <= b.Max.Y + gap && b.Min.Y <= a.Max.Y + gap && a.Min.Z <= b.Max.Z + gap && b.Min.Z <= a.Max.Z + gap;

    /// <summary>How many edges of parts sound by themselves are shared once they are one mesh. Too big a plate is not looked at.</summary>
    private static int Joined(List<(SceneObject Part, Bounds Box)> parts, bool byPlate)
    {
        int joined = 0;
        foreach (var plate in parts.GroupBy(p => byPlate ? p.Part.Plate : 0))
        {
            var near = plate.Where(a => plate.Any(b => b.Part != a.Part && Meet(a.Box, b.Box, 0.001f))).Select(a => a.Part).ToList();
            if (near.Count < 2 || near.Sum(o => o.Mesh.TriangleCount) > 1_000_000 || near.Any(o => !o.Health.IsWatertight)) continue;
            joined += ExportComposer.MergeForStl(near).CheckHealth().NonManifoldEdges;
        }
        return joined;
    }

    /// <param name="who">Whose selection to write and nothing else, or null for everything shown.</param>
    /// <param name="plate">One plate's parts only, moved to the middle of the printer when they stand beside it.</param>
    public async Task<byte[]?> Export(string extension, string? who = null, int? plate = null)
    {
        // Baked on the scene's thread, written off it: a big plate takes a while to write.
        var (stl, parts) = await On<(Mesh?, List<ObjObject>?)>(() =>
        {
            var picks = who is null ? null : clients.FirstOrDefault(c => c.Id == who)?.Picks ?? [];
            var shown = picks is null ? model.Scene.Shown : model.Scene.Shown.Where(o => picks.Contains(o.Id)).ToList();
            if (plate is { } one) shown = shown.Where(o => o.Plate == one).ToList();
            if (shown.Count == 0) return (null, null);
            var by = plate is null ? default : ExportComposer.OntoPlate(shown.ToList(), model.PlateWidth, model.PlateDepth);
            return extension switch
            {
                ".stl" => (ExportComposer.MergeForStl(shown, by: by), null),
                ".3mf" or ".obj" => (null, ExportComposer.ComposeForObj(shown, by: by)),
                _ => (null, null)
            };
        });

        if (stl is not null)
        {
            using var memory = new MemoryStream();
            StlWriter.WriteBinary(memory, stl);
            return memory.ToArray();
        }
        if (parts is null) return null;

        string path = Path.Combine(Path.GetTempPath(), $"3DFastCraft-{Guid.NewGuid():N}{extension}");
        try
        {
            // An OBJ keeps its colours in a second file, and a browser is given one.
            if (extension == ".obj") ObjWriter.Write(path, parts, writeMaterials: false);
            else ThreeMf.Write(path, parts);
            return await File.ReadAllBytesAsync(path);
        }
        finally { File.Delete(path); }
    }

    // --- What they are told -----------------------------------------------------------

    private void Watch()
    {
        foreach (var o in model.Scene.Objects)
            if (watched.Add(o)) o.PropertyChanged += OnObjectChanged;

        foreach (var gone in watched.Except(model.Scene.Objects).ToList())
        {
            watched.Remove(gone);
            gone.PropertyChanged -= OnObjectChanged;
        }
    }

    private void OnObjectChanged(object? sender, PropertyChangedEventArgs e) => Changed();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Follows the pointer while sketching, which is told of by itself.
        if (e.PropertyName == nameof(MainViewModel.SketchReadout)) return;
        if (e.PropertyName is { } said && (said.Contains("Emboss", StringComparison.Ordinal) || said.Contains("WallMount", StringComparison.Ordinal)
            || said.Contains("Keyhole", StringComparison.Ordinal) || said.Contains("SurfaceInfo", StringComparison.Ordinal)))
            previewStale = true;
        Changed();
    }

    /// <summary>
    /// Tells everybody, once, when things have settled: one command raises dozens of these, and a
    /// drag in the app's window raises them on every mouse move.
    /// </summary>
    private void Changed()
    {
        if (telling || clients.Count == 0) return;
        telling = true;
        thread.BeginInvoke(Tell, DispatcherPriority.Background);
    }

    private void TellAll(string notice)
    {
        foreach (var client in clients) client.Tell(new { t = "notice", text = notice });
    }

    private void Tell()
    {
        // Some look the part over first, off this thread, and only then open their panel.
        if (model.IsToolInHand) toolOwner ??= worker;
        if (worker is not null && !AtWork)
        {
            Learn(worker);
            worker = null;
        }
        if (!model.IsToolInHand) toolOwner = null;
        if (!AtWork) doing = null;
        if (OfWindow) foreach (var client in clients) Learn(client);
        // What its tool is showing is selected, with the handles on it.
        else if (toolOwner is not null && worker is null) Learn(toolOwner);

        RefreshPreview();
        Forget();
        Count();

        // Only now: working out the preview says that things changed, and it would go round again.
        telling = false;

        var objects = model.Scene.Objects.Select(o => new
        {
            id = o.Id,
            name = o.Name,
            mesh = NameOf(o.Mesh),
            tris = o.Mesh.TriangleCount,
            p = Numbers(o.Position),
            r = Numbers(o.Rotation),
            s = Numbers(o.Scale),
            m = Numbers(o.Transform),
            colour = Palette.ToHex(o.ShownColour),
            hidden = o.IsHidden,
            locked = o.IsLocked,
            made = o.Recipe is not null,
            assembly = o.Assembly is { } a ? NameOf(a) : null,
            filament = o.Filament,
            plate = o.Plate,
            // Only one set on purpose: the middle of the box is where everything turns about otherwise.
            pivot = o.PivotIsOwn ? Numbers(o.WorldCentre) : null,
            box = BoxOf(o)
        }).ToList();
        var assemblies = model.Scene.Assemblies.Select(a => new { id = NameOf(a), name = a.Name, open = a.IsExpanded, within = a.Parent is { } p ? NameOf(p) : null }).ToList();
        foreach (var client in clients) ForgetBrokenAssemblies(client);
        var spools = model.FilamentChoices.Select(c => new { colour = Palette.ToHex(c.Colour), name = c.Name }).ToList();

        var tool = ToolInHand();
        if (tool is null) reading.Stop();
        else if (model.HasOpenPanel) reading.Start();
        var lines = WebTools.Lines(model);
        float[]? plane = model.IsSplitMode ? [.. Numbers(model.SplitNormal), model.SplitOffset]
            : model.IsExtrudeMode ? [0, 0, 1, model.ExtrudeHeightMillimetres]
            : model.StretchPlane is { } across ? [.. Numbers(across.Normal), across.Offset]
            : null;

        foreach (var client in clients)
            client.Tell(new
            {
                t = "state",
                done = client.Done,
                project = Project,
                // The window's has the name in the window's title, and no place among the web projects until it is saved there.
                window = OfWindow ? new { name = model.ProjectName, filed = model.HasProjectFile } : null,
                saved = OfWindow ? model is { HasProjectFile: true, IsDirty: false } : unsavedSince is null,
                objects,
                assemblies,
                plate = new[] { model.PlateWidth, model.PlateDepth },
                light = model.Light,
                picks = client.Picks,
                whole = client.Assemblies.Select(NameOf),
                people = clients.Select(c => new { id = c.Id, name = c.Name, colour = c.Colour, picks = c.Picks }),
                undo = model.Undo.NextUndoLabel,
                redo = model.Undo.NextRedoLabel,
                status = model.Status,
                notice = model.Notice,
                busy = AtWork
                    ? new
                    {
                        title = model.IsBusy ? model.BusyTitle : model.WaitMessage.TrimEnd('.'),
                        stage = model.BusyStage,
                        fraction = model.BusyIndeterminate ? (double?)null : model.BusyFraction,
                        stop = model.CanAbort
                    }
                    : null,
                // Work under way has a panel of its own.
                held = AtWork ? null : Held(client),
                tool = toolOwner == client ? tool : null,
                preview = preview is null ? null : NameOf(preview),
                // With a panel open: what it is about, the rest of the plate standing aside, and
                // whether what it shows can be taken hold of.
                only = model.IsSketchMode ? [] : model.PreviewOnly?.Select(o => o.Id),
                sketch = model.IsSketchMode && toolOwner == client ? WebTools.SketchNow(model) : null,
                lines,
                movable = model.PanelHandles && toolOwner == client ? model.ResizeOffered ? "all" : "turn" : null,
                plane,
                keep = model.IsSplitMode ? model.SplitKeep.ToString() : null,
                tapes = model.IsMeasureMode
                    ? model.KeptMeasures.Append(model.MeasurePoints).Select(run => run.Select(p => Numbers(p))).ToList()
                    : null,
                // Whether the next point carries on from the last, so the pointer is followed from it.
                tapeOpen = model.IsMeasureMode && !model.MeasureFinished && model.MeasurePoints.Count > 0,
                offcut = model.IsSplitMode ? model.SplitOffcut.ToString() : null,
                // Custom's Show the triangles, which is the app's wireframe while its panel is open.
                triangles = toolOwner == client && model.HasOpenPanel && model.ShowWireframe,
                dots = model.IsSurfaceInfoMode ? model.SurfaceInfoAnchors.Select(Numbers).ToList() : null,
                scene = new
                {
                    height = model.PlateHeight,
                    printer = model.PrinterModelName,
                    presets = model.LightPresets.Select(p => p.Name),
                    preset = model.SelectedLightPreset?.Name,
                    scale = model.ModelScale,
                    scaleText = model.ModelScaleText,
                    scales = model.ModelScales
                },
                filaments = model.ShowFilamentColours,
                spools
            });
    }

    private void RefreshPreview()
    {
        if (!(model.IsEmbossMode && model.HasEmbossFace || model.IsWallMountMode || model.IsEditHoleMode || model.IsSurfaceInfoMode))
        {
            preview = null;
            previewStale = false;
            return;
        }
        if (!previewStale || model.IsBusy) return;

        preview = model.IsEmbossMode ? model.EmbossPreview()
            : model.IsWallMountMode ? model.WallMountPreview()
            : model.IsEditHoleMode ? model.EditHolePreview()
            : Lit(model.SurfaceInfoFace);
        previewStale = false;
    }

    /// <summary>A face on its own, a hair in front of the part, to light it as the app does.</summary>
    private static Mesh? Lit(FacePatch? face)
    {
        if (face is null) return null;
        var positions = new List<Vector3>(face.Triangles.Count * 3);
        foreach (int first in face.Triangles)
            for (int corner = 0; corner < 3; corner++)
                positions.Add(face.Mesh.Positions[face.Mesh.Indices[first + corner]] + face.Normal * 0.05f);
        return new Mesh(positions, Enumerable.Range(0, positions.Count));
    }

    private static float[] Numbers(Vector3 v) => [v.X, v.Y, v.Z];

    // Row vectors here and column vectors in the browser, which also writes its matrices out the
    // other way round: the sixteen numbers come out in the same order.
    private static float[] Numbers(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    private string NameOf(Mesh mesh)
    {
        if (meshNames.TryGetValue(mesh, out string? name)) return name;

        name = $"{ThisRun}-{Interlocked.Increment(ref meshes)}";
        meshNames.Add(mesh, name);
        meshesByName[name] = new WeakReference<Mesh>(mesh);
        return name;
    }

    private void Forget()
    {
        if (meshesByName.Count < 500) return;
        foreach (var (name, mesh) in meshesByName.ToList())
            if (!mesh.TryGetTarget(out _)) meshesByName.Remove(name);
    }

    /// <summary>
    /// Two counts, then the corners as floats, then the triangles as ints: what the graphics card
    /// wants, with nothing to parse.
    /// </summary>
    public Task<byte[]?> MeshBytes(string name) => On(() =>
    {
        if (!meshesByName.TryGetValue(name, out var kept) || !kept.TryGetTarget(out var mesh)) return null;

        int corners = mesh.Positions.Count * 12;
        var bytes = new byte[8 + corners + mesh.Indices.Count * 4];
        BitConverter.TryWriteBytes(bytes.AsSpan(0), mesh.Positions.Count);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), mesh.Indices.Count);
        MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(mesh.Positions)).CopyTo(bytes.AsSpan(8));
        MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(mesh.Indices)).CopyTo(bytes.AsSpan(8 + corners));
        return (byte[]?)bytes;
    });
}
