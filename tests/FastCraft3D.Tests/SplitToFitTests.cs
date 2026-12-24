using System.IO;
using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>A part too big for the printer, cut into pieces that fit it and laid on plates.</summary>
public class SplitToFitTests
{
    private static Mesh At(Mesh mesh, float x, float y, float z) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));

    private static double Volume(Mesh mesh) => mesh.ComputeSignedVolume();

    private static FitResult Made(Mesh mesh, FitPieces options) => SplitToFit.Cut(mesh, SplitToFit.Plan(mesh, options)!, options);

    private static void Sound(FitResult made, FitPieces options, bool turned, string of)
    {
        var most = turned ? new Vector3(options.Largest.Y, options.Largest.X, options.Largest.Z) : options.Largest;
        foreach (var piece in made.Pieces)
        {
            var health = piece.Mesh.CheckHealth();
            Assert.True(health.IsWatertight && health.SignedVolume > 0, $"{of}: {piece.Column} {piece.Row} {piece.Level}: {health}");
            var size = piece.Mesh.ComputeBounds().Size;
            Assert.True(size.X <= most.X + 0.01f && size.Y <= most.Y + 0.01f && size.Z <= most.Z + 0.01f, $"{of}: {size} for {most}");
        }
    }

    [Fact]
    public void APartIsCutIntoAsFewPiecesAsFitAndNothingIsLost()
    {
        var beam = At(Primitives.Box(500, 60, 40), 0, 0, 20);
        var options = new FitPieces(new(190, 190, 200), Pins: false);
        var made = Made(beam, options);

        Assert.Equal(3, made.Pieces.Count);
        Assert.Equal(2, made.Seams);
        Sound(made, options, false, "beam");
        Assert.Equal(Volume(beam), made.Pieces.Sum(p => Volume(p.Mesh)), 1.0);
        Assert.Null(SplitToFit.Plan(At(Primitives.Box(180, 190, 200), 5, 5, 5), options));
        // It fits lying the other way, so there is nothing to cut.
        Assert.Null(SplitToFit.Plan(Primitives.Box(100, 280, 20), new(new(290, 110, 100))));
    }

    [Fact]
    public void PiecesAreTurnedWhereThatTakesFewer()
    {
        var plan = SplitToFit.Plan(Primitives.Box(200, 580, 20), new(new(300, 210, 100)))!;
        Assert.True(plan.Turned);
        Assert.Equal((1, 2, 1), plan.Count);
    }

    /// <summary>Every pin has its hole whole, in two pieces, and no two holes run into each other.</summary>
    [Fact]
    public void EverySeamHasPinsAndNoneIsCutByAnotherSeam()
    {
        var block = At(Primitives.Box(300, 300, 150), 0, 0, 75);
        var options = new FitPieces(new(160, 160, 80));
        var made = Made(block, options);

        Assert.Equal((8, 12, 0), (made.Pieces.Count, made.Seams, made.Bare));
        Assert.True(made.Pins >= 24, $"{made.Pins}");
        Sound(made, options, false, "block");

        double hole = Math.PI * Math.Pow(options.Diameter / 2 + options.Clearance, 2) * 2 * (options.Depth + options.Clearance);
        Assert.Equal(made.Pins * hole, Volume(block) - made.Pieces.Sum(p => Volume(p.Mesh)), made.Pins * hole * 0.03);
    }

    /// <summary>A cut in the face of a wall leaves a skin on one side of it or the other.</summary>
    [Fact]
    public void ACutKeepsClearOfTheFacesOfThePart()
    {
        // The step is just where the middle cut would go.
        var step = ManifoldCsg.Union(At(Primitives.Box(300, 60, 20), 0, 0, 10), At(Primitives.Box(150, 60, 40), -75, 0, 39))!;
        var options = new FitPieces(new(190, 190, 200));
        var plan = SplitToFit.Plan(step, options)!;
        Assert.InRange(MathF.Abs(plan.X[1]), 0.14f, 2f);
        Sound(SplitToFit.Cut(step, plan, options), options, false, "step");
    }

    [Fact]
    public void PiecesThatOnlyPassEachOtherAreNoSeamAndThinOnesAreSaidToBeBare()
    {
        // Two legs and a bridge: the cut across the legs has two seams' worth of face in one pair, and the
        // corner pieces of an L are not beside anything.
        var ell = ManifoldCsg.Union(At(Primitives.Box(300, 60, 30), 0, 0, 15), At(Primitives.Box(60, 300, 30), -120, 120, 15))!;
        var made = Made(ell, new(new(160, 160, 100)));
        Assert.Equal(3, made.Pieces.Count);
        Assert.Equal(2, made.Seams);

        var sheet = At(Primitives.Box(300, 100, 2), 0, 0, 1);
        var thin = Made(sheet, new(new(160, 160, 100)));
        Assert.Equal((2, 0, 1, 1), (thin.Pieces.Count, thin.Pins, thin.Seams, thin.Bare));
    }

    [Fact]
    public void AnythingComesApartClosed()
    {
        var random = new Random(21);
        Mesh[] shapes =
        [
            Primitives.Sphere(120, 48, 24), Primitives.Torus(110, 30, 64, 32), Primitives.Prism(100, 220, 64),
            ManifoldCsg.Subtract(Primitives.Prism(130, 180, 64), At(Primitives.Prism(122, 180, 64), 0, 0, 10))!,
            ManifoldCsg.Union(Primitives.Sphere(90, 40, 20), At(Primitives.Box(260, 40, 40), 60, 0, 0))!
        ];
        var tries = Enumerable.Range(0, 30).Select(n => (n, Turn: Matrix4x4.CreateFromYawPitchRoll(n % 3 * random.NextSingle(), n % 2 * random.NextSingle(), random.NextSingle()),
            Options: new FitPieces(new(110 + random.Next(110), 110 + random.Next(110), 110 + random.Next(130)), n % 4 != 0, 3 + random.Next(6), 4 + random.Next(8), 0.1f * random.Next(4)))).ToList();
        Parallel.ForEach(tries, new ParallelOptions { MaxDegreeOfParallelism = 4 }, one =>
        {
            var (n, turn, options) = one;
            var mesh = MeshTransform.Transformed(shapes[n % shapes.Length], turn);
            if (SplitToFit.Plan(mesh, options) is not { } plan) return;
            var made = SplitToFit.Cut(mesh, plan, options);
            Sound(made, options, plan.Turned, $"{n}: {options}");
            if (!options.Pins) Assert.Equal(Volume(mesh), made.Pieces.Sum(p => Volume(p.Mesh)), Volume(mesh) * 0.001);
        });
    }

    /// <summary>A wall 8 mm thick has room for a 5 mm pin, though not for the 3 mm round it that a pin has elsewhere.</summary>
    [Fact]
    public void AThinWallHasPinsToo()
    {
        var cup = ManifoldCsg.Subtract(Primitives.Prism(130, 180, 64), At(Primitives.Prism(122, 180, 64), 0, 0, 10))!;
        var options = new FitPieces(new(140, 140, 100));
        var made = Made(cup, options);
        Assert.Equal((8, 12, 0), (made.Pieces.Count, made.Seams, made.Bare));
        Sound(made, options, false, "cup");
    }

    [Fact]
    public void FootprintsArePackedOnPlatesWithoutTouching()
    {
        var random = new Random(3);
        for (int n = 0; n < 200; n++)
        {
            var plate = new Vector2(150 + random.Next(200), 150 + random.Next(200));
            var sizes = Enumerable.Range(0, 1 + random.Next(20)).Select(_ => new Vector2(5 + random.Next((int)plate.X - 5), 5 + random.Next((int)plate.Y - 5))).ToList();
            var places = PlatePacking.Lay(sizes, plate);
            var boxes = places.Select((p, i) => (p.Plate, p.Middle, Half: (p.Turned ? new Vector2(sizes[i].Y, sizes[i].X) : sizes[i]) / 2)).ToList();
            for (int i = 0; i < boxes.Count; i++)
            {
                Assert.True(MathF.Abs(boxes[i].Middle.X) + boxes[i].Half.X <= plate.X / 2 + 0.01f && MathF.Abs(boxes[i].Middle.Y) + boxes[i].Half.Y <= plate.Y / 2 + 0.01f);
                for (int j = 0; j < i; j++)
                {
                    var apart = Vector2.Abs(boxes[i].Middle - boxes[j].Middle) - boxes[i].Half - boxes[j].Half;
                    Assert.True(boxes[i].Plate != boxes[j].Plate || apart.X > 4.99f || apart.Y > 4.99f, $"{n}: {i} and {j}");
                }
            }
            Assert.Equal(Enumerable.Range(0, places.Max(p => p.Plate) + 1), places.Select(p => p.Plate).Distinct().Order());
        }

        // Alike, they go in order.
        Assert.Equal([0, 1, 2], PlatePacking.Lay(Enumerable.Repeat(new Vector2(180, 150), 3).ToList(), new(200, 200)).Select(p => p.Plate));

        // Four quarters of a plate go on one.
        Assert.All(PlatePacking.Lay(Enumerable.Repeat(new Vector2(95, 95), 4).ToList(), new(200, 200)), p => Assert.Equal(0, p.Plate));
    }

    private static void Sta(Action body)
    {
        Exception? fault = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { fault = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }

    private static SceneObject Box(string name, float x, float y, float z, Vector3 at, int plate) => new(name, Primitives.Box(x, y, z)) { Position = at, Plate = plate };

    /// <summary>Laid out to print, and one press from being the part again, to see which piece is which.</summary>
    [Fact]
    public void ThePiecesLieOnTheirPlatesAndReassemblePutsThePartBackUp() => Sta(() =>
    {
        var model = new MainViewModel();
        float wide = model.PlateWidth * 2.4f;
        var source = new SceneObject("Shelf", Primitives.Box(wide, 80, 30)) { Position = new(20, 10, 15), Filament = 2 };
        model.Scene.Objects.Add(source);
        var whole = source.WorldBounds;
        var options = new FitPieces(new(model.PlateWidth - 10, model.PlateDepth - 10, model.PlateHeight));
        model.LayOut(source, Made(source.ToWorldMesh(), options), options);

        var pieces = model.Scene.Objects.Where(o => !o.Name.EndsWith("pins")).ToList();
        Assert.Equal(["Shelf A1", "Shelf B1", "Shelf C1"], pieces.Select(o => o.Name));
        Assert.All(model.Scene.Objects, o =>
        {
            var box = o.WorldBounds;
            float middle = (o.Plate - 1) * (model.PlateWidth + 20);
            Assert.Equal(0f, box.Min.Z, 0.001f);
            Assert.True(box.Min.X >= middle - model.PlateWidth / 2 && box.Max.X <= middle + model.PlateWidth / 2, $"{o.Name} on plate {o.Plate}: {box.Min.X} to {box.Max.X}");
            Assert.Equal(2, o.Filament);
        });

        Assert.True(model.ReassembleCommand.CanExecute(null));
        model.ReassembleCommand.Execute(null);
        var back = pieces.Select(o => o.WorldBounds).Aggregate((a, b) => a.Union(b));
        Assert.True(Vector3.Distance(whole.Min, back.Min) < 0.01f && Vector3.Distance(whole.Max, back.Max) < 0.01f, $"{back.Min} {back.Max}");

        model.UndoCommand.Execute(null);
        model.UndoCommand.Execute(null);
        Assert.Same(source, Assert.Single(model.Scene.Objects));
    });

    /// <summary>Plates after the first stand beside it on the screen, and a slicer has only the one.</summary>
    [Fact]
    public void APlatesFileHasItsPartsOnThePlate()
    {
        var far = new List<SceneObject> { Box("a", 50, 50, 20, new(600, 40, 10), 3), Box("b", 30, 30, 20, new(660, 40, 10), 3) };
        var by = ExportComposer.OntoPlate(far, 200, 200);
        var whole = ExportComposer.MergeForStl(far, by: by).ComputeBounds();
        Assert.Equal((0f, 0f, 0f), (MathF.Round(whole.Center.X, 3), MathF.Round(whole.Center.Y, 3), MathF.Round(whole.Min.Z, 3)));
        var parts = ExportComposer.ComposeForObj(far, by: by);
        Assert.Equal(60, parts[1].Mesh.ComputeBounds().Center.X - parts[0].Mesh.ComputeBounds().Center.X, 0.01);

        // What is on it already stays where it was put.
        Assert.Equal(Vector3.Zero, ExportComposer.OntoPlate([Box("c", 50, 50, 20, new(70, -70, 10), 1)], 200, 200));
    }

    [Fact]
    public void PrintCheckJudgesEachPlateByItself()
    {
        PrintAnswer Fits(params SceneObject[] parts) => PrintCheck.Of(parts.Select(PrintPart.Of).ToList(), new(200, 200, 200), 45, mm => $"{mm:0.#} mm")
            .Answers.Single(a => a.Concern == PrintConcern.Fits);

        var here = Box("here", 150, 150, 20, new(0, 0, 10), 1);
        Assert.Equal(PrintState.Good, Fits(here, Box("there", 150, 150, 20, new(220, 0, 10), 2)).State);
        // All on one plate, that is off its edge.
        Assert.Equal(PrintState.Bad, Fits(here, Box("there", 150, 150, 20, new(220, 0, 10), 1)).State);
        var crowded = Fits(here, Box("one", 150, 150, 20, new(220, 0, 10), 2), Box("two", 150, 150, 20, new(400, 0, 10), 2));
        Assert.Equal(PrintState.Bad, crowded.State);
        Assert.Contains("plate 2", crowded.Said);
        Assert.Contains("too big", Fits(here, Box("huge", 250, 250, 20, new(300, 0, 10), 2)).Said);
    }
}
