using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Whether the plate will print, in one place: nothing wrong goes unsaid, and what is right is not nagged about.</summary>
public class PrintCheckTests
{
    private static SceneObject Box(string name, float x, float y, float bottom, float w = 20, float d = 20, float h = 20) =>
        new(name, Primitives.Box(w, d, h)) { Position = new Vector3(x, y, bottom + h / 2) };

    private static PrintCheck Check(params SceneObject[] parts) =>
        PrintCheck.Of(parts.Select(PrintPart.Of).ToList(), new Vector3(200, 200, 200), 45f, mm => $"{mm:0.##} mm");

    private static PrintAnswer Of(PrintCheck check, PrintConcern concern) => check.Answers.Single(a => a.Concern == concern);

    [Fact]
    public void ACubeOnThePlateIsReadyAndAnEmptyPlateHasNothingToSay()
    {
        var check = Check(Box("Cube", 0, 0, 0));
        Assert.Equal(PrintState.Good, check.State);
        Assert.Equal(4, check.Answers.Count);
        Assert.All(check.Answers, a => Assert.Empty(a.Parts));
        Assert.Empty(check.Lifts);

        Assert.Empty(Check().Answers);
    }

    [Fact]
    public void SmallOverhangsAreNotNaggedAboutUnlessAskedFor()
    {
        var part = new SceneObject("Sign", FastCraft3D.Generators.Shapes.Union([
            FastCraft3D.Generators.Shapes.Box(0, 0, 0, 5, 40, 30), FastCraft3D.Generators.Shapes.Box(4, 5, 20, 6, 35, 25)]));
        PrintAnswer Said(float line) => Of(PrintCheck.Of([PrintPart.Of(part)], new(200, 200, 200), 45f, mm => $"{mm:0.##} mm", line: line), PrintConcern.Overhangs);

        Assert.Equal(PrintState.Good, Said(0.4f).State);
        Assert.Contains("A small overhang prints as it is.", Said(0.4f).Said);
        Assert.Equal(PrintState.Look, Said(0f).State);
    }

    [Fact]
    public void AnOpenPartAndOneInsideOutAreBothSaid()
    {
        var box = Primitives.Box(20, 20, 20);
        var open = new SceneObject("Open", new Mesh(box.Positions, box.Indices.Skip(3))) { Position = new Vector3(-40, 0, 10) };
        var turned = new SceneObject("Turned", new Mesh(box.Positions, box.Indices.AsEnumerable().Reverse())) { Position = new Vector3(40, 0, 10) };

        var answer = Of(Check(open, Box("Sound", 0, 0, 0), turned), PrintConcern.Closed);

        Assert.Equal(PrintState.Bad, answer.State);
        Assert.Equal([open, turned], answer.Parts);

        // One that is mirrored is turned the right way round as it is placed, and is as sound as any.
        var mirrored = Box("Mirrored", 0, 0, 0);
        mirrored.Scale = new Vector3(-1, 1, 1);
        Assert.Equal(PrintState.Good, Check(mirrored).State);
    }

    [Fact]
    public void ARoofOnItsWallsIsNotInTheAirButALampAboveThemIs()
    {
        SceneObject walls = Box("Walls", 0, 0, 0), roof = Box("Roof", 0, 0, 20, h: 5), chimney = Box("Chimney", 0, 0, 25, 4, 4, 6);
        Assert.Equal(PrintState.Good, Of(Check(walls, roof, chimney), PrintConcern.OnPlate).State);

        var lamp = Box("Lamp", 0, 0, 40, 5, 5, 5);
        var answer = Of(Check(chimney, roof, walls, lamp), PrintConcern.OnPlate);
        Assert.Equal(PrintState.Look, answer.State);
        Assert.Equal([lamp], answer.Parts);
        Assert.Contains("40 mm", answer.Said);
    }

    /// <summary>Boxes that overlap are not parts that touch: a ball beside a leaning rod.</summary>
    [Fact]
    public void WhetherSomethingRestsOnAnotherIsMeasuredOnThePartsAndNotTheirBoxes()
    {
        var leaning = new SceneObject("Rod", Primitives.Box(4, 4, 80)) { Rotation = new Vector3(0, 45, 0) };
        leaning.Position = leaning.Position with { Z = leaning.Position.Z - leaning.WorldBounds.Min.Z };
        var ball = new SceneObject("Ball", Primitives.Create(PrimitiveKind.Sphere, segments: 32)) { Position = new Vector3(-18, 0, 45) };

        Assert.Equal([ball], Of(Check(leaning, ball), PrintConcern.OnPlate).Parts);
    }

