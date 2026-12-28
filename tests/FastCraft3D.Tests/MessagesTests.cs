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
            try { body(new MainViewModel()); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [Fact]
    public void WhatWasDoneIsConfirmedInTheWordsOfTheStatusBar() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        Settle();
        Assert.Equal("Inserted Cube", model.Confirmation);
        Assert.Equal(model.Status, model.Confirmation);
        Assert.False(model.HasGuide);

        // Undo has nothing to say for itself there, and goes by the name of the step.
        model.UndoCommand.Execute(null);
        Settle();
        Assert.Equal("Undo Insert Cube", model.Confirmation);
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
            Assert.False(model.HasConfirmation);
        }
        model.Undo.Execute(TransformCommand.CreateIfChanged("Move", [cube], before)!);
        Settle();
        Assert.Equal("Moved 5, 0 mm", model.Confirmation);

        model.UndoCommand.Execute(null);
        Settle();
        Assert.Equal("Undo Move", model.Confirmation);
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
        Assert.Equal(confirmed, model.HasConfirmation);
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
        Assert.StartsWith("Pulled the face", model.Confirmation);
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
    public void EitherCanBeTurnedOffAndStaysOff() => WithModel(model =>
    {
        Assert.True(model.ShowConfirmations && model.ShowGuides);
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(20, 20, 20)));
        model.ShowConfirmations = model.ShowGuides = false;
        model.InsertCommand.Execute("Cube");
        model.BeginSurfaceInfoCommand.Execute(null);
        Settle();
        Assert.False(model.HasConfirmation || model.HasGuide);

        // Nor does the one turn up in the place of the other.
        model.ShowGuides = true;
        model.PickSurfaceInfo(model.Scene.Objects[0], new(1, 2, 10), Vector3.UnitZ);
        string guide = model.Guide;
        model.PullSurfaceCommand.Execute(null);
        Settle();
        Assert.Equal((false, guide), (model.HasConfirmation, model.Guide));
        model.ShowGuides = false;

        // Turned on with a tool out, what it asks for is there at once.
        model.ShowGuides = true;
        Assert.True(model.HasGuide);

        var next = new MainViewModel();
        next.ApplySettings(model.Remembered);
        Assert.False(next.ShowConfirmations);
        Assert.True(next.ShowGuides);
        next.ApplySettings(System.Text.Json.JsonSerializer.Deserialize<RememberedSettings>("{}"));
        Assert.True(next.ShowConfirmations && next.ShowGuides);
    });
}
