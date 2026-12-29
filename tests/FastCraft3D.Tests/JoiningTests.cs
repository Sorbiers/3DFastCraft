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

    // --- A cutter that misses ------------------------------------------------------------------------

    private static void Subtract(MainViewModel model, params Mesh[] parts) => Do(model, m => m.ApplySubtractCommand.Execute(null), parts);

    /// <summary>It was used up, the part marked as changed, and all of it called watertight.</summary>
    [Theory]
    [InlineData(26f, "The gap is 1 mm")]
    [InlineData(27f, "The gap is 2 mm")]
    [InlineData(35f, "The gap is 10 mm")]
    [InlineData(25f, "do not overlap")]
    public void ACutterThatMissesStaysAndTheGapIsSaid(float x, string said) => WithModel(model =>
    {
        Subtract(model, Primitives.Box(40, 30, 20), At(Primitives.Box(10, 10, 10), x));
        Assert.Contains("Nothing was cut", model.Status);
        Assert.Contains(said, model.Status);
        Assert.Equal(["Part 1", "Part 2"], model.Scene.Objects.Select(o => o.Name));
        Assert.False(model.Undo.CanUndo);
    });

    /// <summary>In the hole of a ring their boxes overlap, and there is still nothing to cut.</summary>
    [Fact]
    public void ACutterInAHoleItDoesNotFillMissesToo() => WithModel(model =>
    {
        var ring = LocalCsg.Apply(Primitives.Box(40, 40, 10), Primitives.Prism(10, 20, 96), BooleanOp.Subtract);
        Subtract(model, ring, Primitives.Prism(7, 20, 96));
        Assert.Contains("The gap is 3", model.Status);
        Assert.Equal(2, model.Scene.Objects.Count);
    });

    [Fact]
    public void OfSeveralPartsThoseTheCutterMissesAreLeftAsTheyAreAndNamed() => WithModel(model =>
    {
        Subtract(model, Primitives.Box(20, 20, 20), At(Primitives.Box(20, 20, 20), 60), Primitives.Prism(4, 30, 48));
        var far = model.Scene.Objects.Single(o => o.Name == "Part 2");
        Assert.Contains("does not reach Part 2", model.Status);
        Assert.Equal(12, far.Mesh.TriangleCount);
        Assert.True(model.Scene.Objects.Single(o => o.Name == "Part 1").Mesh.TriangleCount > 12);
        Assert.Equal(2, model.Scene.Objects.Count);
        model.UndoCommand.Execute(null);
        Assert.Equal(["Part 1", "Part 2", "Part 3"], model.Scene.Objects.Select(o => o.Name));
        Assert.Contains(far, model.Scene.Objects);
    });

    /// <summary>Told from a miss by what the two share, not by a volume that hardly changes.</summary>
    [Fact]
    public void ASmallHoleInALargePartIsNoMiss()
    {
        var block = Primitives.Box(400, 400, 100);
        var pin = At(Primitives.Prism(0.3f, 1, 24), 30, 40, 50);
        Assert.NotNull(Joining.CutIfReached(block, pin));
        Assert.Null(Joining.CutIfReached(block, At(pin, 0, 0, 0.6f)));
    }

    /// <summary>With no inside to measure there is still a surface: off it nothing is cut, and through it something is.</summary>
    [Fact]
    public void AnOpenPartIsMissedOnlyWhereTheCutterDoesNotMeetIt()
    {
        var ragged = Ragged();
        Assert.Null(Joining.CutIfReached(ragged, At(Primitives.Box(2, 2, 2), 14)));
        Assert.NotNull(Joining.CutIfReached(ragged, At(Primitives.Box(6, 6, 6), 9)));
    }

    /// <summary>Every third triangle gone: no small hole to fill, and nothing to say what is inside.</summary>
    private static Mesh Ragged()
    {
        var ball = Primitives.Sphere(10, 32, 16);
        var ragged = new Mesh(ball.Positions, Enumerable.Range(0, ball.TriangleCount).Where(t => t % 3 != 0).SelectMany(t => ball.Indices.Skip(3 * t).Take(3)));
        Assert.False(Joining.Mended(ragged).CheckHealth().IsWatertight);
        return ragged;
    }

    /// <summary>What is asked, answered yes, and whether Rebuild's panel then came up, from scratch. It is closed again.</summary>
    private static (string Asked, bool Opened) Watching(Action body)
    {
        string asked = "";
        bool opened = false;
        Prompt.Elsewhere = (text, _) => { asked += text; return MessageBoxResult.Yes; };
        ToolPanel.Host = panel =>
        {
            if (panel is not RebuildDialog dialog) return;
            opened = ((System.Windows.Controls.RadioButton)dialog.FindName("ScratchChoice")).IsChecked == true;
            dialog.Dispatcher.BeginInvoke(() => dialog.Close());
        };
        try { body(); }
        finally { Prompt.Elsewhere = null; ToolPanel.Host = null; }
        return (asked, opened);
    }

    [Fact]
    public void APartThatCannotBeClosedIsOfferedToRebuildAndClosingThatChangesNothing() => WithModel(model =>
    {
        var (asked, opened) = Watching(() => Merge(model, Ragged(), Primitives.Box(12, 12, 12)));
        Assert.Contains("Open Rebuild for", asked);
        Assert.True(opened);
        Assert.Equal(2, model.Scene.Objects.Count);
        Assert.Contains("nothing was changed", model.Status);
    });

    /// <summary>It said it would, and went home before it got to it.</summary>
    [Fact]
    public void RepairOffersRebuildForWhatItCannotMend() => WithModel(model =>
    {
        var (asked, opened) = Watching(() => Do(model, m => m.RepairCommand.Execute(null), Ragged()));
        if (model.Scene.Objects.Single().Mesh.CheckHealth().IsWatertight) return; // Windows' own engine managed it
        Assert.Contains("Open Rebuild for", asked);
        Assert.True(opened);
    });

    // --- The panels of Rebuild and Melt -------------------------------------------------------------

    /// <summary>Opens a tool, does something to its panel, and presses its button.</summary>
    private static void Panel<T>(MainViewModel model, Action<MainViewModel> open, Action<T> set, params Mesh[] parts) where T : ToolPanel
    {
        ToolPanel.Host = panel =>
        {
            if (panel is not T one) return;
            one.Dispatcher.BeginInvoke(() =>
            {
                set(one);
                var accept = Named<System.Windows.Controls.Button>(one, "AcceptButton");
                if (accept.IsEnabled) accept.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                else one.Close();
            });
        };
        try { Do(model, open, parts); }
        finally { ToolPanel.Host = null; }
    }

    private static T Named<T>(ToolPanel panel, string name) => (T)panel.FindName(name);

    [Theory]
    [InlineData(20f, "20")]
    [InlineData(1.9f, "80")]
    [InlineData(1900f, "80")]
    public void MakePrintableStartsFromTheHeightItHasUnlessThatIsNoHeightAtAll(float tall, string offered) => WithModel(model =>
    {
        string first = "";
        Panel<RebuildDialog>(model, m => m.PrintableCommand.Execute(null), d =>
        {
            Assert.True(Named<System.Windows.Controls.RadioButton>(d, "PrintableChoice").IsChecked);
            first = Named<System.Windows.Controls.TextBox>(d, "HeightBox").Text;
            Named<System.Windows.Controls.TextBox>(d, "BaseBox").Text = "0";
            Named<System.Windows.Controls.TextBox>(d, "ResolutionBox").Text = "48";
        }, Primitives.Box(tall, tall, tall));
        Assert.Equal(offered, first);

        var made = model.Scene.Objects.Single();
        Assert.Equal(float.Parse(offered), made.WorldBounds.Size.Z, 0.6f);
        Assert.Equal(0, made.WorldBounds.Min.Z, 1e-3f);
        Assert.True(made.Mesh.CheckHealth().IsWatertight);
    });

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void FromScratchMakesOneOfThemOrEachByItself(bool asOne, int left) => WithModel(model =>
    {
        Panel<RebuildDialog>(model, m => m.RebuildCommand.Execute(null), d =>
        {
            Named<System.Windows.Controls.RadioButton>(d, "ScratchChoice").IsChecked = true;
            var box = Named<System.Windows.Controls.CheckBox>(d, "AsOneBox");
            Assert.Equal(Visibility.Visible, box.Visibility);
            box.IsChecked = asOne;
            Named<System.Windows.Controls.TextBox>(d, "ResolutionBox").Text = "48";
        }, Ragged(), At(Primitives.Box(12, 12, 12), 8));
        Assert.Equal(left, model.Scene.Objects.Count);
        Assert.All(model.Scene.Objects, o => Assert.True(o.Mesh.CheckHealth().IsWatertight));
        model.UndoCommand.Execute(null);
        Assert.Equal(["Part 1", "Part 2"], model.Scene.Objects.Select(o => o.Name));
    });

    [Fact]
    public void MeltMakesOneOfTwoAndSaysHowFarApartTheyAreWhenItCannot() => WithModel(model =>
    {
        void Over(string width) => Panel<MeltDialog>(model, m => m.MeltCommand.Execute(null), d => Named<System.Windows.Controls.TextBox>(d, "AmountBox").Text = width);
        Do(model, _ => { }, Primitives.Box(20, 20, 20), At(Primitives.Sphere(8, 48, 24), 20));

        Over("3");
        Assert.Contains("are 2 mm apart", model.Status);
        Assert.Contains("more than 4", model.Status);
        Assert.Equal(2, model.Scene.Objects.Count);

        Over("6");
        Assert.StartsWith("Melted 2 objects into one over 6 mm", model.Status);
        Assert.Single(model.Scene.Objects);
        model.UndoCommand.Execute(null);
        Assert.Equal(2, model.Scene.Objects.Count);
    });

    /// <summary>Shown as it is set, and everything as it was once it is closed - the mesh itself and not a copy of it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void MeltIsShownAsItIsSetAndCancelPutsEverythingBack(int parts) => WithModel(model =>
    {
        Mesh[] given = [Primitives.Box(20, 20, 20), At(Primitives.Sphere(8, 48, 24), 12)];
        Mesh? shown = null;
        Vector3 place = new(9, 9, 9);
        string said = "";
        ToolPanel.Host = panel =>
        {
            if (panel is not MeltDialog dialog) return;
            var first = model.Scene.Objects[0];
            var clock = Stopwatch.StartNew();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) =>
            {
                if (ReferenceEquals(first.Mesh, given[0]) && clock.Elapsed.TotalSeconds < 15) return;
                timer.Stop();
                shown = first.Mesh;
                place = first.Scale == Vector3.One ? first.Position : new(9, 9, 9);
                said = Named<System.Windows.Controls.TextBlock>(dialog, "SummaryText").Text;
                dialog.Close();
            };
            timer.Start();
        };
        try { Do(model, m => { m.Scene.Objects[0].Scale = new(2, 1, 0.5f); m.MeltCommand.Execute(null); }, given[..parts]); }
        finally { ToolPanel.Host = null; }

        Assert.NotSame(given[0], shown);
        Assert.True(shown!.CheckHealth().IsPrintable);
        Assert.StartsWith("Size ", said);
        Assert.Same(given[0], model.Scene.Objects[0].Mesh);
        Assert.Equal((Vector3.Zero, new Vector3(2, 1, 0.5f)), (place, model.Scene.Objects[0].Scale));
        Assert.Null(model.PreviewOnly);
        Assert.Equal(parts, model.Scene.Objects.Count);
        Assert.False(model.UndoCommand.CanExecute(null));
    });
}
