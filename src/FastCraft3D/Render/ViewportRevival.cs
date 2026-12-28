using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;

namespace FastCraft3D.Render;

/// <summary>
/// Brings the 3D view back after it lost the screen or its graphics device - a screen lock, a
/// switch of account, a remote session, a driver update.
///
/// Three cures came before this one. Left to itself the viewport printed the exception over a black
/// view until the app was restarted. Restarting it once, at once, ran while the screen was still
/// locked, drew nothing, and nothing tried again. Trying until a frame was drawn still left it black
/// after a switch of account, for two reasons:
///
/// A frame drawn proves nothing. WPF shows the toolkit's picture through a surface on a device of its
/// own, and when that device is lost WPF swallows every failure and leaves it to the app to ask; the
/// toolkit never asks, and goes on drawing on a surface nobody sees. So the device is asked here, and
/// coming back from another session makes a new picture whatever the old one says.
///
/// And taking the viewport out of the window and putting it back made nothing new: it only pauses a
/// host that thinks it is running. It has to be ended and started.
///
/// The fourth was still black after somebody else had played a game in their own account, and the log had
/// why. Windows resizes the window while the other account has the screen; there is no device to be had for
/// a picture of the new size, and the toolkit trips over that. And at any fault at all, handled or not, the
/// viewport throws its canvas away and never makes another: every cure before was looking for a canvas to
/// restart, and there was none. So where there is none, the viewport is told to make one.
///
/// Nothing in here can say that a picture is seen, either. So the screen itself is looked at for a while
/// after coming back, and while the view is black on it, more and more is built again - the picture, the
/// graphics device, and in the end what WPF draws the window with.
/// </summary>
public sealed class ViewportRevival : IDisposable
{
    private readonly Viewport3DX view;
    private readonly IEffectsManager effects;
    private readonly DispatcherTimer clock;
    private DPFCanvas? canvas;
    private D3DImage? picture;
    private bool broken;
    private bool wasAlive;
    private bool onceMore;
    private int attempts;
    private int looks;
    private int blacks;
    private bool inSoftware;

    /// <summary>How many looks at the screen after coming back: half a minute of them.</summary>
    private const int LooksAfterwards = 15;

    /// <summary>How often a view that is there but black is built again before it is left alone. A black part held close is black too.</summary>
    private const int MostForBlack = 12;

    /// <param name="every">Between one try and the next; two seconds unless told otherwise.</param>
    public ViewportRevival(Viewport3DX view, IEffectsManager effects, TimeSpan? every = null)
    {
        this.view = view;
        this.effects = effects;

        clock = new DispatcherTimer(DispatcherPriority.Background, view.Dispatcher) { Interval = every ?? TimeSpan.FromSeconds(2) };
        clock.Tick += (_, _) =>
        {
            if (Away) return;

            if (broken || onceMore)
            {
                onceMore = false;
                Restart();
            }
            else if (looks > 0)
            {
                looks--;
                if (IsBlack())
                {
                    if (++blacks > MostForBlack)
                    {
                        Say?.Invoke($"Still black after {attempts} tries - left alone");
                        looks = 0;
                        return;
                    }

                    Say?.Invoke($"Black on the screen after try {attempts}: {State()}");
                    looks = LooksAfterwards;
                    Restart();
                }

                // A frame whatever was seen: WPF may lose what it had been given and be ready for it again
                // without a word, and the toolkit hands over nothing until something in the view changes.
                view.InvalidateRender();
            }
            else
            {
                clock.Stop();
                attempts = 0;
                blacks = 0;
            }
        };

        view.Loaded += OnLoaded;
    }

    /// <summary>The session is locked or another account has the screen: nothing drawn now would last.</summary>
    public bool Away { get; set; }

    /// <summary>Whether the view is black on the screen; null when that cannot be told. For a test to answer in its place.</summary>
    public Func<bool?>? Look { get; set; }

    /// <summary>Told what is tried and what was found, for the log: this cannot be seen happening.</summary>
    public Action<string>? Say { get; set; }

