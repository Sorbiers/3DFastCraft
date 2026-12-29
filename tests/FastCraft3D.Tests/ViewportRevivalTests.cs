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

    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(150);

    /// <summary>Every device says it is well and the screen is black: it is built again, more of it each time, until it is not.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    public void AViewThatIsBlackOnTheScreenIsMadeAgainUntilItIsSeen(int black) => OnAWindow((window, view, effects) =>
    {
        int looked = 0;
        var said = new List<string>();
        using var revival = new ViewportRevival(view, effects, Soon) { Look = () => ++looked <= black, Say = said.Add };
        Open(window, revival);
        if (!revival.HasPicture) return;

        revival.Away = true;
        revival.Back();
        Wait(() => looked > black, 20);
        var canvas = Canvas(view)!;
        var seen = canvas.Source;
        Wait(() => false, 1);
        Assert.Same(seen, canvas.Source);
        Assert.Equal(Colors.Red, Middle(canvas));
        Assert.Equal(black, said.Count(s => s.StartsWith("Black on the screen")));
        Assert.DoesNotContain(said, s => s.Contains("failed"));
        output.WriteLine(string.Join(Environment.NewLine, said));
    });

    [Fact]
    public void AViewThatStaysBlackIsLeftAloneInTheEndAndStillDraws() => OnAWindow((window, view, effects) =>
    {
        var said = new List<string>();
        using var revival = new ViewportRevival(view, effects, Soon) { Look = () => true, Say = said.Add };
        Open(window, revival);
        if (!revival.HasPicture) return;

        revival.Back();
        Wait(() => said.Any(s => s.Contains("left alone")), 30);
        Assert.Contains(said, s => s.Contains("left alone"));
        var canvas = Canvas(view)!;
        var last = canvas.Source;
        Wait(() => false, 1);
        Assert.Same(last, canvas.Source);
        Assert.Equal(Colors.Red, Middle(canvas));
    });

    /// <summary>
    /// What the log had of it, three times over: somebody else has the screen, Windows changes the size of the
    /// window, and there is no Direct3D 9 to be had for the picture of the new size. The viewport throws its canvas
    /// away for that, and with nothing to restart the view stayed black for good.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResizeWhileSomebodyElseHasTheScreenIsRecoveredFrom(bool lateToReturn) => OnAWindow((window, view, effects) =>
    {
        var faults = new List<string>();
        var said = new List<string>();
        using var revival = new ViewportRevival(view, effects, Soon) { Look = () => null, Say = said.Add };
        view.RenderExceptionOccurred += (_, e) => { e.Handled = true; faults.Add(e.Exception.ToString()); revival.Lost(); };

        // Something in the view, lit and in a group as the app has it: the ground coming back is not enough.
        var group = new GroupModel3D();
        var ball = new HelixToolkit.SharpDX.Core.MeshBuilder();
        ball.AddSphere(SharpDX.Vector3.Zero, 3);
        group.Children.Add(new MeshGeometryModel3D { Geometry = ball.ToMeshGeometry3D(), Material = new PhongMaterial { DiffuseColor = new SharpDX.Color4(0, 0, 1, 1), AmbientColor = new SharpDX.Color4(0, 0, 1, 1) } });
        view.Items.Add(new AmbientLight3D { Color = Colors.White });
        view.Items.Add(group);
        view.Camera = new HelixToolkit.Wpf.SharpDX.PerspectiveCamera { Position = new(0, -10, 0), LookDirection = new(0, 10, 0), UpDirection = new(0, 0, 1) };
        Open(window, revival);
        if (!revival.HasPicture) return;

        var lost = Canvas(view)!;
        var ballColor = Middle(lost);
        Assert.True(ballColor.B > 100 && ballColor.R < 50, $"{ballColor}");
        var adapter = typeof(EffectsManager).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).First(f => f.Name.Contains("AdapterIndex"));
        int real = effects.AdapterIndex;
        revival.Away = true;
        Screen(lost, true);
        Screen(lost, false);
        adapter.SetValue(effects, 99);
        window.Width = 420;
        Wait(() => faults.Count > 0);
        Assert.Contains("OnNewBufferCreated", Assert.Single(faults));
        Assert.Null(Canvas(view));

        // Windows may say the session is back before there is a device again: tried until there is.
        if (lateToReturn)
        {
            revival.Back();
            Wait(() => false, 1.5);
            Assert.False(revival.HasPicture);
        }
        adapter.SetValue(effects, real);
        if (!lateToReturn) revival.Back();
        Wait(() => revival.HasPicture, 8);
        Wait(() => false, 1);
        output.WriteLine($"{faults.Count} faults{Environment.NewLine}{string.Join(Environment.NewLine, said)}");

        var canvas = Canvas(view);
        Assert.NotNull(canvas);
        Assert.NotSame(lost, canvas);
        Assert.Equal(ballColor, Middle(canvas!));
        int wide = ((D3DImage)canvas!.Source).PixelWidth;
        Assert.InRange(wide, 380, 420 * 3);

        // And it goes on as a view does: another size, another picture.
        window.Width = 300;
        Wait(() => ((D3DImage)canvas.Source).PixelWidth < wide);
        Assert.True(((D3DImage)canvas.Source).PixelWidth < wide);
        Wait(() => false, 0.5);
        Assert.Equal(ballColor, Middle(canvas));
    });

    /// <summary>The word that the screen is back can go missing; a mouse over the window is as good.</summary>
    [Fact]
    public void BeingUsedIsBeingBack() => OnAWindow((window, view, effects) =>
    {
        using var revival = new ViewportRevival(view, effects, Soon);
        Open(window, revival);
        if (!revival.HasPicture) return;

        var before = Canvas(view)!.Source;
        revival.Away = true;
        revival.Lost();
        Wait(() => false, 0.5);
        Assert.Same(before, Canvas(view)!.Source);

        revival.Used(cameToTheFront: false);
        Assert.False(revival.Away);
        Assert.NotSame(before, Canvas(view)!.Source);
    });

    /// <summary>Puts a small window on the screen for a moment, so only when FC_SCREEN asks for it.</summary>
    [Fact]
    public void WhatIsOnTheScreenIsTold() 
    {
        if (Environment.GetEnvironmentVariable("FC_SCREEN") is not { Length: > 0 }) return;
        foreach (bool black in new[] { false, true })
            OnAWindow((window, view, effects) =>
            {
                view.BackgroundColor = black ? Colors.Black : Color.FromRgb(20, 22, 26);
                (window.Left, window.Top, window.Topmost) = (40, 40, true);
                var said = new List<string>();
                using var revival = new ViewportRevival(view, effects, Soon) { Say = said.Add };
                Open(window, revival);
                revival.Back();
                Wait(() => false, 1.5);
                output.WriteLine(string.Join(Environment.NewLine, said));
                Assert.Equal(black, said.Any(s => s.StartsWith("Black on the screen")));
            });
    }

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

    internal static DPFCanvas? Canvas(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as DPFCanvas ?? Canvas(child)) is { } found) return found;
        }

        return null;
    }

    internal static void Wait(Func<bool> until, double seconds = 5)
    {
        var frame = new DispatcherFrame();
        var end = DateTime.UtcNow.AddSeconds(seconds);
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        clock.Tick += (_, _) => frame.Continue = !until() && DateTime.UtcNow < end;
        clock.Start();
        Dispatcher.PushFrame(frame);
        clock.Stop();
    }

    internal static void OnAWindow(Action<Window, Viewport3DX, IEffectsManager> test)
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