    /// <summary>A bearing cast into a block touches none of its surface, and is not loose in the air either.</summary>
    [Fact]
    public void APartWhollyInsideAnotherIsHeldByIt() =>
        Assert.Equal(PrintState.Good, Of(Check(Box("Block", 0, 0, 0), Box("Core", 0, 0, 7, 6, 6, 6)), PrintConcern.OnPlate).State);

    [Fact]
    public void WhatIsBelowThePlateIsLiftedWithWhatStandsOnIt()
    {
        SceneObject walls = Box("Walls", 0, 0, -3), roof = Box("Roof", 0, 0, 17, h: 5), other = Box("Other", 50, 0, 0);

        var check = Check(walls, roof, other);

        var answer = Of(check, PrintConcern.OnPlate);
        Assert.Equal(PrintState.Bad, answer.State);
        Assert.Equal([walls], answer.Parts);
        Assert.Contains("3 mm below", answer.Said);
        Assert.Equal(2, check.Lifts.Count);
        Assert.Equal(3f, check.Lifts[walls], 3);
        Assert.Equal(3f, check.Lifts[roof], 3);
    }

    [Fact]
    public void AnAssemblyOffThePlateGoesToItAsOneAndALockedPartStaysPut()
    {
        var set = new Assembly("Set");
        SceneObject box = Box("Box", 0, 0, 10), lid = Box("Lid", 0, 0, 45, h: 3), stuck = Box("Stuck", 60, 0, 5);
        box.Assembly = lid.Assembly = set;
        stuck.IsLocked = true;

        var check = Check(box, lid, stuck);

        Assert.Equal(3, Of(check, PrintConcern.OnPlate).Parts.Count);
        Assert.Equal(-10f, check.Lifts[box], 3);
        Assert.Equal(-10f, check.Lifts[lid], 3);
        Assert.False(check.Lifts.ContainsKey(stuck));
    }

    [Theory]
    [InlineData(0, 0, 0, 200, 200, 200, PrintState.Good, "Inside")]
    [InlineData(95, 0, 0, 20, 20, 20, PrintState.Bad, "5 mm off the edge")]
    [InlineData(0, 0, 0, 250, 20, 20, PrintState.Bad, "too big")]
    [InlineData(0, 0, 0, 20, 20, 210, PrintState.Bad, "too big")]
    [InlineData(0, 0, 190, 20, 20, 20, PrintState.Bad, "210 mm up")]
    public void WhatDoesNotFitThePrinterSaysHow(float x, float y, float z, float w, float d, float h, PrintState state, string says)
    {
        var answer = Of(Check(Box("Part", x, y, z, w, d, h)), PrintConcern.Fits);
        Assert.Equal(state, answer.State);
        Assert.Contains(says, answer.Said);
    }

    [Fact]
    public void OverhangsAreWorthALookAndNotInTheWay()
    {
        var cone = new SceneObject("Cone", Primitives.Create(PrimitiveKind.Cone, segments: 48)) { Rotation = new Vector3(180, 0, 0) };
        cone.Position = cone.Position with { Z = cone.Position.Z - cone.WorldBounds.Min.Z };
        cone.Scale = new Vector3(3, 3, 1);
        cone.Position = cone.Position with { Z = cone.Position.Z - cone.WorldBounds.Min.Z };

        var check = Check(cone);

        Assert.Equal([cone], Of(check, PrintConcern.Overhangs).Parts);
        Assert.Equal(PrintState.Look, check.State);
    }

    /// <summary>Two letters' worth of blocks raised from a plaque as a part of their own, sunk a hair into it as Emboss leaves them.</summary>
    private static (SceneObject Plaque, SceneObject Letters) Raised(float lift = -0.02f)
    {
        var letters = FastCraft3D.Generators.Shapes.Union([
            FastCraft3D.Generators.Shapes.Box(-15, -4, 5 + lift, -5, 4, 6), FastCraft3D.Generators.Shapes.Box(5, -4, 5 + lift, 15, 4, 6)]);
        return (Box("Plaque", 0, 0, 0, 40, 20, 5), new SceneObject("Letters", letters));
    }

