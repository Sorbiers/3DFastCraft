using System.Windows;
using System.Windows.Threading;
using FastCraft3D.Io;

namespace FastCraft3D;

public partial class App : Application
{
    private int reported;

    /// <summary>
    /// What the app was asked to open, from the command line.
    ///
    /// This is how Windows opens a file with a program: it runs the exe with the path as an
    /// argument. So this is all that "Open with" and a file association need on this side -
    /// there is no other message, and a program that ignores its arguments comes up empty and
    /// looks broken.
    ///
    /// Read before the window is made, because the window reads it back on the way up.
    /// </summary>
    public static IReadOnlyList<string> Opening { get; private set; } = [];

    /// <summary>
    /// --no-start-page: neither the start page nor, on a first run, the question of which mode.
    /// For a script that starts the app and builds in it: a dialog left open holds up every
    /// request from the web interface until somebody comes to close it.
    /// </summary>
    public static bool NoStartPage { get; private set; }

    /// <summary>--mcp: no window, a model talking to the app over standard input and output. See tools/mcp/README.md.</summary>
    public static bool Mcp { get; private set; }

    /// <summary>The web interface, when --web asked for it. See docs/plan-web-ui.md.</summary>
    public static FastCraft3D.Web.WebOptions? Web { get; private set; }

    /// <summary>
    /// Whether the app is on its way down because something threw rather than because the user
    /// closed it. The window clears the crash file on a close it was told about; after a fault
    /// the crash file is the only copy of the work there is, so it stays.
    /// </summary>
    public static bool Crashed { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        FastCraft3D.Mcp.McpHost.FindWindows();

        // Before anything is read or written: the window would otherwise put back the settings,
        // the recent list and the file association on its way up and down.
        if (Uninstall.Asked(e.Args))
        {
            bool done = RunUninstall(quiet: Uninstall.Quiet(e.Args));
            // Not Shutdown(): the window named in StartupUri is still made after OnStartup returns,
            // and StartupUri refuses null. Exiting here is the one way to be sure it never is.
            Environment.Exit(done ? 0 : 1);
        }

        Opening = IncomingFiles.Wanted(e.Args);
        Web = FastCraft3D.Web.WebOptions.From(e.Args);
        NoStartPage = e.Args.Contains("--no-start-page", StringComparer.OrdinalIgnoreCase);
        Mcp = FastCraft3D.Mcp.McpHost.Wanted(e.Args);

        // Off the UI thread: telling Explorer an association changed can take a moment.
        Task.Run(ShellRegistration.RegisterProjectFile);

        FastCraft3D.View.Theme.DressTitleBars();
        FastCraft3D.View.Lang.TeachWindows();
        base.OnStartup(e);

        // Set here rather than in App.xaml, where it cannot be left out: with --mcp there is no
        // window at all, and the app lives until the model's client hangs up.
        if (Mcp) FastCraft3D.Mcp.McpHost.Start(this, e.Args);
        else StartupUri = new Uri("MainWindow.xaml", UriKind.Relative);
    }

