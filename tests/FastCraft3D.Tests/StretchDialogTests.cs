using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Stretch's panel, and what it leaves on the plate.</summary>
public class StretchDialogTests
{
    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static T Named<T>(ToolPanel panel, string name) => (T)panel.FindName(name);

    private static void Press(ToolPanel panel, string name) => Named<Button>(panel, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void TheLengthAndTheAmountFollowEachOtherAndTheWaysAreTheParts() => OnSta(() =>
    {
        var bar = MeshTransform.Transformed(Primitives.Box(20, 60, 10), Matrix4x4.CreateTranslation(100, 0, 5));
        IReadOnlyList<Mesh>? shown = null;
        (Axis Axis, float At) plane = default;
        var panel = new StretchDialog("a bar", [bar], m => shown = m, (axis, at) => plane = (axis, at));

        // The way it is longest, the plane in the middle.
        Assert.Equal(Axis.Y, plane.Axis);
        Assert.Equal(0, plane.At, 0.01);

        Named<TextBox>(panel, "LengthBox").Text = "85";
        Assert.Equal("25", Named<TextBox>(panel, "ByBox").Text);
        Named<RadioButton>(panel, "AxisX").IsChecked = true;
        Assert.Equal("45", Named<TextBox>(panel, "LengthBox").Text);
        Assert.Equal(100, plane.At, 0.01);

        // Slid in the view, in plate coordinates; the box says it from the part's own end.
        panel.MovePlane(94);
        Assert.Equal("4", Named<TextBox>(panel, "AtBox").Text);

        Press(panel, "AcceptButton");
        Assert.Equal(45, Assert.Single(panel.Result!).ComputeBounds().Size.X, 0.01);
        Assert.Null(shown);   // the plate is as it was until the step is made
    });

    [Fact]
    public void ShorterThanItCanBeIsSaidAndCannotBeAccepted() => OnSta(() =>
    {
        var panel = new StretchDialog("a bar", [Primitives.Box(20, 60, 10)], _ => { }, (_, _) => { });
        Named<TextBox>(panel, "ByBox").Text = "-70";
        Press(panel, "AcceptButton");
        Assert.Null(panel.Result);
        Assert.False(Named<Button>(panel, "AcceptButton").IsEnabled);
        Assert.Contains("straight for 60 mm", Named<TextBlock>(panel, "ProblemText").Text);
        panel.Close();
    });

    [Fact]
    public void ACaseAndItsLidGoTogetherInOneStepKeepTheirTurnAndCanBeUndone() => OnSta(() =>
    {
        var model = new MainViewModel();
        var box = new SceneObject("Case", Primitives.Box(80, 40, 20)) { Position = new Vector3(0, 0, 10), Colour = new Vector3(1, 0, 0) };
        // Turned a quarter and twice as large: its own Y is the plate's X.
        var lid = new SceneObject("Lid", Primitives.Box(20, 40, 1)) { Position = new Vector3(0, 0, 21), Rotation = new Vector3(0, 0, 90), Scale = new Vector3(2, 2, 2) };
        model.Scene.Objects.Add(box);
        model.Scene.Objects.Add(lid);
        box.IsSelected = lid.IsSelected = true;

        ToolPanel.Host = panel =>
        {
            if (panel is not StretchDialog stretch) return;
            stretch.Dispatcher.BeginInvoke(() =>
            {
                Assert.NotNull(model.StretchPlane);
                Named<TextBox>(stretch, "ByBox").Text = "30";
                Press(stretch, "AcceptButton");
            });
        };
        try { model.StretchCommand.Execute(null); }
        finally { ToolPanel.Host = null; }

        Assert.Null(model.StretchPlane);
        var (made, over) = (model.Scene.Objects.Single(o => o.Name == "Case"), model.Scene.Objects.Single(o => o.Name == "Lid"));
        Assert.Equal(110, made.WorldBounds.Size.X, 0.01);
        Assert.Equal(110, over.WorldBounds.Size.X, 0.01);
        Assert.Equal(made.WorldBounds.Center.X, over.WorldBounds.Center.X, 0.01);
        Assert.Equal(90, over.Rotation.Z, 0.01);
        Assert.Equal(new Vector3(1, 0, 0), made.Colour);
        Assert.Contains("Stretched 2", model.Status);

        model.UndoCommand.Execute(null);
        Assert.All(model.Scene.Objects, o => Assert.Equal(80, o.WorldBounds.Size.X, 0.01));
    });
}