    [Fact]
    public void WhatLiesOnAnotherPartWantsNoSupport()
    {
        var (plaque, letters) = Raised();
        Assert.Equal(PrintState.Good, Of(Check(plaque, letters), PrintConcern.Overhangs).State);

        // By themselves in the air they do, and half a millimeter over it, and past its edge.
        Assert.Equal([letters], Of(Check(letters), PrintConcern.Overhangs).Parts);
        var (under, above) = Raised(0.5f);
        Assert.Equal([above], Of(Check(under, above), PrintConcern.Overhangs).Parts);
        letters.Position = letters.Position with { X = letters.Position.X + 12 };
        Assert.Equal([letters], Of(Check(plaque, letters), PrintConcern.Overhangs).Parts);
    }

    [Fact]
    public void ALidOnItsRimStillHangsOverTheBox()
    {
        var box = new SceneObject("Box", FastCraft3D.Generators.Shapes.Subtract(FastCraft3D.Generators.Shapes.Box(-30, -30, 0, 30, 30, 20), FastCraft3D.Generators.Shapes.Box(-28, -28, 2, 28, 28, 21)));
        Assert.Equal(["Lid"], Of(Check(box, Box("Lid", 0, 0, 20, 60, 60, 2)), PrintConcern.Overhangs).Parts.Select(p => p.Name));
    }

    [Fact]
    public void AShortBridgeIsGoodAndSaidAndALongOneIsWorthALook()
    {
        PrintAnswer Doorway(float wide)
        {
            var mesh = FastCraft3D.Generators.Shapes.Subtract(FastCraft3D.Generators.Shapes.Box(-30, -5, 0, 30, 5, 30),
                FastCraft3D.Generators.Shapes.Box(-wide / 2, -6, -1, wide / 2, 6, 20));
            return Of(Check(new SceneObject("Gate", mesh)), PrintConcern.Overhangs);
        }

        var low = Doorway(8);
        Assert.Equal(PrintState.Good, low.State);
        Assert.Contains("A bridge of 8 mm is short enough to print", low.Said);

        var wide = Doorway(40);
        Assert.Equal(PrintState.Look, wide.State);
        Assert.Contains("The longest bridge is 40 mm, over the 10 mm allowed", wide.Said);
    }

    [Fact]
    public void ASlitNarrowerThanAPrintedLineIsNoBridgeToTellOf()
    {
        Mesh Slit(Mesh from, float x, float wide) => FastCraft3D.Generators.Shapes.Subtract(from,
            FastCraft3D.Generators.Shapes.Box(x - wide / 2, -6, -1, x + wide / 2, 6, 20));
        var block = FastCraft3D.Generators.Shapes.Box(-30, -5, 0, 30, 5, 30);

        var slits = Of(Check(new SceneObject("Gate", Slit(Slit(block, -20, 0.05f), 20, 0.05f))), PrintConcern.Overhangs);
        Assert.Equal(PrintState.Good, slits.State);
        Assert.DoesNotContain("bridge", slits.Said);

        var both = Of(Check(new SceneObject("Gate", Slit(Slit(block, -20, 0.05f), 10, 8f))), PrintConcern.Overhangs);
        Assert.Contains("A bridge of 8 mm is short enough to print", both.Said);
    }

    // --- The panel ---------------------------------------------------------------------------

    /// <summary>With the window's thread running, as the check goes away from it and comes back.</summary>
    private static void WithModel(Func<MainViewModel, Task> body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await body(new MainViewModel { LeavesTheComputerAlone = true }); }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static async Task Until(Func<bool> so)
    {
        for (int i = 0; i < 200 && !so(); i++) await Task.Delay(25);
        Assert.True(so());
    }

    /// <summary>A post with a wide top on it: a table on its foot, needing support until it is turned over.</summary>
    private static Mesh Table(float wide) => FastCraft3D.Generators.Shapes.Union([
        FastCraft3D.Generators.Shapes.Box(-5, -5, 0, 5, 5, 30), FastCraft3D.Generators.Shapes.Box(-wide / 2, -wide / 2, 29, wide / 2, wide / 2, 35)]);

