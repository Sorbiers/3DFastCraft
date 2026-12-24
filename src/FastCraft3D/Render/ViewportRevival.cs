using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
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

    public ViewportRevival(Viewport3DX view, IEffectsManager effects)
    {
        this.view = view;
        this.effects = effects;

        clock = new DispatcherTimer(DispatcherPriority.Background, view.Dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        clock.Tick += (_, _) =>
        {
            if (Away) return;

            if (broken || onceMore)
            {
                onceMore = false;
                Restart();
            }
            else
            {
                clock.Stop();
                attempts = 0;
            }
        };

        view.Loaded += OnLoaded;
    }

    /// <summary>The session is locked or another account has the screen: nothing drawn now would last.</summary>
    public bool Away { get; set; }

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
        Restart();
        clock.Stop();
        clock.Start();
    }

    /// <summary>The window came to the front: no waiting for the clock.</summary>
    public void Retry()
    {
        if (broken && !Away) Restart();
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
            if (canvas is null) return;

            var host = canvas.RenderHost;
            host.EndD3D();
            if (attempts >= 3)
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
        catch
        {
            // Tried again on the next tick.
        }
    }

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