    /// <summary>Whether what the view draws has anywhere to be seen.</summary>
    public bool HasPicture => canvas?.Source is D3DImage { PixelWidth: > 0 };

    /// <summary>Something broke: tried again every couple of seconds until there is a picture.</summary>
    public void Lost()
    {
        broken = true;
        clock.Start();
        view.InvalidateRender();
    }

    /// <summary>
    /// The screen is ours again: a new picture now, and another in a couple of seconds, because WPF may
    /// still be getting its own device back when Windows says the session is, and nothing tells a picture
    /// made too early from a good one.
    /// </summary>
    public void Back()
    {
        Away = false;
        broken = true;
        onceMore = true;
        attempts = 0;
        looks = LooksAfterwards;
        blacks = 0;
        Say?.Invoke($"Back: {State()}");
        Restart();
        clock.Stop();
        clock.Start();
    }

    /// <summary>
    /// The window came to the front, or the mouse is over it. Nobody can do that to it from behind a lock,
    /// so if nothing has said the screen is ours again, this does: the word from Windows can go missing, and
    /// then the view waited for it for good.
    /// </summary>
    public void Used(bool cameToTheFront)
    {
        if (Away)
        {
            Say?.Invoke("In use, and Windows never said the screen was back");
            Back();
        }
        else if (broken && cameToTheFront) Restart();
        else if (cameToTheFront && !clock.IsEnabled)
        {
            looks = 1;
            clock.Start();
        }
    }