    [Fact]
    public void WhatIsSaidOfOverhangsFollowsThePart() => WithModel(async model =>
    {
        var table = new SceneObject("Table", Table(40));
        model.Scene.Objects.Add(table);
        model.ShowOverhangs = true;
        await Until(() => model.BetterFaceNote.Contains("15 cm\u00b2 less"));
        Assert.StartsWith("15 cm\u00b2", model.Status);

        // A bigger top: a bigger figure, in the panel and on the status line it still stands on.
        model.Undo.Execute(new FastCraft3D.Model.Commands.ReshapeCommand("Widen", table, table.Mesh, Table(60)));
        await Until(() => model.BetterFaceNote.Contains("35 cm\u00b2 less"));
        Assert.StartsWith("35 cm\u00b2", model.Status);

        // What a command had to say is not written over.
        model.UndoCommand.Execute(null);
        model.Status = "Something else";
        await Until(() => model.BetterFaceNote.Contains("15 cm\u00b2 less"));
        Assert.Equal("Something else", model.Status);

        // Two parts are not turned as one, and a hidden one is not looked at.
        var cube = Box("Cube", 60, 0, 0);
        model.Scene.Objects.Add(cube);
        await Until(() => !model.HasBetterFaceNote);
        cube.IsSelected = true;
        model.HideSelectionCommand.Execute(null);
        await Until(() => model.BetterFaceNote.Contains("15 cm\u00b2 less"));

        // Turned over, nothing leans out and there is nothing to gain.
        var over = MeshTransform.Transformed(Table(40), Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, 35));
        model.Undo.Execute(new FastCraft3D.Model.Commands.ReshapeCommand("Turn", table, table.Mesh, over));
        await Until(() => !model.HasBetterFaceNote);
    });

    [Fact]
    public void ThePanelLooksAgainAfterEveryChangeAndPutsRightWhatItFinds() => WithModel(async model =>
    {
        model.IsPrintCheckOpen = true;
        await Until(() => model.PrintVerdict.Contains("nothing on the plate"));

        var cube = Box("Cube", 0, 0, -4);
        model.Scene.Objects.Add(cube);
        await Until(() => model.PrintVerdict.StartsWith("Not ready"));
        var row = model.PrintRows.Single(r => r.Title == "On the plate");
        Assert.True(row.HasFix && row.HasParts);

        row.DoFix.Execute(null);
        Assert.Equal(0f, cube.WorldBounds.Min.Z, 3);
        await Until(() => model.PrintVerdict == "Ready to print.");
        Assert.All(model.PrintRows, r => Assert.False(r.HasFix || r.HasParts));

        model.UndoCommand.Execute(null);
        await Until(() => model.PrintVerdict.StartsWith("Not ready"));

        cube.IsSelected = true;
        model.HideSelectionCommand.Execute(null);
        await Until(() => model.PrintVerdict.Contains("One hidden part"));

        model.ShowAllCommand.Execute(null);
        model.PlateWidth = 20;
        model.PlateDepth = 20;
        await Until(() => model.PrintRows.Any(r => r.Title == "Fits the printer" && r.State == PrintState.Good));

        model.IsPrintCheckOpen = false;
        Assert.Empty(model.PrintRows);
    });

    [Fact]
    public void ItsRepairMendsThePartsItNamedInsideOutOnesToo() => WithModel(async model =>
    {
        var box = Primitives.Box(20, 20, 20);
        model.Scene.Objects.Add(Box("Sound", 40, 0, 0));
        model.Scene.Objects.Add(new SceneObject("Turned", new Mesh(box.Positions, box.Indices.AsEnumerable().Reverse())) { Position = new Vector3(0, 0, 10) });
        model.IsPrintCheckOpen = true;
        await Until(() => model.PrintRows.Any(r => r.Title == "Closed" && r.State == PrintState.Bad));

        model.PrintRows.Single(r => r.Title == "Closed").DoFix.Execute(null);

        await Until(() => model.PrintVerdict == "Ready to print.");
        Assert.All(model.Scene.Objects, o => Assert.False(o.Health.IsInsideOut));
    });
}
