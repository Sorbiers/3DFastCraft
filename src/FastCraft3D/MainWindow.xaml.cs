using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.Render;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;
using Axis = FastCraft3D.Geometry.Axis;
using HitTestResult = HelixToolkit.SharpDX.Core.HitTestResult;
using Media3D = System.Windows.Media.Media3D;
using SharpDXVector2 = SharpDX.Vector2;
using SharpDXVector3 = SharpDX.Vector3;

namespace FastCraft3D;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel = new();
    private SceneRenderer? renderer;

    /// <summary>The sketch point taken hold of, and where it was before the drag started.</summary>
    private (int Loop, int Index, Vector2 From)? sketchGrab;

    private bool sketchDragging;

    /// <summary>The picture under the sketch being dragged, the same way.</summary>
    private (Vector2 Start, Vector2 From)? sketchPictureDrag;

    /// <summary>The face under the sketch being dragged: where its middle was when the drag began, and the pointer.</summary>
    private (Vector2 Start, Vector2 From)? sketchFaceDrag;

    /// <summary>Where the right button went down, to tell a click from the drag that pans.</summary>
    private Point rightPressScreen;

    /// <summary>Asks the viewport for a frame. The renderer is given this same one.</summary>
    private ViewportRepaint? repaint;
    private MeasureOverlay? measure;
    private SketchOverlay? sketchTags;

    /// <summary>Which end of the tape is being dragged: 0, 1, or -1 for none.</summary>
    private List<(int Tape, int Index)>? heldMeasure;

    /// <summary>The part last added, waiting for the list to be rebuilt round it before it is scrolled to.</summary>
    private SceneObject? scrollTo;
    private PlateLook? plateShown;
    private GizmoController? gizmo;
    private SplitPlaneGizmo? splitGizmo;
    private SurfacePlacementGizmo? placeGizmo;
    private SelectionListSync? listSync;
    private MeshGeometryModel3D? splitPlaneVisual;

    // Drag-to-move state. A press only becomes a move once the pointer actually travels,
    // so a plain click still reads as a selection.
    private SceneObject? dragTarget;
    private Point dragStartScreen;
    private Vector3 dragStartHit;
    private List<SceneObject> dragObjects = [];
    private List<TransformState> dragBefore = [];

    /// <summary>The shapes a drag is pushing and what stands in their way, taken once per drag.</summary>
    private List<Mesh>? dragMeshes;
    private List<Mesh>? dragObstacles;

    /// <summary>The last contact worked out, kept while the drag keeps heading the same way.</summary>
    private (Vector3 Way, float Allowed)? dragContact;
    private bool dragMoved;
    private bool pendingToggleOff;
    private bool pendingExclusive;

    /// <summary>
    /// The press that began this one was made with Alt: one part of an assembly alone, not the lot.
    /// Held from the press, since Alt may be let go of by the release.
    /// </summary>
    private bool pressedAlone;
    private bool pendingClear;

    /// <summary>Where a Shift range starts: the object last clicked without Shift.</summary>
    private SceneObject? selectionAnchor;
    private Point pressScreen;

    /// <summary>Alt went down during a drag, so its release belongs to the drag too.</summary>
    private bool swallowAltUp;

    /// <summary>How far the pointer may wander and still count as a click rather than a drag.</summary>
    private const double ClickSlopPixels = 3.0;

    // Captured when a properties field takes focus, so one edit is one undo step.
    private List<SceneObject> editObjects = [];
    private List<TransformState> editBefore = [];

    /// <summary>The viewport behind the plate: as it sits normally, and while a tool is running.</summary>
    private static Color PlainBackground => BuildPlateVisual.BackgroundOf(Theme.IsDark);
    private static Color ToolBackground => Theme.IsDark ? Color.FromRgb(0x2B, 0x37, 0x47) : Color.FromRgb(0xA6, 0xB2, 0xC4);

    /// <summary>
    /// Align to face's own colour for a face once it is picked, so it reads differently from the
    /// ordinary blue used for hovering over one - and for engraving and lettering, which mark a
    /// face the same way but mean something else by it. Centre face to face reuses it for the
    /// first face it picks - the one on the selection - and a second colour of its own for the
    /// second, so the two faces on screen at once read as two different things.
    /// </summary>
    private static readonly Color AlignFacePickedColour = Color.FromRgb(0x3F, 0xA3, 0x4D);
    private static readonly Color CentreFaceSecondColour = Color.FromRgb(0xE8, 0x8A, 0x2E);

    public MainWindow()
    {
        InitializeComponent();
        WindowPlacement.Restore(this);
        DataContext = viewModel;

        // Before the plate is first drawn, or it is drawn at the default size and then redrawn.
        // No settings at all is the first run, when the mode is asked for.
        var remembered = LocalSettings.Load();
        bool firstRun = remembered is null;
        if (remembered is { } kept)
        {
            viewModel.ApplySettings(kept);
            if (kept.SidePanelWidth >= 260f) SidePanel.Width = kept.SidePanelWidth;
        }
        viewModel.SettingsChanged += () => LocalSettings.Save(viewModel.Remembered);
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.IsChatOpen)) ShowChat(); };
        WireTheme();
        WireLanguage();

        toolStrip = new ToolStrip(SidePanel, ClassicToolHost, ClassicToolBar);
        toolStrip.Place(viewModel.IsClassicMode);
        viewModel.UseSavedPrinter();

        ToolPanel.Host = viewModel.ShowPanel;

        EffectsManager = new DefaultEffectsManager();
        View.EffectsManager = EffectsManager;
        View.RenderExceptionOccurred += OnRenderFault;
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        revival = new ViewportRevival(View, EffectsManager) { Say = LogRevival };
        Activated += (_, _) => revival.Used(cameToTheFront: true);
        PreviewMouseMove += (_, _) => { if (revival.Away) revival.Used(cameToTheFront: false); };
        View.Camera = CreateCamera();
        ConfigureCameraGestures();

        repaint = new ViewportRepaint(View);

        // A first frame, asked for once the view is up. Everything asked for before then went to
        // a host that was not yet drawing, and nothing asked again: started in Classic the view
        // stayed black until something changed. In Beginner and Advanced the ribbon happened to
        // ask - its rows settle over a second layout pass, which resizes the view, which asks -
        // and Classic's one row of buttons settles in one.
        View.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Repaint));

        RebuildPlate();
        viewModel.ViewChanged += ApplyViewSettings;

        renderer = new SceneRenderer(ContentGroup, viewModel.Scene, repaint);
        ApplyLight();
        viewModel.Reframe = ReframeLight;

        // A setting remembered from last time was applied to the view model above, before there
        // was a renderer to hear ViewChanged - Reflections restored checked but undrawn, since
        // nothing had told the renderer about it yet. One catch-up call puts every such setting
        // on the renderer that is only ever pushed there through that event.
        ApplyViewSettings();

        SetUpCustomTab();
        measure = new MeasureOverlay(MeasureLayer, new Viewport3DXProjector(View));
        // Shift down or up changes what a click on a point does, and the cursor over it, without
        // waiting for the pointer to move.
        PreviewKeyDown += (_, e) => { if (e.Key is Key.LeftShift or Key.RightShift && viewModel.IsMeasureMode) measure.Editing = true; };
        PreviewKeyUp += (_, e) => { if (e.Key is Key.LeftShift or Key.RightShift) measure.Editing = false; };

        // A part added - inserted, pasted, cloned, made by a tool - is scrolled to in the list, so
        // it can be seen to have arrived. Once per burst: opening a project adds its parts one by one.
        viewModel.Scene.Objects.CollectionChanged += (_, e) =>
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add
                || e.NewItems is not { Count: > 0 } items || items[^1] is not SceneObject added)
                return;

            bool waiting = scrollTo is not null;
            scrollTo = added;
            if (waiting) return;

            Dispatcher.BeginInvoke(() =>
            {
                if (scrollTo is { } shown && ObjectList.Items.Contains(shown)) ObjectList.ScrollIntoView(shown);
                scrollTo = null;
            }, DispatcherPriority.Background);
        };

        viewModel.MeasureChanged += () =>
        {
            measure.Show(viewModel.MeasurePoints, viewModel.MeasureLegs, viewModel.MeasureMultipoint, viewModel.MeasureFinished,
                viewModel.KeptMeasures);
            if (!viewModel.IsMeasureMode)
            {
                measure.Hover(null);
                snapShapes.Clear();
            }
        };
        sketchTags = new SketchOverlay(SketchLayer, new Viewport3DXProjector(View), SayLength);
        viewModel.SketchChanged += () =>
        {
            renderer?.ShowSketch(
                viewModel.IsSketchMode ? viewModel.CurrentSketch : null, viewModel.SketchCursor, viewModel.CurrentSketchTool);

            ShowSketchTags();

            // Entering and leaving sketch mode comes through here as well.
            RefreshFocus();
        };
        // Every tool picked up or put down says so through IsToolInHand.
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsToolInHand)) RefreshFocus();
        };
        viewModel.LookFromTopRequested += top =>
        {
            // Taken once, on the way in: changing tool inside the sketch asks for the top again.
            if (top) viewBeforeSketch ??= CameraNow();
            else viewBeforeSketch = null;

            if (top) OnViewTop(this, new RoutedEventArgs());
            else OnViewIso(this, new RoutedEventArgs());
        };
        viewModel.ViewRestoreRequested += RestoreViewBeforeSketch;

        viewModel.EngraveFaceChanged += ShowFacePreview;
        viewModel.GeneratorFaceChanged += () => renderer?.ShowFace(viewModel.GeneratorFace, tint: AlignFacePickedColour);
        viewModel.WallMountChanged += () => renderer?.ShowFace(viewModel.WallMountFace, null, viewModel.WallMountPreview());
        viewModel.EditHoleChanged += ShowEditHole;
        viewModel.RestingFacesChanged += () => renderer?.ShowRestingFaces(viewModel.RestingFaceList, viewModel.RestingHover);
        viewModel.AlignFaceDefaulted += OnAlignFaceDefaulted;
        viewModel.AlignFaceChanged += () =>
        {
            renderer?.ShowFace(viewModel.AlignFace, tint: viewModel.HasAlignFaceTarget ? AlignFacePickedColour : null);
            ShowAnchors(viewModel.AlignFaceAnchors, viewModel.AlignFaceLinkPoints);
        };
        viewModel.HandCursorChanged += () =>
        {
            var cursor = viewModel.HandCursor;
            renderer?.ShowHandCursor(cursor?.Mark, cursor?.Fits ?? false, cursor?.Removes ?? false,
                                     viewModel.ConnectorPlane?.Normal ?? Vector3.UnitZ);
        };

        viewModel.SurfaceInfoChanged += () =>
        {
            renderer?.ShowFace(viewModel.SurfaceInfoFace, tint: viewModel.SurfaceInfoShowsPicked ? AlignFacePickedColour : null);
            ShowAnchors(viewModel.SurfaceInfoAnchors, face: viewModel.SurfaceInfoAcross);
        };
        viewModel.CentreFaceChanged += () =>
        {
            renderer?.ShowFace(viewModel.CentreFaceA, tint: viewModel.HasCentreFaceA ? AlignFacePickedColour : null);
            renderer?.ShowSecondFace(viewModel.CentreFaceB, tint: viewModel.HasCentreFaceB ? CentreFaceSecondColour : null);
            ShowAnchors(viewModel.CentreFaceAnchors);
        };
        viewModel.Applying += OnRecordBefore;
        viewModel.Undo.Executed += OnRecordAfter;

        listSync = new SelectionListSync(ObjectList, viewModel.Scene);
        listSync.ChangedFromList += viewModel.RefreshSelection;
        viewModel.SelectionChanged += () => listSync.PushToList();
        viewModel.RowsRebuilding += listSync.Hold;
        viewModel.RowsRebuilt += listSync.Release;

        gizmo = new GizmoController(GizmoLayer, new Viewport3DXProjector(View), viewModel.Scene, viewModel.Undo);
        gizmo.Feedback += text => viewModel.LiveStatus = text;
        gizmo.GroupRotated += viewModel.NoteGroupTurn;
        gizmo.Length = viewModel.InUnit;
        gizmo.ShowSizes = viewModel.ShowSizeLabels;
        gizmo.KeepOnBedMove = viewModel.KeepOnBedMove;
        gizmo.KeepOnBedScale = viewModel.KeepOnBedScale;
        GizmoLayer.PreviewMouseLeftButtonDown += OnGizmoDown;
        GizmoLayer.PreviewMouseMove += OnGizmoMove;
        GizmoLayer.PreviewMouseLeftButtonUp += OnGizmoUp;

        splitGizmo = new SplitPlaneGizmo(SplitGizmoLayer, new Viewport3DXProjector(View));
        splitGizmo.Feedback += text => viewModel.LiveStatus = text;
        splitGizmo.Changed += (offset, normal) =>
        {
            // The same arrows slide Extrude down's plane, which only ever lies flat: the height is
            // all there is to change, and the plane follows through the height's own notification.
            if (viewModel.IsExtrudeMode)
            {
                viewModel.ExtrudeHeightMillimetres = offset;
                return;
            }

            // And Stretch's, which its panel keeps.
            if (viewModel.StretchPlane is not null)
            {
                viewModel.SlideStretchPlane(offset);
                return;
            }

            viewModel.SplitOffset = offset;
            viewModel.SplitNormal = normal;
            UpdateSplitPlane();
            RefreshSplitPreview();
        };
        splitGizmo.Turned += (axis, degrees) => viewModel.TurnSplitPlane(axis, degrees);
        SplitGizmoLayer.PreviewMouseLeftButtonDown += OnSplitGizmoDown;
        SplitGizmoLayer.PreviewMouseMove += OnSplitGizmoMove;
        SplitGizmoLayer.PreviewMouseLeftButtonUp += OnSplitGizmoUp;

        placeGizmo = new SurfacePlacementGizmo(PlacementGizmoLayer, new Viewport3DXProjector(View));
        placeGizmo.Feedback += text => viewModel.LiveStatus = text;
        placeGizmo.Changed += placement =>
        {
            if (viewModel.IsEmbossMode) viewModel.EmbossPlacement = placement;
            else if (viewModel.IsWallMountMode) viewModel.WallMountPlacement = placement;
            else if (viewModel.IsEditHoleMode) viewModel.EditHolePlacement = placement;
            else if (viewModel.IsEngraveMode) viewModel.EngravePlacement = placement;
        };
        placeGizmo.Resized += factor =>
        {
            if (viewModel.IsEmbossMode) viewModel.ResizeEmbossBy(factor);
        };
        PlacementGizmoLayer.PreviewMouseLeftButtonDown += OnTextGizmoDown;
        PlacementGizmoLayer.PreviewMouseMove += OnTextGizmoMove;
        PlacementGizmoLayer.PreviewMouseLeftButtonUp += OnTextGizmoUp;

        viewModel.PlacementChanged += RefreshPlacementGizmo;

        // The handles are projected from the camera, so they have to follow it. Repositioning
        // only when something actually moved keeps this off the per-frame allocation path.
        CompositionTarget.Rendering += OnFrame;

        // A resize changes where everything projects to without touching the camera, so the
        // dirty check above would not notice on its own. The scene has to be asked for as well:
        // the frame the host draws as it resizes can go out before it has the meshes to draw,
        // which is the plate that comes back with its squares missing.
        View.SizeChanged += (_, _) =>
        {
            gizmo?.Reposition();
            measure?.Reposition();
            ShowSketchTags();
            repaint?.AskAfterResize();
        };

        viewModel.ZoomExtentsRequested += () => Dispatcher.BeginInvoke(new Action(ZoomExtents));

        // The view kept in a project's .3dfp. After the zoom asked for on opening, not instead of
        // it: queued behind it, so it is the one left standing.
        viewModel.CaptureView = CaptureView;
        viewModel.ProjectViewRestoreRequested += view => Dispatcher.BeginInvoke(new Action(() => RestoreView(view)));
        viewModel.PropertyChanged += OnViewModelChanged;

        // One undo entry per field edit rather than one per keystroke.
        AddHandler(GotFocusEvent, new RoutedEventHandler(OnFieldGotFocus), true);
        AddHandler(LostFocusEvent, new RoutedEventHandler(OnFieldLostFocus), true);

        // "+=5" is read before the box loses focus, because losing focus is when the binding
        // writes the text back - and "+=5" is not a number it can write.
        AddHandler(PreviewLostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFieldLeaving), true);

        // Reaching a numeric field selects what is in it, so a new value can just be typed.
        AddHandler(GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFieldFocused), true);
        AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnFieldClicked), true);

        // Ahead of everything else: while a long operation runs the keyboard has to be shut
        // as firmly as the panel shuts the mouse.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnBusyKey), true);
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnToolKey), true);

        // Ctrl, Alt and Shift change a resize while it is under way, so they are read going down
        // and coming up - a key let go without the mouse moving still has to show.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnDragModifier), true);
        AddHandler(PreviewKeyUpEvent, new KeyEventHandler(OnDragModifier), true);

        // Arrow keys and the wheel nudge the numeric fields: the transform boxes here, every other
        // number box by itself, by the same step.
        NumberField.Step = () => viewModel.UnitStep;
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnFieldKey), true);
        AddHandler(PreviewMouseWheelEvent, new MouseWheelEventHandler(OnFieldWheel), true);

        PreviewKeyDown += OnWindowKeyDown;
        PreviewKeyUp += OnWindowKeyUp;
        Deactivated += (_, _) => viewModel.EndNudge();
        BindShortcuts();

        // The panel appears with nothing focused, so Tab would start from wherever the user
        // last was - behind it. Focusing Abort puts the only thing they can still do first.
        BusyOverlay.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) AbortButton.Focus();
        };

        MeasureLayer.PreviewMouseLeftButtonDown += OnMeasureDown;
        MeasureLayer.PreviewMouseMove += OnMeasureMove;
        MeasureLayer.PreviewMouseLeftButtonUp += OnMeasureUp;

        View.PreviewMouseLeftButtonDown += OnViewportLeftDown;
        View.PreviewMouseMove += OnViewportMove;
        View.PreviewMouseLeftButtonUp += OnViewportLeftUp;
        View.PreviewMouseRightButtonDown += OnViewportRightDown;
        View.PreviewMouseRightButtonUp += OnViewportRightUp;
        WireObjectMenus();

        // The last chance to save: this is the only path where unsaved work would vanish
        // without the user having asked for anything.
        Closing += (_, e) =>
        {
            // A tool's panel is waiting in the middle of its command, and closing under it would
            // run the rest of that command against a window already torn down. The tool is put
            // down first, and the close asked for again once it has let go.
            if (ToolPanel.Open is { } panel)
            {
                e.Cancel = true;
                panel.DialogResult = false;
                Dispatcher.BeginInvoke(new Action(Close));
                return;
            }

            e.Cancel = !viewModel.ConfirmDiscardChanges();
        };

        // After the close above has had its say, so a close that was called off keeps nothing.
        WindowPlacement.Track(this);

        Closed += (_, _) =>
        {
            // The close was confirmed, so whatever is unsaved was meant to go. What is left in
            // the recovery folder after this is the work of a run that never got here.
            recoveryClock.Stop();
            if (!App.Crashed)
            {
                Recovery.Clear();
                viewModel.LeaveSession();
            }

            CompositionTarget.Rendering -= OnFrame;
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            listSync?.Dispose();
            revival.Dispose();
            renderer?.Dispose();
            (EffectsManager as IDisposable)?.Dispose();
        };

        if (App.Web is { } web) Loaded += async (_, _) => await StartWeb(web);

        recoveryClock.Tick += (_, _) => viewModel.KeepRecovery();
        recoveryClock.Start();

        // Anything left over from an earlier run, and then whatever the app was double-clicked
        // with. Queued rather than done here: both raise the busy panel and can put a message box
        // up, and neither has a window to belong to until this constructor has finished.
        //
        // On the first run the mode is asked for before any of it, which needs the window drawn:
        // a dialog cannot belong to a window that has never been shown.
        var opening = App.Opening;
        void Begin()
        {
            // Not asked and not saved with --no-start-page: it is asked on the next start a person makes.
            if (firstRun && !App.NoStartPage) AskForMode();
            bool recovered = OfferRecovery();
            // The work first, and then what became of it. Never where a script or a browser is waiting.
            if (!App.NoStartPage && App.Web is null) OfferCrashFeedback();
            if (recovered) return;

            if (opening.Count > 0) OpenOnStartup(opening);
            else if (StartPage.ShowAtStartup && !App.NoStartPage) ShowStartPage();
        }

        if (firstRun)
        {
            void Once(object? sender, EventArgs e)
            {
                ContentRendered -= Once;
                Begin();
            }

            ContentRendered += Once;
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(Begin));
        }
    }

    /// <summary>
    /// Which mode to start in, asked once. Saved whatever the answer, Cancel included, so it is
    /// not asked again: Advanced is the default and choosing it changes nothing that would
    /// otherwise write the settings.
    /// </summary>
    private void AskForMode()
    {
        var dialog = new ModeDialog { Owner = this };
        dialog.ShowDialog();

        viewModel.UiLevel = dialog.Chosen;
        LocalSettings.Save(viewModel.Remembered);
    }

    /// <summary>
    /// The start page: a new project, a file to open, the pinned projects and the last three opened.
    /// Shown when the app starts with nothing to open, and from the File tab.
    /// </summary>
    private void ShowStartPage()
    {
        // At startup this is asked for before the window has been drawn, and a dialog cannot
        // belong to a window that has never been shown: it waits for the first frame.
        if (!IsVisible)
        {
            void Once(object? sender, EventArgs e)
            {
                ContentRendered -= Once;
                ShowStartPage();
            }

            ContentRendered += Once;
            return;
        }

        // A pinned project is listed once, under Pinned: the three recent are the three after them.
        var pinnedFiles = viewModel.PinnedFiles;
        var pinnedPaths = new HashSet<string>(pinnedFiles.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        // Only files still there: a recent file dropped from a temporary folder, or on a drive that
        // is not plugged in, took a place among the three and could only fail to open.
        var recentThree = viewModel.RecentFiles.Where(r => !pinnedPaths.Contains(r.Path) && File.Exists(r.Path)).Take(3).ToList();
        var page = new StartDialog(pinnedFiles, recentThree, viewModel.Unpin) { Owner = this };
        page.ShowDialog();

        if (page.Project is { } path) viewModel.OpenRecentCommand.Execute(path);
        else if (page.OpenAFile) viewModel.OpenCommand.Execute(null);
        else viewModel.NewProjectFromStartPage();
    }

    private void OnShowStartPage(object sender, RoutedEventArgs e) => ShowStartPage();

    /// <summary>How often the crash file is looked at. What it costs is decided in the view model.</summary>
    private readonly DispatcherTimer recoveryClock =
        new() { Interval = TimeSpan.FromSeconds(2) };

    /// <summary>
    /// Offers back what a run that stopped without closing left behind, and says whether any of
    /// it was taken.
    ///
    /// One at a time, newest first: the one offered goes either way it is answered, so a folder
    /// with several in it empties over the next few starts rather than asking the same question
    /// for ever. Two at once is rare enough not to be worth a picker.
    /// </summary>
    private bool OfferRecovery()
    {
        var abandoned = Recovery.Abandoned();
        if (abandoned.Count == 0) return false;

        var point = abandoned[0];
        string what = point.ProjectPath is null
            ? $"{point.Objects} object(s) from a model that had never been saved"
            : $"{Path.GetFileName(point.ProjectPath)}, with {point.Objects} object(s)";

        var answer = Prompt.Show(
            $"3DFastCraft stopped on {point.SavedUtc.ToLocalTime():d MMMM 'at' HH:mm} without closing, "
            + $"and kept what was on the plate: {what}."
            + Environment.NewLine + Environment.NewLine + "Open it again?",
            "3DFastCraft", MessageBoxButton.YesNo, MessageBoxImage.Question);

        bool taken = answer == MessageBoxResult.Yes && viewModel.Recover(point);

        Recovery.Discard(point);
        return taken;
    }

    /// <summary>
    /// Opens what the command line asked for.
    ///
    /// No dialog, unlike a drop. A file the window is dropped on could reasonably mean either
    /// thing - put this up in place of what I have, or add it to what is here - but a file handed
    /// over by Windows was double-clicked, and the plate behind it is the empty one the app just
    /// started with. There is nothing to ask about and nothing to lose.
    /// </summary>
    private void OpenOnStartup(IReadOnlyList<string> files) => viewModel.OpenFromWindows(files);

    /// <summary>
    /// Swallows the keyboard while a long operation runs.
    ///
    /// The panel over the window stops the mouse, but a shortcut does not need the pointer: the
    /// InputBindings on the window fire wherever focus is, so Ctrl+Z during a rebuild would undo
    /// the step the rebuild is about to replace. Handling the event here is also what stops
    /// those, since a KeyBinding only runs on a key that came through unhandled.
    /// </summary>
    private void OnBusyKey(object sender, KeyEventArgs e)
    {
        // The line that says something is opening has nothing to press, so no key is for anything.
        if (viewModel.IsWaiting)
        {
            e.Handled = true;
            return;
        }

        if (!viewModel.IsBusy) return;

        if (e.Key == Key.Escape)
        {
            if (viewModel.CanAbort) viewModel.AbortCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Tab and the keys that press a button belong to the panel - it cycles focus within
        // itself, so they cannot reach anything behind it.
        if (e.Key is Key.Tab or Key.Space or Key.Enter) return;

        e.Handled = true;
    }

    /// <summary>
    /// Which of the dropped files this app has anything to say about.
    ///
    /// Everything else is ignored rather than refused: a folder or a text dragged over by
    /// accident should do nothing, not raise a dialog about itself.
    /// </summary>
    private static List<string> Droppable(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is not string[] files) return [];

        return files.Where(IncomingFiles.Understood).ToList();
    }

    private void OnFilesDraggedOver(object sender, DragEventArgs e)
    {
        e.Effects = Droppable(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>
    /// Takes files dropped on the window. A project is asked about; anything else is imported.
    ///
    /// A dropped project could reasonably mean either thing - put this up in place of what I
    /// have, or add it to it - and guessing the first way throws away work that was never saved.
    /// A model has only the one thing to mean, so it goes straight in.
    /// </summary>
    private void OnFilesDropped(object sender, DragEventArgs e)
    {
        var files = Droppable(e.Data);
        e.Handled = true;

        if (files.Count == 0 || viewModel.IsBusy || viewModel.TakeInOpenTool(files) || viewModel.IsToolInHand) return;

        if (!IncomingFiles.NeedsAsking(files))
        {
            viewModel.ImportFiles(files);
            return;
        }

        var asking = new DropDialog(files[0]) { Owner = this };
        if (asking.ShowDialog() != true) return;

        if (asking.OpenAsProject) viewModel.OpenDropped(files[0]);
        else viewModel.ImportFiles(files);
    }

    /// <summary>
    /// Swallows the shortcuts while a tool has the object.
    ///
    /// The ribbon greys out, but a shortcut does not need a button: the InputBindings on the
    /// window fire wherever focus is, so Delete during a split took the object out from under
    /// it. Typing is left alone - the tool's own boxes are the one thing still live - and so is
    /// Escape, which is how you put the tool down.
    /// </summary>
    private void OnToolKey(object sender, KeyEventArgs e)
    {
        if (!viewModel.IsToolInHand || e.Key is Key.Escape) return;

        bool typing = Keyboard.FocusedElement is TextBox;

        // While sketching, Enter closes the outline and Backspace takes back a point.
        if (viewModel.IsSketchMode && !typing && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Back)
        {
            if (e.Key == Key.Enter) viewModel.CloseSketch();
            else viewModel.UndoSketch();
            e.Handled = true;
            return;
        }

        // Enter applies the tool, as Escape puts it down: from anywhere but a box being typed in,
        // where Enter keeps meaning "take this number", or a button or list that has its own use
        // for it. Ctrl+Enter applies from inside a box too, taking the number first.
        if (e.Key is Key.Enter && !viewModel.IsSketchMode
            && (Keyboard.Modifiers is ModifierKeys.Control
                || (Keyboard.Modifiers is ModifierKeys.None && Keyboard.FocusedElement is not (TextBox or ButtonBase or ComboBox))))
        {
            if (Keyboard.FocusedElement is TextBox box)
            {
                if (NumberField.GetIsOn(box)) NumberField.Resolve(box);
                box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            }
            if (viewModel.ApplyActiveTool())
            {
                e.Handled = true;
                return;
            }
        }

        // Any chord with Ctrl in it, Ctrl+Shift+A - select nothing - among them. Catching Ctrl alone
        // let that one through, and the selection went from under the tool.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            // Cut, copy, paste and select-all belong to the box being typed in.
            if (typing && Keyboard.Modifiers is ModifierKeys.Control && e.Key is Key.C or Key.V or Key.X or Key.A) return;

            e.Handled = true;
            return;
        }

        if (!typing && e.Key is Key.Delete or Key.Back) e.Handled = true;
    }

    /// <summary>
    /// The keys that run a view-model command, bound from the table F1 lists them from, so the
    /// list and the keys cannot come apart.
    /// </summary>
    private void BindShortcuts()
    {
        foreach (var shortcut in Shortcuts.Keyed.Where(s => s.Command is not null))
        {
            var command = (ICommand)typeof(MainViewModel).GetProperty(shortcut.Command!)!.GetValue(viewModel)!;

            // Set property by property rather than through the constructor, which refuses a plain
            // key such as Delete on its own.
            InputBindings.Add(new KeyBinding
            {
                Command = command,
                CommandParameter = shortcut.Parameter,
                Key = shortcut.Key,
                Modifiers = shortcut.Modifiers
            });
        }
    }

    /// <summary>
    /// The keys the window answers itself - modes, nudges, views and F1. Deliberately not
    /// Window.InputBindings: an unmodified key binding there fires no matter what has focus, so
    /// typing an "s" into the name field would silently switch tool instead of typing.
    /// </summary>
    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        // A number typed and not yet taken is taken back first; the next Escape puts the tool down.
        // Here, since this sees the key before the box does.
        if (e.Key is Key.Escape && Keyboard.Modifiers is ModifierKeys.None
            && Keyboard.FocusedElement is TextBox typed && NumberField.Revert(typed))
        {
            e.Handled = true;
            return;
        }

        // Escape first, and before the checks below: it has to work while the caret is sitting
        // in one of the tool's own boxes, which is exactly where it usually is.
        if (e.Key is Key.Escape && Keyboard.Modifiers is ModifierKeys.None
            && viewModel.CancelActiveTool())
        {
            e.Handled = true;
            return;
        }

        var action = Shortcuts.ActionFor(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        if (action == KeyAction.None) return;

        // The list is worth having whatever else is going on, a tool in hand included.
        if (action == KeyAction.ShowShortcuts)
        {
            viewModel.IsShortcutsPanelOpen = !viewModel.IsShortcutsPanelOpen;
            e.Handled = true;
            return;
        }

        if (action == KeyAction.FindTool)
        {
            FindTool();
            e.Handled = true;
            return;
        }

        if (Keyboard.FocusedElement is TextBox) return;

        // X-ray changes only how the plate is drawn, and is most use while a tool has it.
        if (action == KeyAction.Xray)
        {
            viewModel.ShowXray = !viewModel.ShowXray;
            e.Handled = true;
            return;
        }

        if (viewModel.IsToolInHand) return; // the mode buttons are greyed out with the rest
        if (Shortcuts.IsNudge(action) && FocusWantsArrows()) return;

        float step = viewModel.NudgeStep * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10f : 1f);

        switch (action)
        {
            case KeyAction.Move: viewModel.GizmoMode = GizmoMode.Move; break;
            case KeyAction.Rotate: viewModel.GizmoMode = GizmoMode.Rotate; break;
            case KeyAction.Resize: viewModel.GizmoMode = GizmoMode.Scale; break;
            case KeyAction.OneWayOnly: viewModel.ScaleOneSide = !viewModel.ScaleOneSide; break;
            case KeyAction.StopOnContact: viewModel.StopOnContact = !viewModel.StopOnContact; break;
            case KeyAction.NudgeLeft: viewModel.Nudge(new Vector3(-step, 0, 0)); break;
            case KeyAction.NudgeRight: viewModel.Nudge(new Vector3(step, 0, 0)); break;
            case KeyAction.NudgeBack: viewModel.Nudge(new Vector3(0, step, 0)); break;
            case KeyAction.NudgeForward: viewModel.Nudge(new Vector3(0, -step, 0)); break;
            case KeyAction.NudgeUp: viewModel.Nudge(new Vector3(0, 0, step)); break;
            case KeyAction.NudgeDown: viewModel.Nudge(new Vector3(0, 0, -step)); break;
            case KeyAction.ZoomToFit: ZoomExtents(); break;
            case KeyAction.ViewTop: OnViewTop(this, e); break;
            case KeyAction.ViewFront: OnViewFront(this, e); break;
            case KeyAction.ViewRight: OnViewRight(this, e); break;
            case KeyAction.ViewIsometric: OnViewIso(this, e); break;
            case KeyAction.HideSelection: viewModel.HideSelection(); break;
            case KeyAction.ShowAll: viewModel.ShowAll(); break;
            case KeyAction.LockSelection: viewModel.LockSelection(); break;
            case KeyAction.UnlockAll: viewModel.UnlockAll(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>An arrow key coming up ends the nudge it was making, as one undo step.</summary>
    private void OnWindowKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown)
            viewModel.EndNudge();
    }

    /// <summary>
    /// Whether the arrow keys already mean something where the focus is: moving through the object
    /// list or a drop-down, along a slider, or through text. There they are left alone.
    /// </summary>
    private static bool FocusWantsArrows()
    {
        for (var at = Keyboard.FocusedElement as DependencyObject; at is not null;
             at = Tree.Above(at))
        {
            if (at is TextBoxBase or ListBox or ComboBox or Slider) return true;
            if (at is Window) break;
        }

        return false;
    }

    // --- Manipulator ------------------------------------------------------------------

    /// <summary>
    /// A click in the viewport takes the keyboard back from a box in a tool's panel. The panel's
    /// first box has the caret when it opens, and while it has it M, R and S are letters going
    /// into the box, not Move, Rotate and Resize - so the keys did nothing in a Library panel for
    /// as long as anybody had not clicked somewhere else first. The box keeps what was typed:
    /// it is taken when it loses the focus.
    /// </summary>
    private void LeaveTextBox()
    {
        if (Keyboard.FocusedElement is TextBox && !View.Focus()) Keyboard.ClearFocus();
    }

    private void OnGizmoDown(object sender, MouseButtonEventArgs e)
    {
        LeaveTextBox();
        if (gizmo is null) return;

        gizmo.Modifiers = Keyboard.Modifiers;
        if (!gizmo.TryBeginDrag(e.GetPosition(GizmoLayer), e.OriginalSource)) return;

        GizmoLayer.CaptureMouse();
        ProfileFollowsDrag();
        e.Handled = true;
    }

    private void OnGizmoMove(object sender, MouseEventArgs e)
    {
        if (gizmo is not { IsDragging: true }) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        gizmo.Modifiers = Keyboard.Modifiers;
        gizmo.ContinueDrag(e.GetPosition(GizmoLayer));
        e.Handled = true;
    }

    /// <summary>
    /// Re-reads Ctrl, Alt and Shift while a handle is being dragged.
    ///
    /// Alt is swallowed for the whole of it, going down and coming up. Let through, Alt on its own
    /// is Windows' key for the menu: letting it go would put the ribbon into keyboard mode halfway
    /// through a resize, with the pointer still captured by the handle. And it is swallowed even
    /// when it comes up after the mouse, because the drag it belonged to has only just ended.
    /// </summary>
    private void OnDragModifier(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = key is Key.LeftAlt or Key.RightAlt;

        if (!alt && key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift))
            return;

        if (gizmo is { IsDragging: true })
        {
            gizmo.Modifiers = Keyboard.Modifiers;
            gizmo.Refresh();

            if (alt)
            {
                swallowAltUp = e.IsDown;
                e.Handled = true;
            }
            return;
        }

        if (alt && e.IsUp && swallowAltUp)
        {
            swallowAltUp = false;
            e.Handled = true;
        }
    }

    private void OnGizmoUp(object sender, MouseButtonEventArgs e)
    {
        if (gizmo is not { IsDragging: true }) return;

        GizmoLayer.ReleaseMouseCapture();
        gizmo.EndDrag();

        // A Library part resized by its handles is made again at that size, now it is let go.
        viewModel.SettleHeldSize();
        viewModel.RefreshSelection();
        ProfileFollowsDrag();
        e.Handled = true;
    }

    /// <summary>Drags the objects list's bottom edge: taller or shorter, from a few rows to most of the panel.</summary>
    private void OnObjectListGripDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        double most = Math.Max(SidePanel.ActualHeight - 240, 120);
        ObjectListRow.Height = new GridLength(Math.Clamp(ObjectListRow.ActualHeight + e.VerticalChange, 60, most));
    }

    private void OnTextGizmoDown(object sender, MouseButtonEventArgs e)
    {
        if (placeGizmo is null) return;
        if (!placeGizmo.TryBeginDrag(e.GetPosition(PlacementGizmoLayer), e.OriginalSource)) return;

        PlacementGizmoLayer.CaptureMouse();
        e.Handled = true;
    }

    private void OnTextGizmoMove(object sender, MouseEventArgs e)
    {
        if (placeGizmo is not { IsDragging: true }) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        placeGizmo.ContinueDrag(e.GetPosition(PlacementGizmoLayer));
        e.Handled = true;
    }

    private void OnTextGizmoUp(object sender, MouseButtonEventArgs e)
    {
        if (placeGizmo is not { IsDragging: true }) return;

        PlacementGizmoLayer.ReleaseMouseCapture();
        placeGizmo.EndDrag();
        ShowFacePreview();
        e.Handled = true;
    }

    // --- Recording ---------------------------------------------------------------------

    private int recordSequence;

    /// <summary>The shot taken the instant Apply was clicked, waiting for the label only Executed knows.</summary>
    private (int Number, System.Drawing.Bitmap Image)? recordPendingBefore;

    /// <summary>
    /// The instant a tool's Apply button is clicked, before anything it does has run. The tool's
    /// own panel and preview are still exactly as the user left them - which is the point of a
    /// "before" shot - so this is captured straight away rather than waited for: nothing has
    /// changed yet, so whatever is on screen already is already the right frame. Held rather than
    /// saved outright, since its file name needs the step's label and only Executed knows that.
    /// </summary>
    private void OnRecordBefore()
    {
        if (!viewModel.IsRecording || viewModel.RecordFolder is null) return;

        recordPendingBefore?.Image.Dispose();
        recordPendingBefore = WindowCapture.Capture(this) is { } bitmap ? (++recordSequence, bitmap) : null;
    }

    /// <summary>
    /// The instant a new undo step commits. Every one gets an "after" shot; one with a "before"
    /// waiting on it - a tool with an Apply button - gets that saved alongside it, both under the
    /// step's own label and the same number, so the pair reads as one action.
    /// </summary>
    private async void OnRecordAfter(IUndoableCommand command)
    {
        if (!viewModel.IsRecording || viewModel.RecordFolder is not { } folder) return;

        string label = MainViewModel.SafeFileName(command.Label);
        int number;

        if (recordPendingBefore is { } before)
        {
            number = before.Number;
            WindowCapture.SaveBitmap(before.Image, System.IO.Path.Combine(folder, $"{number:000}-before-{label}.png"));
            before.Image.Dispose();
            recordPendingBefore = null;
        }
        else
        {
            number = ++recordSequence;
        }

        // The scene has just changed; give the viewport an actual paint before a screenshot of
        // it means anything, and Direct3D's own frame lags a WPF layout pass by a tick or two
        // beyond that.
        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Render);
        await Task.Delay(120);
        WindowCapture.Save(this, System.IO.Path.Combine(folder, $"{number:000}-after-{label}.png"));
    }

    /// <summary>
    /// Redraws whatever the running tool is showing on the face.
    ///
    /// Both tools share the one highlight, so whichever is running has to be the one asked. Going
    /// straight to the lettering while engraving was what made the pattern vanish the moment its
    /// grip was let go: there is no lettering face then, and drawing nothing takes the highlight,
    /// the outline and the pattern away with it.
    /// </summary>
    private void ShowFacePreview()
    {
        if (renderer is null) return;

        if (viewModel.IsEmbossMode) ShowEmbossPreview();
        // Keyholes too: letting go of a handle drew the engraving's preview, which there is none
        // of, and the keyholes went with it.
        else if (viewModel.IsWallMountMode) renderer.ShowFace(viewModel.WallMountFace, null, viewModel.WallMountPreview());
        else if (viewModel.IsEditHoleMode) ShowEditHole();
        else renderer.ShowFace(viewModel.EngraveFace, viewModel.EngravePreview);
    }

    /// <summary>The hole pointed at or picked, lit, and where its mouth is going.</summary>
    private void ShowEditHole() => renderer?.ShowFace(
        viewModel.EditHoleFace, null, viewModel.EditHolePreview(), viewModel.HasEditHole ? AlignFacePickedColour : null);

    /// <summary>
    /// The lettering laid on the object, so its placement can be seen before it is committed.
    ///
    /// Wrapped lettering has to be divided finely enough to follow the curve, which is far too
    /// much geometry to rebuild on every mouse move. During a drag the dashed box carries the
    /// placement on its own and the lettering catches up when the handle is let go.
    /// </summary>
    private void ShowEmbossPreview()
    {
        if (renderer is null) return;

        bool tooHeavy = viewModel.IsEmbossWrapped && placeGizmo is { IsDragging: true };
        renderer.ShowFace(viewModel.EmbossFace, null, tooHeavy ? null : viewModel.EmbossPreview());
    }

    /// <summary>
    /// Keeps the placement handles on whatever is being placed, and hides them outside the tools
    /// that use them. Lettering gets all three handles; an engraved pattern, a laid texture and a
    /// field wrapped round a barrel cover the whole face and have no angle, so they get the grip
    /// alone - and a box round one would be the face itself, which says nothing.
    /// </summary>
    private void RefreshPlacementGizmo()
    {
        if (placeGizmo is null) return;

        // A drag is already moving the handles; re-showing them from the value it just published
        // would fight the pointer.
        if (placeGizmo.IsDragging) return;

        placeGizmo.MeasuredFrom = viewModel.IsEditHoleMode ? "where it was" : "the middle";
        if (viewModel.IsEmbossMode)
        {
            bool slides = viewModel.TextureSlides;

            placeGizmo.Noun = slides ? "Texture" : viewModel.UsesTexture ? "Pattern" : "Lettering";
            placeGizmo.ScalesFreely = viewModel.UsesTexture;
            // Brickwork is set out from the corners, so there is nothing to slide or size.
            placeGizmo.Show(
                viewModel.HasEmbossFace && !viewModel.IsMasonryMode, viewModel.EmbossSurface(),
                viewModel.EmbossPlacement, viewModel.EmbossExtent,
                slides ? PlacementHandles.Move : PlacementHandles.All | PlacementHandles.Scale);
        }
        else if (viewModel.IsWallMountMode)
        {
            placeGizmo.Noun = "Keyholes";
            placeGizmo.ScalesFreely = false;
            placeGizmo.Show(
                viewModel.HasWallMountFace, viewModel.WallMountSurface(),
                viewModel.WallMountPlacement, viewModel.WallMountExtent, PlacementHandles.All);
        }
        else if (viewModel.IsEditHoleMode)
        {
            placeGizmo.Noun = "Hole";
            placeGizmo.ScalesFreely = false;
            placeGizmo.Show(
                viewModel.HasEditHole, viewModel.EditHoleSurface(),
                viewModel.EditHolePlacement, viewModel.EditHoleExtent, PlacementHandles.Move | PlacementHandles.Box);
        }
        else if (viewModel.IsEngraveMode)
        {
            placeGizmo.Noun = "Pattern";
            placeGizmo.Show(
                viewModel.HasEngraveFace, viewModel.EngraveSurface(),
                viewModel.EngravePlacement, viewModel.EngraveExtent, PlacementHandles.Move);
        }
        else
        {
            placeGizmo.Show(false, null, SurfacePlacement.Middle, Vector2.Zero);
        }
    }

    private void OnSplitGizmoDown(object sender, MouseButtonEventArgs e)
    {
        if (splitGizmo is null) return;
        if (!splitGizmo.TryBeginDrag(e.GetPosition(SplitGizmoLayer), e.OriginalSource)) return;

        SplitGizmoLayer.CaptureMouse();
        e.Handled = true;
    }

    private void OnSplitGizmoMove(object sender, MouseEventArgs e)
    {
        if (splitGizmo is not { IsDragging: true }) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        splitGizmo.ContinueDrag(e.GetPosition(SplitGizmoLayer));
        e.Handled = true;
    }

    private void OnSplitGizmoUp(object sender, MouseButtonEventArgs e)
    {
        if (splitGizmo is not { IsDragging: true }) return;

        SplitGizmoLayer.ReleaseMouseCapture();
        splitGizmo.EndDrag();

        // Whatever the throttle was waiting for, the drag is over and the preview should be
        // showing where the plane actually ended up.
        RefreshSplitPreview(now: true);
        e.Handled = true;
    }

    /// <summary>With Profile open, a part taken up is shown whole and one let go of is cut: at once, not when the throttle allows.</summary>
    private void ProfileFollowsDrag()
    {
        if (viewModel.ProfileCuts) RefreshSplitPreview(now: true);
    }

    /// <summary>Keeps the split handles on the plane, and hides them outside split mode.</summary>
    private bool splitPreviewStale;
    private bool connectorMarksStale;
    private readonly Stopwatch splitPreviewClock = Stopwatch.StartNew();
    private double splitPreviewWait;

    private void RefreshSplitGizmo()
    {
        if (splitGizmo is null) return;

        var selection = viewModel.PlaneSubjects;
        bool extrude = viewModel.IsExtrudeMode;
        var stretch = viewModel.StretchPlane;
        bool on = (viewModel.IsSplitMode || extrude || stretch is not null || viewModel.ProfileHandles) && selection.Count > 0;

        // Centred on everything the plane will cut, not on whichever object came first.
        var bounds = Bounds.Empty;
        if (on) foreach (var o in selection) bounds = bounds.Union(o.WorldBounds);
        Vector3 centre = bounds.IsEmpty ? Vector3.Zero : bounds.Center;

        // Extrude down's plane only slides: arrows, never rings, and always flat. Stretch's slides along its axis.
        splitGizmo.Mode = extrude || stretch is not null ? GizmoMode.Move : viewModel.SplitGizmoMode;

        if (extrude) splitGizmo.Show(on, Vector3.UnitZ, viewModel.ExtrudeHeightMillimetres, centre);
        else if (stretch is { } plane) splitGizmo.Show(on, plane.Normal, plane.Offset, centre);
        else splitGizmo.Show(on, viewModel.SplitNormal, viewModel.SplitOffset, centre);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        // The gizmo decides for itself whether it is out of date, by checking where the
        // selection currently projects to rather than by watching the camera and the window
        // size. Those inputs miss a resize that the viewport has not finished applying yet -
        // which is what left the handles stranded in a corner.
        LightTheView();
        CoverWithShadows();
        SettleAnchors();

        if (gizmo is null) return;
        if (gizmo.NeedsReposition || gizmo.IsStale()) gizmo.Reposition();
        if (viewModel.IsSplitMode || viewModel.IsExtrudeMode || viewModel.StretchPlane is not null || viewModel.ProfileHandles) splitGizmo?.Reposition();
        SettleSplitPreview();
        SettleConnectorMarks();
        if (viewModel.IsEmbossMode || viewModel.IsEngraveMode || viewModel.IsWallMountMode || viewModel.IsEditHoleMode) placeGizmo?.Reposition();

        // The tape is anchored to the model rather than to the screen, so it is reprojected with
        // the camera. Only while it is out: this runs on every frame.
        if (viewModel.IsMeasureMode) measure?.Reposition();
        if (viewModel.IsSketchMode) sketchTags?.Reposition();
    }

    private void ShowSketchTags()
    {
        if (viewModel.IsSketchMode)
            sketchTags?.Show(
                viewModel.SketchCursor, viewModel.SketchDimensions(),
                new Vector2(viewModel.PlateWidth / 2f, viewModel.PlateDepth / 2f));
        else
            sketchTags?.Clear();
    }

    /// <summary>A length in the unit the app is set to, with its name: what the tags on a sketch say.</summary>
    private static string SayLength(float millimetres)
    {
        var unit = FastCraft3D.View.LengthConverter.Unit;
        return unit.From(millimetres).ToString(unit.Millimetres <= 1f ? "0.##" : "0.###", System.Globalization.CultureInfo.CurrentCulture)
             + " " + unit.Label;
    }

    public IEffectsManager EffectsManager { get; }

    /// <summary>Brings the 3D view back after a lock, a switch of account or a lost device.</summary>
    private readonly ViewportRevival revival;

    private void OnRenderFault(object? sender, HelixToolkit.SharpDX.Core.Utilities.RelayExceptionEventArgs e)
    {
        e.Handled = true;
        LogRenderFault(e.Exception);
        revival.Lost();
    }

    private int renderFaultsLogged;

    /// <summary>Classic's tool bar, which takes the side panel's tool panels while Classic is chosen.</summary>
    private readonly ToolStrip toolStrip;

    /// <summary>
    /// What broke the drawing, written down: a fault here is swallowed and the drawing restarted,
    /// so one that comes back every frame left a black view and nothing anywhere to say why. The
    /// first few of a run, beside the crash log; a fault every frame would otherwise fill the disk.
    /// </summary>
    private void LogRenderFault(Exception? fault)
    {
        if (fault is null || renderFaultsLogged++ >= 5) return;
        LogRender($"{viewModel.UiMode.Name}{Environment.NewLine}{fault}{Environment.NewLine}");
    }

    private int revivalsLogged;

    /// <summary>What bringing the view back took, in the same log: it happens behind a lock, and only on some computers.</summary>
    private void LogRevival(string what)
    {
        if (revivalsLogged++ < 200) LogRender(what);
    }

    private static void LogRender(string what)
    {
        try
        {
            string log = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3DFastCraft", "render.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}");
        }
        catch
        {
            // Nowhere to write it: the drawing is restarted all the same.
        }
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => LogRevival($"Windows: {e.Reason}"));
        switch (e.Reason)
        {
            case Microsoft.Win32.SessionSwitchReason.SessionLock:
            case Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect:
            case Microsoft.Win32.SessionSwitchReason.RemoteDisconnect:
                revival.Away = true;
                break;

            case Microsoft.Win32.SessionSwitchReason.SessionUnlock:
            case Microsoft.Win32.SessionSwitchReason.ConsoleConnect:
            case Microsoft.Win32.SessionSwitchReason.RemoteConnect:
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(revival.Back));
                break;
        }
    }

    /// <summary>
    /// Left drag orbits, right drag pans, the wheel zooms.
    ///
    /// Two separate things have to agree that Z is up. The camera's own UpDirection only decides
    /// which way the picture is oriented; the turntable spins about <c>ModelUpDirection</c>, a
    /// property of the viewport that defaults to Y. Leaving it at the default made a horizontal
    /// drag orbit around the green axis and let the scene roll onto its side, which is wrong for
    /// a build plate. Zoom-to-extents reads the same property. (The toolkit's view cube did too,
    /// and still came out with the colours and labels of a Y-up cube - a blue face reading "L" -
    /// so it is off: the View tab and keys 1-4 do what it did, and the axis indicator in the
    /// corner already says which way is up.) The toolkit
    /// already defaults to turntable rotation, which is the behaviour we want once it is told
    /// which way is up.
    ///
    /// The gestures are set explicitly too: the toolkit's defaults bind panning to the middle
    /// button, which is awkward on a trackpad and not what 3D Builder does.
    /// </summary>
    /// <summary>The web interface, while it is running.</summary>
    private Web.WebServer? webServer;

    private async Task StartWeb(Web.WebOptions options)
    {
        Web.WebServer server;
        try
        {
            server = await Web.WebServer.Start(options, viewModel);
        }
        catch (IOException ex)
        {
            Prompt.Show($"The web interface could not start on port {options.Port}. {ex.Message}", "Web interface",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Closed += (_, _) => server.Stop();
        webServer = server;
        WebLinkButton.Visibility = ClassicWebLinkButton.Visibility = Visibility.Visible;
        viewModel.Status = $"Web interface on port {options.Port}";

        // Said, not just done: the link made up from the short key is refused, with nothing to say why.
        if (options.KeyTooShort)
            Prompt.Show($"The password given with --web-password is too short: it takes {Web.WebOptions.ShortestKey} characters or more. "
                + "One was made up instead. It is under File > Web link, or Web link in the menu of Classic mode.",
                "Web interface", MessageBoxButton.OK, MessageBoxImage.Warning);

        if (options.OpenBrowser) Process.Start(new ProcessStartInfo(server.OwnLink) { UseShellExecute = true });
    }

    private void ConfigureCameraGestures()
    {
        View.ModelUpDirection = new Media3D.Vector3D(0, 0, 1);

        View.UseDefaultGestures = false;
        View.InputBindings.Clear();
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Rotate, new MouseGesture(MouseAction.LeftClick)));
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Pan, new MouseGesture(MouseAction.RightClick)));
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Zoom, new MouseGesture(MouseAction.MiddleClick)));

        // The same with Ctrl held, which a gesture with no keys in it does not match: while
        // measuring, Ctrl is how the view is moved over a part without putting a point down.
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Rotate, new MouseGesture(MouseAction.LeftClick, ModifierKeys.Control)));
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Pan, new MouseGesture(MouseAction.RightClick, ModifierKeys.Control)));
        View.InputBindings.Add(new MouseBinding(ViewportCommands.Zoom, new MouseGesture(MouseAction.MiddleClick, ModifierKeys.Control)));
    }

    /// <summary>The perspective camera's horizontal field of view, and what the orthographic one is sized to match.</summary>
    private const double FieldOfViewDegrees = 45;

    private static PerspectiveCamera CreateCamera() => new()
    {
        // Z-up to match the STL/slicer convention and the build plate.
        Position = new Media3D.Point3D(180, -240, 160),
        LookDirection = new Media3D.Vector3D(-180, 240, -160),
        UpDirection = new Media3D.Vector3D(0, 0, 1),
        NearPlaneDistance = 0.5,
        FarPlaneDistance = 20000,
        FieldOfView = FieldOfViewDegrees
    };

    /// <summary>
    /// Swaps the camera between perspective and orthographic when the View tab asks.
    ///
    /// A new camera rather than a setting on the old one: the toolkit has no such setting. It is
    /// put where the old one was looking from, sized so the part at the middle of the view
    /// stays the same size on screen - an orthographic camera has no distance, only a width, and
    /// the width a 45 degree view covers at the point it is looking at is what keeps the switch
    /// from jumping.
    /// </summary>
    private void ApplyProjection()
    {
        if (View.Camera is not ProjectionCamera now) return;

        bool orthographic = viewModel.ShowOrthographic;
        if (orthographic == now is OrthographicCamera) return;

        var look = now.LookDirection;
        double distance = look.Length;
        if (distance < 1e-6) return;

        var target = now.Position + look;
        double halfTan = Math.Tan(FieldOfViewDegrees * Math.PI / 360.0);

        ProjectionCamera next;
        if (orthographic)
        {
            next = new OrthographicCamera { Width = 2 * distance * halfTan, Position = now.Position, LookDirection = look };
        }
        else
        {
            double width = now is OrthographicCamera ortho ? ortho.Width : 2 * distance * halfTan;
            double back = Math.Max(width / (2 * halfTan), 1);
            var along = look / distance;
            next = new PerspectiveCamera { FieldOfView = FieldOfViewDegrees, Position = target - along * back, LookDirection = along * back };
        }

        next.UpDirection = now.UpDirection;
        next.NearPlaneDistance = 0.5;
        next.FarPlaneDistance = 20000;
        View.Camera = next;
    }

    // --- Dragging the ends of the tape -------------------------------------------------
    //
    // The first click of a measurement is rarely on the exact corner meant, and correcting it
    // used to mean starting the measurement again - the third click begins a fresh one. The
    // markers are hit-testable now, so an end can simply be taken hold of and moved.

    private void OnMeasureDown(object sender, MouseButtonEventArgs e)
    {
        if (measure is null || !viewModel.IsMeasureMode || IsControlDown || !IsShiftDown) return;

        var held = measure.PointsAt(e.GetPosition(View));
        if (held.Count == 0) return;
        heldMeasure = held;

        MeasureLayer.CaptureMouse();
        e.Handled = true;
    }

    private void OnMeasureMove(object sender, MouseEventArgs e)
    {
        if (heldMeasure is not { } held || e.LeftButton != MouseButtonState.Pressed) return;

        var screen = e.GetPosition(View);
        var hit = FirstHit(screen);
        var target = renderer?.Resolve(hit?.ModelHit);

        // Off the model there is nothing to measure to, so the end simply stays where it was
        // rather than flying off to wherever the ground plane happens to be.
        if (target is null) return;

        var to = SnappedPoint(screen, target, ToVector3(hit!.PointHit));
        foreach (var (tape, index) in held) viewModel.MoveMeasurePoint(tape, index, to);
        e.Handled = true;
    }

    private void OnMeasureUp(object sender, MouseButtonEventArgs e)
    {
        if (heldMeasure is null) return;

        heldMeasure = null;
        MeasureLayer.ReleaseMouseCapture();
        e.Handled = true;
    }

    // --- Selection and dragging ------------------------------------------------------

    private void OnViewportLeftDown(object sender, MouseButtonEventArgs e)
    {
        LeaveTextBox();
        var screen = e.GetPosition(View);
        var hit = FirstHit(screen, selectable: true);
        var target = renderer?.Resolve(hit?.ModelHit);

        pendingToggleOff = false;
        pendingExclusive = false;
        pendingClear = false;
        pressScreen = screen;

        // Placing connectors by hand: the click is read on release, so a drag still turns the view.
        if (viewModel.IsConnectMode && viewModel.ConnectorsByHand) return;

        // A tool's panel leaves the viewport live for looking round its preview, not for picking:
        // a click that changed the selection would change what the tool is working on.
        if (viewModel.PanelHoldsScene) return;

        // Sketching: a click places a point on the plate and nothing else. The press is kept from
        // the camera, so clicks do not turn the view; right-drag and the wheel still pan and zoom.
        if (viewModel.IsSketchMode)
        {
            if (TryIntersectPlane(screen, 0f, out var onPlate))
            {
                if (viewModel.SketchSizing)
                {
                    viewModel.PlaceSizePoint(new Vector2(onPlate.X, onPlate.Y));
                }
                else if (viewModel.SketchMovesPicture)
                {
                    sketchPictureDrag = (viewModel.SketchPictureAt, new(onPlate.X, onPlate.Y));
                    View.CaptureMouse();
                }
                else if (viewModel is { HasSketchFace: true, SketchMovesFace: true })
                {
                    sketchFaceDrag = (new(viewModel.SketchFaceX, viewModel.SketchFaceY), new(onPlate.X, onPlate.Y));
                    View.CaptureMouse();
                }
                else if (viewModel.CurrentSketchTool == FastCraft3D.Geometry.Sketches.SketchTool.Freehand)
                {
                    // Held, so the stroke still ends if the pointer is let go off the viewport.
                    viewModel.BeginSketchStroke(new Vector2(onPlate.X, onPlate.Y));
                    View.CaptureMouse();
                }
                else if (SketchHandleAt(screen) is { } grabbed)
                {
                    // Taken hold of, not yet moved: a press that goes nowhere is still a click,
                    // and a click on the first point is what closes the outline. Which of the two
                    // it was is settled when the button comes up.
                    sketchGrab = grabbed;
                    sketchDragging = false;
                    View.CaptureMouse();
                }
                else
                {
                    viewModel.PlaceSketchPoint(new Vector2(onPlate.X, onPlate.Y), OnFirstSketchPoint(screen));
                }
            }

            e.Handled = true;
            return;
        }

        if (viewModel.IsLayMode && SightLine(screen) is var (origin, direction)
            && viewModel.LayOnRestingFace(origin, direction))
        {
            e.Handled = true;
            return;
        }

        if (target is null)
        {
            // With sticky selection on, empty space never changes anything. With it off, a
            // click out here clears the selection - but only a click: the same press is also
            // how a camera orbit begins, so the decision waits for the release.
            // Never while a tool is out: the tool is working on the selection.
            if (!viewModel.IsToolInHand && !viewModel.StickySelection && !IsShiftDown && !IsControlDown) pendingClear = true;
            return; // unhandled, so the camera gesture takes over
        }

        // Profile's plane is to go on the next face clicked.
        if (viewModel.ProfilePicksFace && viewModel.ProfileCuts)
        {
            viewModel.PutProfileOn(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        // Measuring takes over the click before anything else does; the tape is the only
        // thing a click means while it is out.
        if (viewModel.IsMeasureMode)
        {
            // Ctrl held hands the press to the camera alone - turn, pan, zoom - even over a part,
            // where a plain press would put a point down. It picks and moves nothing.
            if (IsControlDown) return;

            // Shift is for taking hold of a point already down; off one, it puts nothing down.
            if (IsShiftDown)
            {
                e.Handled = true;
                return;
            }

            viewModel.TakeMeasurePoint(SnappedPoint(screen, target, ToVector3(hit!.PointHit)));
            e.Handled = true;
            return;
        }

        if (viewModel.IsLayMode)
        {
            viewModel.LayOnFace(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        // Snapped as the tape's ends are: a pivot is nearly always a corner, the middle of an
        // edge or the centre of a hole, and none of those is where the pointer actually landed.
        if (viewModel.IsPivotMode)
        {
            viewModel.TakePivot(target, SnappedPoint(screen, target, ToVector3(hit!.PointHit)));
            RefreshPivotMark();
            e.Handled = true;
            return;
        }

        if (viewModel.IsWallMountMode)
        {
            if (!viewModel.Scene.Selection.Contains(target))
            {
                PressLikeFileExplorer(target);
                viewModel.RefreshSelection();
            }

            viewModel.PickWallMountFace(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        if (viewModel.IsEditHoleMode)
        {
            viewModel.PickEditHole(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        // A cutter's panel is open on a part: a click on one of its faces puts the cutter there.
        if (viewModel.GeneratorFacePick is { } pickFace && pickFace(target, ToVector3(hit!.PointHit), NormalAt(hit)))
        {
            e.Handled = true;
            return;
        }

        if (viewModel.IsEmbossMode)
        {
            // Ctrl+click carries a texture round the walls on to the next one, or lets an end one go.
            if (IsControlDown && viewModel.AddEmbossWall(target, ToVector3(hit!.PointHit), NormalAt(hit)))
            {
                e.Handled = true;
                return;
            }

            if (!viewModel.Scene.Selection.Contains(target))
            {
                PressLikeFileExplorer(target);
                viewModel.RefreshSelection();
            }

            viewModel.PickEmbossFace(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        // Splitting on a picked face: the click sets the plane rather than the selection. The
        // gizmo handles its own drags before this, so only a click on the model itself lands here.
        if (viewModel.IsSplitMode && viewModel.PickSplitPlane(
                target, ToVector3(hit!.PointHit), NormalAt(hit)))
        {
            e.Handled = true;
            return;
        }

        // Surface info reads any face, selected or not, and leaves the selection alone.
        if (viewModel.IsSurfaceInfoMode && viewModel.PickSurfaceInfo(
                target, ToVector3(hit!.PointHit), NormalAt(hit)))
        {
            e.Handled = true;
            return;
        }

        // Align to face: the click picks the reference, not necessarily on a selected object, so
        // the selection is left alone exactly as Split leaves it.
        if (viewModel.IsAlignFaceMode && viewModel.PickAlignFace(
                target, ToVector3(hit!.PointHit), NormalAt(hit)))
        {
            e.Handled = true;
            return;
        }

        // Centre face to face: which of the two faces a click sets follows the object clicked,
        // not the order clicked in, so the selection is left alone here too.
        if (viewModel.IsCentreFaceMode && viewModel.PickCentreFace(
                target, ToVector3(hit!.PointHit), NormalAt(hit)))
        {
            e.Handled = true;
            return;
        }

        // While a face is being picked the click means something else entirely, so it never
        // reaches the selection logic. Clicking a different object switches the selection to it
        // first, which is the only way to engrave something else without leaving the mode.
        if (viewModel.IsEngraveMode)
        {
            if (!viewModel.Scene.Selection.Contains(target))
            {
                PressLikeFileExplorer(target);
                viewModel.RefreshSelection();
            }

            viewModel.PickEngraveFace(target, ToVector3(hit!.PointHit), NormalAt(hit));
            e.Handled = true;
            return;
        }

        if (viewModel.StickySelection) PressWithStickySelection(target);
        else PressLikeFileExplorer(target);

        dragTarget = target;
        dragStartScreen = screen;
        dragMoved = false;
        dragObjects = viewModel.Scene.Selection.ToList();
        dragBefore = dragObjects.Select(TransformState.Capture).ToList();
        dragStartHit = ToVector3(hit!.PointHit);
        dragMeshes = null;
        dragObstacles = null;
        dragContact = null;

        View.CaptureMouse();
        e.Handled = true; // suppress camera orbit while moving an object
    }

    /// <summary>
    /// Each object's corners and edges on the plate, kept while measuring: the pointer asks on
    /// every move, and nothing the tape measures moves while it is out.
    /// </summary>
    private readonly Dictionary<SceneObject, (Mesh Source, Matrix4x4 Transform, Mesh World, List<(Vector3 A, Vector3 B)> Edges)> snapShapes = [];

    /// <summary>How near on screen a corner or an edge has to be to take the point, in pixels.</summary>
    private const double SnapReachPixels = 12;

    /// <summary>
    /// Pulls a picked point onto the corner or edge under the pointer that is nearest the viewer.
    ///
    /// Measured on screen, not in the model. Looking straight down a wall, its top corner and its
    /// foot are the same spot on screen, and the nearest corner in the model to a click on the
    /// floor beside it was the foot: the tape went to the floor while the eye was on the top. So
    /// every corner and edge within reach of the pointer on screen is a candidate, and the one
    /// nearest the viewer wins - except anything behind the face under the pointer, which is
    /// hidden by it.
    /// </summary>
    private Vector3 SnappedPoint(Point screen, SceneObject target, Vector3 hit)
    {
        if (!viewModel.MeasureSnap) return hit;
        if (SnapShape(target) is not var (world, edges)) return SnappedPoint(target, hit);

        var projector = new Viewport3DXProjector(View);
        var view = projector.ViewDirection;
        if (view.LengthSquared() < 1e-12f || SightLine(screen) is not var (origin, direction)) return hit;
        view = Vector3.Normalize(view);

        // Millimetres per pixel at the point hit, to rule out most of the mesh before projecting.
        var across = Vector3.Normalize(Vector3.Cross(view, MathF.Abs(view.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY));
        if (!projector.TryProject(hit, out var onHit) || !projector.TryProject(hit + across, out var onAcross)) return hit;
        double pixelsPerMm = (onAcross - onHit).Length;
        if (pixelsPerMm < 1e-9) return hit;

        float reachMm = (float)(SnapReachPixels / pixelsPerMm);
        float hidden = Vector3.Dot(hit, view) + MathF.Max(reachMm * 0.25f, 0.05f);

        Vector3? best = null;
        float bestDepth = float.MaxValue;
        double bestPixels = double.MaxValue;

        void Consider(Vector3 p, double reach)
        {
            float depth = Vector3.Dot(p, view);
            if (depth > hidden || viewModel.TakenAwayByProfile(p)) return;
            if (Vector3.Cross(p - origin, direction).Length() > reachMm * 2) return;
            if (!projector.TryProject(p, out var at)) return;

            double pixels = (at - screen).Length;
            if (pixels > reach) return;

            // Nearest the viewer first; between two at the same depth, nearest the pointer.
            bool nearer = depth < bestDepth - 0.01f || (MathF.Abs(depth - bestDepth) <= 0.01f && pixels < bestPixels);
            if (!nearer) return;

            best = p;
            bestDepth = depth;
            bestPixels = pixels;
        }

        foreach (var p in world.Positions) Consider(p, SnapReachPixels);
        foreach (var (a, b) in edges) Consider((a + b) * 0.5f, SnapReachPixels);
        if (best is { } corner) return corner;

        foreach (var (a, b) in edges) Consider(ClosestOnSegment(a, b, origin, direction), SnapReachPixels * 0.75);
        return best ?? hit;
    }

    /// <summary>The point of the segment from <paramref name="a"/> to <paramref name="b"/> nearest the sight line.</summary>
    private static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 origin, Vector3 direction)
    {
        var u = b - a;
        var w = a - origin;
        float uu = Vector3.Dot(u, u), ud = Vector3.Dot(u, direction), dd = Vector3.Dot(direction, direction);
        float uw = Vector3.Dot(u, w), dw = Vector3.Dot(direction, w);
        float denominator = uu * dd - ud * ud;
        float s = denominator < 1e-12f ? 0f : Math.Clamp((ud * dw - dd * uw) / denominator, 0f, 1f);
        return a + u * s;
    }

    private (Mesh World, List<(Vector3 A, Vector3 B)> Edges)? SnapShape(SceneObject o)
    {
        // Past this, walking every corner on every move of the pointer is felt; the old snap,
        // nearest in the model, is cheap enough and still right most of the time.
        if (o.Mesh.TriangleCount > 300_000) return null;

        var transform = o.Transform;
        if (snapShapes.TryGetValue(o, out var kept) && ReferenceEquals(kept.Source, o.Mesh) && kept.Transform == transform)
            return (kept.World, kept.Edges);

        var world = o.ToWorldMesh();
        var edges = FeatureEdges.Build(world);
        snapShapes[o] = (o.Mesh, transform, world, edges);
        return (world, edges);
    }

    /// <summary>
    /// Pulls a picked point onto the nearest corner or edge midpoint of the object clicked.
    ///
    /// The radius is generous in world terms but the click has already landed on this object, so
    /// there is no risk of catching something else; measuring corner to corner is the common case
    /// and worth being forgiving about.
    /// </summary>
    private Vector3 SnappedPoint(SceneObject target, Vector3 hit)
    {
        if (!viewModel.MeasureSnap) return hit;

        var world = target.ToWorldMesh();
        float radius = Math.Max(target.WorldBounds.Diagonal * 0.04f, 0.5f);

        return VertexSnap.Nearest(world, hit, radius);
    }

    /// <summary>
    /// Sticky selection: a click toggles just the object clicked and never touches the rest.
    /// No modifier keys, because accumulating is already the default.
    /// </summary>
    private void PressWithStickySelection(SceneObject target)
    {
        pressedAlone = IsAltDown;

        if (target.IsSelected)
        {
            // Acting on the release, not the press. Changing the selection under the pointer now
            // would make an existing selection impossible to drag - the moment you grabbed it,
            // it would be gone.
            pendingToggleOff = true;
        }
        else
        {
            Pick(target);
            viewModel.RefreshSelection();
        }

        selectionAnchor = target;
    }

    /// <summary>
    /// A click on a part of an assembly picks the whole of it and a click on a picked one lets go of
    /// the whole of it - a model made of parts is one thing to point at. Alt picks the one part.
    /// </summary>
    private void Pick(SceneObject target)
    {
        if (pressedAlone) target.IsSelected = true;
        else viewModel.Scene.SelectWithMates(target);
    }

    private void LetGo(SceneObject target)
    {
        if (pressedAlone) target.IsSelected = false;
        else viewModel.Scene.ReleaseWithMates(target);
    }

    /// <summary>
    /// Sticky selection off: the conventions from File Explorer. A plain click selects one
    /// object, Ctrl adds or removes one, and Shift takes everything between the last object
    /// clicked and this one, in the order they appear in the object list.
    /// </summary>
    private void PressLikeFileExplorer(SceneObject target)
    {
        pressedAlone = IsAltDown;

        if (IsShiftDown && selectionAnchor is not null)
        {
            SelectRange(selectionAnchor, target);
            return; // the anchor deliberately stays put, so the range can be re-dragged
        }

        if (IsControlDown)
        {
            if (target.IsSelected) LetGo(target);
            else Pick(target);
            viewModel.RefreshSelection();
            selectionAnchor = target;
            return;
        }

        if (target.IsSelected)
        {
            // Part of a multi-selection: keep the group so it can be dragged, and narrow to
            // this one object - or its assembly - only if the press turns out to be a plain
            // click. An assembly that is the whole selection has nothing to narrow to.
            pendingExclusive = viewModel.Scene.Selection.Count > 1
                && (pressedAlone || !viewModel.Scene.IsOnlyItsAssembly(target));
        }
        else
        {
            viewModel.Scene.ClearSelection();
            Pick(target);
            viewModel.RefreshSelection();
        }

        selectionAnchor = target;
    }

    /// <summary>Selects everything between two objects inclusive, by their order in the scene.</summary>
    private void SelectRange(SceneObject from, SceneObject to)
    {
        var objects = viewModel.Scene.Objects;
        int a = objects.IndexOf(from), b = objects.IndexOf(to);
        if (a < 0 || b < 0) return;

        if (a > b) (a, b) = (b, a);

        viewModel.Scene.ClearSelection();
        for (int i = a; i <= b; i++) objects[i].IsSelected = true;
        viewModel.RefreshSelection();
    }

    private void OnViewportRightDown(object sender, MouseButtonEventArgs e)
    {
        rightPressScreen = e.GetPosition(View);

        // Alt with the right button swings the light. Not the left: Alt and a click there already
        // picks one part of an assembly, and a drag would pick whatever it started on.
        if (IsAltDown)
        {
            BeginLightSwing(rightPressScreen);
            e.Handled = true;
        }
    }

    /// <summary>
    /// The right button, clicked rather than dragged, finishes the outline being sketched: the
    /// usual way out of a polyline, and one hand's worth of mouse nearer than Enter. A right-drag
    /// is the camera's pan and is left to it.
    /// </summary>
    private void OnViewportRightUp(object sender, MouseButtonEventArgs e)
    {
        if (lightSwing is not null)
        {
            EndLightSwing();
            e.Handled = true;
            return;
        }

        // The same for a run of measured points: a right click ends it, and leaves it to be read.
        if (viewModel.IsMeasureMode && IsClick(e.GetPosition(View), rightPressScreen))
        {
            viewModel.FinishMeasure();
            return;
        }

        // Anywhere else a click, not a drag, is the menu: on an object, for the selection; on the plate, for the plate.
        if (!viewModel.IsSketchMode && viewModel.NothingInHand && IsClick(e.GetPosition(View), rightPressScreen))
        {
            // Once the release has been all the way round. The camera's pan starts on the press and has the mouse,
            // and an open menu takes it: opened from here, the camera never heard the button come up, and after the
            // menu had closed the whole plate went about with the pointer.
            var at = e.GetPosition(View);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => OpenViewMenu(at));
            return;
        }

        if (!viewModel.IsSketchMode || !viewModel.CurrentSketch.IsDrawing) return;
        if (!IsClick(e.GetPosition(View), rightPressScreen)) return;

        // Not marked handled, however tempting. The camera's pan starts on the press and has the
        // mouse; if it never sees the release it keeps it, and the plate then slides about under
        // a button nobody is holding. A pan that went nowhere has moved nothing anyway.
        viewModel.EndSketchLine();
    }

    /// <summary>Whether a click is on the first point of the line being sketched, which closes it.</summary>
    private bool OnFirstSketchPoint(Point screen)
    {
        var chain = viewModel.CurrentSketch.Chain;
        if (chain.Count < 2 || !new Viewport3DXProjector(View).TryProject(new Vector3(chain[0], 0f), out var first)) return false;
        return (first - screen).Length <= 10;
    }

    /// <summary>
    /// The sketch point within reach of a place on screen, if there is one. Measured on screen
    /// rather than on the plate, so how near is near enough does not depend on the zoom.
    /// </summary>
    private (int Loop, int Index, Vector2 From)? SketchHandleAt(Point screen)
    {
        var projector = new Viewport3DXProjector(View);
        (int Loop, int Index, Vector2 From)? best = null;
        double nearest = 10;

        foreach (var (loop, index, at) in viewModel.SketchHandles())
        {
            if (!projector.TryProject(new Vector3(at, 0f), out var where)) continue;

            double away = (where - screen).Length;
            if (away > nearest) continue;

            nearest = away;
            best = (loop, index, at);
        }

        return best;
    }

    private void OnViewportMove(object sender, MouseEventArgs e)
    {
        if (lightSwing is not null)
        {
            if (e.RightButton == MouseButtonState.Pressed) SwingLight(e.GetPosition(View));
            else EndLightSwing();
            e.Handled = true;
            return;
        }

        if (viewModel.IsMeasureMode && heldMeasure is null && measure is not null)
        {
            measure.Editing = IsShiftDown;
            var pointer = e.GetPosition(View);
            var under = FirstHit(pointer);
            var target = renderer?.Resolve(under?.ModelHit);
            measure.Hover(target is null || IsControlDown || IsShiftDown ? null : SnappedPoint(pointer, target, ToVector3(under!.PointHit)));
        }

        if (viewModel.IsPivotMode) RefreshPivotMark(e.GetPosition(View));

        if (viewModel.IsAlignFaceMode)
        {
            var faceHit = FirstHit(e.GetPosition(View), selectable: true);
            if (faceHit is not null && renderer?.Resolve(faceHit.ModelHit) is { } hovered)
                viewModel.HoverAlignFace(hovered, ToVector3(faceHit.PointHit), NormalAt(faceHit));
            else
                viewModel.HoverAlignFace(null, Vector3.Zero, Vector3.Zero);
        }

        if (viewModel.IsConnectMode && viewModel.ConnectorsByHand && SightLine(e.GetPosition(View)) is { } handSight)
            viewModel.HoverConnector(handSight.Origin, handSight.Direction);

        if (viewModel.IsSurfaceInfoMode)
        {
            var faceHit = FirstHit(e.GetPosition(View), selectable: true);
            if (faceHit is not null && renderer?.Resolve(faceHit.ModelHit) is { } hovered)
                viewModel.HoverSurfaceInfo(hovered, ToVector3(faceHit.PointHit), NormalAt(faceHit));
            else
                viewModel.HoverSurfaceInfo(null, Vector3.Zero, Vector3.Zero);
        }

        if (viewModel.IsEditHoleMode && !viewModel.HasEditHole)
        {
            var faceHit = FirstHit(e.GetPosition(View), selectable: true);
            if (faceHit is not null && renderer?.Resolve(faceHit.ModelHit) is { } hovered)
                viewModel.HoverEditHole(hovered, ToVector3(faceHit.PointHit), NormalAt(faceHit));
            else
                viewModel.HoverEditHole(null, Vector3.Zero, Vector3.Zero);
        }

        if (viewModel.IsCentreFaceMode)
        {
            var faceHit = FirstHit(e.GetPosition(View), selectable: true);
            if (faceHit is not null && renderer?.Resolve(faceHit.ModelHit) is { } hovered)
                viewModel.HoverCentreFace(hovered, ToVector3(faceHit.PointHit), NormalAt(faceHit));
            else
                viewModel.HoverCentreFace(null, Vector3.Zero, Vector3.Zero);
        }

        if (viewModel.IsSketchMode && TryIntersectPlane(e.GetPosition(View), 0f, out var onPlate))
        {
            if (sketchPictureDrag is { } pulled)
            {
                viewModel.DragSketchPicture(pulled.Start, pulled.From, new Vector2(onPlate.X, onPlate.Y));
                return;
            }

            if (sketchFaceDrag is { } drag)
            {
                viewModel.DragSketchFace(drag.Start, drag.From, new Vector2(onPlate.X, onPlate.Y));
                return;
            }

            viewModel.MoveSketchCursor(new Vector2(onPlate.X, onPlate.Y));

            if (sketchGrab is { } grab && e.LeftButton == MouseButtonState.Pressed)
            {
                // Still within a click's slack of where it was pressed: it may yet turn out to
                // have been a click rather than a drag.
                if (!sketchDragging && IsClick(e.GetPosition(View), pressScreen)) return;

                sketchDragging = true;
                viewModel.MoveSketchHandle(grab.Loop, grab.Index, new Vector2(onPlate.X, onPlate.Y));
            }
        }

        if (viewModel.IsLayMode && e.LeftButton != MouseButtonState.Pressed
            && SightLine(e.GetPosition(View)) is var (origin, direction))
            viewModel.HoverRestingFace(origin, direction);

        if (dragTarget is null || e.LeftButton != MouseButtonState.Pressed) return;

        var screen = e.GetPosition(View);
        if (!dragMoved)
        {
            // A few pixels of slop so a click with a shaky hand is still a click.
            if (IsClick(screen, dragStartScreen)) return;
            dragMoved = true;
            ProfileFollowsDrag();

            if (!viewModel.CanDragParts)
                viewModel.Status = "Move lock is on - choose Move in the bar below to drag a part, or use its arrows";
        }

        // Held: the press still selected, and the release ends it without a move to undo.
        if (!viewModel.CanDragParts) return;

        // Objects slide on the horizontal plane through the point originally grabbed.
        if (!TryIntersectPlane(screen, dragStartHit.Z, out var current)) return;

        Vector3 delta = current - dragStartHit;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            // Constrain to the dominant axis.
            if (Math.Abs(delta.X) >= Math.Abs(delta.Y)) delta.Y = 0;
            else delta.X = 0;
        }
        delta.Z = 0;

        // Snapped against the object actually grabbed, with the same correction applied to the
        // rest of the selection so the group keeps its shape.
        double step = viewModel.SnapStep;
        if (step > 0)
        {
            delta.X = (float)GizmoMath.SnapTravel(dragBefore[0].Position.X, delta.X, step);
            delta.Y = (float)GizmoMath.SnapTravel(dragBefore[0].Position.Y, delta.Y, step);
        }

        bool stopped = false;
        if (viewModel.StopOnContact)
        {
            float allowed = ContactAllowed(delta);
            float wanted = delta.Length();

            stopped = allowed < wanted - 1e-4f;
            delta = wanted > 1e-6f ? delta * (allowed / wanted) : Vector3.Zero;
        }

        for (int i = 0; i < dragObjects.Count; i++)
            dragObjects[i].Position = dragBefore[i].Position + delta;

        viewModel.LiveStatus = stopped
            ? $"Moved {delta.X:0.#}, {delta.Y:0.#} mm - stopped against another object"
            : $"Moved {delta.X:0.#}, {delta.Y:0.#} mm";
    }

    private void OnViewportLeftUp(object sender, MouseButtonEventArgs e)
    {
        // A panel that takes a click in the view - a corner for Corner tabs - reads it on release,
        // so a drag still turns the view. On a part, the point on it; off one, the point on the plate.
        if (viewModel.HasOpenPanel && viewModel.PanelClick is { } panelClick)
        {
            var released = e.GetPosition(View);
            if (!IsClick(released, pressScreen)) return;

            if (FirstHit(released) is { } hit) panelClick(ToVector3(hit.PointHit));
            else if (TryIntersectPlane(released, 0f, out var onPlate)) panelClick(onPlate);
            return;
        }

        if (viewModel.IsConnectMode && viewModel.ConnectorsByHand)
        {
            if (IsClick(e.GetPosition(View), pressScreen) && SightLine(e.GetPosition(View)) is { } sight)
                viewModel.ClickConnector(sight.Origin, sight.Direction);
            return;
        }

        if (viewModel.IsSketchMode)
        {
            if (View.IsMouseCaptured) View.ReleaseMouseCapture();
            if (sketchPictureDrag is not null)
            {
                sketchPictureDrag = null;
                return;
            }
            if (sketchFaceDrag is not null)
            {
                sketchFaceDrag = null;
                return;
            }
            if (viewModel.CurrentSketch.IsDrawingStroke) viewModel.EndSketchStroke();

            if (sketchGrab is { } grab)
            {
                if (sketchDragging)
                {
                    viewModel.SettleSketchHandle(grab.Loop, grab.Index, grab.From);
                }
                else if (TryIntersectPlane(e.GetPosition(View), 0f, out var onPlate))
                {
                    // It never moved, so it was a click on the point after all.
                    viewModel.PlaceSketchPoint(new Vector2(onPlate.X, onPlate.Y), OnFirstSketchPoint(e.GetPosition(View)));
                }

                sketchGrab = null;
                sketchDragging = false;
            }

            return;
        }

        if (pendingClear)
        {
            pendingClear = false;
            if (IsClick(e.GetPosition(View), pressScreen))
            {
                viewModel.Scene.ClearSelection();
                viewModel.RefreshSelection();
            }
            return;
        }

        if (dragTarget is null) return;
        View.ReleaseMouseCapture();

        if (dragMoved)
        {
            if (TransformCommand.CreateIfChanged("Move", dragObjects, dragBefore) is { } command)
                viewModel.Undo.Execute(command);
        }
        else if (pendingToggleOff)
        {
            // A click, not a drag, on something already selected - so let go of it, and of the
            // rest of its assembly.
            LetGo(dragTarget);
        }
        else if (pendingExclusive)
        {
            // Non-sticky: a plain click on one of several picks out just that object, or its assembly.
            viewModel.Scene.ClearSelection();
            Pick(dragTarget);
        }

        pendingToggleOff = false;
        pendingExclusive = false;
        dragTarget = null;
        dragObjects = [];
        dragBefore = [];
        viewModel.RefreshSelection();
        ProfileFollowsDrag();
    }

    /// <summary>
    /// How far a drag may go the way it is heading before the selection meets something, measured
    /// against the shapes themselves - the same sweep the handles use with Stop on contact, so
    /// pushing an object by its own body and pushing it by an arrow stop in the same place.
    ///
    /// The shapes are taken once for the drag, and the answer is kept while the drag holds its
    /// course: a sweep over a dense model is not something to do on every mouse move, and a drag
    /// that curves round asks again.
    /// </summary>
    private float ContactAllowed(Vector3 travel)
    {
        float wanted = travel.Length();
        if (wanted < 1e-4f) return 0f;

        var way = travel / wanted;

        if (dragContact is { } last && Vector3.Dot(last.Way, way) > 0.9998f)
            return MathF.Min(wanted, last.Allowed);

        dragMeshes ??= dragObjects
            .Select((o, i) => WorldMeshAt(o, dragBefore[i]))
            .ToList();

        dragObstacles ??= viewModel.Scene.Objects
            .Where(o => !dragObjects.Contains(o) && !o.IsHidden)
            .Select(o => o.ToWorldMesh())
            .ToList();

        float allowed = dragObstacles.Count == 0
            ? float.PositiveInfinity
            : MeshSweep.Distance(dragMeshes, dragObstacles, way);

        dragContact = (way, allowed);

        return MathF.Min(wanted, allowed);
    }

    /// <summary>The object in world space as it stood when the drag began.</summary>
    private static Mesh WorldMeshAt(SceneObject o, TransformState state)
    {
        var now = TransformState.Capture(o);
        state.ApplyTo(o);
        var mesh = o.ToWorldMesh();
        now.ApplyTo(o);

        return mesh;
    }

    /// <summary>
    /// The bright red ball: where a pivot would be taken while one is being picked, and where the
    /// pivot is once it has been. Sized off the object, so it reads the same on a 5 mm pin and on
    /// a 200 mm case.
    ///
    /// Without it the tool looked broken. Setting a pivot moves nothing on the plate - that is
    /// what it is for - and the handles are down while a tool is running, so there was nothing on
    /// screen to say anything had happened at all.
    /// </summary>
    private void RefreshPivotMark(Point? pointer = null)
    {
        if (renderer is null) return;

        var selected = viewModel.Selected;
        if (selected is null)
        {
            renderer.ShowPivot(null, 0f);
            return;
        }

        float radius = Math.Clamp(selected.WorldBounds.Size.Length() * 0.014f, 0.3f, 2.5f);

        if (viewModel.IsPivotMode)
        {
            // Only over the object being worked on: a ball hovering over the part next door
            // would say a click there was going to do something, and it is not.
            if (pointer is { } screen)
            {
                var hit = FirstHit(screen, selectable: true);
                pivotHover = renderer.Resolve(hit?.ModelHit) == selected
                    ? SnappedPoint(selected, ToVector3(hit!.PointHit))
                    : null;
            }

            renderer.ShowPivot(pivotHover, radius);
            return;
        }

        pivotHover = null;
        renderer.ShowPivot(selected.PivotIsOwn ? selected.WorldCentre : null, radius);
    }

    /// <summary>Where the pointer last rested on the object, while a pivot is being picked.</summary>
    private Vector3? pivotHover;

    /// <summary>A press and release close enough together to count as a click, not a drag.</summary>
    private static bool IsClick(Point release, Point press) =>
        Math.Abs(release.X - press.X) < ClickSlopPixels && Math.Abs(release.Y - press.Y) < ClickSlopPixels;

    /// <param name="selectable">
    /// Only an object that can be selected: a click to select goes straight through a locked one
    /// to whatever is behind it. Measuring still lands on locked objects - they are there.
    /// </param>
    private HitTestResult? FirstHit(Point screen, bool selectable = false)
    {
        var hits = View.FindHits(screen);
        if (hits is null) return null;

        foreach (var hit in hits)
            if (hit.IsValid && renderer?.Resolve(hit.ModelHit) is { } o && (!selectable || o.CanBeSelected))
                return hit;

        return null;
    }

    /// <summary>
    /// Projects a screen point onto the horizontal plane at height <paramref name="z"/>.
    /// Returns false when the view direction is parallel to that plane.
    /// </summary>
    private bool TryIntersectPlane(Point screen, float z, out Vector3 point)
    {
        point = default;
        var ray = View.UnProject(new SharpDXVector2((float)screen.X, (float)screen.Y));
        var origin = ray.Position;
        var direction = ray.Direction;
        if (Math.Abs(direction.Z) < 1e-6f) return false;

        float t = (z - origin.Z) / direction.Z;
        if (t < 0) return false;

        var hit = origin + direction * t;
        point = new Vector3(hit.X, hit.Y, hit.Z);
        return true;
    }

    private static Vector3 ToVector3(SharpDXVector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// The outward normal of the face hit.
    ///
    /// The renderer works it out from the triangle as stored and then transformed, and a mirrored
    /// part keeps its triangles wound the old way round - so on one the normal pointed in. Every
    /// tool that finds a face by it then threw out the face clicked, or on a thin wall took the
    /// one on the far side: a mirrored wall could not be read by Surface at all.
    /// </summary>
    private Vector3 NormalAt(HitTestResult hit)
    {
        var normal = ToVector3(hit.NormalAtHit);
        return renderer?.Resolve(hit.ModelHit) is { } o && o.Transform.GetDeterminant() < 0 ? -normal : normal;
    }

    /// <summary>The line from the eye through a point on the screen, in world space.</summary>
    private (Vector3 Origin, Vector3 Direction)? SightLine(Point screen)
    {
        var ray = View.UnProject(new SharpDXVector2((float)screen.X, (float)screen.Y));
        var direction = ToVector3(ray.Direction);
        return direction.LengthSquared() < 1e-12f ? null : (ToVector3(ray.Position), Vector3.Normalize(direction));
    }

    private static bool IsControlDown => Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
    private static bool IsAltDown => Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
    private static bool IsShiftDown => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    // --- Properties-panel undo coalescing --------------------------------------------

    private void OnFieldGotFocus(object sender, RoutedEventArgs e)
    {
        // A tool's preview is placed, not edited: it goes when the panel closes, and an undo step
        // for it would only undo nothing.
        if (e.OriginalSource is not TextBox { Tag: "transform" } || viewModel.PanelHandles) return;
        editObjects = viewModel.Scene.Selection.ToList();
        editBefore = editObjects.Select(TransformState.Capture).ToList();
    }

    /// <summary>
    /// Selects the whole value when a numeric field is reached, so typing replaces it rather than
    /// landing in the middle of what is already there.
    /// </summary>
    private void OnFieldFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is TextBox { Tag: "transform" } box) box.SelectAll();
    }

    /// <summary>
    /// The first click on a field focuses it and goes no further.
    ///
    /// Without this the selection made above is undone immediately: focus arrives first, and the
    /// click that caused it then puts the caret where the pointer was and clears the selection.
    /// Swallowing that one click is the usual way round it, and a second click still places the
    /// caret, so picking out a single digit still works.
    /// </summary>
    private void OnFieldClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;

        var box = FindTextBox(source);
        if (box is null || box.IsKeyboardFocusWithin) return;

        box.Focus();
        e.Handled = true;
    }

    /// <summary>
    /// The numeric field a click landed in. A click lands on whatever part of the box's template
    /// is under the pointer, not on the box, so the tree has to be walked back up.
    /// </summary>
    internal static TextBox? FindTextBox(DependencyObject from)
    {
        for (DependencyObject? at = from; at is not null; at = Tree.Above(at))
            if (at is TextBox { Tag: "transform" } box)
                return box;

        return null;
    }

    private void OnFieldLostFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TextBox { Tag: "transform" } || editObjects.Count == 0) return;

        if (TransformCommand.CreateIfChanged("Edit transform", editObjects, editBefore) is { } command)
            viewModel.Undo.Execute(command);

        editObjects = [];
        editBefore = [];
        viewModel.RefreshSelection();
    }

    private void OnFieldLeaving(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OriginalSource is TextBox box) ChangeFieldBy(box);
    }

    /// <summary>
    /// Applies "+=5", "-=5" or "+5" typed into a transform box as a change by that much.
    ///
    /// A plain number, negative ones included, still sets the value: positions below zero are
    /// normal on a plate centred on the origin, so "-5" has to go on meaning minus five.
    ///
    /// Several objects each on their own are changed one by one, since the box shows nothing when
    /// they differ. Everything else - one object, or several as one - has a single value behind
    /// the box, and that value is read, added to and written back through the same property the
    /// box is bound to, so the unit, the lock and the pivot all apply exactly as for a typed number.
    /// </summary>
    private bool ChangeFieldBy(TextBox box)
    {
        if (box.Tag is not "transform") return false;

        bool times = false;
        if (FieldInput.TryParseRelative(box.Text, out float delta)) { }
        else if (FieldInput.TryParseFactor(box.Text, out delta)) times = true;
        else return false;

        var binding = box.GetBindingExpression(TextBox.TextProperty);
        if (binding?.ResolvedSource is not { } source || binding.ResolvedSourcePropertyName is not { } name)
            return false;

        if (!(ReferenceEquals(source, viewModel) && viewModel.ChangeEachBy(name, delta, times)))
        {
            var property = source.GetType().GetProperty(name);
            if (property is null || property.PropertyType != typeof(float) || !property.CanWrite) return false;

            float now = (float)property.GetValue(source)!;
            if (!float.IsFinite(now)) return false;

            property.SetValue(source, times ? now * delta : now + delta);
        }

        // Shows the new value, which also means the binding has nothing left to write on the way out.
        binding.UpdateTarget();
        return true;
    }

    // --- Nudging the numeric fields ---------------------------------------------------

    /// <summary>
    /// How much one nudge moves a value. Shift takes bigger steps and Ctrl finer ones, which is
    /// the convention everywhere else and saves reaching for the keyboard to type an exact figure.
    /// </summary>
    /// <summary>
    /// How much one press moves a field.
    ///
    /// Taken from the unit rather than fixed at one, because one of whatever the box holds is the
    /// wrong amount everywhere except millimetres: one inch is a long way and one thousandth of a
    /// metre is nothing. Shift is ten of them and Ctrl a tenth, as before.
    /// </summary>
    private double NudgeStep()
    {
        double step = viewModel.UnitStep;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return step * 10;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return step / 10;
        return step;
    }

    private void OnFieldKey(object sender, KeyEventArgs e)
    {
        // Enter commits whatever has been typed, in any box. Everything here writes back on
        // losing focus, which is right for undo - but it means a value typed and left sitting
        // there never takes effect, and the last field anyone fills in is exactly the one they
        // do not tab out of.
        if (e.Key == Key.Enter && e.OriginalSource is TextBox typed)
        {
            if (ChangeFieldBy(typed)) typed.SelectAll();

            // A number box works its own "+=5" out first, then puts it into effect itself - all but
            // the transform boxes, which it leaves to this window, a plain number included.
            else if (!NumberField.GetIsOn(typed) || typed.Tag is "transform")
                typed.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            return;
        }

        if (e.OriginalSource is not TextBox { Tag: "transform" } box) return;

        double direction = e.Key switch { Key.Up => 1, Key.Down => -1, _ => 0 };
        if (direction == 0) return;

        Nudge(box, direction * NudgeStep());
        e.Handled = true;
    }

    private void OnFieldWheel(object sender, MouseWheelEventArgs e)
    {
        // Only while the field has focus, so scrolling the properties panel still scrolls it.
        if (e.OriginalSource is not TextBox { Tag: "transform" } box
            || !box.IsKeyboardFocusWithin) return;

        Nudge(box, Math.Sign(e.Delta) * NudgeStep());
        e.Handled = true;
    }

    /// <summary>
    /// Adds to the value in a field and pushes it through immediately.
    ///
    /// These fields commit on focus loss, which keeps typing from being applied a digit at a
    /// time; a nudge is a finished edit on its own, so it updates the source at once. The undo
    /// entry still covers the whole time the field held focus, so holding an arrow key down
    /// produces one step rather than fifty.
    /// </summary>
    private static void Nudge(TextBox box, double amount)
    {
        if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double current))
            return;

        double updated = current + amount;

        // Snap onto the step grid so repeated nudges tidy up a value like 4.37 rather than
        // carrying its rounding error along forever.
        double step = Math.Abs(amount);
        if (step > 0) updated = Math.Round(updated / step) * step;

        box.Text = updated.ToString("0.####", CultureInfo.CurrentCulture);
        box.CaretIndex = box.Text.Length;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    // --- Cut plane preview -----------------------------------------------------------

    /// <summary>
    /// Puts the view settings into the scene. The plate is rebuilt rather than scaled: its
    /// squares are 10 mm so that it doubles as a ruler, and stretching it would make them lie.
    /// </summary>
    private void ApplyViewSettings()
    {
        if (renderer is null) return;

        renderer.Wireframe = viewModel.ShowWireframe;
        ApplyProjection();
        renderer.Xray = viewModel.ShowXray;
        renderer.ShowOutlines = viewModel.ShowOutlines;
        renderer.ShowEdges = viewModel.ShowOrthographic;
        renderer.ShowReflections = viewModel.ShowReflections;
        RefreshFocus();
        renderer.ShowOverhangs(viewModel.ShowOverhangs, viewModel.OverhangAngle, viewModel.OverhangBridge, viewModel.OverhangLine, viewModel.OverhangColour);

        if (plateShown != PlateNow()) RebuildPlate();

        PlateGroup.Visibility = viewModel.ShowPlate ? Visibility.Visible : Visibility.Collapsed;
        Repaint();
    }

    /// <summary>
    /// Asks for a frame after something outside the renderer has changed what is drawn: the
    /// plate, the split plane, a view setting, the window's own size. See ViewportRepaint for
    /// why anything has to ask at all.
    /// </summary>
    private void Repaint() => repaint?.Ask();

    private void RebuildPlate()
    {
        Repaint();

        foreach (var element in PlateGroup.Children) element.Dispose();
        PlateGroup.Children.Clear();

        var look = PlateNow();
        foreach (var element in BuildPlateVisual.Create(look))
            PlateGroup.Children.Add(element);

        plateShown = look;
    }

    /// <summary>Everything the plate is drawn from, so a change to any of it redraws it.</summary>
    /// <remarks>
    /// Classic's table is 3D Builder's: no colored axes, and always the distances, whatever the
    /// Scene panel of the other modes was left at - Classic has no such panel to change them in.
    /// </remarks>
    private PlateLook PlateNow() => new(
        viewModel.PlateWidth, viewModel.PlateDepth, viewModel.PlateHeight,
        viewModel.ShowAxes && !viewModel.IsClassicMode, viewModel.ShowZAxis && !viewModel.IsClassicMode,
        viewModel.ShowGridLabels || viewModel.IsClassicMode,
        viewModel.Unit.Label, viewModel.Unit.Millimetres, Endless: viewModel.IsClassicMode,
        Reflects: viewModel.IsClassicMode && viewModel.ShowReflections, Dark: Theme.IsDark);

    /// <summary>The theme put on as the window opens and whenever another is chosen, and what draws with colours of its own told.</summary>
    private void WireTheme()
    {
        Theme.Use(viewModel.ThemeChoice);
        ShowBackground();
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ThemeChoice)) Theme.Use(viewModel.ThemeChoice); };
        Theme.Changed += () =>
        {
            ShowBackground();
            ApplyViewSettings();
            RefreshSplitPreview();
            viewModel.RetonePrintCheck();
        };
    }

    /// <summary>The language put on as the window opens and whenever another is chosen: see <see cref="Lang"/>.</summary>
    private void WireLanguage()
    {
        Speak();
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.LanguageName)) Speak(); };

        void Speak()
        {
            Lang.Use(viewModel.SpokenPhrases);
            viewModel.SayScalesAgain();
        }
    }

    private void ShowBackground()
    {
        View.BackgroundColor = viewModel.IsToolInHand ? ToolBackground : PlainBackground;
        Repaint();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.GizmoMode) or nameof(MainViewModel.Selected))
        {
            if (gizmo is not null)
            {
                gizmo.Mode = viewModel.GizmoMode;
                gizmo.Rebuild();
            }
        }

        if (e.PropertyName is nameof(MainViewModel.Selected) or nameof(MainViewModel.IsPivotMode))
            RefreshPivotMark();

        if (e.PropertyName is nameof(MainViewModel.VoronoiOutline))
            renderer?.ShowVoronoi(viewModel.VoronoiOutline);

        // The labels are written in the current unit, so a change of unit redraws them.
        if (e.PropertyName is nameof(MainViewModel.UnitLabel)) ApplyViewSettings();

        // Classic draws the table on past the plate, as 3D Builder did, and shows a tool's settings
        // in the bar over the ribbon rather than in the side panel.
        if (e.PropertyName is nameof(MainViewModel.IsClassicMode))
        {
            ApplyViewSettings();
            toolStrip.Place(viewModel.IsClassicMode);
        }

        if (e.PropertyName is nameof(MainViewModel.UniformScale) && gizmo is not null)
            gizmo.UniformScale = viewModel.UniformScale;

        if (e.PropertyName is nameof(MainViewModel.ShowSizeLabels) && gizmo is not null)
            gizmo.ShowSizes = viewModel.ShowSizeLabels;

        if (e.PropertyName is nameof(MainViewModel.Unit)) gizmo?.Reposition();

        if (e.PropertyName is nameof(MainViewModel.ScaleOneSide) && gizmo is not null)
            gizmo.ScaleOneSide = viewModel.ScaleOneSide;

        if (e.PropertyName is nameof(MainViewModel.AroundSelectionCentre) && gizmo is not null)
            gizmo.AroundSelectionCentre = viewModel.AroundSelectionCentre;

        // Not for a face moved under a sketch: the parts it would stop at are not even shown.
        if (e.PropertyName is nameof(MainViewModel.StopOnContact) or nameof(MainViewModel.SketchMovesFace) && gizmo is not null)
            gizmo.StopOnContact = viewModel.StopOnContact && !viewModel.SketchMovesFace;

        if (e.PropertyName is nameof(MainViewModel.KeepOnBedMove) && gizmo is not null)
            gizmo.KeepOnBedMove = viewModel.KeepOnBedMove;

        if (e.PropertyName is nameof(MainViewModel.KeepOnBedScale) && gizmo is not null)
            gizmo.KeepOnBedScale = viewModel.KeepOnBedScale;

        if (e.PropertyName is nameof(MainViewModel.SnapStep) && gizmo is not null)
            gizmo.SnapStep = viewModel.SnapStep;

        // A fresh recording starts its own numbering, rather than carrying on from whichever
        // number an earlier one in the same session left off at.
        if (e.PropertyName is nameof(MainViewModel.IsRecording) && viewModel.IsRecording)
        {
            recordSequence = 0;
            recordPendingBefore?.Image.Dispose();
            recordPendingBefore = null;
        }

        if (e.PropertyName is nameof(MainViewModel.SnapRotation))
        {
            if (gizmo is not null) gizmo.SnapRotation = viewModel.SnapRotation;
            if (splitGizmo is not null) splitGizmo.SnapRotation = viewModel.SnapRotation;
            if (placeGizmo is not null) placeGizmo.SnapRotation = viewModel.SnapRotation;
        }

        if (e.PropertyName is nameof(MainViewModel.IsToolRunning)
            or nameof(MainViewModel.IsEmbossMode)
            or nameof(MainViewModel.IsWallMountMode)
            or nameof(MainViewModel.IsEditHoleMode)
            or nameof(MainViewModel.IsEngraveMode)
            or nameof(MainViewModel.PanelHandles))
        {
            // A tool that has taken the object over owns the handles on it, so the move and
            // resize ones stand down rather than sitting underneath the placement ones - unless the
            // tool hands them to its preview, to be put where it is wanted.
            if (gizmo is not null)
            {
                gizmo.Enabled = !viewModel.IsToolRunning || viewModel.PanelHandles;
                gizmo.RecordsUndo = !viewModel.PanelHandles;
            }
            RefreshPlacementGizmo();
        }

        // A tool has the object: the plate goes a shade cooler, so which mode the window is in
        // can be seen rather than worked out from which buttons have gone grey.
        if (e.PropertyName is nameof(MainViewModel.Light)) ApplyLight();

        if (e.PropertyName is nameof(MainViewModel.IsToolInHand))
            ShowBackground();

        if (e.PropertyName is nameof(MainViewModel.IsSplitMode) or nameof(MainViewModel.IsConnectMode)
            or nameof(MainViewModel.SplitNormal) or nameof(MainViewModel.SplitOffset)
            or nameof(MainViewModel.SplitWithConnectors) or nameof(MainViewModel.Selected)
            || e.PropertyName?.StartsWith("Connector") == true)
        {
            connectorMarksStale = true;
            if (e.PropertyName?.StartsWith("Connector") == true) RefreshSplitPreview();
            if (e.PropertyName != "ConnectorPoints") renderer?.ShowHandFace(viewModel.HandView?.Face);
        }

        if (e.PropertyName is nameof(MainViewModel.SketchPicture)) renderer?.ShowSketchPicture(viewModel.SketchPicture);
        if (e.PropertyName is nameof(MainViewModel.SketchSizeLines)) renderer?.ShowSketchSize(viewModel.SketchSizeLines);
        if (e.PropertyName is nameof(MainViewModel.SketchBackdrop)) renderer?.ShowSketchBackdrop(viewModel.SketchBackdrop);
        if (e.PropertyName is nameof(MainViewModel.SketchFaceSurface))
            renderer?.ShowSketchFace(viewModel.SketchFaceLines, viewModel.SketchFaceSurface, viewModel.SketchFaceColour);

        if (e.PropertyName is nameof(MainViewModel.SplitGizmoMode) && splitGizmo is not null)
            splitGizmo.Mode = viewModel.SplitGizmoMode;

        if (e.PropertyName is nameof(MainViewModel.IsSplitMode)
            or nameof(MainViewModel.SplitGizmoMode)
            or nameof(MainViewModel.SplitNormal)
            or nameof(MainViewModel.SplitOffset)
            or nameof(MainViewModel.IsExtrudeMode)
            or nameof(MainViewModel.ExtrudeHeightMillimetres)
            or nameof(MainViewModel.ProfileCuts)
            or nameof(MainViewModel.ProfileHandles)
            or nameof(MainViewModel.StretchPlane)
            or nameof(MainViewModel.Selected))
        {
            RefreshSplitGizmo();
        }

        // Connect objects is in the list as well: it fades the upper part so the marks on the face
        // the two share can be seen. Left out, the fade neither arrived when the tool opened nor
        // went when it closed, and a part stayed see-through after Cancel.
        if (e.PropertyName is nameof(MainViewModel.IsSplitMode)
            or nameof(MainViewModel.IsConnectMode)
            or nameof(MainViewModel.SplitWithConnectors)
            or nameof(MainViewModel.SplitNormal)
            or nameof(MainViewModel.SplitOffset)
            or nameof(MainViewModel.SplitKeep)
            or nameof(MainViewModel.SplitOffcut)
            or nameof(MainViewModel.SplitFillsCut)
            or nameof(MainViewModel.ProfileCuts)
            or nameof(MainViewModel.ProfileKeep)
            or nameof(MainViewModel.ShowProfile)
            or nameof(MainViewModel.OutlineProfile)
            or nameof(MainViewModel.ProfileColour)
            or nameof(MainViewModel.Selected))
        {
            RefreshSplitPreview();
        }

        if (e.PropertyName is nameof(MainViewModel.IsSplitMode)
            or nameof(MainViewModel.SplitAxis)
            or nameof(MainViewModel.SplitNormal)
            or nameof(MainViewModel.SplitOffset)
            or nameof(MainViewModel.SplitPlaneVisible)
            or nameof(MainViewModel.StretchPlane)
            or nameof(MainViewModel.ProfileCuts)
            or nameof(MainViewModel.IsExtrudeMode)
            or nameof(MainViewModel.ExtrudeHeightMillimetres))
        {
            UpdateSplitPlane();
        }
    }

    private void UpdateSplitPlane()
    {
        Repaint();

        if (splitPlaneVisual is not null)
        {
            OverlayGroup.Children.Remove(splitPlaneVisual);
            splitPlaneVisual.Dispose();
            splitPlaneVisual = null;
        }

        if (!viewModel.SplitPlaneVisible && !viewModel.IsExtrudeMode && viewModel.StretchPlane is null) return;

        var selection = viewModel.PlaneSubjects;
        if (selection.Count == 0) return;

        // One plane cuts everything selected, so the slab has to span the whole group.
        var bounds = Bounds.Empty;
        foreach (var o in selection) bounds = bounds.Union(o.WorldBounds);
        // Extrude down shows the same plane, lying flat at the height it will cut.
        Vector3 normal = viewModel.IsExtrudeMode ? Vector3.UnitZ : viewModel.StretchPlane?.Normal ?? viewModel.SplitNormal;
        float offset = viewModel.IsExtrudeMode ? viewModel.ExtrudeHeightMillimetres : viewModel.StretchPlane?.Offset ?? viewModel.SplitOffset;

        // Wide enough to overhang the solid whichever way the plane is tilted.
        float width = bounds.Diagonal + 12f;
        const float thickness = 0.15f; // a thin slab, not a zero-thickness quad, which z-fights

        // Built flat on XY, then swung onto the normal and moved onto the plane. The anchor is
        // the point of the plane nearest the solid, so the slab stays over the object as it tilts.
        float distance = Vector3.Dot(normal, bounds.Center) - offset;
        Vector3 anchor = bounds.Center - normal * distance;

        var slab = MeshTransform.Transformed(
            Primitives.Box(width, width, thickness),
            MeshTransform.RotationBetween(Vector3.UnitZ, normal) * Matrix4x4.CreateTranslation(anchor));

        splitPlaneVisual = new MeshGeometryModel3D
        {
            Geometry = MeshConverter.ToGeometry(slab),
            Material = new PhongMaterial
            {
                // Light enough to see the model through. At nearly half opaque it painted
                // everything behind it orange, which mattered little while the whole object was
                // drawn and a great deal once the off cut could be taken away.
                DiffuseColor = new SharpDX.Color4(1f, 0.6f, 0.2f, 0.22f),
                AmbientColor = new SharpDX.Color4(0.35f, 0.18f, 0.04f, 1f)
            },
            IsTransparent = true,
            IsHitTestVisible = false
        };

        OverlayGroup.Children.Add(splitPlaneVisual);
    }

    private void OnSplitKeepChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out SplitKeep keep))
            viewModel.SplitKeep = keep;
    }

    private void OnSplitOffcutChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out SplitOffcut offcut))
            viewModel.SplitOffcut = offcut;
    }

    /// <summary>Reads "Axis:Mode" off the radio button's Tag, e.g. "X:Centre" or "Y:None" for "leave it".</summary>
    /// <summary>The edge of the side panel dragged: wider for long names and big tool panels, narrower for more plate.</summary>
    private void OnSidePanelResize(object sender, DragDeltaEventArgs e)
    {
        double most = Math.Max(300, ActualWidth - 420);
        SidePanel.Width = Math.Clamp(SidePanel.Width - e.HorizontalChange, 260, most);
    }

    /// <summary>Let go: the width is kept for next time. Saved once, not at every step of the drag.</summary>
    private void OnSidePanelResized(object sender, DragCompletedEventArgs e) => viewModel.SidePanelWidth = (float)SidePanel.Width;

    /// <summary>The anchor spheres, sized to the plate's contents as the pivot's is to its part.</summary>
    private (IReadOnlyList<Vector3> Points, IReadOnlyList<Vector3>? Linked, float? Face)? anchorsShown;
    private float anchorsRadius;

    /// <param name="face">The smaller side of the face the marker stands on, so it does not swallow it.</param>
    private void ShowAnchors(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3>? linked = null, float? face = null)
    {
        if (renderer is null) return;
        anchorsShown = points.Count > 0 ? (points, linked, face) : null;
        anchorsRadius = AnchorRadius(points, face);
        renderer.ShowAnchors(points, anchorsRadius, linked);
    }

    /// <summary>
    /// How big the marker on a face is drawn.
    ///
    /// It was sized from the whole scene, so on a house it was a 5 mm ball whether the view was on
    /// the whole plate or a brick, and on a sliver of face it hid what it marked. Now it is a set
    /// number of pixels across wherever the camera is, and no more than a fraction of the face.
    /// </summary>
    private float AnchorRadius(IReadOnlyList<Vector3> points, float? face)
    {
        if (points.Count == 0 || PixelSize(points[0]) is not { } pixel)
        {
            var reach = BedPlacement.Reach(viewModel.Scene.Objects.Where(o => !o.IsHidden));
            return reach.IsEmpty ? 1f : Math.Clamp(reach.Size.Length() * 0.008f, 0.4f, 2.5f);
        }

        float radius = 7f * pixel;
        if (face is > 0f and { } across) radius = MathF.Min(radius, across * 0.3f);
        return MathF.Max(radius, 3f * pixel);
    }

    /// <summary>How many millimetres one pixel of the viewport spans at a point in the scene.</summary>
    private float? PixelSize(Vector3 at)
    {
        if (View.ActualHeight < 1 || View.ActualWidth < 1) return null;

        if (View.Camera is OrthographicCamera ortho) return (float)(ortho.Width / View.ActualWidth);
        if (View.Camera is not PerspectiveCamera perspective) return null;

        var look = perspective.LookDirection;
        if (look.Length < 1e-9) return null;
        look.Normalize();
        var from = perspective.Position;
        double distance = (at.X - from.X) * look.X + (at.Y - from.Y) * look.Y + (at.Z - from.Z) * look.Z;
        if (distance <= 0) return null;

        return (float)(2 * distance * Math.Tan(perspective.FieldOfView * Math.PI / 360.0) / View.ActualHeight);
    }

    /// <summary>Redraws the face marker once a zoom has changed its size on screen by a tenth.</summary>
    private void SettleAnchors()
    {
        if (anchorsShown is not { } shown) return;
        float radius = AnchorRadius(shown.Points, shown.Face);
        if (MathF.Abs(radius - anchorsRadius) > 0.1f * anchorsRadius) ShowAnchors(shown.Points, shown.Linked, shown.Face);
    }

    /// <summary>Shows the way of lining up the tool chose on picking a face, on the radio buttons.</summary>
    private void OnAlignFaceDefaulted(IReadOnlyList<string> tags)
    {
        var wanted = new HashSet<string>(tags);
        foreach (var radio in AllRadios(AlignFacePanel))
            if (radio.Tag is string tag && wanted.Contains(tag)) radio.IsChecked = true;
    }

    private static IEnumerable<RadioButton> AllRadios(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is RadioButton radio) yield return radio;
            foreach (var inner in AllRadios(child)) yield return inner;
        }
    }

    private void OnAlignFaceModeChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;

        // "X:Minimum" is a place on the face; "SX:Minimum" the point of the selection that goes there.
        var parts = tag.Split(':');
        bool ofSelection = parts[0].StartsWith('S');
        if (parts.Length != 2 || !Enum.TryParse<Axis>(parts[0].TrimStart('S'), out var axis)) return;

        AlignMode? mode = parts[1] != "None" && Enum.TryParse<AlignMode>(parts[1], out var parsed) ? parsed : null;
        viewModel.SetAlignFaceMode(axis, mode, ofSelection);
    }

    /// <summary>
    /// Says the split preview needs redoing. Leaving is done at once; anything else waits for
    /// <see cref="SettleSplitPreview"/>, because a drag asks for this on every mouse move.
    /// </summary>
    /// <summary>
    /// Redraws the marks on the cut face when they are out of date. On the frame tick with the
    /// split preview, since reading the section is the same order of work and both follow the
    /// plane as it slides.
    /// </summary>
    private void SettleConnectorMarks()
    {
        if (!connectorMarksStale || renderer is null) return;

        connectorMarksStale = false;
        renderer.ShowConnectorMarks(viewModel.ConnectorMarks(), viewModel.ConnectorPlane?.Normal ?? viewModel.SplitNormal);
    }

    /// <summary>
    /// Tells the renderer what a tool has in hand, so everything else can stand aside. The one
    /// place that decides it: a split and a tool's preview both want the plate to themselves,
    /// and they are set from different corners of the window - each having its own way of asking
    /// meant either could undo the other's.
    /// </summary>
    private void RefreshFocus()
    {
        if (renderer is null) return;

        IReadOnlyList<SceneObject>? working = null;

        // Nothing in hand and everything aside: a sketch is drawn on the plate itself, and
        // anything standing on it is in the way of both the drawing and the clicks.
        if (viewModel.IsSketchMode) working = [];
        else if (viewModel.PreviewOnly is { Count: > 0 } previewing) working = previewing;
        else if (viewModel.HandShown is { } shown) working = [shown];
        else if (viewModel.IsSplitMode || viewModel.ConnectorPlane is not null) working = viewModel.Scene.Selection;

        // Any other tool that works on the selection has the plate to itself as well - Hole,
        // Emboss, Voronoi and the rest - not the four that pick a face on anything. With nothing
        // selected there is nothing to keep, and everything stays.
        else if (viewModel.ToolKeepsToSelection && viewModel.Scene.Selection.Count > 0) working = viewModel.Scene.Selection.ToList();

        renderer.Focus(working);
    }

    private void RefreshSplitPreview(bool now = false)
    {
        if (renderer is null) return;

        if (!viewModel.IsSplitMode && viewModel.ConnectorPlane is null && !viewModel.ProfileCuts)
        {
            splitPreviewStale = false;
            RefreshFocus();
            renderer.ClearSplit();
            return;
        }

        // Immediately, not on the throttle below: this is a visibility flag, not geometry.
        RefreshFocus();

        splitPreviewStale = true;
        if (now) splitPreviewWait = 0;
    }

    /// <summary>
    /// Redraws the selection as the split would leave it, at a rate the machine can stand.
    ///
    /// Cutting the triangles is one pass, but the shading normals have to be worked out again
    /// afterwards and on a dense model that is not free. So the preview is redone at most every
    /// so often, and the wait is set from how long the last one actually took: a light model
    /// follows the plane about, a heavy one catches up a few times a second, and neither leaves
    /// the pointer waiting on the geometry.
    /// </summary>
    private void SettleSplitPreview()
    {
        if (!splitPreviewStale || renderer is null) return;
        bool splitting = viewModel.IsSplitMode || viewModel.ConnectorPlane is not null;
        if (!splitting && !viewModel.ProfileCuts) return;
        if (splitPreviewClock.Elapsed.TotalMilliseconds < splitPreviewWait) return;

        splitPreviewStale = false;

        if (!splitting)
        {
            long began = Stopwatch.GetTimestamp();
            // Whole while it is dragged, to be seen where it goes, and cut again when it is let go.
            bool dragging = gizmo is { IsDragging: true } || dragTarget is not null && dragMoved && viewModel.CanDragParts;
            renderer.ShowSplit(viewModel.ProfileSubjects(dragging ? viewModel.Scene.Selection : []), viewModel.SplitNormal, viewModel.SplitOffset,
                               viewModel.ProfileKeep, SplitOffcut.Hidden, fill: true, viewModel.CutFaceColour, viewModel.OutlineProfile, traced: true);
            splitPreviewWait = Math.Clamp(Stopwatch.GetElapsedTime(began).TotalMilliseconds * 4, 60, 600);
            splitPreviewClock.Restart();
            return;
        }

        // Placing by hand, the part on top is not drawn at all - see RefreshFocus - and the face
        // the two share is drawn in its place, so there is no half to fade.
        if (viewModel.HandShown is not null)
        {
            renderer.ClearSplit();
            return;
        }

        // Connectors keep both halves, so nothing is being thrown away to fade - but the marks on
        // the cut face are inside the model, and the half above them has to come off to see any of
        // it. The upper half is the one faded, whichever way the plane faces.
        var plane = viewModel.ConnectorPlane;
        var normal = plane?.Normal ?? viewModel.SplitNormal;
        float offset = plane?.Offset ?? viewModel.SplitOffset;
        var keep = plane is null ? viewModel.SplitKeep
            : normal.Z >= 0f ? SplitKeep.Back : SplitKeep.Front;
        var offcut = plane is null ? viewModel.SplitOffcut
            : viewModel.IsConnectMode && viewModel.ConnectorsByHand ? SplitOffcut.Hidden
            : SplitOffcut.Faded;

        long started = Stopwatch.GetTimestamp();
        renderer.ShowSplit(viewModel.Scene.Selection, normal, offset, keep, offcut,
                           plane is null && viewModel.SplitFillsCut);

        splitPreviewWait = Math.Clamp(Stopwatch.GetElapsedTime(started).TotalMilliseconds * 4, 60, 600);
        splitPreviewClock.Restart();
    }

    // --- View presets ----------------------------------------------------------------

    /// <summary>
    /// Reframes the scene while keeping the current viewing direction and Z pointing up.
    ///
    /// The toolkit's own ZoomExtents does not preserve the up vector, and on a small part it
    /// can swing the camera under the build plate, which is disorienting and hard to recover
    /// from. Recomputing the position from the existing direction keeps the view predictable.
    /// </summary>
    private void ZoomExtents()
    {
        if (viewModel.Scene.Objects.Count == 0) return;
        if (View.Camera is not ProjectionCamera camera) return;

        var back = -camera.LookDirection;
        if (back.Length < 1e-6) return;

        // Keep whichever way up the view already is. Forcing Z-up reads as harmless until the
        // camera is looking straight down, where up and the view direction are the same line -
        // the camera degenerates and the viewport comes back empty, build plate and all. That is
        // what Zoom to fit did in the Top view.
        LookFrom(back, camera.UpDirection, FrameBounds());
    }

    /// <summary>What Zoom to fit frames: the selection when there is one, everything on the plate otherwise.</summary>
    private Bounds FrameBounds()
    {
        var selection = viewModel.Scene.Selection;
        if (selection.Count == 0) return viewModel.Scene.ComputeShownBounds();

        var bounds = Bounds.Empty;
        foreach (var o in selection) bounds = bounds.Union(o.WorldBounds);
        return bounds;
    }

    /// <summary>
    /// Drops the recent-files menu under its button. A context menu is used rather than a popup
    /// so the list styles and behaves like every other menu in Windows.
    /// </summary>
    /// <summary>
    /// The menu over the object list, on a left click as a menu button should. Under the button
    /// with its right edges lined up: the list is at the right of the window, and a menu hanging
    /// off to the right of it runs over the edge.
    /// </summary>
    /// <summary>
    /// The list opens the object menu itself, on the row the right button has just selected - a
    /// heading selects its assembly's parts. Nothing selected, as on the space below the rows, has
    /// no menu.
    /// </summary>
    private void WireObjectMenus()
    {
        var menu = (ContextMenu)FindResource("ObjectMenu");
        ObjectList.ContextMenu = menu;
        ObjectList.ContextMenuOpening += (_, e) =>
        {
            if (viewModel.Scene.Selection.Count == 0) e.Handled = true;
            else PrepareObjectMenu(menu);
        };
    }

    /// <summary>
    /// The view's menu, opened here rather than by WPF, which would open it after a right-drag too
    /// and that is the camera's pan. A part clicked that is not selected is selected first, with
    /// its assembly as a left click takes it, so the menu is plainly about what it was opened on.
    /// </summary>
    private void OpenViewMenu(Point at)
    {
        ContextMenu menu;
        if (FirstHit(at, selectable: true) is { } hit && renderer?.Resolve(hit.ModelHit) is { } target)
        {
            if (!target.IsSelected)
            {
                viewModel.Scene.ClearSelection();
                viewModel.Scene.SelectWithMates(target);
                viewModel.RefreshSelection();
            }

            menu = (ContextMenu)FindResource("ObjectMenu");
            PrepareObjectMenu(menu, target);
        }
        else
        {
            menu = (ContextMenu)FindResource("PlateMenu");
            menu.DataContext = viewModel;
        }

        menu.PlacementTarget = View;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>The part the menu was opened on, which may be one of an assembly picked whole.</summary>
    private SceneObject? menuPart;

    /// <param name="under">The part under the pointer; null for the list, where the one selected is meant.</param>
    private void PrepareObjectMenu(ContextMenu menu, SceneObject? under = null)
    {
        menuPart = under ?? viewModel.Selected;
        menu.DataContext = viewModel;
        bool one = viewModel.Scene.Selection.Count == 1;

        // Wired here, once for each menu made: a handler named in XAML on a resource made afresh
        // for each owner is not one to rely on.
        if (menu.Tag is null)
        {
            menu.Tag = true;
            Tagged(menu, "Rename").Click += OnRenameFromMenu;
            Tagged(menu, "EditPart").Click += (_, _) => { if (menuPart is { } part) viewModel.EditSettingsOf(part); };
        }

        Tagged(menu, "Rename").IsEnabled = one;
        Tagged(menu, "EditPart").Visibility = menuPart?.Recipe is null ? Visibility.Collapsed : Visibility.Visible;
        Tagged(menu, "History").Visibility = one ? Visibility.Visible : Visibility.Collapsed;
        FillPutInto(Tagged(menu, "PutInto"));
        FillAssign(Tagged(menu, "Plate"), viewModel.ObjectPlate, viewModel.PlatesInUse, SceneObject.MostPlates, viewModel.SetPlateCommand, "Plate");
        FillAssign(Tagged(menu, "Filament"), viewModel.ObjectFilament, viewModel.FilamentsInUse, SceneObject.MostFilaments, viewModel.SetFilamentCommand, "Filament");
    }

    /// <summary>The assemblies the selection can go into, each by where it stands: two chests may both have a Drawer.</summary>
    private void FillPutInto(MenuItem into)
    {
        into.Items.Clear();
        foreach (var a in viewModel.AssembliesToPutInto)
            into.Items.Add(new MenuItem
            {
                Header = new TextBlock { Text = string.Join(" > ", a.Outward.Reverse().Select(o => o.Name)) },
                Command = viewModel.PutIntoAssemblyCommand,
                CommandParameter = a
            });
        into.IsEnabled = into.Items.Count > 0;
    }

    private static MenuItem Tagged(ContextMenu menu, string tag) => menu.Items.OfType<MenuItem>().First(m => Equals(m.Tag, tag));

    /// <summary>A Plate or Filament submenu: each in use, the selection's own ticked, then the next one free.</summary>
    private static void FillAssign(MenuItem into, int? current, IReadOnlyList<(int Number, int Objects)> inUse, int most,
        System.Windows.Input.ICommand choose, string one)
    {
        into.Items.Clear();
        var numbers = inUse.Select(u => u.Number).ToList();
        int next = Math.Min(numbers.DefaultIfEmpty(1).Max() + 1, most);

        foreach (int n in numbers.Append(next).Distinct().Order())
        {
            into.Items.Add(new MenuItem
            {
                Header = numbers.Contains(n) ? $"{one} {n}" : $"{one} {n} - new",
                IsChecked = current == n,
                Command = choose,
                CommandParameter = n
            });
        }
    }

    /// <summary>To the name box in the properties panel, all of it selected to type over.</summary>
    private void OnRenameFromMenu(object sender, RoutedEventArgs e) =>
        // Once the menu has closed and handed focus back, or it takes it straight back again.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ObjectNameBox.BringIntoView();
            ObjectNameBox.Focus();
            ObjectNameBox.SelectAll();
        });

    private void OnObjectsMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;

        menu.DataContext = viewModel;
        FillFilter(PlateFilterMenu, viewModel.ListPlate, viewModel.PlatesInUse, viewModel.FilterPlateCommand, "plates", "Plate");
        FillFilter(FilamentFilterMenu, viewModel.ListFilament, viewModel.FilamentsInUse, viewModel.FilterFilamentCommand, "filaments", "Filament");
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) =>
            [new(new Point(target.Width - popup.Width, target.Height), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        menu.IsOpen = true;
    }

    /// <summary>One of the filter's submenus: every one, then each in use with how many objects it has, the one chosen ticked.</summary>
    private static void FillFilter(MenuItem into, int? chosen, IReadOnlyList<(int Number, int Objects)> inUse,
        System.Windows.Input.ICommand choose, string plural, string one)
    {
        into.IsChecked = chosen is not null;
        into.Items.Clear();
        into.Items.Add(new MenuItem { Header = $"All {plural}", IsChecked = chosen is null, Command = choose, CommandParameter = null });
        into.Items.Add(new Separator());
        foreach (var (number, objects) in inUse)
        {
            into.Items.Add(new MenuItem
            {
                Header = $"{one} {number}",
                InputGestureText = objects == 1 ? "1 object" : $"{objects} objects",
                IsChecked = chosen == number,
                Command = choose,
                CommandParameter = number
            });
        }
    }

    private void OnShowRecent(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.ContextMenu is not { } menu) return;

        if (viewModel.RecentFiles.Count == 0)
        {
            viewModel.Status = "No recent projects yet";
            return;
        }

        // Built here each time rather than bound: the list ends with Clear, which is not a project.
        menu.DataContext = viewModel;
        menu.Items.Clear();
        var tile = (DataTemplate)menu.Resources["RecentTile"];
        foreach (var entry in viewModel.RecentFiles)
        {
            menu.Items.Add(new MenuItem
            {
                Header = entry,
                HeaderTemplate = tile,
                ToolTip = entry.Path,
                Command = viewModel.OpenRecentCommand,
                CommandParameter = entry.Path
            });
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = "Clear the list",
            ToolTip = "Forget the projects opened recently. Pinned ones stay.",
            Command = viewModel.ClearRecentCommand
        });
        // Beside the copy on the Custom tab when that is where it was clicked: the original may be on a tab that is not showing.
        menu.PlacementTarget = CustomTab.ClickedCopy ?? button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;

        // The names first, then the pictures as they are read: the list never waits for them.
        _ = viewModel.LoadRecentPicturesAsync();
    }

    /// <summary>
    /// A scale picked from the list takes effect at once. Typing still waits for the field to
    /// be left, so "160" is not read as 1 and then 16 on its way in.
    /// </summary>
    private void OnScaleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox box && box.SelectedItem is string chosen)
            viewModel.ModelScaleText = chosen;
    }

    // --- The Custom tab ----------------------------------------------------------------------

    private List<CustomTab.Entry> ribbonButtons = [];
    private readonly List<UIElement> customCopies = [];

    /// <summary>
    /// Names every button of the ribbon, offers each a right-click to put it on the Custom tab,
    /// and builds the tab from what was chosen last time.
    /// </summary>
    private void SetUpCustomTab()
    {
        ribbonButtons = CustomTab.Collect(Ribbon, CustomTabItem);

        // A button with a menu of its own - the recent projects - is added from the Add button instead.
        // Shown on a disabled button as well: most of them are while an object is not selected,
        // which is exactly when somebody is setting the tab up.
        foreach (var entry in ribbonButtons.Where(e => e.Button.ContextMenu is null))
        {
            entry.Button.ContextMenu = AddToCustomMenu(entry);
            ContextMenuService.SetShowOnDisabled(entry.Button, true);
        }

        viewModel.CustomButtonsChanged += BuildCustomTab;
        BuildCustomTab();
    }

    // --- Ctrl+K ------------------------------------------------------------------------------

    /// <summary>The tools last started from the search, for as long as the app is open.</summary>
    private readonly List<string> lastFound = [];

    private void FindTool() => new ToolFinder(FindableTools(), lastFound) { Owner = this }.Show();

    /// <summary>
    /// Everything the search can start: the ribbon's buttons whatever the mode - a key works in
    /// every mode, and so does this - the Library's parts, and what has only a key or a menu.
    /// </summary>
    private List<ToolFinder.Entry> FindableTools()
    {
        var found = new List<ToolFinder.Entry>();
        foreach (var entry in ribbonButtons.Where(b => !ToolSearch.LeftOut.Contains(b.Id)))
        {
            // Hidden for want of a server rather than by the mode, so no mode would show it.
            if (entry.Id == "File/Web link" && webServer is null) continue;

            // Where to find it next time, which is nowhere when this mode does not show it.
            string where = viewModel.IsClassicMode ? "" : entry.Button.Visibility == Visibility.Visible ? entry.Tab : "Advanced mode";
            found.Add(new(ToolSearch.Of(entry.Id, entry.Label, where, entry.Button.ToolTip as string ?? ""),
                entry.Button.Tag as System.Windows.Media.Geometry, () => CustomTab.CanPress(entry.Button), () => CustomTab.Press(entry.Button)));
        }

        void Command(string label, string tip, string words, ICommand command) =>
            found.Add(new(new("Selection/" + label, label, "", tip, words), null, () => command.CanExecute(null), () => command.Execute(null)));

        Command("Hide", "Hide the selection (H)", "invisible, make disappear", viewModel.HideSelectionCommand);
        Command("Show only this", "Hide everything but the selection", "isolate, solo, focus", viewModel.ShowOnlySelectionCommand);
        Command("Show everything hidden", "Bring back all that is hidden (Alt+H)", "unhide, visible, disappeared, missing, show all", viewModel.ShowAllCommand);
        Command("Lock", "Lock the selection, so nothing can select or change it (L)", "protect, freeze, fix in place", viewModel.LockSelectionCommand);
        Command("Unlock everything", "Unlock all that is locked (Alt+L)", "cannot select, frozen", viewModel.UnlockAllCommand);
        Command("Select everything", "Select all that is shown (Ctrl+A)", "select all", viewModel.SelectAllCommand);
        Command("Select nothing", "Let go of the selection (Ctrl+Shift+A)", "deselect, unselect, clear selection", viewModel.DeselectAllCommand);
        Command("Group", "Make the selection one object (Ctrl+G)", "keep together, bundle", viewModel.GroupCommand);
        Command("Ungroup", "Take a group apart into its pieces (Ctrl+Shift+G)", "separate, break apart, explode, split into pieces", viewModel.UngroupCommand);
        Command("Make assembly", "Keep the selected parts together, each still an object of its own", "keep together, collect, folder", viewModel.AssembleCommand);
        Command("Edit settings", "Open the panel a Library part was made with, to change its numbers", "change a library part, parameters, resize box", viewModel.EditGeneratedCommand);
        Command("Repeat the last tool", "The last tool again, with what it was last given (Ctrl+Space)", "again, same again", viewModel.RepeatLastCommand);
        Command("Export selection", "Export only what is selected", "save stl, 3mf, slicer, print one part", viewModel.ExportSelectionCommand);

        found.Add(new(new("Window/Settings", "Settings", "", "Units, the view, the mouse, printing and AI, in one window",
                "options, preferences, configure, set up, units, inches, sticky selection, shadows, slicer to use, plate size, bed size, dark mode, dark theme, night"),
            (System.Windows.Media.Geometry)FindResource("IconSettings"), () => viewModel.NothingInHand, ShowSettings));

        void Handles(string label, string tip, string words, GizmoMode mode) =>
            found.Add(new(new("Handles/" + label, label, "", tip, words), null, () => true, () => viewModel.GizmoMode = mode));

        Handles("Move", "Handles to drag the selection about (M)", "position, drag, shift, slide, place", GizmoMode.Move);
        Handles("Rotate", "Handles to turn the selection (R)", "turn, spin, angle, tilt, upside down", GizmoMode.Rotate);
        Handles("Resize", "Handles to change the size of the selection (S)", "scale, bigger, smaller, larger, stretch, size, enlarge, shrink", GizmoMode.Scale);

        var icon = (System.Windows.Media.Geometry)FindResource("IconLibrary");
        foreach (var part in viewModel.Generators.Where(g => g.Listed))
            found.Add(new(new(MainViewModel.LibraryButton(part), part.Title, "Library", part.Summary, part.Category), icon,
                () => viewModel.InsertGeneratedCommand.CanExecute(part), () => viewModel.InsertGeneratedCommand.Execute(part)));

        return found;
    }

    private static MenuItem MenuEntry(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }

    private ContextMenu AddToCustomMenu(CustomTab.Entry entry)
    {
        var item = MenuEntry("", () =>
        {
            if (viewModel.HasCustomButton(entry.Id)) viewModel.RemoveCustomButton(entry.Id);
            else viewModel.AddCustomButton(entry.Id);
        });

        var menu = new ContextMenu();
        menu.Items.Add(item);
        menu.Opened += (_, _) =>
            item.Header = viewModel.HasCustomButton(entry.Id) ? "Remove from Custom tab" : "Add to Custom tab";
        return menu;
    }

    private ContextMenu CustomCopyMenu(string id)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuEntry("Move left", () => viewModel.MoveCustomButton(id, -1)));
        menu.Items.Add(MenuEntry("Move right", () => viewModel.MoveCustomButton(id, 1)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("Remove from Custom tab", () => viewModel.RemoveCustomButton(id)));
        return menu;
    }

    /// <summary>The tab built again: a copy of every button chosen that is still on the ribbon, in order, ahead of the Add button.</summary>
    private void BuildCustomTab()
    {
        foreach (var copy in customCopies) CustomPanel.Children.Remove(copy);
        customCopies.Clear();

        var byId = ribbonButtons.ToDictionary(e => e.Id);
        foreach (string id in viewModel.CustomButtons)
        {
            ButtonBase copy;
            if (byId.TryGetValue(id, out var entry)) copy = CustomTab.Mirror(entry.Button);
            else if (LibraryPart(id) is { } part) copy = CustomTab.ForPart(part, viewModel.InsertGeneratedCommand, (System.Windows.Media.Geometry)FindResource("IconLibrary"),
                FastCraft3D.Generators.LibraryPictures.Shared);
            else continue;

            copy.ContextMenu = CustomCopyMenu(id);
            ContextMenuService.SetShowOnDisabled(copy, true);
            CustomPanel.Children.Insert(customCopies.Count, copy);
            customCopies.Add(copy);
        }

        CustomHint.Visibility = customCopies.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Every button on the ribbon by tab, ticked where it is on the Custom tab; ticking one adds it, unticking takes it off.</summary>
    private void OnAddCustomButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddCustomButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        foreach (var tab in ribbonButtons.GroupBy(b => b.Tab))
        {
            var group = new MenuItem { Header = tab.Key };
            foreach (var entry in tab)
            {
                var item = new MenuItem
                {
                    Header = entry.Label,
                    IsCheckable = true,
                    IsChecked = viewModel.HasCustomButton(entry.Id),
                    StaysOpenOnClick = true
                };
                item.Click += (_, _) =>
                {
                    if (item.IsChecked) viewModel.AddCustomButton(entry.Id);
                    else viewModel.RemoveCustomButton(entry.Id);
                };
                group.Items.Add(item);
            }

            menu.Items.Add(group);
        }

        // The Library by its categories, as it lists them.
        var library = new MenuItem { Header = "Library" };
        foreach (var category in viewModel.Generators.Where(g => g.Listed).GroupBy(g => g.Category).OrderBy(c => c.Key))
        {
            var group = new MenuItem { Header = category.Key };
            foreach (var part in category.OrderBy(g => g.Title))
            {
                string id = MainViewModel.LibraryButton(part);
                var item = new MenuItem { Header = part.Title, IsCheckable = true, IsChecked = viewModel.HasCustomButton(id), StaysOpenOnClick = true };
                item.Click += (_, _) =>
                {
                    if (item.IsChecked) viewModel.AddCustomButton(id);
                    else viewModel.RemoveCustomButton(id);
                };
                group.Items.Add(item);
            }
            library.Items.Add(group);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(library);

        menu.IsOpen = true;
    }

    private FastCraft3D.Generators.Generator? LibraryPart(string id) =>
        id.StartsWith(MainViewModel.LibraryPrefix, StringComparison.Ordinal)
            ? viewModel.Generators.FirstOrDefault(g => g.Id == id[MainViewModel.LibraryPrefix.Length..])
            : null;

    private void OnAbout(object sender, RoutedEventArgs e) =>
        new AboutDialog { Owner = this }.ShowDialog();

    /// <summary>The scene in this window shared with AI models over MCP, while it is.</summary>
    private Mcp.WindowMcp? aiLink;

    /// <summary>Says whether the scene is shared with AI models, and starts or stops it from there.</summary>
    private void OnAiLink(object sender, RoutedEventArgs e) => ShowAiLink(this);

    private void ShowAiLink(Window over) =>
        new AiLinkDialog(aiLink?.Address, StartAiLink, EndAiLink) { Owner = over }.ShowDialog();

    private void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings() => ShowSettings(0);

    private void ShowSettings(int page)
    {
        var dialog = new SettingsDialog(viewModel, () => aiLink is not null, ShowAiLink) { Owner = this };
        dialog.Pages.SelectedIndex = page;
        dialog.ShowDialog();
        if (dialog.PrintTest) viewModel.TestPrinterProfile();
    }

    private async Task<string> StartAiLink()
    {
        aiLink ??= await Mcp.WindowMcp.Start(viewModel);
        Closed -= StopAiLink;
        Closed += StopAiLink;
        viewModel.Status = "AI link on - an AI model connected to it works in this scene";
        return aiLink.Address;
    }

    private async Task EndAiLink()
    {
        if (aiLink is not { } stopping) return;
        aiLink = null;
        Closed -= StopAiLink;
        await stopping.DisposeAsync();
        viewModel.Status = "AI link off";
    }

    private void StopAiLink(object? sender, EventArgs e)
    {
        if (aiLink is { } link) _ = link.DisposeAsync().AsTask();
        aiLink = null;
    }

    private ChatPanel? chat;

    /// <summary>The chat opened or closed. Closed it is only out of sight: an answer under way goes on, and the talk is kept.</summary>
    private void ShowChat()
    {
        if (!viewModel.IsChatOpen) return;
        if (chat is null)
        {
            ChatSide.Child = chat = new ChatPanel(viewModel, () => ShowSettings(SettingsDialog.AiPage));
            Closed += (_, _) => _ = chat.DisposeAsync().AsTask();
        }
        // Once it is laid out: a box not yet shown does not take the keyboard.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(chat.Opened));
    }

    private void OnWebLink(object sender, RoutedEventArgs e)
    {
        // The button is hidden without a server, but a copy of it on the Custom tab is not.
        if (webServer is null)
            Prompt.Show("The web interface is not running. Start 3DFastCraft with --web to use it.", "Web link",
                MessageBoxButton.OK, MessageBoxImage.Information);
        else
            new WebLinkDialog(webServer) { Owner = this }.ShowDialog();
    }

    private void OnClassicWebLink(object sender, RoutedEventArgs e)
    {
        ClassicMenu.IsOpen = false;
        OnWebLink(sender, e);
    }

    // --- Classic mode's ribbon and menu ------------------------------------------------------

    /// <summary>
    /// Every row of the menu: it is a popup, which stays open over a click on a button inside it,
    /// so each row closes it before its command takes over the window with a dialog.
    /// </summary>
    private void OnClassicMenuItem(object sender, RoutedEventArgs e) => ClassicMenu.IsOpen = false;

    /// <summary>The settings beside the menu fold away with it, so it opens as a menu again next time.</summary>

    private void OnClassicSettings(object sender, RoutedEventArgs e)
    {
        ClassicMenu.IsOpen = false;
        ShowSettings();
    }

    private void OnClassicAbout(object sender, RoutedEventArgs e)
    {
        ClassicMenu.IsOpen = false;
        OnAbout(sender, e);
    }

    private void OnClassicFeedback(object sender, RoutedEventArgs e)
    {
        ClassicMenu.IsOpen = false;
        OnFeedback(sender, e);
    }

    private void OnFeedback(object sender, RoutedEventArgs e) => new FeedbackDialog(viewModel.UiLevel.ToString()) { Owner = this }.ShowDialog();

    /// <summary>After a crash, once, on the next start: whoever saw it is the only one who can say what they were doing.</summary>
    private void OfferCrashFeedback()
    {
        if (!Feedback.AskAboutCrash(Feedback.CrashLog, DateTime.UtcNow)) return;
        if (Prompt.Show("3DFastCraft stopped with an error the last time. Would you like to report it? You will see everything before it goes.",
                "Feedback", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            new FeedbackDialog(viewModel.UiLevel.ToString(), aboutCrash: true) { Owner = this }.ShowDialog();
    }

    private void OnUserGuide(object sender, RoutedEventArgs e) => OpenInBrowser("https://3dfastcraft.com/#guides");

    // UseShellExecute, or .NET tries to run the URL as a program and throws.
    private static void OpenInBrowser(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>
    /// Mirror is one button in Classic, as in 3D Builder; a click opens its menu of axes under it,
    /// as a right-click would.
    /// </summary>
    private void OnSlicerMenu(object sender, RoutedEventArgs e) =>
        SlicerMenu.Open(viewModel, CustomTab.ClickedCopy ?? (FrameworkElement)sender);

    private void OnClassicMirror(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;

        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnZoomExtents(object sender, RoutedEventArgs e) => ZoomExtents();

    private (Media3D.Point3D Position, Media3D.Vector3D Look, Media3D.Vector3D Up)? viewBeforeSketch;

    private (Media3D.Point3D, Media3D.Vector3D, Media3D.Vector3D)? CameraNow() =>
        View.Camera is ProjectionCamera camera ? (camera.Position, camera.LookDirection, camera.UpDirection) : null;

    /// <summary>Puts the camera back where it was when the sketch took it to the top: leaving a sketch without a solid is leaving the view alone.</summary>
    private void RestoreViewBeforeSketch()
    {
        if (viewBeforeSketch is { } view && View.Camera is ProjectionCamera camera)
        {
            camera.Position = view.Position;
            camera.LookDirection = view.Look;
            camera.UpDirection = view.Up;
        }

        viewBeforeSketch = null;
    }

    private void OnViewTop(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(0, 0, 1), new Media3D.Vector3D(0, 1, 0));

    private void OnViewFront(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(0, -1, 0), new Media3D.Vector3D(0, 0, 1));

    private void OnViewRight(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(1, 0, 0), new Media3D.Vector3D(0, 0, 1));

    private void OnViewIso(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(0.8, -1, 0.7), new Media3D.Vector3D(0, 0, 1));

    // A building has four walls and the views only reached two of them. Without these, bringing
    // the back or the left of a model round to face the camera meant turning the object itself
    // half a revolution and turning it back afterwards - which bakes the rotation into the mesh
    // and shifts its centre a little every time.
    private void OnViewBack(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(0, 1, 0), new Media3D.Vector3D(0, 0, 1));

    private void OnViewLeft(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(-1, 0, 0), new Media3D.Vector3D(0, 0, 1));

    private void OnViewBottom(object sender, RoutedEventArgs e) =>
        LookFrom(new Media3D.Vector3D(0, 0, -1), new Media3D.Vector3D(0, 1, 0));

    private Media3D.Vector3D litFrom;

    /// <summary>
    /// Keeps the key light with the camera, a little above it and off to one side.
    ///
    /// Both lights used to be fixed in the world and both pointed downwards, which cost twice
    /// over: an upright wall was lit by neither and came back nearly black beside a bright top
    /// face, and turning the camera to the far side of a model put you behind the light, looking
    /// at the half of it nothing reached. A modelling view wants whatever is being looked at to
    /// be lit, which is what every other CAD viewport does.
    ///
    /// Not straight down the line of sight, though: a light exactly where the eye is casts no
    /// shading at all, and a curved surface then reads as a flat silhouette. Off to one side and
    /// up by a third or so gives the shape back without leaving anything in the dark.
    ///
    /// The fill stays fixed in the world and comes from below, which is what keeps a sense of
    /// which way up the model is now that the key no longer says.
    /// </summary>
    /// <summary>
    /// Hands the Light section's settings to the lamps and the parts.
    ///
    /// The ambient lamp itself is left as it always was, and its share is set on the parts instead
    /// - see SceneRenderer.SetSurface; its colour, a third of white, is what that share is measured
    /// against. The fill keeps its faint blue.
    /// </summary>
    private void ApplyLight()
    {
        var light = viewModel.Light;
        const float AmbientLamp = 0x52 / 255f;

        KeyLight.Color = Grey(light.Key);
        FillLight.Color = Color.FromRgb(Channel(0x4E, light.Fill), Channel(0x52, light.Fill), Channel(0x58, light.Fill));
        ShadowMap.Intensity = 1 - light.Shadow;
        renderer?.SetSurface(light.Ambient / AmbientLamp, light.Shine);

        static Color Grey(float level)
        {
            byte b = (byte)Math.Clamp(MathF.Round(level * 255f), 0f, 255f);
            return Color.FromRgb(b, b, b);
        }

        // The fill as it was drawn at its standard 32 per cent, scaled to the level asked for.
        static byte Channel(int standard, float level) =>
            (byte)Math.Clamp(MathF.Round(standard * level / 0.32f), 0f, 255f);
    }

    private ShadowCover shadowsOver;

    /// <summary>Works the shadows out for all that is on the plate, wherever it stands. Every part's bounds are kept, so asking on each frame costs nothing.</summary>
    private void CoverWithShadows()
    {
        if (!viewModel.ShowShadows) return;

        var wanted = ShadowCover.For(viewModel.Scene.Shown.Select(o => o.WorldBounds));
        if (wanted == shadowsOver) return;

        shadowsOver = wanted;
        ShadowMap.OrthoWidth = wanted.Width;
        ShadowMap.Distance = wanted.Distance;
        ShadowMap.FarFieldDistance = wanted.Far;
        ShadowMap.Bias = wanted.Bias;
        Repaint();
    }

    private void LightTheView()
    {
        // The frame tick can arrive before the window has finished putting itself together, and
        // this runs ahead of the gizmo check that used to be the guard for everything below it.
        if (KeyLight is null || View?.Camera is not ProjectionCamera camera) return;

        if (LightSource(viewModel.Light, camera) is not { } source) return;
        var wanted = -source;

        // Only when it has actually moved: setting a light asks the viewport to redraw, and an
        // orbit that has come to rest should stop costing frames.
        if ((wanted - litFrom).Length < 0.002) return;

        litFrom = wanted;
        KeyLight.Direction = wanted;
    }

    private ViewState? CaptureView()
    {
        if (View.Camera is not ProjectionCamera camera) return null;

        static double[] Of(Media3D.Vector3D v) => [v.X, v.Y, v.Z];
        var at = camera.Position;
        return new ViewState([at.X, at.Y, at.Z], Of(camera.LookDirection), Of(camera.UpDirection),
            camera is OrthographicCamera, camera is OrthographicCamera ortho ? ortho.Width : 0);
    }

    private void RestoreView(ViewState view)
    {
        if (view.Position is not { Length: 3 } at || view.Look is not { Length: 3 } look || view.Up is not { Length: 3 } up) return;

        // The projection first: switching it makes a new camera, which would take no notice of
        // anything set on the old one.
        if (viewModel.ShowOrthographic != view.Orthographic) viewModel.ShowOrthographic = view.Orthographic;
        if (View.Camera is not ProjectionCamera camera) return;

        camera.Position = new Media3D.Point3D(at[0], at[1], at[2]);
        camera.LookDirection = new Media3D.Vector3D(look[0], look[1], look[2]);
        camera.UpDirection = new Media3D.Vector3D(up[0], up[1], up[2]);
        if (camera is OrthographicCamera ortho && view.Width > 0) ortho.Width = view.Width;
    }

    /// <summary>The way from the model to the key light, in the scene, for the light as set.</summary>
    /// <remarks>
    /// Following the view, it is measured in the camera's own frame - back towards the viewer,
    /// right, and up - with up as the camera holds it rather than squared to the view: that is the
    /// frame the light always used, at back 1, up 0.45 and left 0.3, which the standard angles are.
    /// </remarks>
    private static Media3D.Vector3D? LightSource(LightSettings light, ProjectionCamera camera)
    {
        double turn = light.Turn * Math.PI / 180, height = light.Height * Math.PI / 180;
        double back = Math.Cos(height) * Math.Cos(turn), side = Math.Cos(height) * Math.Sin(turn), up = Math.Sin(height);

        Media3D.Vector3D source;
        if (light.FixedInScene)
        {
            // Nought in front of the plate, looking from -Y, as the Front view does.
            source = new Media3D.Vector3D(side, -back, up);
        }
        else
        {
            if (ViewFrame(camera) is not { } frame) return null;
            source = -frame.Forward * back + frame.Right * side + frame.Up * up;
        }

        if (source.Length < 1e-9) return null;
        source.Normalize();
        return source;
    }

    private static (Media3D.Vector3D Forward, Media3D.Vector3D Right, Media3D.Vector3D Up)? ViewFrame(ProjectionCamera camera)
    {
        var forward = camera.LookDirection;
        if (forward.Length < 1e-6) return null;
        forward.Normalize();

        var up = Upright(forward, camera.UpDirection);
        var right = Media3D.Vector3D.CrossProduct(forward, up);
        if (right.Length < 1e-6) return null;
        right.Normalize();

        return (forward, right, up);
    }

    /// <summary>
    /// The same light, measured the other way: in the scene when it is to stay put, or against the
    /// view when it is to follow - so switching leaves it where it is at that moment rather than
    /// jumping to wherever its angles happen to point in the other frame.
    /// </summary>
    private LightSettings ReframeLight(LightSettings light, bool fixedInScene)
    {
        var moved = light with { FixedInScene = fixedInScene };
        if (View.Camera is not ProjectionCamera camera || LightSource(light, camera) is not { } s) return moved;

        double back, side, up;
        if (fixedInScene)
        {
            (back, side, up) = (-s.Y, s.X, s.Z);
        }
        else
        {
            if (ViewFrame(camera) is not { } frame) return moved;

            // Up is not square to the view, so back and up are found together from the part of the
            // way to the light that is not to the side.
            side = Media3D.Vector3D.DotProduct(s, frame.Right);
            var rest = s - frame.Right * side;
            double k = Media3D.Vector3D.DotProduct(frame.Forward, frame.Up);
            double p = Media3D.Vector3D.DotProduct(rest, frame.Forward), q = Media3D.Vector3D.DotProduct(rest, frame.Up);
            if (1 - k * k < 1e-9) return moved;
            up = (q - p * k) / (1 - k * k);
            back = up * k - p;
        }

        double turn = Math.Atan2(side, back) * 180 / Math.PI;
        double height = Math.Atan2(up, Math.Sqrt(back * back + side * side)) * 180 / Math.PI;
        return moved with { Turn = (float)turn, Height = (float)Math.Clamp(height, 0, 90) };
    }

    // The light being swung round with Alt and the right button: where the drag began, and the
    // angles the light had then.
    private (Point From, double Turn, double Height)? lightSwing;

    private void BeginLightSwing(Point at)
    {
        lightSwing = (at, viewModel.Light.Turn, viewModel.Light.Height);
        View.CaptureMouse();
        ShowLightArrow();
        viewModel.Status = "Swinging the light - across turns it round, up and down raises it";
    }

    private void SwingLight(Point at)
    {
        if (lightSwing is not { } swing) return;

        // A third of a degree a pixel across, a quarter up: a drag across the view is about a
        // half turn, which is as far as anyone swings a light in one go.
        viewModel.SwingLight(swing.Turn + (at.X - swing.From.X) / 3, swing.Height - (at.Y - swing.From.Y) / 4);
        ShowLightArrow();
    }

    private void EndLightSwing()
    {
        lightSwing = null;
        if (View.IsMouseCaptured) View.ReleaseMouseCapture();
        renderer?.ShowLightArrow(null, default);
        viewModel.Status = $"Light from {viewModel.Light.Turn:0}° round, {viewModel.Light.Height:0}° up";
    }

    /// <summary>A sun where the light is, out past the model, and a line from it to the model's middle.</summary>
    private void ShowLightArrow()
    {
        if (renderer is null || View.Camera is not ProjectionCamera camera || LightSource(viewModel.Light, camera) is not { } s) return;

        var reach = BedPlacement.Reach(viewModel.Scene.Objects.Where(o => !o.IsHidden));
        var middle = reach.Center;
        float distance = reach.IsEmpty ? 60f : MathF.Max(reach.Size.Length() * 0.75f, 40f);
        var sun = middle + new Vector3((float)s.X, (float)s.Y, (float)s.Z) * distance;
        renderer.ShowLightArrow(sun, middle);
    }

    /// <summary>
    /// An up vector the camera can actually use. Anything parallel to the way it is looking
    /// leaves the view matrix with no left and no right, and the renderer draws nothing at all.
    /// </summary>
    private static Media3D.Vector3D Upright(Media3D.Vector3D direction, Media3D.Vector3D up)
    {
        direction.Normalize();

        if (up.Length < 1e-6) up = new Media3D.Vector3D(0, 0, 1);
        up.Normalize();

        if (Math.Abs(Media3D.Vector3D.DotProduct(direction, up)) < 0.999) return up;

        // Looking along the axis it was using: pick another. Straight up or down wants Y;
        // everything else can have Z.
        return Math.Abs(direction.Z) > 0.9
            ? new Media3D.Vector3D(0, 1, 0)
            : new Media3D.Vector3D(0, 0, 1);
    }

    private void LookFrom(Media3D.Vector3D direction, Media3D.Vector3D up, Bounds? frame = null)
    {
        if (View.Camera is not ProjectionCamera camera) return;

        up = Upright(direction, up);
        direction.Normalize();

        var bounds = frame ?? viewModel.Scene.ComputeShownBounds();
        var centre = bounds.IsEmpty ? new Vector3(0, 0, 0) : bounds.Center;
        double distance = bounds.IsEmpty ? 320 : DistanceToFit(bounds, direction, up, FieldOfViewDegrees);

        camera.Position = new Media3D.Point3D(
            centre.X + direction.X * distance,
            centre.Y + direction.Y * distance,
            centre.Z + direction.Z * distance);
        camera.LookDirection = new Media3D.Vector3D(-direction.X * distance, -direction.Y * distance, -direction.Z * distance);
        camera.UpDirection = up;

        // Orthographic has no distance to back off by, only a width: the one a perspective view
        // covers from that far back.
        if (camera is OrthographicCamera ortho)
            ortho.Width = 2 * distance * Math.Tan(FieldOfViewDegrees * Math.PI / 360.0);
    }

    /// <summary>
    /// How far back the camera has to sit, along this direction, for the box to just fill the
    /// frame.
    ///
    /// A fixed multiple of the box's own diagonal sized for the worst case - every corner as far
    /// from the middle as the longest one, as if the box might be viewed end-on from any angle at
    /// once - which is right for nothing shaped less like a sphere than a printed part usually is,
    /// and left a wide, constant gap around it. Projecting the actual corners onto the screen's
    /// own right and up axes measures what this particular view really has to fit.
    /// </summary>
    private double DistanceToFit(Bounds bounds, Media3D.Vector3D direction, Media3D.Vector3D up, double horizontalFovDegrees)
    {
        var forward = Vector3.Normalize(new Vector3((float)-direction.X, (float)-direction.Y, (float)-direction.Z));
        var rough = new Vector3((float)up.X, (float)up.Y, (float)up.Z);
        var right = Vector3.Normalize(Vector3.Cross(forward, rough));
        var screenUp = Vector3.Cross(right, forward);

        var centre = bounds.Center;
        float halfWidth = 0f, halfHeight = 0f;

        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                (i & 1) == 0 ? bounds.Min.X : bounds.Max.X,
                (i & 2) == 0 ? bounds.Min.Y : bounds.Max.Y,
                (i & 4) == 0 ? bounds.Min.Z : bounds.Max.Z) - centre;

            halfWidth = MathF.Max(halfWidth, MathF.Abs(Vector3.Dot(corner, right)));
            halfHeight = MathF.Max(halfHeight, MathF.Abs(Vector3.Dot(corner, screenUp)));
        }

        double aspect = View.ActualWidth > 0 && View.ActualHeight > 0 ? View.ActualWidth / View.ActualHeight : 1.0;
        double halfHorizontalFov = horizontalFovDegrees * Math.PI / 360.0;
        double halfVerticalFov = Math.Atan(Math.Tan(halfHorizontalFov) / aspect);

        // A slim margin so the model does not touch the very edge of the view, not the 1.8x
        // diagonal that used to leave most of the window empty.
        const double margin = 1.1;
        double forWidth = halfWidth / Math.Tan(halfHorizontalFov) * margin;
        double forHeight = halfHeight / Math.Tan(halfVerticalFov) * margin;

        return Math.Max(Math.Max(forWidth, forHeight), 60);
    }
}
