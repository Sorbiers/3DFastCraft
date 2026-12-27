using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.Render;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Drives the manipulator against a stand-in camera. Because the controller only asks for a
/// projection, the handle layout and every drag can be exercised with no GPU and no window -
/// which is the only way this behaviour gets checked automatically, since WPF shapes expose
/// nothing to accessibility tools.
/// </summary>
public class GizmoControllerTests
{
    /// <summary>
    /// A fixed orthographic view down -Y: world X runs right, world Z runs up the screen, and
    /// 4 pixels is one millimetre. Simple enough that expected pixel values can be hand-checked.
    /// </summary>
    private sealed class FrontProjector : IScreenProjector
    {
        public const double PixelsPerMm = 4.0;

        /// <summary>How far the view is zoomed, about the middle of the scene.</summary>
        public double Zoom { get; set; } = 1.0;

        /// <summary>Set false to stand in for a viewport mid-resize.</summary>
        public bool Ready { get; set; } = true;

        public bool TryProject(Vector3 world, out Point screen)
        {
            // A viewport that cannot project collapses everything onto one point.
            screen = Ready
                ? new Point(500 + world.X * PixelsPerMm * Zoom, 400 - world.Z * PixelsPerMm * Zoom)
                : new Point(0, 0);
            return true;
        }

        public Vector3 ViewDirection => Vector3.UnitY;

        public bool IsReady => Ready;
    }

    /// <summary>An orthographic view that can be turned from one named side to another.</summary>
    private sealed class TurningProjector : IScreenProjector
    {
        public Vector3 Right { get; set; } = Vector3.UnitX;
        public Vector3 Up { get; set; } = Vector3.UnitY;

        public bool TryProject(Vector3 world, out Point screen)
        {
            screen = new Point(500 + Vector3.Dot(world, Right) * 4, 400 - Vector3.Dot(world, Up) * 4);
            return true;
        }

        public Vector3 ViewDirection => Vector3.Cross(Up, Right);
        public bool IsReady => true;
    }

