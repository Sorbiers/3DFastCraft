using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Edit hole from the click to the undo.</summary>
public class EditHoleFlowTests
{
    /// <summary>A bar 60 x 20 x 6 on the plate, its middle at 5, 0, with an 8 mm hole through that.</summary>
    private static void Stage(Action<MainViewModel, SceneObject> body)
    {
        ExceptionDispatchInfo? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var model = new MainViewModel();
                var bar = new SceneObject("Bar", ManifoldCsg.Subtract(Primitives.Box(60, 20, 6), Primitives.Prism(4, 10, 48))!)
                {
                    Position = new Vector3(5, 0, 3),
                    Filament = 3
                };
                model.Scene.Objects.Add(bar);
                model.Scene.SelectOnly(bar);
                model.RefreshSelection();

                model.BeginEditHoleCommand.Execute(null);
                body(model, bar);
            }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void Settle(MainViewModel model)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        while (model.IsBusy && DateTime.UtcNow < until);
    }

    private static bool Hole(SceneObject o, float x) =>
        ManifoldCsg.Intersect(o.ToWorldMesh(), new Mesh(Primitives.Box(1, 1, 1).Positions.Select(p => p + new Vector3(x, 0, 3)), Primitives.Box(1, 1, 1).Indices))
            is not { TriangleCount: > 0 };

    private static void Click(MainViewModel model, SceneObject bar) =>
        Assert.True(model.PickEditHole(bar, new Vector3(9, 0, 3), -Vector3.UnitX), model.Status);

    /// <summary>With two parts and neither selected, the hole clicked says which. A click that misses one selects nothing.</summary>
    [Fact]
    public void WithNothingSelectedTheHoleClickedSaysWhichPart() => Stage((model, bar) =>
    {
        model.CancelEditHoleCommand.Execute(null);
        model.Scene.Objects.Add(new SceneObject("Other", Primitives.Box(10, 10, 10)) { Position = new Vector3(0, 60, 5) });
        model.Scene.SelectOnly(null);
        model.RefreshSelection();
        model.BeginEditHoleCommand.Execute(null);

        Assert.False(model.PickEditHole(bar, new Vector3(-20, 0, 6), Vector3.UnitZ));
        Assert.Empty(model.Scene.Selection);

        model.HoverEditHole(bar, new Vector3(9, 0, 3), -Vector3.UnitX);
        Click(model, bar);
        Assert.Same(bar, Assert.Single(model.Scene.Selection));
        Assert.True(model.HasEditHole);

        model.EditHoleAcross = 6;
        model.ApplyEditHoleCommand.Execute(null);
        Settle(model);
        Assert.True(Hole(model.Scene.Objects.Single(o => o.Name == "Bar"), 11), model.Status);
    });

    [Fact]
    public void AHoleIsMovedAndResizedWhereItWasTypedAndOneUndoPutsItBack() => Stage((model, bar) =>
    {
        Click(model, bar);
        Assert.Equal("Move X", model.EditHoleAcrossLabel);
        Assert.Equal("Move Y", model.EditHoleUpLabel);
        Assert.False(model.ApplyEditHoleCommand.CanExecute(null)); // nothing to change yet

        model.EditHoleAcross = 15;
        model.EditHoleDiameter = 5;
        Assert.NotNull(model.EditHolePreview());
        model.ApplyEditHoleCommand.Execute(null);
        Settle(model);

        Assert.False(model.IsEditHoleMode, model.Status);
        var changed = Assert.Single(model.Scene.Objects);
        Assert.True(Hole(changed, 20));
        Assert.False(Hole(changed, 5));
        Assert.Equal(3, changed.Filament);
        Assert.Equal(new Vector3(5, 0, 3), changed.WorldBounds.Center); // the part itself has not moved

        model.UndoCommand.Execute(null);
        Assert.True(Hole(Assert.Single(model.Scene.Objects), 5));
    });

    [Fact]
    public void AHoleIsRemoved() => Stage((model, bar) =>
    {
        Click(model, bar);
        model.RemoveEditHoleCommand.Execute(null);
        Settle(model);

        Assert.False(Hole(Assert.Single(model.Scene.Objects), 5));
    });

    [Fact]
    public void AMoveOffTheFaceChangesNothingAndLeavesTheHoleInHand() => Stage((model, bar) =>
    {
        Click(model, bar);
        model.EditHoleUp = 50;
        model.ApplyEditHoleCommand.Execute(null);
        Settle(model);

        Assert.True(model.IsEditHoleMode);
        Assert.True(model.HasEditHole);
        Assert.Contains("off the face", model.Status);
        Assert.Same(bar, Assert.Single(model.Scene.Objects));
    });

    [Fact]
    public void AClickThatMissesSaysWhatToClickAndEscapePutsTheToolDown() => Stage((model, bar) =>
    {
        Assert.False(model.PickEditHole(bar, new Vector3(20, 0, 6), Vector3.UnitZ));
        Assert.Contains("wall inside a hole", model.EditHoleSummary);

        Assert.True(model.CancelActiveTool());
        Assert.False(model.IsEditHoleMode);
        Assert.False(model.IsToolRunning);
    });
}