    /// <summary>
    /// Asks first, because the recovery copies are unsaved work and go with everything else.
    /// With --yes it neither asks nor reports: a script cannot click OK, so it learns how it went
    /// from the exit code - 0 when everything went, 1 when something was left.
    /// </summary>
    private static bool RunUninstall(bool quiet)
    {
        if (quiet) return Uninstall.Run().Count == 0;

        string question =
            "Remove everything 3DFastCraft keeps on this computer?" + Environment.NewLine + Environment.NewLine +
            "Settings, recent and pinned files, window position, saved recipes, Library pictures, " +
            "recovery copies of unsaved work, and the .3dfp file association." + Environment.NewLine + Environment.NewLine +
            "Your projects and models are not touched. " + (Packaged.IsStoreEdition
                ? "Uninstall the app in Windows Settings, Apps, afterwards to finish."
                : "Delete 3DFastCraft.exe afterwards to finish.");
        if (MessageBox.Show(question, "Uninstall 3DFastCraft", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return true;

        var failed = Uninstall.Run();
        if (failed.Count == 0)
        {
            MessageBox.Show(Packaged.IsStoreEdition
                    ? "Done. You can uninstall 3DFastCraft in Windows Settings, Apps, now."
                    : "Done. You can delete 3DFastCraft.exe now.", "Uninstall 3DFastCraft",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        MessageBox.Show("Some of it could not be removed - is 3DFastCraft still open?" + Environment.NewLine +
                        Environment.NewLine + string.Join(Environment.NewLine, failed),
            "Uninstall 3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    /// <summary>
    /// Says what went wrong instead of vanishing.
    ///
    /// Worth having for one failure in particular. The viewport is Direct3D 11, and the device is
    /// built in the window's constructor - so on a machine that cannot provide one the app died
    /// before it drew anything, with a stack trace and no clue that graphics were the problem.
    /// That is not an exotic case: a remote desktop, a virtual machine without a display driver,
    /// or a bare Windows install with only the Basic Display Adapter will all do it.
    /// </summary>
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;

        // Once, and never from inside itself.
        //
        // Showing a dialog pumps the dispatcher, so whatever threw gets another go while the box
        // is up - it throws again, lands here again, opens another box, and round it goes until
        // the stack runs out. That is not theoretical: this handler in its first form turned a
        // single layout fault into a stack overflow, which kills the process outright with no
        // dialog at all and is exactly the crash it was written to prevent.
        if (Interlocked.Exchange(ref reported, 1) == 1) return;

        // Nobody is at the screen to close a box, and the client reads only what MCP says.
        if (Mcp)
        {
            Console.Error.WriteLine(e.Exception);
            reported = 0;
            return;
        }

        // Before the dialog, because the dialog pumps the dispatcher and anything could happen
        // under it. The window is gone on the graphics failure, which has nothing to keep anyway.
        Crashed = true;
        if (MainWindow?.DataContext is ViewModels.MainViewModel model)
        {
            try { model.KeepRecovery(now: true); } catch { }
        }

        // Written down whole, since the box shows only the message - and some exceptions carry
        // none, which left "Something went wrong:" and nothing to go on.
        string log = Feedback.CrashLog;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log)!);
            System.IO.File.WriteAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{e.Exception}");
        }
        catch { /* the box still says what it can */ }

        bool graphics = LooksLikeGraphics(e.Exception);
        string what = string.IsNullOrWhiteSpace(e.Exception.Message) ? e.Exception.GetType().Name : e.Exception.Message;

        string message = graphics
            ? "3DFastCraft could not start its 3D view.\n\n"
              + "It needs a graphics adapter that supports Direct3D 11 - which almost any "
              + "machine since about 2010 has, including integrated graphics. It is usually "
              + "missing on a virtual machine with no display driver, over some remote desktop "
              + "connections, or on a fresh Windows install still using the Basic Display "
              + "Adapter. Installing the graphics driver for the machine normally fixes it.\n\n"
              + what
            : "Something went wrong:\n\n" + what;

        message += $"\n\nThe details are in {log}";

        MessageBox.Show(FastCraft3D.View.Lang.Of(message), "3DFastCraft", MessageBoxButton.OK, MessageBoxImage.Error);

        // And then out. An unhandled exception on the UI thread leaves the window in a state
        // nobody can reason about, and carrying on would only mean a second one nothing reports.
        Shutdown();
    }

    /// <summary>
    /// Whether this is the graphics device failing rather than anything else.
    ///
    /// Matched on the text as well as the type: the device failure surfaces as a SharpDX
    /// exception, but it also arrives wrapped by whatever was constructing it at the time.
    /// </summary>
    private static bool LooksLikeGraphics(Exception ex)
    {
        for (var at = ex; at is not null; at = at.InnerException)
        {
            if (at.GetType().FullName?.StartsWith("SharpDX", StringComparison.Ordinal) == true)
                return true;

            string text = at.Message;
            if (text.Contains("D3D", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Direct3D", StringComparison.OrdinalIgnoreCase)
                || text.Contains("adapter", StringComparison.OrdinalIgnoreCase)
                || text.Contains("device", StringComparison.OrdinalIgnoreCase)
                   && text.Contains("create", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
