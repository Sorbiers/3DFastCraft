using System.Diagnostics;
using System.Numerics;
using System.Windows;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Merge and Subtract for parts put together by eye: what no print would show is taken for what was meant.</summary>
public class JoiningTests
{
    private static Mesh At(Mesh mesh, float x, float y = 0, float z = 0) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));

    /// <summary>Nought for a solid with one hole right through it, two for one with none.</summary>
    private static int Euler(Mesh mesh)
    {
        var one = mesh.Welded();
        return one.Indices.Distinct().Count() - one.TriangleCount * 3 / 2 + one.TriangleCount;
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.0001f)]
    [InlineData(0.004f)]
    [InlineData(0.049f)]
    public void PartsAHairApartMergeIntoOnePiece(float gap)
    {
        var made = Joining.Merge([Primitives.Box(20, 20, 20), At(Primitives.Prism(8, 20, 64), 0, 0, 20 + gap)]);
        Assert.Equal(1, made.Pieces);
        Assert.True(made.Mesh.CheckHealth().IsPrintable, made.Mesh.CheckHealth().Describe());
    }

    /// <summary>Askew, where no nudge along an axis is the way to go.</summary>
    [Fact]
    public void ATurnedPartIsMovedTheWayTheGapIs()
    {
        var turn = Matrix4x4.CreateRotationX(0.5f) * Matrix4x4.CreateRotationZ(0.7f);
        var under = MeshTransform.Transformed(Primitives.Box(20, 20, 20), turn);
        var over = MeshTransform.Transformed(At(Primitives.Box(10, 10, 10), 0, 0, 15.03f), turn);
        Assert.Equal(1, Joining.Merge([under, over]).Pieces);
    }

    [Fact]
    public void ARowOfThemClosesUpAlongItsLengthInWhateverOrderTheyWerePicked()
    {
        Mesh Brick(int n) => At(Primitives.Box(10, 10, 10), n * 10.03f);
        var made = Joining.Merge([Brick(3), Brick(0), Brick(4), Brick(1), Brick(2)]);
        Assert.Equal(1, made.Pieces);
        Assert.Equal(5000, made.Mesh.ComputeSignedVolume(), 2.0);
    }

    [Fact]
    public void PartsThatDoNotTouchAreLeftWhereTheyAreAndTheGapIsSaid()
    {
        var made = Joining.Merge([Primitives.Box(10, 10, 10), At(Primitives.Box(10, 10, 10), 11.2f)]);
        Assert.Equal(2, made.Pieces);
        Assert.Equal(1.2f, made.Apart, 0.001f);
        Assert.Equal(21.2f, made.Mesh.ComputeBounds().Size.X, 0.001f);
    }

    /// <summary>The surface inside a hollow part is not a second piece, and is not moved out through its wall.</summary>
    [Fact]
    public void AHollowPartIsOnePieceAndKeepsItsHollow()
    {
        var hollow = LocalCsg.Apply(Primitives.Box(20, 20, 20), Primitives.Box(16, 16, 16), BooleanOp.Subtract);
        var made = Joining.Merge([hollow, At(Primitives.Box(10, 10, 10), 15.02f)]);
        Assert.Equal(1, made.Pieces);
        Assert.Equal(8000 - 4096 + 1000, made.Mesh.ComputeSignedVolume(), 1.0);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.00001f)]
    [InlineData(-0.00001f)]
    [InlineData(0.01f)]
    [InlineData(0.049f)]
    public void ACutterThatStopsAHairShortOfAFaceGoesThroughIt(float shy)
    {
        // As tall as the block and set a hair low, so it is short at the top and out at the bottom.
        var made = Joining.Cut(Primitives.Box(40, 40, 20), At(Primitives.Prism(5, 20, 96), 0, 0, -shy));
        Assert.True(made.CheckHealth().IsPrintable, made.CheckHealth().Describe());
        Assert.Equal(0, Euler(made));
    }

    [Fact]
    public void APocketWithAFloorThatPrintsKeepsItsFloorAndItsDepth()
    {
        // From 0.4 above the bottom, up to just under the top.
        var tool = At(Primitives.Box(10, 10, 19.57f), 0, 0, 0.185f);
        var made = Joining.Cut(Primitives.Box(40, 40, 20), tool);
        Assert.Equal(2, Euler(made));
        Assert.Equal(32000 - 100 * 19.6, made.ComputeSignedVolume(), 1.0);
    }

    [Fact]
    public void AModelWithATriangleMissingIsMendedAndMergedAtOnce()
    {
        var torn = Primitives.Sphere(10, 100, 50);
        torn.Indices.RemoveRange(300, 3);
        Assert.False(torn.CheckHealth().IsWatertight);

        var clock = Stopwatch.StartNew();
        var made = Joining.Merge([Joining.Mended(torn), At(Primitives.Sphere(10, 100, 50), 8)]);
        Assert.True(made.Mesh.CheckHealth().IsPrintable);
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:0.0} s");
    }

    // --- As the button has it ----------------------------------------------------------------------

    private static void WithModel(Action<MainViewModel> body)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(new MainViewModel()); }
            catch (Exception ex) { error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void Merge(MainViewModel model, params Mesh[] parts) => Do(model, m => m.BooleanCommand.Execute("Union"), parts);

    private static void Do(MainViewModel model, Action<MainViewModel> command, params Mesh[] parts)
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        for (int i = 0; i < parts.Length; i++) model.Scene.Objects.Add(new SceneObject($"Part {i + 1}", parts[i]));
        model.SelectAllCommand.Execute(null);
        command(model);
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        var clock = Stopwatch.StartNew();
        timer.Tick += (_, _) => { if (!model.IsBusy || clock.Elapsed.TotalSeconds > 20) { timer.Stop(); frame.Continue = false; } };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public void MergingPartsThatDoNotTouchSaysSoAndHowFarApartTheyAre() => WithModel(model =>
    {
        Merge(model, Primitives.Box(10, 10, 10), At(Primitives.Box(10, 10, 10), 11.5f));
        Assert.Single(model.Scene.Objects);
        Assert.Contains("do not touch", model.Status);
        Assert.Contains("1.5 mm", model.Status);
    });

    /// <summary>Every third triangle gone: no small hole to fill, and nothing to say what is inside.</summary>
    private static Mesh Ragged()
    {
        var ball = Primitives.Sphere(10, 32, 16);
        var ragged = new Mesh(ball.Positions, Enumerable.Range(0, ball.TriangleCount).Where(t => t % 3 != 0).SelectMany(t => ball.Indices.Skip(3 * t).Take(3)));
        Assert.False(Joining.Mended(ragged).CheckHealth().IsWatertight);
        return ragged;
    }

    /// <summary>What is asked, answered yes, and whether Fuse's panel then came up. It is closed again without fusing.</summary>
    private static (string Asked, bool Opened) Watching(Action body)
    {
        string asked = "";
        bool opened = false;
        Prompt.Elsewhere = (text, _) => { asked += text; return MessageBoxResult.Yes; };
        ToolPanel.Host = panel =>
        {
            if (panel is not FuseDialog dialog) return;
            opened = true;
            dialog.Dispatcher.BeginInvoke(() => dialog.Close());
        };
        try { body(); }
        finally { Prompt.Elsewhere = null; ToolPanel.Host = null; }
        return (asked, opened);
    }

    [Fact]
    public void APartThatCannotBeClosedIsOfferedToFuseAndClosingThatChangesNothing() => WithModel(model =>
    {
        var (asked, opened) = Watching(() => Merge(model, Ragged(), Primitives.Box(12, 12, 12)));
        Assert.Contains("Fuse", asked);
        Assert.True(opened);
        Assert.Equal(2, model.Scene.Objects.Count);
        Assert.Contains("nothing was changed", model.Status);
    });

    /// <summary>It said it would, and went home before it got to it.</summary>
    [Fact]
    public void RepairOffersFuseForWhatItCannotMend() => WithModel(model =>
    {
        var (asked, opened) = Watching(() => Do(model, m => m.RepairCommand.Execute(null), Ragged()));
        if (model.Scene.Objects.Single().Mesh.CheckHealth().IsWatertight) return; // Windows' own engine managed it
        Assert.Contains("Fuse", asked);
        Assert.True(opened);
    });
}
