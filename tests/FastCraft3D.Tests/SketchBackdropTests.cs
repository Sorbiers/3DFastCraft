using System.Numerics;
using System.Runtime.ExceptionServices;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Drawings;
using FastCraft3D.Model;
using FastCraft3D.Render;
using FastCraft3D.ViewModels;
using HelixToolkit.Wpf.SharpDX;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The parts on the plate as lines under a sketch, to draw by.</summary>
public class SketchBackdropTests
{
    private static void Sta(Action body)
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

    [Fact]
    public void ItIsThePartsWhereTheyStandAndOnlyWhileSketching() => Sta(() =>
    {
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        Assert.False(model.HasPartsToSketchOver);
        model.Scene.Objects.Add(new SceneObject("Box", Primitives.Box(40, 20, 10)) { Position = new Vector3(10, 5, 30) });
        model.Scene.Objects.Add(new SceneObject("Hidden", Primitives.Box(40, 20, 10)) { Position = new Vector3(100, 5, 5), IsHidden = true });

        model.SketchOverParts = true;
        Assert.Null(model.SketchBackdrop); // not sketching
        model.BeginSketchCommand.Execute(null);
        model.DrawnFromAbove.Wait(TimeSpan.FromSeconds(20));

        var ends = model.SketchBackdrop!.SelectMany(l => new[] { l.A, l.B }).ToList();
        Assert.Equal((-10f, 30f), (MathF.Round(ends.Min(p => p.X), 1), MathF.Round(ends.Max(p => p.X), 1)));
        Assert.Equal((-5f, 15f), (MathF.Round(ends.Min(p => p.Y), 1), MathF.Round(ends.Max(p => p.Y), 1)));

        model.SketchOverParts = false;
        Assert.Null(model.SketchBackdrop);
        model.SketchOverParts = true;
        model.DrawnFromAbove.Wait(TimeSpan.FromSeconds(20));
        Assert.NotNull(model.SketchBackdrop);
        model.DoneSketchCommand.Execute(null);
        Assert.Null(model.SketchBackdrop);
        Assert.True(model.SketchOverParts); // for the next one
    });

    /// <summary>A closed box, 40 x 20 with walls of 4 mm: from above its lid, and cut at half its height its walls.</summary>
    [Fact]
    public void WithProfileOpenItIsThePartsAsCutAndFollowsThePlane() => Sta(() =>
    {
        var model = new MainViewModel { LeavesTheComputerAlone = true };
        var hollow = Geometry.Csg.LocalCsg.Apply(Primitives.Box(40, 20, 20), Primitives.Box(32, 12, 12), Geometry.Csg.BooleanOp.Subtract);
        model.Scene.Objects.Add(new SceneObject("Box", hollow) { Position = new Vector3(0, 0, 10) });
        model.IsProfileOpen = true;
        model.SplitAxis = Axis.Z;
        model.SplitOffset = 10;
        model.SketchOverParts = true;
        model.BeginSketchCommand.Execute(null);

        List<Vector2> Ends()
        {
            Assert.True(model.DrawnFromAbove.Wait(TimeSpan.FromSeconds(20)));
            return model.SketchBackdrop!.SelectMany(l => new[] { l.A, l.B }).ToList();
        }
        bool Inside(List<Vector2> ends) => ends.Any(p => MathF.Abs(p.X) < 17 && MathF.Abs(p.Y) < 7);

        var ends = Ends();
        Assert.True(Inside(ends), "the walls inside are not there");
        Assert.Equal(20f, ends.Max(p => p.X), 1);

        // Over the hollow, the lid is whole again.
        model.SplitOffset = 19;
        Assert.False(Inside(Ends()));

        // Cut across, half of it is left.
        model.SplitAxis = Axis.X;
        model.SplitOffset = 0;
        Assert.InRange(Ends().Max(p => p.X), -0.1f, 0.1f);
        model.ProfileKeepsFront = true;
        Assert.InRange(Ends().Min(p => p.X), -0.1f, 0.1f);

        // Closed, the part is whole.
        model.IsProfileOpen = false;
        ends = Ends();
        Assert.False(Inside(ends));
        Assert.Equal((-20f, 20f), (MathF.Round(ends.Min(p => p.X), 1), MathF.Round(ends.Max(p => p.X), 1)));
    });

    [Fact]
    public void ItLiesUnderTheSketchAndGoesWithoutATrace() => Sta(() =>
    {
        var root = new GroupModel3D();
        using var renderer = new SceneRenderer(root, new Scene());
        int before = root.Children.Count;

        renderer.ShowSketchBackdrop([new Line2(new(0, 0), new(10, 0))]);
        renderer.ShowSketchBackdrop([new Line2(new(0, 0), new(20, 0))]);
        var lines = Assert.Single(root.Children.Skip(before).OfType<LineGeometryModel3D>());
        Assert.False(lines.IsHitTestVisible);
        Assert.All(((HelixToolkit.SharpDX.Core.LineGeometry3D)lines.Geometry).Positions, p => Assert.InRange(p.Z, 0.001f, 0.059f));

        renderer.ShowSketchBackdrop(null);
        Assert.Equal(before, root.Children.Count);
    });
}
