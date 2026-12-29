using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The status bar's messages said again over the view: what was done in green, what a tool asks for in blue.</summary>
public class MessagesTests
{
    private static void WithModel(Action<MainViewModel> body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(new MainViewModel { ShowConfirmations = true, ShowGuides = true }); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    /// <summary>The latest thing said to be done.</summary>
    private static string Confirmed(MainViewModel model) => model.Sayings.LastOrDefault(s => s.Kind == SayingKind.Done)?.Text ?? "";

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [Fact]
    public void WhatWasDoneIsConfirmedInTheWordsOfTheStatusBar() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        Settle();
        Assert.Equal("Inserted Cube", Confirmed(model));
        Assert.Equal(model.Status, Confirmed(model));
        Assert.False(model.HasGuide);

        // Undo has nothing to say for itself there, and goes by the name of the step.
        model.UndoCommand.Execute(null);
        Settle();
        Assert.Equal("Undo Insert Cube", Confirmed(model));
    });

    [Fact]
    public void ADragIsConfirmedOnceItIsLetGoAndNotAtEveryMove() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        var cube = model.Scene.Objects.Single();
        var before = new[] { TransformState.Capture(cube) };
        Settle();
        model.ShowConfirmations = false;
        model.ShowConfirmations = true;

        for (int x = 1; x <= 5; x++)
        {
            cube.Position += Vector3.UnitX;
            model.LiveStatus = $"Moved {x}, 0 mm";
            Settle();
            Assert.Empty(Confirmed(model));
        }
        model.Undo.Execute(TransformCommand.CreateIfChanged("Move", [cube], before)!);
        Settle();
        Assert.Equal("Moved 5, 0 mm", Confirmed(model));

        model.UndoCommand.Execute(null);
        Settle();
        Assert.Equal("Undo Move", Confirmed(model));
    });

    [Theory]
    [InlineData("Saved box.3mf", true)]
    [InlineData("Exported 2 object(s) to box.stl", true)]
    [InlineData("2 object(s) selected", false)]
    [InlineData("Boolean failed: no reason", false)]
    [InlineData("Saved box.3mf, but box.3dfp could not be written: full", false)]
    public void AFileWrittenIsConfirmedTooAndTroubleNeverIs(string said, bool confirmed) => WithModel(model =>
    {
        model.Status = said;
        Settle();
        Assert.Equal(confirmed, Confirmed(model).Length > 0);
        Assert.False(model.HasGuide);
    });

    [Fact]
    public void AToolsGuideIsUpWhileTheToolIsOutAndWhatItDoesIsConfirmedBesideIt() => WithModel(model =>
    {
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(20, 20, 20)));
        model.BeginSurfaceInfoCommand.Execute(null);
        Assert.Equal(model.Status, model.Guide);
        Assert.StartsWith("Point at a face", model.Guide);

        model.PickSurfaceInfo(model.Scene.Objects[0], new(1, 2, 10), Vector3.UnitZ);
        string guide = model.Guide;
        model.PullSurfaceCommand.Execute(null);
        Settle();
        Assert.StartsWith("Pulled the face", Confirmed(model));
        Assert.Equal(guide, model.Guide);

        model.CancelSurfaceInfoCommand.Execute(null);
        Assert.False(model.HasGuide);
    });

    [Fact]
    public void WhatADragReadsDoesNotTakeThePlaceOfTheGuide() => WithModel(model =>
    {
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(20, 20, 20)));
        model.BeginSurfaceInfoCommand.Execute(null);
        string guide = model.Guide;
        model.LiveStatus = "Split plane at 3 mm";
        Assert.Equal(guide, model.Guide);
    });

    [Fact]
    public void BothAreOffUntilTurnedOnAndEachByItself() => WithModel(model =>
    {
        var fresh = new MainViewModel();
        Assert.False(fresh.ShowConfirmations || fresh.ShowGuides);
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(20, 20, 20)));
        model.ShowConfirmations = model.ShowGuides = false;
        model.InsertCommand.Execute("Cube");
        model.BeginSurfaceInfoCommand.Execute(null);
        Settle();
        Assert.False(Confirmed(model).Length > 0 || model.HasGuide);

        // Nor does the one turn up in the place of the other.
        model.ShowGuides = true;
        model.PickSurfaceInfo(model.Scene.Objects[0], new(1, 2, 10), Vector3.UnitZ);
        string guide = model.Guide;
        model.PullSurfaceCommand.Execute(null);
        Settle();
        Assert.Equal((false, guide), (Confirmed(model).Length > 0, model.Guide));
        model.ShowGuides = false;

        // Turned on with a tool out, what it asks for is there at once.
        model.ShowGuides = true;
        Assert.True(model.HasGuide);

        var next = new MainViewModel();
        next.ApplySettings(model.Remembered);
        Assert.False(next.ShowConfirmations);
        Assert.True(next.ShowGuides);
        next.ApplySettings(System.Text.Json.JsonSerializer.Deserialize<RememberedSettings>("{}"));
        Assert.False(next.ShowConfirmations || next.ShowGuides);
    });

    [Theory]
    [InlineData("Inserted Cube", null)]
    [InlineData("Nothing needs repairing - everything on the plate is watertight", null)]
    [InlineData("Unlocked 2 objects, locked 1 object", null)]
    [InlineData("Click a face to put the plane on it", null)]
    [InlineData("Left the face as it was - the face is not quite flat", SayingKind.Warning)]
    [InlineData("Not merged - nothing was changed", SayingKind.Warning)]
    [InlineData("Rebuild could not close the result - nothing was changed. Try more detail.", SayingKind.Warning)]
    [InlineData("Melting aborted - nothing was changed", SayingKind.Warning)]
    [InlineData("Box is locked - unlock it to split it", SayingKind.Warning)]
    [InlineData("Melted, but it came apart into 3 pieces - undo and try less", SayingKind.Warning)]
    [InlineData("Boolean failed: out of memory", SayingKind.Error)]
    [InlineData("Saved box.3mf, but box.3dfp could not be written: full", SayingKind.Error)]
    [InlineData("Could not read drawing.svg: no such file", SayingKind.Error)]
    public void WhatWasNotDoneIsToldFromWhatWentWrong(string said, SayingKind? kind) => Assert.Equal(kind, MainViewModel.KindOf(said));

    [Fact]
    public void TheyStandUnderEachOtherAreClosedOneByOneAndGoWhenAToolIsTakenUp() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        Settle();
        model.Status = "Not merged - nothing was changed";
        model.Status = "Export failed: full";
        Assert.Equal([SayingKind.Done, SayingKind.Warning, SayingKind.Error], model.Sayings.Select(s => s.Kind));
        Assert.Equal("Export failed: full", model.Notice);

        // The same again does not stand there twice.
        model.Status = "Not merged - nothing was changed";
        Assert.Equal(["Inserted Cube", "Export failed: full", "Not merged - nothing was changed"], model.Sayings.Select(s => s.Text));

        model.Sayings[1].CloseCommand.Execute(null);
        Assert.Equal(2, model.Sayings.Count);

        for (int i = 0; i < 9; i++) model.Status = $"Export failed: {i}";
        Assert.Equal(5, model.Sayings.Count);
        Assert.Equal("Export failed: 8", model.Sayings[^1].Text);

        model.BeginMeasureCommand.Execute(null);
        Assert.Empty(model.Sayings);
        Assert.False(model.HasNotice);

        // What the tool itself has to say stays while it is out, and after it.
        model.Status = "Measure failed: no reason";
        model.CancelMeasureCommand.Execute(null);
        Assert.Single(model.Sayings);
    });

    /// <summary>Turned off, what was done is not said; what was not done is all the same.</summary>
    [Fact]
    public void WhatCouldNotBeDoneIsSaidWhateverTheSetting() => WithModel(model =>
    {
        model.ShowConfirmations = false;
        model.InsertCommand.Execute("Cube");
        Settle();
        model.Status = "Not merged - nothing was changed";
        Assert.Equal(SayingKind.Warning, Assert.Single(model.Sayings).Kind);
    });
}
