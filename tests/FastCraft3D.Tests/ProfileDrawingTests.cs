using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Render;
using HelixToolkit.Wpf.SharpDX;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What stands in the view while Profile cuts the parts open: the models the renderer keeps there, with no screen to draw them on.</summary>
public class ProfileDrawingTests
{
    private static void WithRenderer(Action<GroupModel3D, Scene, SceneRenderer> test)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var root = new GroupModel3D();
                var scene = new Scene();
                using var renderer = new SceneRenderer(root, scene);
                test(root, scene, renderer);
            }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static SceneObject Add(Scene scene, float x)
    {
        var o = new SceneObject("Part", Primitives.Box(20, 20, 20)) { Position = new Vector3(x, 0, 10) };
        scene.Objects.Add(o);
        return o;
    }

    /// <summary>Everything right of X = 0 taken away.</summary>
    private static void Cut(SceneRenderer renderer, params SceneObject[] parts) =>
        renderer.ShowSplit(parts, Vector3.UnitX, 0, SplitKeep.Back, SplitOffcut.Hidden, fill: true, new Vector3(1, 0, 0), traced: true);

    private static List<Element3D> Seen(GroupModel3D root) => root.Children.Where(m => m.Visibility == Visibility.Visible).ToList();

    [Fact]
    public void ACutPartIsClickedOnWhatIsLeftOfItAndOneTakenAwayIsNotThere() => WithRenderer((root, scene, renderer) =>
    {
        var across = Add(scene, 0);
        var right = Add(scene, 50);
        Cut(renderer, across, right);

        var solids = Seen(root).OfType<MeshGeometryModel3D>().ToList();
        Assert.NotEmpty(solids);
        Assert.All(solids, s => Assert.Same(across, renderer.Resolve(s)));
        Assert.All(solids, s => Assert.True(((HelixToolkit.SharpDX.Core.MeshGeometry3D)s.Geometry).Positions.All(p => p.X <= 0.001f)));
    });

    /// <summary>With nothing of it to be seen, the outline is all that says where its handles belong.</summary>
    [Fact]
    public void ASelectedPartKeepsAnOutlineOnTheSideTakenAwayAndLosesItWithTheSelection() => WithRenderer((root, scene, renderer) =>
    {
        var right = Add(scene, 50);
        right.IsSelected = true;
        var bright = Assert.Single(Seen(root).OfType<LineGeometryModel3D>()).Color;

        Cut(renderer, right);
        Assert.Empty(Seen(root).OfType<MeshGeometryModel3D>());
        Assert.NotEqual(bright, Assert.Single(Seen(root).OfType<LineGeometryModel3D>()).Color);

        right.IsSelected = false;
        Assert.Empty(Seen(root));
        right.IsSelected = true;
        Assert.Single(Seen(root));

        // Taken up to be dragged it is whole, and as bright as ever.
        Cut(renderer);
        Assert.Single(Seen(root).OfType<MeshGeometryModel3D>());
        Assert.Equal(bright, Assert.Single(Seen(root).OfType<LineGeometryModel3D>()).Color);
    });

    /// <summary>Asked for again at every click, so what stands there already is left standing; what has moved has been cut again.</summary>
    [Fact]
    public void AskedForAgainNothingIsCutTwiceAndWhatMovedIsWhereItIs() => WithRenderer((root, scene, renderer) =>
    {
        var across = Add(scene, 0);
        Cut(renderer, across);
        var before = Seen(root).OfType<MeshGeometryModel3D>().Select(m => m.Geometry).ToList();
        Cut(renderer, across);
        Assert.Equal(before, Seen(root).OfType<MeshGeometryModel3D>().Select(m => m.Geometry));

        across.Position = new Vector3(-5, 0, 10);
        float left = Seen(root).OfType<MeshGeometryModel3D>().Min(m => ((HelixToolkit.SharpDX.Core.MeshGeometry3D)m.Geometry).Positions.Min(p => p.X));
        Assert.Equal(-15f, left, 3);
    });

    [Fact]
    public void SplitsOwnPreviewKeepsNoOutline() => WithRenderer((root, scene, renderer) =>
    {
        var part = Add(scene, 0);
        part.IsSelected = true;
        renderer.ShowSplit([part], Vector3.UnitX, 0, SplitKeep.Back, SplitOffcut.Faded, fill: true);
        Assert.Empty(Seen(root).OfType<LineGeometryModel3D>());
        renderer.ClearSplit();
        Assert.Single(Seen(root).OfType<LineGeometryModel3D>());
    });
}
