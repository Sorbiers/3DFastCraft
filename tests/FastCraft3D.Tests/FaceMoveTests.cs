using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Geometry.Sketches;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Pull and Push on the Surface panel, and a face laid under a sketch.</summary>
public class FaceMoveTests
{
    private static readonly Matrix4x4 Askew = Matrix4x4.CreateRotationX(0.4f) * Matrix4x4.CreateRotationZ(0.9f) * Matrix4x4.CreateTranslation(12.3f, -7.1f, 30f);

    private static Mesh At(Mesh mesh, float x, float y, float z) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));

    private static Mesh Moved(Mesh solid, Vector3 point, Vector3 normal, float by)
    {
        var face = FacePatch.Find(solid, point, normal);
        Assert.NotNull(face);
        var (mesh, refusal, _) = FaceMove.Move(solid, face!, by);
        Assert.True(mesh is not null, refusal);
        Assert.True(mesh!.CheckHealth().IsPrintable, mesh.CheckHealth().Describe());
        return mesh;
    }

    [Theory]
    [InlineData(7f, false)]
    [InlineData(-7f, false)]
    [InlineData(7f, true)]
    [InlineData(-7f, true)]
    public void TheTopOfABoxMovesAndTheBoxIsStillTwelveTriangles(float by, bool askew)
    {
        var place = askew ? Askew : Matrix4x4.Identity;
        var box = MeshTransform.Transformed(Primitives.Box(20, 30, 20), place);
        var made = Moved(box, Vector3.Transform(new(1, 2, 10), place), Vector3.TransformNormal(Vector3.UnitZ, place), by);
        Assert.Equal(20 * 30 * (20 + by), made.ComputeSignedVolume(), 1.0);
        Assert.Equal(12, made.TriangleCount);
    }

    /// <summary>A wedge's slope has no straight walls along it on two sides: they stay as they are and a block stands on it.</summary>
    [Theory]
    [InlineData(4f)]
    [InlineData(-4f)]
    public void AFaceBetweenLeaningNeighboursTakesOnlyItsOwnRoom(float by)
    {
        var pyramid = Primitives.Pyramid(30, 30);
        var normal = Vector3.Normalize(new Vector3(0, -2, 1));
        var on = new Vector3(0, -7.5f, 0);
        var face = FacePatch.Find(pyramid, on, normal)!;
        var made = Moved(pyramid, on, normal, by);
        double change = made.ComputeSignedVolume() - pyramid.ComputeSignedVolume();
        Assert.True(by > 0 ? Math.Abs(change - face.Area * by) < 1 : change < 0 && change > face.Area * by, $"{change}");
    }

    [Fact]
    public void TheTopOfABossIsPushedIntoThePartAsAPocketOnceItIsPastItsFoot()
    {
        var plate = LocalCsg.Apply(Primitives.Box(40, 40, 10), At(Primitives.Prism(6, 6, 48), 0, 0, 7), BooleanOp.Union);
        double boss = Primitives.Prism(6, 1, 48).ComputeSignedVolume();
        Assert.Equal(16000 + 2 * boss, Moved(plate, new(1, 1, 10), Vector3.UnitZ, -3).ComputeSignedVolume(), 1.0);
        Assert.Equal(16000 - 3 * boss, Moved(plate, new(1, 1, 10), Vector3.UnitZ, -8).ComputeSignedVolume(), 4.0);
    }

    [Fact]
    public void PushedThroughAPartItLeavesAHole()
    {
        var plate = LocalCsg.Apply(Primitives.Box(40, 40, 10), At(Primitives.Prism(6, 6, 48), 0, 0, 7), BooleanOp.Union);
        var made = Moved(plate, new(1, 1, 10), Vector3.UnitZ, -15);
        Assert.Equal(16000 - 10 * Primitives.Prism(6, 1, 48).ComputeSignedVolume(), made.ComputeSignedVolume(), 10.0);
        Assert.Equal(-5, made.ComputeBounds().Min.Z, 1e-3f);
    }

    [Fact]
    public void PulledAcrossASlotItJoinsTheOtherSide()
    {
        var slotted = LocalCsg.Apply(Primitives.Box(40, 20, 20), At(Primitives.Box(10, 30, 15), 0, 0, 5), BooleanOp.Subtract);
        var made = Moved(slotted, new(-5, 1, 4), Vector3.UnitX, 14);
        Assert.Equal(16000, made.ComputeSignedVolume(), 5.0);
        Assert.Equal(1, MeshComponents.Count(made));
    }

    [Fact]
    public void AllOfAPartPushedAwayIsRefused()
    {
        var box = Primitives.Box(20, 20, 20);
        var (mesh, refusal, _) = FaceMove.Move(box, FacePatch.Find(box, new(1, 2, 10), Vector3.UnitZ)!, -25);
        Assert.Null(mesh);
        Assert.Contains("nothing would be left", refusal);
    }

    [Fact]
    public void AHoleInTheFaceGoesOnThroughWhatIsPulled()
    {
        var holed = LocalCsg.Apply(Primitives.Box(30, 30, 10), Primitives.Prism(5, 12, 64), BooleanOp.Subtract);
        var made = Moved(holed, new(12, 12, 5), Vector3.UnitZ, 5);
        Assert.Equal(holed.ComputeSignedVolume() * 1.5, made.ComputeSignedVolume(), 1.0);
    }

    // --- With its outline grown ----------------------------------------------------------------------

    [Theory]
    [InlineData(5f, -2f, 16 * 26 * 5)]
    [InlineData(5f, 2f, 24 * 34 * 5)]
    [InlineData(-5f, -2f, -16 * 26 * 5)]
    [InlineData(-5f, 2f, -20 * 30 * 5)]
    public void AGrownOutlineMakesABlockOrATrayWithUprightSides(float by, float grow, float change)
    {
        foreach (var place in new[] { Matrix4x4.Identity, Askew })
        {
            var box = MeshTransform.Transformed(Primitives.Box(20, 30, 20), place);
            var normal = Vector3.TransformNormal(Vector3.UnitZ, place);
            var (mesh, refusal, on) = FaceMove.Move(box, FacePatch.Find(box, Vector3.Transform(new(9.5f, 14, 10), place), normal)!, by, grow);
            Assert.True(mesh is not null, refusal);
            Assert.True(mesh!.CheckHealth().IsPrintable, mesh.CheckHealth().Describe());
            Assert.Equal(12000 + change, mesh.ComputeSignedVolume(), 3.0);

            // Picked at the very corner, which a smaller outline leaves behind: the face to go on from is the one moved.
            float across = grow < 0 ? 16 * 26 : by > 0 ? 24 * 34 : 20 * 30;
            Assert.Equal(across, FacePatch.Find(mesh, on, normal)!.Area, 1.0f);
        }
    }

    [Fact]
    public void AHoleGoesTheOtherWayThanTheOutline()
    {
        var holed = LocalCsg.Apply(Primitives.Box(30, 30, 10), Primitives.Box(10, 10, 12), BooleanOp.Subtract);
        var made = FaceMove.Move(holed, FacePatch.Find(holed, new(12, 12, 5), Vector3.UnitZ)!, 4, -1).Mesh!;
        Assert.True(made.CheckHealth().IsPrintable);
        Assert.Equal(8000 + (28 * 28 - 12 * 12) * 4, made.ComputeSignedVolume(), 3.0);
    }

    [Fact]
    public void AnOutlineShrunkToNothingIsRefused()
    {
        var box = Primitives.Box(20, 20, 20);
        var (mesh, refusal, _) = FaceMove.Move(box, FacePatch.Find(box, new(1, 2, 10), Vector3.UnitZ)!, 5, -12);
        Assert.Null(mesh);
        Assert.Contains("vanish", refusal);
    }

    // --- A face under a sketch -----------------------------------------------------------------------

    [Fact]
    public void AFaceLiesUnderTheSketchWithItsMiddleOnTheOriginAndGoesWhereItIsPut()
    {
        var box = MeshTransform.Transformed(Primitives.Box(20, 30, 20), Askew);
        var under = new SketchFace(FacePatch.Find(box, Vector3.Transform(new(1, 2, 10), Askew), Vector3.TransformNormal(Vector3.UnitZ, Askew))!);

        Vector2[] Corners() => [.. under.Lines().SelectMany(l => new[] { l.A, l.B })];
        Assert.Equal(0, Corners().Average(c => c.X), 1e-3f);
        Assert.Equal(0, Corners().Average(c => c.Y), 1e-3f);

        under.At = new(5, -3);
        under.Turn = 30;
        Assert.Equal(5, Corners().Average(c => c.X), 1e-3f);
        Assert.Equal(-3, Corners().Average(c => c.Y), 1e-3f);
    }

    /// <summary>Whatever way it is moved and turned, a corner drawn on the outline comes out at that corner of the part.</summary>
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(5f, -3f, 30f)]
    [InlineData(-20f, 8f, -145f)]
    public void WhatIsDrawnOnTheOutlineIsOnThePart(float x, float y, float turn)
    {
        var box = MeshTransform.Transformed(Primitives.Box(20, 30, 20), Askew);
        var normal = Vector3.TransformNormal(Vector3.UnitZ, Askew);
        var under = new SketchFace(FacePatch.Find(box, Vector3.Transform(new(1, 2, 10), Askew), normal)!) { At = new(x, y), Turn = turn };

        var to = under.ToWorld();
        Assert.All(under.Lines(), l => Assert.Contains(box.Positions, p => Vector3.Distance(p, Vector3.Transform(new Vector3(l.A, 0), to)) < 1e-3f));

        // Up off the plate is out of the part, and nothing is mirrored on the way.
        Assert.Equal(1, Vector3.Dot(normal, Vector3.TransformNormal(Vector3.UnitZ, to)), 1e-4f);
        Assert.Equal(1, to.GetDeterminant(), 1e-4f);
    }
}

