using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.Render;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

public class ViewportRevivalTests(ITestOutputHelper output)
{
    /// <summary>
    /// After a switch of account the picture can be dead and look well: frames are drawn on it and nothing
    /// fails. So it is made again without asking how it is. Taking the view out of the window and putting it
    /// back, the cure there was before, kept the same dead one.
    /// </summary>
    [Fact]
    public void ComingBackMakesANewPictureHoweverWellTheOldOneLooks() => OnAWindow((window, view, effects) =>
    {
        using var revival = new ViewportRevival(view, effects);
        Open(window, revival);
        if (!revival.HasPicture)
        {
            output.WriteLine("No graphics on this machine: nothing to lose.");
            return;
        }

        var canvas = Canvas(view)!;
        var before = canvas.Source;
        window.Content = null;
        Wait(() => false, 0.2);
        window.Content = view;
        Wait(() => false, 0.5);
        Assert.Same(before, canvas.Source);

        revival.Away = true;
        revival.Back();
        var first = canvas.Source;
        Assert.NotSame(before, first);
        Wait(() => false, 0.5);
        Assert.Equal(Colors.Red, Middle(canvas));

        // Once more, for a picture made before WPF had its own device back - and then no more.
        Wait(() => !ReferenceEquals(first, canvas.Source));
        var second = canvas.Source;
        Assert.NotSame(first, second);
        Wait(() => false, 4.5);
        Assert.Same(second, canvas.Source);
        Assert.Equal(Colors.Red, Middle(canvas));
    });

    /// <summary>Nothing is drawn for a screen somebody else has.</summary>
    [Fact]
    public void NothingIsRestartedWhileAway() => OnAWindow((window, view, effects) =>
    {
        using var revival = new ViewportRevival(view, effects);
        Open(window, revival);
        if (!revival.HasPicture) return;

        var before = Canvas(view)!.Source;
        revival.Away = true;
        revival.Lost();
        revival.Retry();
        Wait(() => false, 2.5);
        Assert.Same(before, Canvas(view)!.Source);
    });

    /// <summary>Nothing said the session had changed: the view finds out by itself.</summary>
    [Fact]
    public void ALostPictureIsMadeAgainWithoutBeingTold() => OnAWindow((window, view, effects) =>
    {
        using var revival = new ViewportRevival(view, effects);
        Open(window, revival);
        if (!revival.HasPicture) return;

        var canvas = Canvas(view)!;
        Screen(canvas, true);
        Screen(canvas, false);
        Assert.False(revival.HasPicture);

        view.InvalidateRender();
        Wait(() => revival.HasPicture, 8);
        Assert.True(revival.HasPicture);
        Wait(() => false, 0.5);
        Assert.Equal(Colors.Red, Middle(canvas));
    });

    /// <summary>The third try builds the device again too, and what was on it has to survive that.</summary>
    [Fact]
    public void ANewDeviceShowsTheSameView() => OnAWindow((window, view, effects) =>
    {
        using var revival = new ViewportRevival(view, effects);
        Open(window, revival);
        if (!revival.HasPicture) return;

        var canvas = Canvas(view)!;
        int wide = ((D3DImage)canvas.Source).PixelWidth;
        for (int i = 0; i < 4; i++) revival.Back();
        Wait(() => false, 0.5);
        Assert.True(revival.HasPicture);
        Assert.Equal(wide, ((D3DImage)canvas.Source).PixelWidth);
        Assert.Equal(Colors.Red, Middle(canvas));
    });

    /// <summary>
    /// Shown, and left until it has its size: a resize makes a new picture as well, and one still on
    /// its way from the opening made the view look as if it had come back by itself.
    /// </summary>
    private static void Open(Window window, ViewportRevival revival)
    {
        window.Show();
        Wait(() => revival.HasPicture);
        Wait(() => false, 1);
    }

    /// <summary>What the toolkit is told by Windows when the screen goes or comes back.</summary>
    private static void Screen(DPFCanvas canvas, bool available)
    {
        var host = canvas.RenderHost;
        host.GetType().GetMethod("SurfaceD3D_IsFrontBufferAvailableChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(host, [canvas.Source, new DependencyPropertyChangedEventArgs(D3DImage.IsFrontBufferAvailableProperty, !available, available)]);
    }

    private static Color Middle(DPFCanvas canvas)
    {
        var drawing = new DrawingVisual();
        using (var into = drawing.RenderOpen()) into.DrawImage(canvas.Source, new Rect(0, 0, 100, 100));
        var bitmap = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(50, 50, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static DPFCanvas? Canvas(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as DPFCanvas ?? Canvas(child)) is { } found) return found;
        }

        return null;
    }

    private static void Wait(Func<bool> until, double seconds = 5)
    {
        var frame = new DispatcherFrame();
        var end = DateTime.UtcNow.AddSeconds(seconds);
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        clock.Tick += (_, _) => frame.Continue = !until() && DateTime.UtcNow < end;
        clock.Start();
        Dispatcher.PushFrame(frame);
        clock.Stop();
    }

    private static void OnAWindow(Action<Window, Viewport3DX, IEffectsManager> test)
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var effects = new DefaultEffectsManager();
                var view = new Viewport3DX { EffectsManager = effects, BackgroundColor = Colors.Red, ShowViewCube = false, ShowCoordinateSystem = false };
                var window = new Window
                {
                    Width = 300, Height = 200, Left = -5000, Top = -5000, Content = view, ShowActivated = false,
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                try { test(window, view, effects); }
                finally { window.Close(); }
            }
            catch (Exception ex) { fault = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }
}