    public void Dispose()
    {
        clock.Stop();
        view.Loaded -= OnLoaded;
        if (canvas is not null) canvas.RenderHost.Rendered -= OnFrameDrawn;
        canvas = null;
        WatchPicture(null);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Watch));

    /// <summary>
    /// Listens to the canvas inside the viewport's template, which is another one if the template is
    /// ever applied again.
    /// </summary>
    private void Watch()
    {
        var found = FindCanvas(view);
        if (!ReferenceEquals(found, canvas))
        {
            if (canvas is not null) canvas.RenderHost.Rendered -= OnFrameDrawn;
            canvas = found;
            if (canvas is not null) canvas.RenderHost.Rendered += OnFrameDrawn;
        }

        WatchPicture(canvas?.Source as D3DImage);
    }

    private void WatchPicture(D3DImage? current)
    {
        if (ReferenceEquals(current, picture)) return;

        if (picture is not null) picture.IsFrontBufferAvailableChanged -= OnScreenChanged;
        picture = current;
        wasAlive = false;
        if (picture is not null) picture.IsFrontBufferAvailableChanged += OnScreenChanged;
    }

    /// <summary>
    /// The screen went or came back, whether or not Windows reported a switch of session. Posted: the
    /// toolkit is in the middle of its own answer to the same news.
    /// </summary>
    private void OnScreenChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        bool returned = (bool)e.NewValue;
        view.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (returned && !Away) Back();
            else Lost();
        });
    }

    private void OnFrameDrawn(object? sender, EventArgs e)
    {
        WatchPicture(canvas?.Source as D3DImage);

        // Only a device that was well and no longer is counts as lost. One that never says it is well
        // may show its picture all the same, and restarting for it would never end.
        bool alive = picture is DX11ImageSource { PixelWidth: > 0 } source && source.IsDeviceStateOk();
        if (HasPicture && (alive || !wasAlive)) broken = false;
        else if (!broken) Lost();
        wasAlive |= alive;
    }

    /// <summary>
    /// Ends the host and starts it, which makes a new picture. From the third try on, the device and
    /// everything on it are built again as well, for when it is the device that went.
    /// </summary>
    private void Restart()
    {
        attempts++;
        try
        {
            Watch();
            if (canvas is null)
            {
                // Thrown away by the viewport. This is where it makes its canvas, once, when it is first shown;
                // the canvas then starts by itself, as it did then.
                Say?.Invoke($"Try {attempts}: a new canvas");
                view.OnApplyTemplate();
                view.UpdateLayout();
                Watch();
                view.InvalidateRender();
                return;
            }

            var host = canvas.RenderHost;
            host.EndD3D();
            DrawWindowIn(software: blacks is 5 or >= 8);
            if (attempts >= 3 || DeviceWentAway())
            {
                effects.DisposeAllResources();
                effects.Reinitialize();

                // A new device starts the host by itself, at a size with the screen's scaling in it twice.
                host.EndD3D();
            }

            host.StartD3D((int)canvas.ActualWidth, (int)canvas.ActualHeight);
            WatchPicture(canvas.Source as D3DImage);
            view.InvalidateRender();
        }
        catch (Exception ex)
        {
            // Tried again on the next tick.
            Say?.Invoke($"Try {attempts} failed: {ex.Message}");
        }
    }

    private bool DeviceWentAway() => effects.Device is { } device && device.DeviceRemovedReason.Failure;

    /// <summary>
    /// Has WPF make again what it draws the window with, which is the one link of the chain that is not the
    /// toolkit's: over to software and back. Left in software when nothing else has helped - slower, and seen.
    /// </summary>
    private void DrawWindowIn(bool software)
    {
        if (software == inSoftware || PresentationSource.FromVisual(view) is not HwndSource { CompositionTarget: { } target }) return;
        inSoftware = software;
        target.RenderMode = software ? RenderMode.SoftwareOnly : RenderMode.Default;
    }

    /// <summary>What there is to know of the chain from the scene to the screen.</summary>
    private string State()
    {
        string device = effects.Device is not { } d ? "none" : d.DeviceRemovedReason.Success ? "well" : d.DeviceRemovedReason.ToString();
        string shown = picture is null ? "no picture"
            : $"picture {picture.PixelWidth}x{picture.PixelHeight}, {(picture.IsFrontBufferAvailable ? "shown" : "not shown")}, "
              + $"its device {((picture as DX11ImageSource)?.IsDeviceStateOk() == true ? "well" : "not well")}, {(IsBlank(picture) ? "black itself" : "drawn on")}";
        return $"device {device}, {shown}, WPF tier {RenderCapability.Tier >> 16}{(inSoftware ? " in software" : "")}";
    }

    private static bool IsBlank(D3DImage picture)
    {
        try
        {
            const int side = 16;
            var drawing = new DrawingVisual();
            using (var into = drawing.RenderOpen()) into.DrawImage(picture, new Rect(0, 0, side, side));
            var bitmap = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var pixels = new byte[side * side * 4];
            bitmap.CopyPixels(pixels, side * 4, 0);
            return !pixels.Where((_, i) => i % 4 != 3).Any(b => b != 0);
        }
        catch { return true; }
    }

    // --- The screen --------------------------------------------------------------------------------

    private bool IsBlack() => (Look is { } look ? look() : BlackOnScreen()) == true;

    /// <summary>
    /// A few places in the view as they are on the screen, where nothing is in front of them. Black through and
    /// through is not a color the view has, in the light theme or the dark; one place that is not black is enough,
    /// and the usual end of it, since asking for a pixel waits for the screen.
    /// </summary>
    private bool? BlackOnScreen()
    {
        if (!view.IsVisible || view.ActualWidth < 20 || PresentationSource.FromVisual(view) is not HwndSource source) return null;

        nint screen = GetDC(0);
        if (screen == 0) return null;
        try
        {
            int black = 0;
            foreach (var (x, y) in new[] { (0.12, 0.3), (0.88, 0.3), (0.5, 0.5), (0.3, 0.62), (0.7, 0.62) })
            {
                var at = view.PointToScreen(new Point(view.ActualWidth * x, view.ActualHeight * y));
                var place = new Place { X = (int)at.X, Y = (int)at.Y };
                if (GetAncestor(WindowFromPoint(place), 2) != source.Handle) continue;
                uint color = GetPixel(screen, place.X, place.Y);
                if (color == 0xFFFFFFFF) continue;
                if (color != 0) return false;
                black++;
            }
            return black >= 3 ? true : null;
        }
        finally { ReleaseDC(0, screen); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place { public int X, Y; }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Place at);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);

    private static DPFCanvas? FindCanvas(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is DPFCanvas found) return found;
            if (FindCanvas(child) is { } inner) return inner;
        }

        return null;
    }
}