/// <summary>The three buttons beside Clone, as they are pressed.</summary>
public class SurfaceButtonTests
{
    private static readonly Vector3 Turned = new(30, 0, 50);

    private static void WithBox(Action<FastCraft3D.ViewModels.MainViewModel, Func<Vector3, Vector3>> body)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = new FastCraft3D.ViewModels.MainViewModel();
                var box = new FastCraft3D.Model.SceneObject("Box", Primitives.Box(20, 30, 10)) { Rotation = Turned, Position = new(15, -8, 40), Plate = 2 };
                model.Scene.Objects.Add(box);
                var place = box.Transform;
                model.BeginSurfaceInfoCommand.Execute(null);
                model.PickSurfaceInfo(box, Vector3.Transform(new(1, 2, 5), place), Vector3.TransformNormal(Vector3.UnitZ, place));
                Matrix4x4.Invert(place, out var back);
                body(model, p => Vector3.Transform(p, back));
            }
            catch (Exception ex) { error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    [Fact]
    public void PullPulledAgainAndPushGoOnFromWhereTheFaceIs() => WithBox((model, _) =>
    {
        model.MoveSurfaceBy = 4;
        model.PullSurfaceCommand.Execute(null);
        model.PullSurfaceCommand.Execute(null);
        Assert.Equal(20 * 30 * 18, model.Scene.Objects.Single().ToWorldMesh().ComputeSignedVolume(), 1.0);
        Assert.True(model.HasSurfaceInfo);

        model.PushSurfaceCommand.Execute(null);
        Assert.Equal(20 * 30 * 14, model.Scene.Objects.Single().ToWorldMesh().ComputeSignedVolume(), 1.0);
        Assert.Equal("Box", model.Scene.Objects.Single().Name);

        model.UndoCommand.Execute(null);
        model.UndoCommand.Execute(null);
        model.UndoCommand.Execute(null);
        Assert.Equal(20 * 30 * 10, model.Scene.Objects.Single().ToWorldMesh().ComputeSignedVolume(), 1.0);
    });

    [Fact]
    public void PushedWithASmallerOutlineAndPushedAgainItGoesOnFromTheFloorOfTheTray() => WithBox((model, _) =>
    {
        model.MoveSurfaceBy = 3;
        model.MoveSurfaceGrow = -2;
        model.PushSurfaceCommand.Execute(null);
        model.PushSurfaceCommand.Execute(null);
        Assert.Equal(6000 - 16 * 26 * 3 - 12 * 22 * 3, model.Scene.Objects.Single().ToWorldMesh().ComputeSignedVolume(), 3.0);
        Assert.StartsWith("12 × 22 mm · 264 mm²", model.SurfaceMeasure);
        Assert.Equal(0, model.CloneGrow);
    });

    /// <summary>Drawn with the face moved and turned under it, and still where it was drawn on the face: about its middle, here.</summary>
    [Theory]
    [InlineData(6f)]
    [InlineData(-6f)]
    public void WhatIsExtrudedStandsOnTheFaceOrGoesIntoIt(float height) => WithBox((model, toBox) =>
    {
        model.SketchSurfaceCommand.Execute(null);
        Assert.True(model.IsSketchMode);
        Assert.False(model.IsSurfaceInfoMode);
        Assert.Equal("Box", model.SketchFaceName);
        Assert.Equal(4, model.SketchFaceLines!.Count);

        model.SketchFaceX = 7;
        model.SketchFaceY = 3;
        model.TurnSketchFaceCommand.Execute(null);
        model.SketchRectangle = true;
        model.PlaceSketchPoint(new(5, 1), false);
        model.PlaceSketchPoint(new(9, 5), false);
        model.SketchHeight = height;
        model.SketchExtrudeCommand.Execute(null);

        Assert.False(model.IsSketchMode);
        Assert.False(model.HasSketchFace);
        var made = model.Scene.Objects.Single(o => o.Name != "Box");
        Assert.Equal(2, made.Plate);

        var on = Bounds.FromPoints(made.ToWorldMesh().Positions.Select(toBox));
        Assert.Equal(0, on.Center.X, 1e-2f);
        Assert.Equal(0, on.Center.Y, 1e-2f);
        Assert.Equal(height > 0 ? 5 : -1, on.Min.Z, 1e-2f);
        Assert.Equal(height > 0 ? 11 : 5, on.Max.Z, 1e-2f);
        Assert.Equal(6, Math.Abs(model.SketchHeight));
        Assert.True(model.SketchHeight > 0);
    });

    [Fact]
    public void WhatIsRevolvedStandsOnTheFaceRoundTheOrigin() => WithBox((model, toBox) =>
    {
        model.SketchSurfaceCommand.Execute(null);
        model.SketchFaceX = -4;
        model.SketchRectangle = true;
        model.PlaceSketchPoint(new(0, 0), false);
        model.PlaceSketchPoint(new(3, 8), false);
        model.SketchRevolveCommand.Execute(null);

        var on = Bounds.FromPoints(model.Scene.Objects.Single(o => o.Name != "Box").ToWorldMesh().Positions.Select(toBox));
        Assert.Equal(5, on.Min.Z, 1e-2f);
        Assert.Equal(13, on.Max.Z, 1e-2f);

        // The face's middle was put four to the left of the origin, so the origin is four from its middle.
        Assert.Equal(4, new Vector2(on.Center.X, on.Center.Y).Length(), 1e-2f);
    });

    /// <summary>With the button down the face has the handles and the bar an object has, and nothing is left of that after.</summary>
    [Fact]
    public void TheFaceIsMovedAndTurnedAsAnObjectIsAndStaysFlat() => WithBox((model, _) =>
    {
        var box = model.Scene.Objects.Single();
        box.IsSelected = true;
        model.SketchSurfaceCommand.Execute(null);
        Assert.False(model.ShowManipulatorBar);

        model.SketchMovesFace = true;
        Assert.True(model.ShowManipulatorBar && model.PanelHandles && !model.ResizeOffered);
        var sheet = model.Selected!;
        Assert.NotSame(box, sheet);
        Assert.True(sheet.Mesh.CheckHealth().IsPrintable);

        // Typed into the bar, and by a handle that would take it up off the plate and tip it over.
        model.ObjectPositionX = 7;
        model.ObjectPositionY = -2;
        sheet.Rotation = new Vector3(20, 0, 30);
        sheet.Position += new Vector3(0, 0, 9);
        Assert.Equal((7f, -2f), (model.SketchFaceX, model.SketchFaceY));
        Assert.Equal(30, model.SketchFaceTurn, 1e-3f);
        Assert.Equal((0f, 0f, 0f), (sheet.Position.Z, sheet.Rotation.X, sheet.Rotation.Y));

        model.SnapStep = 5;
        model.DragSketchFace(new(7, -2), new(0, 0), new(4.4f, 1));
        Assert.Equal((10f, 0f), (sheet.Position.X, sheet.Position.Y));
        Assert.Equal(10f, model.SketchFaceX);

        model.SketchMovesFace = false;
        Assert.False(model.ShowManipulatorBar);
        Assert.Same(box, model.Scene.Objects.Single());
        Assert.True(box.IsSelected);
        Assert.Equal(10f, model.SketchFaceX);
        Assert.False(model.UndoCommand.CanExecute(null));
    });

    [Fact]
    public void LeavingTheSketchWithTheFaceStillHeldTakesTheSheetAway() => WithBox((model, _) =>
    {
        model.SketchSurfaceCommand.Execute(null);
        model.SketchMovesFace = true;
        model.DoneSketchCommand.Execute(null);
        Assert.False(model.SketchMovesFace || model.PanelHandles || model.HasSketchFace);
        Assert.Null(model.SketchFaceLines);
        Assert.Single(model.Scene.Objects);
    });

    /// <summary>In the part's own color, but an outline alone when the parts are shown from above, which it would hide.</summary>
    [Fact]
    public void TheFaceIsFilledInUnlessThePartsAreShownFromAbove() => WithBox((model, _) =>
    {
        model.Scene.Objects.Single().Colour = new Vector3(0.2f, 0.4f, 0.6f);
        model.SketchSurfaceCommand.Execute(null);
        Assert.Equal(new Vector3(0.2f, 0.4f, 0.6f), model.SketchFaceColour);
        var corners = model.SketchFaceSurface!;
        float area = 0;
        for (int i = 0; i < corners.Count; i += 3)
            area += Polygon2.SignedArea([corners[i], corners[i + 1], corners[i + 2]]);
        Assert.Equal(2 * 600, area, 0.1f); // which it gives doubled

        model.SketchOverParts = true;
        Assert.Null(model.SketchFaceSurface);
        Assert.NotNull(model.SketchFaceLines);
        model.SketchOverParts = false;
        Assert.NotNull(model.SketchFaceSurface);
    });
}