    [Fact]
    public void TheHandlesOfACubeAreLaidOutAgainForEveryOtherView()
    {
        RunSta(() =>
        {
            (string Name, Vector3 Right, Vector3 Up)[] views =
            [
                ("Top", Vector3.UnitX, Vector3.UnitY), ("Front", Vector3.UnitX, Vector3.UnitZ), ("Right", Vector3.UnitY, Vector3.UnitZ),
                ("Back", -Vector3.UnitX, Vector3.UnitZ), ("Left", -Vector3.UnitY, Vector3.UnitZ), ("Bottom", -Vector3.UnitX, Vector3.UnitY),
            ];
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true });
            var projector = new TurningProjector();
            var gizmo = new GizmoController(new Canvas(), projector, scene, new UndoStack(scene)) { Mode = GizmoMode.Move };
            gizmo.Rebuild();

            foreach (var from in views)
                foreach (var to in views)
                {
                    (projector.Right, projector.Up) = (from.Right, from.Up);
                    gizmo.Reposition();
                    Assert.False(gizmo.IsStale(), $"{from.Name} was laid out and is stale all the same");
                    (projector.Right, projector.Up) = (to.Right, to.Up);
                    Assert.Equal(from.Name != to.Name, gizmo.IsStale());
                }
        });
    }

    /// <summary>WPF objects must be created on an STA thread, which xUnit does not use.</summary>
    private static void RunSta(Action body)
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

    private static (GizmoController Gizmo, Scene Scene, UndoStack Undo, SceneObject Cube) Setup(GizmoMode mode)
    {
        var scene = new Scene();
        var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
        scene.Objects.Add(cube);

        var undo = new UndoStack(scene);
        var gizmo = new GizmoController(new Canvas(), new FrontProjector(), scene, undo) { Mode = mode };
        gizmo.Rebuild();
        return (gizmo, scene, undo, cube);
    }

    [Fact]
    public void MoveModeLaysOutOneArrowPerAxisDirection()
    {
        RunSta(() =>
        {
            var (gizmo, _, _, _) = Setup(GizmoMode.Move);

            // Both ends of all three axes.
            Assert.Equal(6, gizmo.HandleCount);
        });
    }

    [Fact]
    public void RotateModeLaysOutOneRingPerAxis()
    {
        RunSta(() =>
        {
            var (gizmo, _, _, _) = Setup(GizmoMode.Rotate);

            Assert.Equal(3, gizmo.HandleCount);
        });
    }

    [Fact]
    public void ScaleModeAddsTheBoundingBoxAndItsCorners()
    {
        RunSta(() =>
        {
            var (gizmo, _, _, _) = Setup(GizmoMode.Scale);

            // Six arrows, one box outline, eight corner dots.
            Assert.Equal(15, gizmo.HandleCount);
        });
    }

    [Fact]
    public void NothingIsLaidOutWithoutASelection()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var gizmo = new GizmoController(new Canvas(), new FrontProjector(), scene, new UndoStack(scene));

            gizmo.Rebuild();

            Assert.Equal(0, gizmo.HandleCount);
        });
    }

    // --- Sizes written on the box -------------------------------------------------------

    /// <summary>From the front right, above: all three ways show.</summary>
    private sealed class CornerProjector(double pixelsPerMm) : IScreenProjector
    {
        public bool TryProject(Vector3 world, out Point screen)
        {
            screen = new Point(500 + (world.X * 0.8 - world.Y * 0.6) * pixelsPerMm * -1, 400 + (world.X * 0.3 + world.Y * 0.4 - world.Z * 0.85) * pixelsPerMm);
            return true;
        }

        public Vector3 ViewDirection => new(-0.6f, -0.6f, -0.5f);
        public bool IsReady => true;
    }

    private static List<(string Text, Rect At)> Sizes(Canvas canvas) => canvas.Children.OfType<Border>()
        .Where(b => b.Visibility == Visibility.Visible)
        .Select(b => (((TextBlock)b.Child).Text, new Rect(new Point(Canvas.GetLeft(b), Canvas.GetTop(b)), b.DesiredSize))).ToList();

    [Fact]
    public void EachSizeStandsOnASideThatRunsItsWayAndFollowsTheDrag() => RunSta(() =>
    {
        var scene = new Scene();
        var part = new SceneObject("Part", Primitives.Box(40, 30, 20)) { IsSelected = true };
        scene.Objects.Add(part);
        var canvas = new Canvas();
        var gizmo = new GizmoController(canvas, new FrontProjector(), scene, new UndoStack(scene)) { Mode = GizmoMode.Scale };
        gizmo.Rebuild();

        // From the front the depth is seen end on, and has no side to stand on.
        var shown = Sizes(canvas);
        Assert.Equal(["40 mm", "20 mm"], shown.Select(s => s.Text));
        // The width under the part, the height at its side.
        Assert.Equal((500.0, 440.0), (Math.Round(shown[0].At.X + shown[0].At.Width / 2), Math.Round(shown[0].At.Y + shown[0].At.Height / 2)));
        Assert.Equal((580.0, 400.0), (Math.Round(shown[1].At.X + shown[1].At.Width / 2), Math.Round(shown[1].At.Y + shown[1].At.Height / 2)));

        var right = canvas.Children.OfType<FrameworkElement>().Where(h => (h.ToolTip as string) == "Drag to resize along X").MaxBy(Canvas.GetLeft)!;
        Assert.True(gizmo.TryBeginDrag(new Point(600, 400), right));
        gizmo.ContinueDrag(new Point(620, 400));
        Assert.Equal($"{part.SizeX:0.##} mm", Sizes(canvas)[0].Text);
        Assert.NotEqual("40 mm", Sizes(canvas)[0].Text);
        gizmo.EndDrag();
        Assert.Equal($"{part.SizeX:0.##} mm", Sizes(canvas)[0].Text);
    });

    [Theory]
    [InlineData(6.0)]
    [InlineData(1.0)]
    [InlineData(0.7)]
    public void AllThreeCanBeReadHoweverSmallThePartIsOnScreen(double pixelsPerMm) => RunSta(() =>
    {
        var scene = new Scene();
        scene.Objects.Add(new SceneObject("Part", Primitives.Box(40, 30, 20)) { IsSelected = true });
        var canvas = new Canvas();
        var gizmo = new GizmoController(canvas, new CornerProjector(pixelsPerMm), scene, new UndoStack(scene)) { Mode = GizmoMode.Scale };
        gizmo.Rebuild();

        var shown = Sizes(canvas);
        Assert.Equal(["40 mm", "30 mm", "20 mm"], shown.Select(s => s.Text));
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++) Assert.False(shown[i].At.IntersectsWith(shown[j].At), $"{shown[i]} over {shown[j]}");

        // For looking at: FC_RIBBON names a folder to put a picture in.
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        canvas.Background = System.Windows.Media.Brushes.LightGray;
        canvas.Measure(new Size(1000, 800));
        canvas.Arrange(new Rect(0, 0, 1000, 800));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1000, 800, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var to = System.IO.File.Create(System.IO.Path.Combine(folder, $"sizes-{pixelsPerMm}.png"));
        png.Save(to);
    });

    /// <summary>A thin plate's height is a few pixels, and as much worth reading as the rest.</summary>
    [Fact]
    public void AThinPlateHasItsHeightWrittenOnItAndADotHasNothing() => RunSta(() =>
    {
        var scene = new Scene();
        scene.Objects.Add(new SceneObject("Plate", Primitives.Box(100, 80, 1.2f)) { IsSelected = true });
        List<(string Text, Rect At)> At(double pixelsPerMm)
        {
            var canvas = new Canvas();
            new GizmoController(canvas, new CornerProjector(pixelsPerMm), scene, new UndoStack(scene)) { Mode = GizmoMode.Scale }.Rebuild();
            return Sizes(canvas);
        }

        Assert.Equal(["100 mm", "80 mm", "1.2 mm"], At(3).Select(s => s.Text));
        Assert.Empty(At(0.05));
    });

    [Fact]
    public void SizesAreInTheUnitChosenOnlyWhileResizingAndNotWhenTurnedOff() => RunSta(() =>
    {
        var scene = new Scene();
        scene.Objects.Add(new SceneObject("Part", Primitives.Box(25.4f, 30, 20)) { IsSelected = true });
        var canvas = new Canvas();
        var gizmo = new GizmoController(canvas, new CornerProjector(4), scene, new UndoStack(scene)) { Mode = GizmoMode.Scale, Length = mm => FormattableString.Invariant($"{mm / 25.4f:0.##} in") };
        gizmo.Rebuild();
        Assert.Equal("1 in", Sizes(canvas)[0].Text);
        // A click goes through them, to the part or a handle.
        Assert.All(canvas.Children.OfType<Border>(), b => Assert.False(b.IsHitTestVisible));

        gizmo.ShowSizes = false;
        Assert.Empty(Sizes(canvas));
        Assert.Equal(15, gizmo.HandleCount);
        gizmo.ShowSizes = true;
        Assert.Equal(3, Sizes(canvas).Count);
        gizmo.Mode = GizmoMode.Move;
        Assert.Empty(Sizes(canvas));
    });

    // --- Dragging ---------------------------------------------------------------------

    /// <summary>Reaches into the canvas for the handle a real click would have landed on.</summary>
    private static FrameworkElement HandleFor(Canvas canvas, int index) =>
        (FrameworkElement)canvas.Children[index];

    private static GizmoController Build(Canvas canvas, Scene scene, UndoStack undo, GizmoMode mode)
    {
        var gizmo = new GizmoController(canvas, new FrontProjector(), scene, undo) { Mode = mode };
        gizmo.Rebuild();
        return gizmo;
    }

    [Fact]
    public void DraggingTheXArrowMovesTheObjectAlongX()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var undo = new UndoStack(scene);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, undo, GizmoMode.Move);

            // The first arrow built is +X (see BuildAxisArrows).
            var handle = HandleFor(canvas, 0);
            Assert.True(gizmo.TryBeginDrag(new Point(0, 0), handle));

            // 40 px to the right at 4 px/mm is 10 mm.
            gizmo.ContinueDrag(new Point(40, 0));

            Assert.Equal(10f, cube.Position.X, 3);
            Assert.Equal(0f, cube.Position.Y, 3);
            Assert.Equal(0f, cube.Position.Z, 3);
        });
    }

    /// <summary>
    /// Stop on contact, driven through the manipulator as a real drag. A cone is the case the
    /// bounding box gets worst: its box is its base, so a box sweep parks the ball a whole base
    /// radius short of the slope it was being brought up against.
    /// </summary>
    [Fact]
    public void StoppingOnContactMeetsTheShapeRatherThanItsBox()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var ball = new SceneObject("Ball", Primitives.Create(PrimitiveKind.Sphere)) { IsSelected = true };
            var cone = new SceneObject("Cone", Primitives.Create(PrimitiveKind.Cone))
            {
                Position = new Vector3(40, 0, 0)
            };

            scene.Objects.Add(ball);
            scene.Objects.Add(cone);

            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Move);
            gizmo.StopOnContact = true;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0));
            gizmo.ContinueDrag(new Point(4000, 0));   // far further than it can possibly go
            gizmo.EndDrag();

            // The box would have stopped it at 20 mm, where the boxes meet.
            Assert.True(ball.Position.X > 23f, $"stopped short at {ball.Position.X:0.##} mm");

            // And it is touching rather than through: the ball's surface meets the cone's slope.
            var both = FastCraft3D.Geometry.Csg.CsgSolid.Intersect(ball.ToWorldMesh(), cone.ToWorldMesh());
            Assert.True(
                both.TriangleCount == 0 || Math.Abs(both.ComputeSignedVolume()) < 1e-3,
                "the ball ended up inside the cone");
        });
    }

    [Fact]
    public void WithoutStopOnContactADragGoesStraightThrough()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            scene.Objects.Add(new SceneObject("Wall", Primitives.Box(20, 20, 20))
            {
                Position = new Vector3(30, 0, 0)
            });

            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Move);

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0));
            gizmo.ContinueDrag(new Point(200, 0));   // 50 mm
            gizmo.EndDrag();

            Assert.Equal(50f, cube.Position.X, 3);
        });
    }

    [Fact]
    public void AFinishedDragBecomesExactlyOneUndoStep()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var undo = new UndoStack(scene);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, undo, GizmoMode.Move);

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0));
            // Several intermediate moves, as a real drag produces.
            gizmo.ContinueDrag(new Point(10, 0));
            gizmo.ContinueDrag(new Point(25, 0));
            gizmo.ContinueDrag(new Point(40, 0));
            gizmo.EndDrag();

            Assert.True(undo.CanUndo);
            Assert.Equal(10f, cube.Position.X, 3);

            undo.Undo();

            Assert.Equal(0f, cube.Position.X, 3);
            Assert.False(undo.CanUndo);
        });
    }

    [Fact]
    public void ADragThatMovesNothingLeavesNoUndoStep()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var undo = new UndoStack(scene);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, undo, GizmoMode.Move);

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0));
            gizmo.EndDrag();

            Assert.False(undo.CanUndo);
        });
    }

    [Fact]
    public void ClickingSomethingThatIsNotAHandleDoesNotStartADrag()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true });
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Move);

            Assert.False(gizmo.TryBeginDrag(new Point(0, 0), new Button()));
            Assert.False(gizmo.TryBeginDrag(new Point(0, 0), null));
            Assert.False(gizmo.IsDragging);
        });
    }

    /// <summary>The box outline is decoration and must not be draggable; the corner dots resize.</summary>
    [Fact]
    public void TheBoxOutlineIsNotDraggableButItsCornersAre()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true });
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);

            // In scale mode the outline is built first, then the eight corner dots.
            Assert.False(gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0)));
            Assert.True(gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 4)));
        });
    }

    /// <summary>A corner pulled half as far out again grows the object half again, on every axis, whatever the lock says.</summary>
    [Fact]
    public void DraggingACornerResizesInProportionWithTheLockOff()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;
            gizmo.KeepOnBedScale = false;

            Point At(int index)
            {
                var dot = HandleFor(canvas, index);
                return new Point(Canvas.GetLeft(dot) + dot.Width / 2, Canvas.GetTop(dot) + dot.Height / 2);
            }

            // Corner 7 is the far top right, corner 0 its opposite; the middle is halfway between.
            var corner = At(8);
            var opposite = At(1);
            var middle = new Point((corner.X + opposite.X) / 2, (corner.Y + opposite.Y) / 2);

            Assert.True(gizmo.TryBeginDrag(corner, HandleFor(canvas, 8)));
            gizmo.ContinueDrag(new Point(corner.X + (corner.X - middle.X) / 2, corner.Y + (corner.Y - middle.Y) / 2));

            Assert.Equal(30f, cube.SizeX, 1);
            Assert.Equal(30f, cube.SizeY, 1);
            Assert.Equal(30f, cube.SizeZ, 1);
        });
    }

    [Fact]
    public void DraggingAScaleArrowOutwardGrowsTheObject()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;

            // Index 9 is the +X arrow: outline (1) + corners (8) come first.
            Assert.True(gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9)));
            gizmo.ContinueDrag(new Point(20, 0)); // 20 px right = 5 mm outward

            // Both faces move, so 20 mm becomes 30 mm.
            Assert.Equal(30f, cube.SizeX, 2);
            Assert.Equal(20f, cube.SizeY, 2);
        });
    }

    [Fact]
    public void UniformScaleGrowsEveryAxisTogether()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = true;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(20, 0));

            Assert.Equal(30f, cube.SizeX, 2);
            Assert.Equal(30f, cube.SizeY, 2);
            Assert.Equal(30f, cube.SizeZ, 2);
        });
    }

    /// <summary>Ctrl turns Keep proportions the other way for as long as it is held.</summary>
    [Fact]
    public void HoldingCtrlKeepsProportionsWhenTheLockIsOff()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;
            gizmo.Modifiers = ModifierKeys.Control;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(20, 0));

            Assert.Equal(30f, cube.SizeX, 2);
            Assert.Equal(30f, cube.SizeY, 2);
            Assert.Equal(30f, cube.SizeZ, 2);
        });
    }

    /// <summary>Alt holds the far face still when One way only is off, and the part moves to suit.</summary>
    [Fact]
    public void HoldingAltGrowsOneWayWhenThatIsOff()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;
            gizmo.ScaleOneSide = false;
            gizmo.Modifiers = ModifierKeys.Alt;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(20, 0)); // 5 mm outward, on one face only

            Assert.Equal(25f, cube.SizeX, 2);
            Assert.Equal(2.5f, cube.Position.X, 2); // the -X face stays at -10
        });
    }

    /// <summary>Shift lands the dragged side on a whole millimetre, whatever the pointer did.</summary>
    [Fact]
    public void HoldingShiftSnapsTheSizeToWholeMillimetres()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;
            gizmo.ScaleOneSide = true;
            gizmo.Modifiers = ModifierKeys.Shift;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(21, 0)); // 5.25 mm: 25.25 unsnapped

            Assert.Equal(25f, cube.SizeX, 3);
        });
    }

    /// <summary>
    /// A key pressed or let go mid-drag shows at once, without waiting for the mouse to move.
    /// </summary>
    [Fact]
    public void AModifierChangesTheDragWithoutTheMouseMoving()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(20, 0));
            Assert.Equal(20f, cube.SizeY, 2);

            gizmo.Modifiers = ModifierKeys.Control;
            gizmo.Refresh();
            Assert.Equal(30f, cube.SizeY, 2);

            gizmo.Modifiers = ModifierKeys.None;
            gizmo.Refresh();
            Assert.Equal(20f, cube.SizeY, 2);
        });
    }

    private static (Scene Scene, SceneObject A, SceneObject B) TwoApart()
    {
        var scene = new Scene();
        var a = new SceneObject("A", Primitives.Box(10, 10, 10)) { Position = new Vector3(-20, 0, 0), IsSelected = true };
        var b = new SceneObject("B", Primitives.Box(10, 10, 10)) { Position = new Vector3(20, 0, 0), IsSelected = true };
        scene.Objects.Add(a);
        scene.Objects.Add(b);
        return (scene, a, b);
    }

    [Fact]
    public void TurnedAsOneThePartsSwingRoundTheMiddle()
    {
        RunSta(() =>
        {
            var (scene, a, b) = TwoApart();
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Rotate);

            gizmo.TryBeginDrag(new Point(600, 400), HandleFor(canvas, 1)); // the Y ring
            gizmo.ContinueDrag(new Point(500, 300));                      // a quarter turn

            Assert.Equal(0f, b.Position.X, 2);
            Assert.Equal(20f, MathF.Abs(b.Position.Z), 2);
            Assert.Equal(-a.Position.Z, b.Position.Z, 2);
        });
    }

    [Fact]
    public void TurnedEachOnItsOwnThePartsStayWhereTheyAre()
    {
        RunSta(() =>
        {
            var (scene, a, b) = TwoApart();
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Rotate);
            gizmo.AroundSelectionCentre = false;

            gizmo.TryBeginDrag(new Point(600, 400), HandleFor(canvas, 1));
            gizmo.ContinueDrag(new Point(500, 300));

            Assert.Equal(-20f, a.Position.X, 3);
            Assert.Equal(20f, b.Position.X, 3);
            Assert.NotEqual(0f, b.Rotation.Y);
        });
    }

    [Fact]
    public void ResizedAsOneTheGapsGrowWithTheParts()
    {
        RunSta(() =>
        {
            var (scene, a, b) = TwoApart();
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9)); // +X arrow of the lot
            gizmo.ContinueDrag(new Point(20, 0));                     // 5 mm: 50 across becomes 60

            Assert.Equal(12f, b.SizeX, 2);
            Assert.Equal(24f, b.Position.X, 2);
        });
    }

    [Fact]
    public void ResizedEachOnItsOwnThePartsGrowWhereTheyStand()
    {
        RunSta(() =>
        {
            var (scene, a, b) = TwoApart();
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
            gizmo.UniformScale = false;
            gizmo.AroundSelectionCentre = false;

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 9));
            gizmo.ContinueDrag(new Point(20, 0));

            Assert.Equal(12f, b.SizeX, 2);
            Assert.Equal(20f, b.Position.X, 3);
        });
    }

    [Fact]
    public void DraggingARingRotatesAndSnaps()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
            scene.Objects.Add(cube);
            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Rotate);
            gizmo.SnapRotation = true;

            // The Y ring. The camera looks along +Y, so this axis points away from the viewer.
            var ring = HandleFor(canvas, 1);

            // Sweep from due-right of the centre to straight above it - anticlockwise on screen.
            Assert.True(gizmo.TryBeginDrag(new Point(600, 400), ring));
            gizmo.ContinueDrag(new Point(500, 300));

            // The viewer sees X to the right and Z upward. By the right-hand rule a positive
            // turn about +Y carries +Z towards +X, which reads as clockwise from here - so an
            // anticlockwise sweep must come out negative. Asserting the magnitude alone would
            // let a sign error through, and rotating the wrong way is exactly what gets noticed.
            Assert.Equal(-90f, cube.Rotation.Y, 2);
            Assert.Equal(0f, cube.Rotation.X, 3);
            Assert.Equal(0f, cube.Rotation.Z, 3);
        });
    }

    /// <summary>
    /// Handles must sit around the object wherever it is. They used to be stretched between the
    /// object and the plate centre, because the empty bounding box that the selection union
    /// started from was really a zero-size box at the origin, so every union dragged the origin
    /// in. Anything at the origin hid it, which is why it survived the first round of tests.
    /// </summary>
    [Fact]
    public void HandlesFollowAnObjectAwayFromTheOrigin()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20))
            {
                Position = new Vector3(60, 0, 10),
                IsSelected = true
            };
            scene.Objects.Add(cube);

            var canvas = new Canvas();
            Build(canvas, scene, new UndoStack(scene), GizmoMode.Move);

            // Where the projector puts the object's centre: 500 + 60*4 = 740, 400 - 10*4 = 360.
            const double centreX = 740, centreY = 360;

            int visible = 0;
            foreach (FrameworkElement handle in canvas.Children)
            {
                // This stand-in camera looks straight down -Y, so the two Y arrows point at the
                // viewer and are deliberately hidden - they are never given a position.
                if (handle.Visibility != Visibility.Visible) continue;

                visible++;
                double x = Canvas.GetLeft(handle) + handle.Width / 2;
                double y = Canvas.GetTop(handle) + handle.Height / 2;
                double distance = Math.Sqrt(Math.Pow(x - centreX, 2) + Math.Pow(y - centreY, 2));

                // A 20 mm cube at 4 px/mm spans 80 px, so every handle belongs well inside this
                // radius. Dragging the origin in would push one out past 300 px.
                Assert.True(distance < 120,
                    $"a handle sits {distance:0} px from the object - it is being stretched towards the origin");
            }

            // The four arrows that have a direction on screen: both ends of X and of Z.
            Assert.Equal(4, visible);
        });
    }

    [Fact]
    public void RotationRingsAreSizedByTheObjectNotItsDistanceFromTheOrigin()
    {
        RunSta(() =>
        {
            var near = RingWidth(Vector3.Zero);
            var far = RingWidth(new Vector3(120, 0, 10));

            // The same cube must give the same rings wherever it stands.
            Assert.Equal(near, far, 1);
        });

        static double RingWidth(Vector3 position)
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20))
            {
                Position = position,
                IsSelected = true
            });

            var canvas = new Canvas();
            Build(canvas, scene, new UndoStack(scene), GizmoMode.Rotate);
            return ((System.Windows.Shapes.Path)canvas.Children[0]).Data!.Bounds.Width;
        }
    }

    /// <summary>
    /// While the viewport is resizing it cannot project, and everything lands on one point.
    /// Handles must be hidden rather than placed at whatever came back - that is how they ended
    /// up stranded in the corner of the window after a resize.
    /// </summary>
    [Fact]
    public void HandlesAreHiddenWhileTheViewportCannotProject()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true });

            var canvas = new Canvas();
            var projector = new FrontProjector { Ready = false };
            var gizmo = new GizmoController(canvas, projector, scene, new UndoStack(scene))
            {
                Mode = GizmoMode.Move
            };
            gizmo.Rebuild();

            Assert.Equal(Visibility.Collapsed, canvas.Visibility);
            Assert.True(gizmo.NeedsReposition, "the failed layout was not flagged for a retry");
        });
    }

    /// <summary>
    /// And the retry has to actually happen. The per-frame update skips work when the camera has
    /// not moved, so without this flag a layout taken mid-resize would stick indefinitely.
    /// </summary>
    [Fact]
    public void HandlesComeBackOnceTheViewportCanProjectAgain()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            scene.Objects.Add(new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true });

            var canvas = new Canvas();
            var projector = new FrontProjector { Ready = false };
            var gizmo = new GizmoController(canvas, projector, scene, new UndoStack(scene))
            {
                Mode = GizmoMode.Move
            };
            gizmo.Rebuild();
            Assert.True(gizmo.NeedsReposition);

            // The resize finishes.
            projector.Ready = true;
            gizmo.Reposition();

            Assert.False(gizmo.NeedsReposition);
            Assert.Equal(Visibility.Visible, canvas.Visibility);

            // And the handles are back around the object, not at the origin.
            var placed = canvas.Children.Cast<FrameworkElement>()
                .Where(h => h.Visibility == Visibility.Visible)
                .Select(h => Canvas.GetLeft(h) + h.Width / 2)
                .ToList();

            Assert.NotEmpty(placed);
            Assert.All(placed, x => Assert.True(Math.Abs(x - 500) < 120,
                $"a handle is at x={x:0}, nowhere near the object at x=500"));
        });
    }

    [Fact]
    public void MovingAMultipleSelectionShiftsEveryObjectEqually()
    {
        RunSta(() =>
        {
            var scene = new Scene();
            var first = new SceneObject("A", Primitives.Box(20, 20, 20)) { IsSelected = true };
            var second = new SceneObject("B", Primitives.Box(10, 10, 10))
            {
                IsSelected = true,
                Position = new Vector3(50, 0, 0)
            };
            scene.Objects.Add(first);
            scene.Objects.Add(second);

            var canvas = new Canvas();
            var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Move);

            gizmo.TryBeginDrag(new Point(0, 0), HandleFor(canvas, 0));
            gizmo.ContinueDrag(new Point(40, 0));

            Assert.Equal(10f, first.Position.X, 3);
            Assert.Equal(60f, second.Position.X, 3);
        });
    }

    // --- Pivots ---------------------------------------------------------------------------

    private static (GizmoController Gizmo, Canvas Canvas, SceneObject Cube) PivotedCube(
        Vector3 pivot, Vector3? scale = null, bool oneSide = false)
    {
        var scene = new Scene();
        var cube = new SceneObject("Cube", Primitives.Box(20, 20, 20)) { IsSelected = true };
        if (scale is { } mirrored) cube.Scale = mirrored;
        scene.Objects.Add(cube);
        cube.CentredOn(pivot);

        var canvas = new Canvas();
        var gizmo = Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);
        gizmo.ScaleOneSide = oneSide;
        gizmo.Reposition();
        return (gizmo, canvas, cube);
    }

    // Children of the canvas in Scale mode: the box, eight corners, then X+, X-, Y+, Y-, Z+, Z-.
    private const int PlusX = 9, MinusX = 10;

    /// <summary>
    /// Resizing grows a part about its origin, so the face a pivot sits on cannot move, and an arrow
    /// there would only make the far face run off instead. It is not drawn.
    /// </summary>
    [Fact]
    public void ThePivotsOwnFaceHasNoScaleArrow() => RunSta(() =>
    {
        var (_, canvas, _) = PivotedCube(new Vector3(-10, 0, 0)); // the pivot goes to the -X face

        Assert.Equal(Visibility.Visible, HandleFor(canvas, PlusX).Visibility);
        Assert.Equal(Visibility.Collapsed, HandleFor(canvas, MinusX).Visibility);
    });

    [Fact]
    public void AMirroredPartLosesTheArrowOnTheSideItsPivotIsReallyOn() => RunSta(() =>
    {
        // Mirrored along X, the part's own -X face is on the world's +X side.
        var (_, canvas, _) = PivotedCube(new Vector3(-10, 0, 0), scale: new Vector3(-1, 1, 1));

        Assert.Equal(Visibility.Collapsed, HandleFor(canvas, PlusX).Visibility);
        Assert.Equal(Visibility.Visible, HandleFor(canvas, MinusX).Visibility);
    });

    [Fact]
    public void APivotInsideOrOnTheMiddleLeavesEveryArrow() => RunSta(() =>
    {
        foreach (var pivot in new[] { Vector3.Zero, new Vector3(-4, 0, 0), new Vector3(9, 0, 0) })
        {
            var (_, canvas, _) = PivotedCube(pivot);

            Assert.Equal(Visibility.Visible, HandleFor(canvas, PlusX).Visibility);
            Assert.Equal(Visibility.Visible, HandleFor(canvas, MinusX).Visibility);
        }
    });

    /// <summary>One way only keeps the far face still by moving the part, so any face can be dragged.</summary>
    [Fact]
    public void WithOneWayOnlyEveryArrowIsThereWhateverThePivot() => RunSta(() =>
    {
        var (_, canvas, _) = PivotedCube(new Vector3(-10, 0, 0), oneSide: true);

        Assert.Equal(Visibility.Visible, HandleFor(canvas, PlusX).Visibility);
        Assert.Equal(Visibility.Visible, HandleFor(canvas, MinusX).Visibility);
    });

    /// <summary>Moving the pivot or the button changes the arrows without moving the part or the camera.</summary>
    [Fact]
    public void MovingThePivotOrTheButtonRedrawsTheArrows() => RunSta(() =>
    {
        var (gizmo, canvas, cube) = PivotedCube(Vector3.Zero);
        Assert.False(gizmo.IsStale());

        cube.CentredOn(new Vector3(-10, 0, 0));
        Assert.True(gizmo.IsStale());
        gizmo.Reposition();
        Assert.Equal(Visibility.Collapsed, HandleFor(canvas, MinusX).Visibility);
        Assert.False(gizmo.IsStale());

        gizmo.ScaleOneSide = true;
        Assert.True(gizmo.IsStale());
        gizmo.Reposition();
        Assert.Equal(Visibility.Visible, HandleFor(canvas, MinusX).Visibility);
    });

    /// <summary>Zooming straight at a part leaves its middle where it was on screen, and the arrows still have to follow its edges.</summary>
    [Fact]
    public void ZoomingStraightAtAPartMovesItsArrows() => RunSta(() =>
    {
        var scene = new Scene();
        scene.Objects.Add(new SceneObject("A", Primitives.Box(20, 20, 20)) { IsSelected = true });
        var projector = new FrontProjector();
        var gizmo = new GizmoController(new Canvas(), projector, scene, new UndoStack(scene)) { Mode = GizmoMode.Move };
        gizmo.Rebuild();
        gizmo.Reposition();
        Assert.False(gizmo.IsStale());

        projector.Zoom = 0.4;
        Assert.True(gizmo.IsStale());

        gizmo.Reposition();
        Assert.False(gizmo.IsStale());
    });

    [Fact]
    public void SeveralPartsKeepAllTheirArrows() => RunSta(() =>
    {
        var scene = new Scene();
        var first = new SceneObject("A", Primitives.Box(10, 10, 10)) { IsSelected = true };
        var second = new SceneObject("B", Primitives.Box(10, 10, 10)) { IsSelected = true, Position = new Vector3(30, 0, 0) };
        scene.Objects.Add(first);
        scene.Objects.Add(second);
        first.CentredOn(new Vector3(-5, 0, 0));

        var canvas = new Canvas();
        Build(canvas, scene, new UndoStack(scene), GizmoMode.Scale);

        Assert.Equal(Visibility.Visible, HandleFor(canvas, PlusX).Visibility);
        Assert.Equal(Visibility.Visible, HandleFor(canvas, MinusX).Visibility);
    });
}
