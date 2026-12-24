using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Organisers;
using FastCraft3D.Generators.Boxes;
using FastCraft3D.Generators.Clips;
using FastCraft3D.Generators.Fasteners;
using FastCraft3D.Generators.Mechanisms;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Geometry.Motion;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// What each generator in the library promises beyond what the sweep holds every one of them to:
/// the ratio a train comes to, the sizes a standard fixes, the motion a mechanism makes.
/// </summary>
public class LibraryGeneratorTests
{
    private static Vector2[] Square(float x0, float y0, float x1, float y1) =>
        [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    [Fact]
    public void AnArmTurningIntoASliderPushesItAlongItsTrack()
    {
        // An arm along plus X from the origin, and a block beside its path that may only slide in X.
        var arm = PlanarBody.Turning("arm", Vector2.Zero, new PlanarLoop(0, Square(0, -1, 20, 1)));
        var block = PlanarBody.Sliding("block", Vector2.UnitX, new PlanarLoop(0, Square(5, 3, 9, 7)));

        var run = PlanarMotion.Drive([arm, block], 0, 0.25);

        // The arm, turning anticlockwise, sweeps up and to the left through where the block was.
        Assert.False(run.Jammed);
        Assert.True(run.Final[1] < -1, $"the block moved {run.Final[1]:0.##} mm");
    }

    [Fact]
    public void AnArmThatMeetsAWallJams()
    {
        var arm = PlanarBody.Turning("arm", Vector2.Zero, new PlanarLoop(0, Square(0, -1, 20, 1)));
        var wall = PlanarBody.Standing("wall", new PlanarLoop(0, Square(5, 3, 30, 5)));

        var run = PlanarMotion.Drive([arm, wall], 0, 0.25);

        Assert.True(run.Jammed);
        Assert.Contains("wall", run.Jam);
    }

    [Fact]
    public void ASolidCutAcrossGivesItsOutline()
    {
        var loops = Sections.At(Primitives.Box(10, 20, 30), 0f);

        var loop = Assert.Single(loops);
        Assert.Equal(200f, MathF.Abs(Polygon2.SignedArea(loop.ToList())) / 2f, 1);
    }

    [Fact]
    public void GridfinityKeepsToThePublishedSizes()
    {
        Assert.Equal((42f, 7f, 4.75f), (GridfinitySpec.Pitch, GridfinitySpec.HeightUnit, GridfinitySpec.FootHeight));
        Assert.Equal(41.5f, GridfinitySpec.Foot[^1].Width);

        var bin = new GridfinityBin();
        var made = bin.Make(bin.Default with { UnitsX = 2, UnitsY = 1, Units = 3 }, Printer.Default);
        var size = Assert.Single(made.Parts).Mesh.ComputeBounds().Size;

        Assert.Equal((83.5f, 41.5f, 21f), (MathF.Round(size.X, 2), MathF.Round(size.Y, 2), MathF.Round(size.Z, 2)));
    }

    /// <summary>
    /// A bin standing in its plate has the quarter of a millimetre round it that the system is made
    /// for. The pocket was as wide as the foot - the bin's own outside taken for the cell's - and a bin
    /// printed a twentieth fat did not go in; the sizes alone, checked one by one, had looked right.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    public void AGridfinityBinGoesIntoItsBaseplateWithAQuarterMillimetreToSpare(int across, int deep)
    {
        var bin = Assert.Single(new GridfinityBin().Make(new GridfinityBin.Settings(across, deep, 3), Printer.Default).Parts).Mesh;
        var plate = Assert.Single(new GridfinityBaseplate().Make(new GridfinityBaseplate.Settings(across, deep), Printer.Default).Parts).Mesh;

        // Sideways, whichever way it is pushed: under the bin there is only the tenth the system leaves.
        float Pushed(float x, float y) => MeshDistance.Between(MeshTransform.Transformed(bin, Matrix4x4.CreateTranslation(x, y, 0)), plate)!.Value.Distance;
        Assert.True(Pushed(0, 0) > 0.08f);
        foreach (var (x, y) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
        {
            Assert.True(Pushed(x * 0.24f, y * 0.24f) > 0f);
            Assert.Equal(0f, Pushed(x * 0.27f, y * 0.27f));
        }
        Assert.Equal(across * 42f, plate.ComputeBounds().Size.X, 3);

        // The published pocket: 36.3 mm across at the bottom, 37.7 where it is upright.
        Assert.Equal([(0f, 36.3f), (0.7f, 37.7f), (2.5f, 37.7f)], GridfinitySpec.Pocket.Take(3).Select(p => (p.Z, p.Width)));
    }

    /// <summary>
    /// Pushed over to one side, a sliding lid is still in the groove on the other: lifted there it meets
    /// the wall. With a wall of 0.8 mm, or a fit of 0.4, it came straight out, and nothing was said.
    /// </summary>
    [Fact]
    public void ASlidingLidIsHeldHoweverItIsPushedOrIsRefusedWithTheWallItWants()
    {
        var maker = new LiddedBox();
        LiddedBox.Settings Sliding(float wall, float fit) => new(Wall: wall, Fit: fit, Lid: LidKind.Sliding);

        foreach (var s in new[] { Sliding(1.4f, 0.2f), Sliding(1.6f, 0.2f), Sliding(2.2f, 0.4f), Sliding(0.8f, 0.05f) })
        {
            var made = maker.Make(s, Printer.Default);
            Assert.True(made.Refusal is null, made.Refusal);
            Mesh Put(GeneratedPart p, float x, float z) =>
                MeshTransform.Transformed(p.Mesh, (p.Assembled ?? Matrix4x4.Identity) * Matrix4x4.CreateTranslation(x, 0, z));

            var box = Put(made.Parts[0], 0, 0);
            Assert.True(MeshDistance.Between(box, Put(made.Parts[1], s.Fit * 0.95f, 0))!.Value.Distance > 0);
            Assert.Equal(0f, MeshDistance.Between(box, Put(made.Parts[1], s.Fit * 0.95f, s.Fit + 0.3f))!.Value.Distance);
        }

        Assert.Contains("1.4 mm or more", maker.Make(Sliding(0.8f, 0.2f), Printer.Default).Refusal);
        Assert.Contains("2.2 mm or more", maker.Make(Sliding(1.6f, 0.4f), Printer.Default).Refusal);

        // Chosen in the panel, it brings the wall with it, whatever fit the printer has given the box.
        var loose = new Printer(0.4f, 0.2f, 0.4f);
        var start = maker.Defaults(loose);
        var chosen = maker.Adjusted(start, maker.Shape.With(start, "Lid", LidKind.Sliding), "Lid");
        Assert.Null(maker.Make(chosen, loose).Refusal);
        Assert.Equal(2.2f, ((LiddedBox.Settings)chosen).Wall, 3);
    }

    [Theory]
    [InlineData(3f, 4, 3)]
    [InlineData(30f, 8, 3)]
    [InlineData(30f, 12, 10)]
    public void ATraysDividersStayInsideItsRoundCorners(float radius, int across, int deep)
    {
        var tray = Assert.Single(new DividedTray().Make(new DividedTray.Settings(Radius: radius, Columns: across, Rows: deep), Printer.Default).Parts).Mesh;
        var outline = Shapes.Prism(Shapes.RoundedRect(120.02f, 80.02f, radius + 0.01f), -1, 100);

        double inside = FastCraft3D.Geometry.Csg.ManifoldCsg.Intersect(tray, outline)!.ComputeSignedVolume();
        Assert.Equal(tray.ComputeSignedVolume(), inside, 0.5);
        Assert.Single(MeshComponents.Split(tray));
    }

    /// <summary>
    /// The way up the cabinet prints there is nothing over air: it was printed standing, each shelf a
    /// bridge a hand wide. Put together it stands, with each drawer in its slot and clear of it.
    /// </summary>
    [Fact]
    public void ACabinetPrintsWithNoShelfInTheAirAndStandsUpWithItsDrawers()
    {
        var made = new Drawers().Make(new Drawers.Settings(), Printer.Default);
        var cabinet = made.Parts.Single(p => p.Role == "cabinet");

        double over = 0;
        for (int t = 0; t < cabinet.Mesh.Indices.Count; t += 3)
        {
            Vector3 a = cabinet.Mesh.Positions[cabinet.Mesh.Indices[t]], b = cabinet.Mesh.Positions[cabinet.Mesh.Indices[t + 1]], c = cabinet.Mesh.Positions[cabinet.Mesh.Indices[t + 2]];
            var way = Vector3.Cross(b - a, c - a);
            if (way.Z < -0.7f * way.Length() && MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) > 0.1f) over += way.Length() / 2;
        }
        Assert.Equal(0, over, 1.0);

        Mesh Together(GeneratedPart p) => MeshTransform.Transformed(p.Mesh, p.Assembled ?? Matrix4x4.Identity);
        var stands = Together(cabinet).ComputeBounds();
        Assert.Equal((100f, 100f, 90f), (MathF.Round(stands.Size.X, 2), MathF.Round(stands.Size.Y, 2), MathF.Round(stands.Size.Z, 2)));
        foreach (var drawer in made.Parts.Where(p => p != cabinet))
        {
            var at = Together(drawer);
            Assert.True(at.ComputeBounds().Min.Z > stands.Min.Z && at.ComputeBounds().Max.Z < stands.Max.Z);
            // Lifted off its shelf by a hair, it touches nothing.
            Assert.True(MeshDistance.Between(Together(cabinet), MeshTransform.Transformed(at, Matrix4x4.CreateTranslation(0, 0, 0.1f)))!.Value.Distance > 0.05f);
        }
    }

    /// <summary>A coin as deep as its pocket has no edge to get it out by, and the preset made just that.</summary>
    [Fact]
    public void EveryPresetOfTheBatteryHolderLeavesSomethingToTakeTheCellBy()
    {
        foreach (var s in new BatteryHolder().Presets.Select(p => (BatteryHolder.Settings)p.Settings))
            Assert.True(BatteryHolder.Size(s.Cell).Length * (1 - s.Depth / 100f) >= 1f, $"{s.Cell} at {s.Depth}%");
    }

    /// <summary>PETG came out as "P e t g" and AA as "A a": a name was taken apart at each capital.</summary>
    [Fact]
    public void NamesInCapitalsAreLeftWhole()
    {
        var labels = GeneratorRegistry.All.SelectMany(g => g.Parameters).SelectMany(p => p.Choices).Select(c => c.Label).ToList();

        Assert.DoesNotContain(labels, l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\w( \w)+$"));
        Assert.DoesNotContain(labels, l => System.Text.RegularExpressions.Regex.IsMatch(l, "[a-z][A-Z]|[A-Z][A-Z][a-z]"));
        Assert.Superset(new HashSet<string> { "PLA", "PETG", "ABS", "AA", "AAA", "Lid and sides", "Hole cutter", "D shaft" }, labels.ToHashSet());
    }

    [Theory]
    [InlineData(12f, 2)]
    [InlineData(50f, 3)]
    [InlineData(5.5f, 1)]
    public void AGearTrainComesWithinAPercentOfTheRatioAsked(float ratio, int stages)
    {
        var train = new GearTrain();
        var settings = train.Default with { Ratio = ratio, Stages = stages, Largest = 80 };

        double made = GearTrain.Teeth(settings).Aggregate(1.0, (r, b) => r * b / settings.Pinion);
        Assert.InRange(made, ratio * 0.99, ratio * 1.01);
    }

    [Fact]
    public void APlanetarySetWhoseTeethDoNotShareOutSaysWhatSunWould()
    {
        var set = new Planetary();
        var made = set.Make(set.Default with { Sun = 13, Planet = 12, Planets = 3 }, Printer.Default);

        Assert.Empty(made.Parts);
        Assert.Contains("Try a sun of", made.Refusal);
    }

    [Fact]
    public void ASnapFitBentPastWhatItsMaterialTakesIsRefused()
    {
        var snap = new SnapFit();
        var made = snap.Make(snap.Default with { Material = Material.PLA, Length = 8, Thickness = 3, Hook = 2 }, Printer.Default);

        Assert.Empty(made.Parts);
        Assert.Contains("past what PLA takes", made.Refusal);
    }

    [Fact]
    public void AGenevaWheelStepsOneSlotForEachTurnOfItsDriver()
    {
        var geneva = new Geneva();
        var made = geneva.Make(geneva.Default with { Slots = 6 }, Printer.Default);

        Assert.Null(made.Refusal);
        Assert.Equal(2, made.Parts.Count);
        Assert.Contains(made.Notes, n => n.Contains("steps 60 degrees"));
    }

    [Fact]
    public void AFourBarWithTheShortestCrankIsACrankRocker()
    {
        var linkage = new FourBar();
        Assert.StartsWith("A crank-rocker", FourBar.Kind(linkage.Default));
        Assert.StartsWith("No link turns", FourBar.Kind(linkage.Default with { Ground = 100, Crank = 40, Coupler = 45, Rocker = 50 }));
    }

    [Fact]
    public void ACamLiftsItsFollowerByTheRiseAskedAndNoMore()
    {
        var cam = new Cam();
        var s = cam.Default with { Follower = FollowerKind.Flat, Base = 20, Rise = 8 };

        Assert.Equal(0, Cam.Motion(s, 0).Lift, 6);
        Assert.Equal(8, Cam.Motion(s, (s.RiseAngle + s.Dwell / 2) * Math.PI / 180).Lift, 6);

        var part = Assert.Single(cam.Make(s, Printer.Default).Parts, p => p.Role == "cam");
        var profile = MeshTransform.Transformed(part.Mesh, part.Assembled!.Value);
        float reach = profile.Positions.Max(p => new Vector2(p.X, p.Y).Length());
        Assert.Equal(28f, reach, 0);
    }

    [Fact]
    public void ACrankSliderOnItsAxisStrokesTwiceTheCrank()
    {
        var slider = new CrankSlider();
        Assert.Equal(40, CrankSlider.Stroke(slider.Default with { Crank = 20, Offset = 0 }), 1);
    }

    [Fact]
    public void ANewInsertGoesClearOfWhatIsAlreadyOnThePlate()
    {
        var size = new Vector2(64, 64);
        Assert.Equal(Vector2.Zero, FastCraft3D.Model.BedPlacement.Clear(size, [], 200, 200));

        bool Apart(Vector2 c, Bounds b) => c.X - 32 >= b.Max.X || c.X + 32 <= b.Min.X || c.Y - 32 >= b.Max.Y || c.Y + 32 <= b.Min.Y;

        // Room on the plate beside a smaller part: it goes there.
        var small = new Bounds(new Vector3(-20, -20, 0), new Vector3(20, 20, 8));
        var clear = FastCraft3D.Model.BedPlacement.Clear(size, [small], 200, 200);
        Assert.True(Apart(clear, small), $"put at {clear}, on top of what was there");
        Assert.True(MathF.Abs(clear.X) + 32 <= 100 && MathF.Abs(clear.Y) + 32 <= 100, "put off the plate when there was room on it");

        // No room: beside it off the plate's edge, never on top of it.
        var big = new Bounds(new Vector3(-90, -90, 0), new Vector3(90, 90, 8));
        Assert.True(Apart(FastCraft3D.Model.BedPlacement.Clear(size, [big], 200, 200), big));
    }

    /// <summary>The whole of a set as one mesh: a door or a window with its glass in it.</summary>
    private static Mesh Whole(Generated made) => Mesh.Combine(made.Parts.Select(p => p.Mesh));

    [Fact]
    public void AWindowsGlassIsAPartOfItsOwnInTheFrameFillingEveryPane()
    {
        var window = new FastCraft3D.Generators.Buildings.Window();
        var s = window.Default with { Columns = 3, Rows = 2, GlassThickness = 0.4f, Flat = true };
        var made = window.Make(s, Printer.Default);
        var bare = Assert.Single(window.Make(s with { Glass = false }, Printer.Default).Parts);

        Assert.Equal(["frame", "glass"], made.Parts.Select(p => p.Role));
        var glass = made.Parts[1];
        Assert.Equal(FastCraft3D.Generators.Buildings.Glazing.Filament, glass.Filament);

        double panes = FastCraft3D.Generators.Buildings.Window.Panes(s).Sum(p => (p.X1 - p.X0) * (p.Y1 - p.Y0));
        // Within the hair each pane is drawn in by, so as not to share the frame's corners.
        Assert.InRange(glass.Mesh.ComputeSignedVolume(), panes * 0.4 * 0.97, panes * 0.4);
        Assert.Equal(bare.Mesh.ComputeSignedVolume(), made.Parts[0].Mesh.ComputeSignedVolume(), 3);
        Assert.True(glass.Mesh.CheckHealth().IsWatertight);

        // One pane of glass in each opening, lying on the plate at the back of the frame.
        var pieces = MeshComponents.Split(glass.Mesh);
        Assert.Equal(3 * 2, pieces.Count);
        Assert.All(pieces, p => Assert.Equal(0f, p.ComputeBounds().Min.Z, 4));
    }

    /// <summary>
    /// The sets whose parts print where they go together - a window or a door and its glass, a
    /// dormer and its glass, a hinge printed in one, the clearance plate with its pins in it - go
    /// down as an assembly, not as loose parts nor grouped into one object.
    /// </summary>
    [Theory]
    [InlineData("building.window")]
    [InlineData("building.door")]
    [InlineData("building.dormer")]
    [InlineData("hinge.knuckle")]
    [InlineData("calibration.clearance")]
    public void ASetThatPrintsWhereItGoesTogetherGoesDownAsAnAssembly(string id)
    {
        var generator = GeneratorRegistry.Find(id)!;
        var settings = generator.Defaults();
        if (settings is FastCraft3D.Generators.Buildings.Door.Settings door)
            settings = door with { Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed };

        var made = generator.Make(settings, Printer.Default);

        Assert.True(made.Parts.Count > 1, $"{id} made {made.Parts.Count} part");
        Assert.False(made.LaidOut, $"{id} is laid out as loose parts");
        Assert.All(made.Parts, p => Assert.True(p.Mesh.CheckHealth().IsWatertight, $"{p.Name} is not closed"));
    }

    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Gable, FastCraft3D.Generators.Buildings.RoofCovering.Tiles)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Hip, FastCraft3D.Generators.Buildings.RoofCovering.Slates)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Mansard, FastCraft3D.Generators.Buildings.RoofCovering.Smooth)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Gable, FastCraft3D.Generators.Buildings.RoofCovering.Corrugated)]
    public void DormersAreMergedIntoTheRoofAsOneSoundSolid(FastCraft3D.Generators.Buildings.RoofShape shape, FastCraft3D.Generators.Buildings.RoofCovering covering)
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var s = roof.Default with { Shape = shape, Covering = covering, Width = 60, Length = 90, Dormers = 2, DormerHeight = 6, DormerSetBack = 0 };
        var bare = Assert.Single(roof.Make(s with { Dormers = 0 }, Printer.Default).Parts).Mesh;
        var with = Assert.Single(roof.Make(s, Printer.Default).Parts).Mesh;

        Assert.True(with.CheckHealth().IsWatertight);
        Assert.True(with.ComputeSignedVolume() > bare.ComputeSignedVolume() + 4 * 100);
    }

    [Fact]
    public void DormersOnEveryRoofShapeAndCoveringAreRefusedOrSound()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var faults = new List<string>();
        int made = 0;

        foreach (var shape in Enum.GetValues<FastCraft3D.Generators.Buildings.RoofShape>().Where(r => r != FastCraft3D.Generators.Buildings.RoofShape.Flat))
            foreach (var covering in Enum.GetValues<FastCraft3D.Generators.Buildings.RoofCovering>())
                foreach (var (count, sides, width, height, back) in new[]
                         {
                             (1, FastCraft3D.Generators.Buildings.DormerSides.One, 14f, 8f, 2f),
                             (3, FastCraft3D.Generators.Buildings.DormerSides.Both, 10f, 6f, 0f),
                             (2, FastCraft3D.Generators.Buildings.DormerSides.Both, 20f, 12f, 6f)
                         })
                {
                    var s = roof.Default with
                    {
                        Shape = shape, Covering = covering, Width = 70, Length = 110,
                        Dormers = count, DormerSides = sides, DormerWidth = width, DormerHeight = height, DormerSetBack = back
                    };
                    var result = roof.Make(s, Printer.Default);
                    if (result.IsRefused) continue;

                    made++;
                    var mesh = Assert.Single(result.Parts).Mesh;
                    if (!mesh.CheckHealth().IsWatertight) faults.Add($"{shape} {covering} {count}x{width}: not closed");
                    if (mesh.ComputeBounds().Min.Z < -1e-3f) faults.Add($"{shape} {covering} {count}x{width}: below the plate");
                }

        Assert.Empty(faults);
        Assert.True(made > 40, $"Only {made} made - the sweep is mostly refusals");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DormersApartAreAPartEachPluggingIntoAHoleInTheRoof(bool hollow)
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var s = roof.Default with { Width = 60, Length = 90, Dormers = 2, DormerHeight = 6, Hollow = hollow };
        var merged = Assert.Single(roof.Make(s, Printer.Default).Parts).Mesh;
        var made = roof.Make(s with { DormersApart = true }, Printer.Default);

        Assert.False(made.LaidOut);
        Assert.Equal(1 + 2 * 2 * 2, made.Parts.Count);
        Assert.All(made.Parts, p => Assert.True(p.Mesh.CheckHealth().IsWatertight, p.Name));
        Assert.All(made.Parts.Skip(1), p => Assert.True(p.Mesh.ComputeSignedVolume() > 50, $"{p.Name} is {p.Mesh.ComputeSignedVolume():0} mm3"));
        Assert.True(made.Parts[0].Mesh.ComputeSignedVolume() < merged.ComputeSignedVolume() - 4 * 50, "the dormers are still in the roof");
    }

    [Fact]
    public void MoreDormersThanASlopeHasRoomForAreRefused()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var made = roof.Make(roof.Default with { Length = 40, Dormers = 5 }, Printer.Default);

        Assert.True(made.IsRefused);
        Assert.Contains("Fewer, or narrower", made.Refusal);
    }

    [Fact]
    public void AWindowSaysItsRealSizeAtTheModelsScale()
    {
        var window = new FastCraft3D.Generators.Buildings.Window();
        var said = window.Readouts(window.Default with { Width = 14, Height = 16 }, 87f);

        Assert.Contains("At 1:87, a window 1218 x 1392 mm.", said);
    }

    [Fact]
    public void ADoorIsGlazedOnlyInTheTopPanelsAsked()
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var s = door.Default with { Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed, Panels = 3, Glazed = 1, Flat = true };
        var made = door.Make(s, Printer.Default);

        // The glass is a part of its own, one pane in the top panel.
        var glass = Assert.Single(MeshComponents.Split(Assert.Single(made.Parts, p => p.Role == "glass").Mesh));
        var top = FastCraft3D.Generators.Buildings.Door.Panels(s)[0];
        var bounds = glass.ComputeBounds();
        Assert.Equal(top.Y0, bounds.Min.Y, 1);
        Assert.Equal(top.Y1, bounds.Max.Y, 1);

        Assert.Single(MeshComponents.Split(Assert.Single(door.Make(door.Default, Printer.Default).Parts).Mesh));
    }

    [Fact]
    public void ADoorsGlassIsOptionalAndWithoutItTheGlazedPanelsAreOpen()
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var s = door.Default with { Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed, Panels = 3, Glazed = 2, PaneColumns = 2, Flat = true };

        var glazed = Whole(door.Make(s, Printer.Default));
        var open = Assert.Single(door.Make(s with { Glass = false }, Printer.Default).Parts).Mesh;

        // The door alone, one piece, with the openings where the glass was: the glass is all
        // that went.
        Assert.Single(MeshComponents.Split(open));
        Assert.True(open.CheckHealth().IsWatertight);
        var panes = MeshComponents.Split(glazed).Where(p => p.ComputeBounds().Max.Z <= s.GlassThickness + 1e-3f).ToList();
        Assert.Equal(2 * 2, panes.Count);
        Assert.Equal(glazed.ComputeSignedVolume() - panes.Sum(p => p.ComputeSignedVolume()), open.ComputeSignedVolume(), 2);
    }

    /// <summary>
    /// The glass can be as thick as the leaf is deep and no thicker - the old limit of 2 mm had
    /// nothing to do with the door it was in.
    /// </summary>
    [Fact]
    public void ADoorsGlassIsLimitedByTheLeafNotByTwoMillimetres()
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var s = door.Default with { Depth = 6f, SetBack = 0.5f, Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed, Panels = 2, Flat = true };

        var thick = door.Make(s with { GlassThickness = 5.5f }, Printer.Default);
        Assert.False(thick.IsRefused, thick.Refusal);
        var pane = Assert.Single(MeshComponents.Split(Assert.Single(thick.Parts, p => p.Role == "glass").Mesh));
        Assert.Equal(5.5f, pane.ComputeBounds().Max.Z, 3);

        Assert.True(door.Make(s with { GlassThickness = 5.6f }, Printer.Default).IsRefused);
    }

    /// <summary>
    /// The back is flat: panes lie in their openings flush with the back of the door, or as one
    /// clear sheet across the whole back with the door standing on it - which closes the gap
    /// between two leaves as well.
    /// </summary>
    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.DoorGlass.Panes)]
    [InlineData(FastCraft3D.Generators.Buildings.DoorGlass.Sheet)]
    public void ADoorsBackIsFlatWithItsGlassOnIt(FastCraft3D.Generators.Buildings.DoorGlass glassAs)
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var s = door.Default with
        {
            Type = FastCraft3D.Generators.Buildings.DoorType.French, Width = 18, Leaves = 2,
            Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed, Panels = 1, Glazed = 1, PaneColumns = 2, PaneRows = 3,
            GlassAs = glassAs, GlassThickness = 0.6f, Flat = true
        };
        var made = Whole(door.Make(s, Printer.Default));
        Assert.True(made.CheckHealth().IsWatertight, made.CheckHealth().Describe());

        var pieces = MeshComponents.Split(made);
        var glass = pieces.Where(p => p.ComputeBounds().Max.Z <= 0.6f + 1e-3f).ToList();
        Assert.All(glass, p => Assert.Equal(0f, p.ComputeBounds().Min.Z, 4));

        if (glassAs == FastCraft3D.Generators.Buildings.DoorGlass.Panes)
        {
            // Two leaves of six panes each, and the door on the plate beside them.
            Assert.Equal(2 * 2 * 3, glass.Count);
            Assert.Equal(0f, pieces.Except(glass).Min(p => p.ComputeBounds().Min.Z), 4);
            return;
        }

        // One sheet the size of the door, and the door standing on it a hair clear.
        var sheet = Assert.Single(glass);
        var body = Assert.Single(pieces.Except(glass));
        Assert.Equal(18f, sheet.ComputeBounds().Size.X, 1);
        Assert.Equal(s.Height, sheet.ComputeBounds().Size.Y, 1);
        Assert.InRange(body.ComputeBounds().Min.Z, 0.6f, 0.6f + 0.02f);
        Assert.Equal(s.Depth, body.ComputeBounds().Max.Z, 3);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(2.5f)]
    public void AnArchedDoorIsTheSquareOneWithItsTopCornersRoundedOff(float rise)
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var square = door.Default with { Leaf = FastCraft3D.Generators.Buildings.DoorLeaf.Glazed, Panels = 3, Glazed = 1, PaneColumns = 2, PaneRows = 2, Flat = true };
        var arched = square with { Shape = FastCraft3D.Generators.Buildings.DoorShape.Arched, Rise = rise };

        var made = door.Make(arched, Printer.Default);
        Assert.False(made.IsRefused, made.Refusal);
        var mesh = Whole(made);
        Assert.True(mesh.CheckHealth().IsWatertight, mesh.CheckHealth().Describe());

        // As tall as asked at its crown, and nothing standing at its top corners.
        var bounds = mesh.ComputeBounds();
        Assert.Equal(square.Height, bounds.Size.Y, 2);
        Assert.DoesNotContain(mesh.Positions, p => MathF.Abs(p.X) > square.Width / 2f - 0.5f && p.Y > square.Height - 0.5f);

        // A round arch takes more off than a shallow one, and both less than the whole top.
        double cut = Whole(door.Make(square, Printer.Default)).ComputeSignedVolume() - mesh.ComputeSignedVolume();
        float w = square.Width / 2f;
        Assert.True(cut > 0.05 * w * w * square.Depth, $"only {cut:0.0} mm3 came off");

        // The top panel follows the arch round, inside the frame and the rail.
        var top = FastCraft3D.Generators.Buildings.Door.Panels(arched)[0];
        Assert.True(top.Y1 < square.Height - square.Frame - 0.5f);
    }

    [Fact]
    public void AnArchRisingPastHalfTheWidthIsRefused()
    {
        var door = new FastCraft3D.Generators.Buildings.Door();
        var made = door.Make(door.Default with { Shape = FastCraft3D.Generators.Buildings.DoorShape.Arched, Width = 11, Rise = 6 }, Printer.Default);

        Assert.True(made.IsRefused);
        Assert.Contains("half the door's width", made.Refusal);
    }

    [Theory]
    [InlineData(true, FastCraft3D.Generators.Buildings.Handrail.None)]
    [InlineData(true, FastCraft3D.Generators.Buildings.Handrail.Solid)]
    [InlineData(false, FastCraft3D.Generators.Buildings.Handrail.Posts)]
    [InlineData(false, FastCraft3D.Generators.Buildings.Handrail.None)]
    public void AStairsPorchIsALevelPlatformAtTheTopOfTheFlight(bool solid, FastCraft3D.Generators.Buildings.Handrail rail)
    {
        var stair = new FastCraft3D.Generators.Buildings.Stair();
        var s = stair.Default with { Solid = solid, Handrail = rail };
        var bare = Assert.Single(stair.Make(s, Printer.Default).Parts).Mesh;
        var made = stair.Make(s with { Porch = true, PorchDepth = 20, PorchWidth = 22 }, Printer.Default);
        Assert.False(made.IsRefused, made.Refusal);
        var porch = Assert.Single(made.Parts).Mesh;

        Assert.True(porch.CheckHealth().IsWatertight, porch.CheckHealth().Describe());
        Assert.Single(MeshComponents.Split(porch));
        Assert.Equal(bare.ComputeBounds().Size.X + 20f, porch.ComputeBounds().Size.X, 2);
        Assert.Equal(22f, porch.ComputeBounds().Size.Y, 2);
        Assert.True(porch.ComputeSignedVolume() > bare.ComputeSignedVolume() + 20 * 22 * 2);
        Assert.True(stair.Make(s with { Porch = true, PorchWidth = 5 }, Printer.Default).IsRefused);
    }

    [Fact]
    public void ADoorTooLowForPeopleAtTheModelsScaleSaysSo()
    {
        var door = new FastCraft3D.Generators.Buildings.Door();

        Assert.Contains(door.Readouts(door.Default with { Height = 18 }, 87f), line => line.Contains("people would stoop"));
        Assert.DoesNotContain(door.Readouts(door.Default with { Height = 25 }, 87f), line => line.Contains("stoop"));
    }

    [Fact]
    public void ARoofSitsOnItsWallsWithItsEavesOverhangingAndItsRidgeWhereThePitchPutsIt()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var s = roof.Default with { Width = 60, Length = 80, Pitch = 40, Eaves = 3, Verge = 2, Fascia = 1.5f,
            Hollow = false, Covering = FastCraft3D.Generators.Buildings.RoofCovering.Smooth, Ridge = false };
        var bounds = Assert.Single(roof.Make(s, Printer.Default).Parts).Mesh.ComputeBounds();

        Assert.Equal(66f, bounds.Size.X, 2);
        Assert.Equal(84f, bounds.Size.Y, 2);
        Assert.Equal(0f, bounds.Min.Z, 3);
        Assert.Equal(1.5f + 33f * MathF.Tan(40f * MathF.PI / 180f), bounds.Max.Z, 2);
    }

    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Gable)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.Gambrel)]
    public void ARoofStretchedUpGoesToThatHeightByItsPitch(FastCraft3D.Generators.Buildings.RoofShape shape)
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var s = roof.Default with { Shape = shape, Pitch = 30, LowerPitch = 60, UpperPitch = 20 };
        var taller = Assert.IsType<FastCraft3D.Generators.Buildings.Roof.Settings>(roof.Stretched(s, s, new Vector3(1, 1, 1.5f)));

        Assert.Equal(FastCraft3D.Generators.Buildings.Roof.Top(s) * 1.5f, FastCraft3D.Generators.Buildings.Roof.Top(taller), 1);
        Assert.Equal(s.Width, taller.Width);
    }

    [Fact]
    public void AHipRoofIsTheGableCutBackAtBothEnds()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var gable = roof.Default with { Hollow = false, Covering = FastCraft3D.Generators.Buildings.RoofCovering.Smooth, Ridge = false, Verge = 3 };
        double Volume(FastCraft3D.Generators.Buildings.RoofShape shape) =>
            roof.Make(gable with { Shape = shape }, Printer.Default).Parts[0].Mesh.ComputeSignedVolume();

        double full = Volume(FastCraft3D.Generators.Buildings.RoofShape.Gable);
        Assert.True(Volume(FastCraft3D.Generators.Buildings.RoofShape.HalfHip) < full);
        Assert.True(Volume(FastCraft3D.Generators.Buildings.RoofShape.Hip) < Volume(FastCraft3D.Generators.Buildings.RoofShape.HalfHip));
    }

    [Fact]
    public void AHollowRoofIsAShellAndItsTilesAreLaidOnIt()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var smooth = roof.Default with { Covering = FastCraft3D.Generators.Buildings.RoofCovering.Smooth, Ridge = false };
        double Volume(FastCraft3D.Generators.Buildings.Roof.Settings s) => roof.Make(s, Printer.Default).Parts[0].Mesh.ComputeSignedVolume();

        double solid = Volume(smooth with { Hollow = false });
        double shell = Volume(smooth);
        Assert.True(shell < solid / 3, $"the shell is {shell:0} mm3 of {solid:0}");
        Assert.True(Volume(smooth with { Covering = FastCraft3D.Generators.Buildings.RoofCovering.Tiles }) > shell);
    }

    /// <summary>
    /// The slabs stand on the whole of each slope, not half of it. Laid on a face made of two
    /// triangles that did not share their corners, they stopped at the diagonal, and every test
    /// that only asked whether the roof grew passed.
    /// </summary>
    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.RoofCovering.Tiles)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofCovering.Slates)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofCovering.Shingles)]
    public void TilesCoverTheWholeOfEverySlope(FastCraft3D.Generators.Buildings.RoofCovering covering)
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var (course, width, relief) = FastCraft3D.Generators.Buildings.Roof.Proportions(covering);
        var smooth = roof.Default with { Hollow = false, Ridge = false, Covering = FastCraft3D.Generators.Buildings.RoofCovering.Smooth };
        var tiled = smooth with { Covering = covering, Course = course, TileWidth = width, Relief = relief };
        double Volume(FastCraft3D.Generators.Buildings.Roof.Settings s) => roof.Make(s, Printer.Default).Parts[0].Mesh.ComputeSignedVolume();

        // Two slopes 84 mm long and 33 / cos 40 up, most of it under slabs a relief thick.
        double slopes = 2 * 84 * 33 / Math.Cos(40 * Math.PI / 180);
        double added = Volume(tiled) - Volume(smooth);
        Assert.True(added > 0.6 * slopes * relief, $"the {covering} added {added:0} mm3, under {0.6 * slopes * relief:0} for two whole slopes");
    }

    [Fact]
    public void ChoosingACoveringBringsItsOwnProportions()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var start = roof.Default;
        var slates = (FastCraft3D.Generators.Buildings.Roof.Settings)roof.Adjusted(start,
            start with { Covering = FastCraft3D.Generators.Buildings.RoofCovering.Slates }, "Covering");

        Assert.NotEqual((start.Course, start.TileWidth, start.Relief), (slates.Course, slates.TileWidth, slates.Relief));
    }

    [Fact]
    public void ARoofSaysHowHighItsRidgeIsAtTheModelsScale()
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        Assert.Contains(roof.Readouts(roof.Default, 87f), line => line.Contains("m at 1:87"));
    }

    [Theory]
    [InlineData(MotionTeeth.Small)]
    [InlineData(MotionTeeth.Standard)]
    [InlineData(MotionTeeth.Large)]
    public void MotionWorkIsTwelveToOneWithBothPairsTheSameDistanceApart(MotionTeeth set)
    {
        var (cannon, minute, pinion, hour) = MotionWork.Teeth(set);

        Assert.Equal(12.0, (double)minute / cannon * hour / pinion, 9);
        Assert.Equal(cannon + minute, pinion + hour);
    }

    [Fact]
    public void EachFitTestPlateHasItsFitCutIntoItsTop()
    {
        var test = new FastCraft3D.Generators.Calibration.FitTest();
        var made = test.Make(test.Default, Printer.Default);

        Assert.Equal(4, made.Parts.Count);
        var plain = BrickStuds.FitCoupon(-0.2f, 1)!;
        double cut = plain.ComputeSignedVolume() - made.Parts[0].Mesh.ComputeSignedVolume();
        Assert.True(cut > 1, $"only {cut:0.##} mm3 was cut for the label");
        Assert.Equal(BrickStuds.PlateHeight + BrickStuds.StudHeight, made.Parts[0].Mesh.ComputeBounds().Size.Z, 2);
    }

    [Fact]
    public void ARetractionTestSaysWhatToRetractAtEachHeight()
    {
        var test = new FastCraft3D.Generators.Calibration.RetractionTest();
        var made = test.Make(test.Default with { From = 0.4f, Step = 0.4f, Bands = 3, BandHeight = 5, Base = 1 }, Printer.Default);

        Assert.Contains("Z 1–6 mm: 0.4 mm", made.Notes);
        Assert.Contains("Z 11–16 mm: 1.2 mm", made.Notes);
        Assert.Equal(16f, made.Parts[0].Mesh.ComputeBounds().Max.Z, 3);
    }

    [Fact]
    public void ATemperatureTowerHasABandForEachTemperatureAndATowerForEachSpeed()
    {
        var tower = new FastCraft3D.Generators.Calibration.TemperatureTower();
        var made = tower.Make(tower.Default with { From = 230, Step = -5, Bands = 6, Speeds = 3 }, Printer.Default);

        Assert.Equal(3, made.Parts.Count);
        Assert.Contains("Z 1.2–9.2 mm: 230 °C", made.Notes);
        Assert.Contains("Z 41.2–49.2 mm: 205 °C", made.Notes);
        Assert.Contains(made.Parts, p => p.Name == "Tower 100 mm/s");
    }

    [Fact]
    public void ChoosingAWasherSizeFillsInItsIsoNumbers()
    {
        var washer = new Washer();
        var after = (Washer.Settings)washer.Adjusted(washer.Default, washer.Default with { Size = WasherSize.M5 }, "Size");

        Assert.Equal((5.4f, 10f, 1f), (after.Inside, after.Outside, after.Thickness));
    }

    /// <summary>A printed washer has to go over its own screw: M3 came with a hole for punched steel, 0.2 mm over it.</summary>
    [Fact]
    public void EveryWasherSizeGoesOverItsScrewAsPrinted()
    {
        var washer = new Washer();
        foreach (var size in Enum.GetValues<WasherSize>())
        {
            // From another size, as choosing the one already chosen changes nothing.
            var chosen = (Washer.Settings)washer.Adjusted(washer.Default, washer.Default with { Size = size }, "Size");
            float screw = float.Parse(size.ToString()[1..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(chosen.Inside >= screw + 2 * Printer.Default.HoleClearance - 1e-3f, $"{size}: {chosen.Inside}");
        }
    }

    [Fact]
    public void AKnobPrintsAsItLiesWithNothingInTheAir()
    {
        var knob = new Knob();
        foreach (var s in knob.Presets.Select(p => (Knob.Settings)p.Settings).Append(knob.Default))
        {
            var mesh = knob.Make(s, Printer.Default).Parts[0].Mesh;
            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]], c = mesh.Positions[mesh.Indices[i + 2]];
                var facing = Vector3.Cross(b - a, c - a);
                if (facing.Length() > 1e-5f && facing.Z / facing.Length() < -0.5f) Assert.True(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) < 0.01f);
            }
        }
    }

    /// <summary>
    /// The hollows between a knob's lobes come in on the nut's corners: refused until there is plastic
    /// between them, and made at the size the refusal gives.
    /// </summary>
    [Fact]
    public void AKnobKeepsPlasticRoundItsNutOrSaysHowBigItWouldHaveToBe()
    {
        var knob = new Knob();
        foreach (var size in Enum.GetValues<KnobSize>())
        foreach (int lobes in new[] { 0, 1, 2, 3, 5, 6, 8, 12 })
        foreach (float fit in new[] { 0.05f, 0.2f, 1f })
        {
            var s = knob.Default with { Size = size, Lobes = lobes, Fit = fit, Height = 20, Diameter = 10 };
            string refusal = knob.Make(s, Printer.Default).Refusal!;
            Assert.StartsWith("Too small round a", refusal);
            float least = float.Parse(System.Text.RegularExpressions.Regex.Match(refusal, @"at least (\d+)").Groups[1].Value);

            Assert.NotNull(knob.Make(s with { Diameter = least - 1 }, Printer.Default).Refusal);
            var made = knob.Make(s with { Diameter = least }, Printer.Default);
            Assert.True(made.Refusal is null, made.Refusal);

            // The pocket is only in the top face; the edge is the same all the way up.
            var points = made.Parts[0].Mesh.Positions.Select(p => new Vector2(p.X, p.Y)).ToList();
            float across = Knob.Nut(size).AcrossFlats + 2 * fit;
            var edge = points.Where(p => p.Length() > across / MathF.Sqrt(3f) + 0.05f).ToList();
            foreach (var corner in Enumerable.Range(0, 6).Select(k => MathF.PI / 6 + k * MathF.PI / 3))
            {
                var at = across / MathF.Sqrt(3f) * new Vector2(MathF.Cos(corner), MathF.Sin(corner));
                Assert.True(edge.Min(p => Vector2.Distance(p, at)) > 1.05f, $"{size}, {lobes} lobes, fit {fit}");
            }
        }
    }

    /// <summary>
    /// A bore was made exactly the size typed, and a printed hole comes out smaller: the 5 mm shaft of
    /// a bought motor did not go into the 5 mm bore of its gear, and nothing said why.
    /// </summary>
    [Theory]
    [InlineData("mechanism.gear", "BoreSize")]
    [InlineData("mechanism.gear-train", "Bore")]
    [InlineData("mechanism.planetary", "Bore")]
    [InlineData("mechanism.geneva", "Bore")]
    [InlineData("mechanism.cam", "Bore")]
    [InlineData("mechanism.bearing", "Bore")]
    public void ABoreHasRoomForTheShaftItIsNamedAfterAndAPartSavedBeforeKeepsItsOwn(string id, string bore)
    {
        var generator = GeneratorRegistry.All.First(g => g.Id == id);
        var printer = Printer.Default with { PressFit = 0.15f };

        // Round the axis the first part turns about, which is where the mechanism has its origin.
        float Hole(object settings)
        {
            var made = generator.Make(settings, printer);
            Assert.True(made.Refusal is null, made.Refusal);
            var part = made.Parts[0];
            return 2 * MeshTransform.Transformed(part.Mesh, part.Assembled ?? Matrix4x4.Identity).Positions.Min(p => new Vector2(p.X, p.Y).Length());
        }

        float shaft = (float)generator.Shape.Read(generator.Defaults(printer), bore);
        Assert.Equal(shaft + 0.3f, Hole(generator.Defaults(printer)), 0.02f);

        var saved = Recipes.Read(generator, $"{{\"{bore}\":{shaft.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}");
        Assert.Equal(shaft, Hole(saved), 0.02f);
    }

    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.05f, true)]
    [InlineData(0.1f, false)]
    [InlineData(0.15f, false)]
    public void GearsWithTooLittlePlayToPrintSaySo(float backlash, bool tight)
    {
        var gear = new Gear();
        foreach (bool mate in new[] { true, false })
        foreach (bool working in new[] { true, false })
        {
            var made = gear.Make(gear.Default with { Backlash = backlash, HasPartner = mate, Demo = working }, Printer.Default);
            Assert.True(made.Refusal is null, made.Refusal);
            Assert.Equal(tight, made.Notes[0].StartsWith("Too little backlash"));
        }

        Assert.DoesNotContain(gear.Make(gear.Default with { Kind = GearKind.Ratchet, Backlash = 0 }, Printer.Default).Notes, n => n.StartsWith("Too little"));
    }

    /// <summary>
    /// Every sun or planet offered in place of one that does not work has to work itself: two in three
    /// did not, and the panel sent people from one refusal to the next.
    /// </summary>
    [Fact]
    public void WhatAPlanetarySetOffersInsteadIsMade()
    {
        var set = new Planetary();
        int offered = 0;
        foreach (int sun in new[] { 8, 11, 16, 30 })
        foreach (int planet in new[] { 8, 10, 13, 24 })
        foreach (int planets in new[] { 3, 4, 5, 7 })
        foreach (float module in new[] { 1f, 3f })
        {
            var s = set.Default with { Sun = sun, Planet = planet, Planets = planets, Module = module, Bore = 0, Pin = 1.5f };
            foreach (string problem in set.Problems(s, Printer.Default))
            {
                var other = System.Text.RegularExpressions.Regex.Match(problem, @"Try (?:a sun|planets) of (\d+)");
                if (!other.Success) continue;

                offered++;
                int teeth = int.Parse(other.Groups[1].Value);
                var instead = problem.Contains("Try a sun") ? s with { Sun = teeth } : s with { Planet = teeth };
                Assert.True(set.Problems(instead, Printer.Default).Count == 0, $"{s}: {problem}");
            }
        }

        Assert.True(offered > 20, $"only {offered} offered");
    }

    /// <summary>
    /// The ring's teeth against a planet's, rolled a tooth's worth and measured between the parts
    /// themselves: none that is made may touch, and one with few teeth and a large module is not made.
    /// </summary>
    [Theory]
    [InlineData(3f, 8, 8, false)]
    [InlineData(3f, 10, 10, false)]
    [InlineData(2f, 10, 8, false)]
    [InlineData(1f, 8, 8, true)]
    [InlineData(1.5f, 12, 12, true)]
    [InlineData(3f, 12, 12, true)]
    [InlineData(3f, 24, 17, true)]
    public void APlanetsTeethAreClearOfTheRingsOrTheSetIsRefused(float module, int sun, int planet, bool made)
    {
        var set = new Planetary();
        var s = set.Default with { Module = module, Sun = sun, Planet = planet, Planets = 2, Bore = 0, Pin = 1.5f, Thickness = 3 };
        var parts = set.Make(s, Printer.Default);
        Assert.Equal(made, parts.Refusal is null);
        if (!made)
        {
            Assert.Contains("dig into planets", parts.Refusal);
            return;
        }

        int ring = Planetary.Ring(s);
        var at = parts.Motion!.Moving[1].Centre;
        Mesh Put(GeneratedPart p, double turn, Vector2 about) => MeshTransform.Transformed(p.Mesh, (p.Assembled ?? Matrix4x4.Identity)
            * Matrix4x4.CreateTranslation(-about.X, -about.Y, 0) * Matrix4x4.CreateRotationZ((float)turn) * Matrix4x4.CreateTranslation(about.X, about.Y, 0));

        for (int k = 0; k < 8; k++)
        {
            double turn = k / 8.0 * 2 * Math.PI / ring;
            var gap = MeshDistance.Between(Put(parts.Parts[1], turn * ring / planet, at), Put(parts.Parts[^2], turn, Vector2.Zero))!.Value.Distance;
            Assert.True(gap > 0.01f, $"{gap} mm at {k}/8 of a tooth");
        }
    }

    /// <summary>A preset says the sizes it is for; the clearances it does not speak of are this printer's.</summary>
    [Fact]
    public void APresetTakesTheClearancesItDoesNotSayFromThePrinter()
    {
        var loose = Printer.Default with { XyClearance = 0.35f };
        var knob = new Knob();
        foreach (var preset in knob.Presets) Assert.Equal(0.35f, ((Knob.Settings)knob.SettingsOf(preset, loose)).Fit);
        Assert.All(knob.Presets, p => Assert.Equal(p.Settings, knob.SettingsOf(p, Printer.Default)));

        // One that does say, and the sizes, stand as they were shipped.
        var said = new Preset("Tight", knob.Default with { Diameter = 40, Fit = 0.1f });
        Assert.Equal(said.Settings, knob.SettingsOf(said, loose));
    }

    /// <summary>The hinge and the bearing are printed inside themselves, and started with a lid's clearance under a hint asking for more.</summary>
    [Fact]
    public void WhatIsPrintedInPlaceStartsLooserThanWhatSlides()
    {
        var printer = Printer.Default with { XyClearance = 0.25f };
        Assert.Equal(0.35f, ((FastCraft3D.Generators.Hinges.Hinge.Settings)new FastCraft3D.Generators.Hinges.Hinge().Defaults(printer)).Clearance, 4);
        Assert.Equal(0.4f, ((Bearing.Settings)new Bearing().Defaults(printer)).Clearance, 4);
        Assert.Equal(0.25f, ((LiddedBox.Settings)new LiddedBox().Defaults(printer)).Fit, 4);
    }

    [Fact]
    public void ASpacerIsMadeForItsScrewUntilItsHoleIsTyped()
    {
        var spacer = new Spacer();
        foreach (var size in Enum.GetValues<SpacerSize>().Where(z => z != SpacerSize.Custom))
        {
            var other = spacer.Default with { Size = SpacerSize.Custom, Length = 25 };
            var chosen = (Spacer.Settings)spacer.Adjusted(other, other with { Size = size }, "Size");
            Assert.Equal(Spacer.For(size)!.Value.Inside, chosen.Inside);
            Assert.Equal(25, chosen.Length);
            Assert.Null(spacer.Make(chosen, Printer.Default).Refusal);
            Assert.Equal(SpacerSize.Custom, ((Spacer.Settings)spacer.Adjusted(chosen, chosen with { Inside = 10 }, "Inside")).Size);
        }

        // One saved before there was a list is what it was, and not said to be for an M3.
        var old = (Spacer.Settings)Recipes.Read(spacer, """{"Inside":8.4,"Outside":14,"Length":10,"Hexagonal":false}""");
        Assert.Equal((SpacerSize.Custom, 8.4f), (old.Size, old.Inside));
    }

    /// <summary>The slow turn of a planetary set had nothing to take it off by.</summary>
    [Theory]
    [InlineData(1.5f, 12, 12, 5f)]
    [InlineData(1.5f, 12, 12, 3f)]
    [InlineData(1f, 24, 24, 12f)]
    [InlineData(2f, 18, 15, 20f)]
    public void APlanetaryOutputShaftGoesIntoItsCarrierAndTurnsWithIt(float module, int sun, int planet, float output)
    {
        var set = new Planetary();
        var s = set.Default with { Module = module, Sun = sun, Planet = planet, Output = output };
        var made = set.Make(s, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
        Assert.All(made.Parts, p => Assert.True(p.Mesh.CheckHealth().IsWatertight, p.Name));

        Mesh Put(string role, float turn = 0) => MeshTransform.Transformed(made.Parts.First(p => p.Role == role) is var p ? p.Mesh : new(),
            p.Assembled!.Value * Matrix4x4.CreateRotationZ(turn));
        var carrier = Put("carrier");
        var shaft = Put("output");

        // A little under the fit, where one is a corner of its circle and the other a side.
        Assert.InRange(MeshDistance.Between(carrier, shaft)!.Value.Distance, 0.7f * s.ShaftFit, s.ShaftFit + 0.001f);
        Assert.Equal(s.OutputLength, shaft.ComputeBounds().Max.Z - carrier.ComputeBounds().Max.Z, 2);
        Assert.Equal(carrier.ComputeBounds().Max.Z - MathF.Max(3, 0.8f * output), shaft.ComputeBounds().Min.Z, 2);
        Assert.True(MeshDistance.Between(carrier, Put("output", 0.6f))!.Value.Distance < 1e-4, "the shaft turns in the carrier by itself");
    }

    [Fact]
    public void APlanetaryOutputShaftTooWideSaysWhatFitsAndThatIsMade()
    {
        var set = new Planetary();
        string refusal = set.Make(set.Default with { Module = 1, Output = 20 }, Printer.Default).Refusal!;
        float most = float.Parse(System.Text.RegularExpressions.Regex.Match(refusal, @"to ([\d.]+) mm").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Null(set.Make(set.Default with { Module = 1, Output = most }, Printer.Default).Refusal);
        Assert.Null(set.Make(set.Default with { Output = 20, Demo = true }, Printer.Default).Refusal);
        Assert.Equal(set.Make(set.Default, Printer.Default).Parts.Count + 1, set.Make(set.Default with { Output = 6 }, Printer.Default).Parts.Count);
    }

    /// <summary>A thin pin on a long crank was stepped over the wheel's edge by the check, which then refused a good drive.</summary>
    [Theory]
    [InlineData(3, 120f, 2f)]
    [InlineData(4, 120f, 2f)]
    [InlineData(6, 120f, 2f)]
    [InlineData(5, 100f, 2f)]
    [InlineData(4, 40f, 4f)]
    public void ALargeGenevaWithAThinPinIsMade(int slots, float distance, float pin)
    {
        var geneva = new Geneva();
        var made = geneva.Make(geneva.Default with { Slots = slots, Distance = distance, Pin = pin }, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
    }

    [Fact]
    public void ALivingHingeShutsAsItComesAndSaysWhatWebWouldShutOneThatDoesNot()
    {
        var hinge = new FastCraft3D.Generators.Hinges.LivingHinge();
        Assert.Contains("It folds shut", hinge.Make(hinge.Default, Printer.Default).Notes[0]);

        var stiff = hinge.Default with { Thickness = 6, WebLength = 6 };
        string note = hinge.Make(stiff, Printer.Default).Notes[0];
        float web = float.Parse(System.Text.RegularExpressions.Regex.Match(note, @"a web ([\d.]+) mm").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.StartsWith("It folds 59 degrees", note);
        Assert.Contains("It folds shut", hinge.Make(stiff with { WebLength = web }, Printer.Default).Notes[0]);
    }

    /// <summary>
    /// The links are put where a formula says, and went through whatever was there: a double crank's crank
    /// passed the rocker's fixed pin on every turn, and Turn it said it ran clear.
    /// </summary>
    [Fact]
    public void ALinkThatWouldGoThroughTheFixedPinIsAJamAndIsSaid()
    {
        var bars = new FourBar();
        var through = bars.Make(bars.Default with { Ground = 20, Crank = 60, Coupler = 70, Rocker = 70 }, Printer.Default);
        var film = Films.Shoot(through);
        Assert.Contains("runs into Pin 4", film.Jam);
        Assert.Contains(through.Notes, n => n.Contains("runs into the rocker's fixed pin"));
        Assert.DoesNotContain(through.Notes, n => n.StartsWith("Turned right round"));

        // Checked against the parts themselves, a little before the jam and at it.
        var pin = through.Parts[7];
        double at = film.Last(1);
        Mesh Crank(double turn) => MeshTransform.Transformed(through.Parts[1].Mesh, through.Parts[1].Assembled!.Value * Matrix4x4.CreateRotationZ((float)turn));
        var post = MeshTransform.Transformed(pin.Mesh, pin.Assembled!.Value);
        Assert.Equal(0f, MeshDistance.Between(Crank(at), post)!.Value.Distance, 0.05f);
        Assert.True(MeshDistance.Between(Crank(at - Math.Sign(at) * 0.1), post)!.Value.Distance > 0.5f);

        var clear = bars.Make(bars.Default, Printer.Default);
        Assert.True(Films.Shoot(clear).Clear);
        Assert.Contains(clear.Notes, n => n.StartsWith("Turned right round"));
    }

    [Theory]
    [InlineData(20f, 0f)]
    [InlineData(40f, 0f)]
    [InlineData(20f, 10f)]
    public void ASliderIsNotDrawnIntoItsCrankOrTheRodItWantsIsSaid(float crank, float offset)
    {
        var slider = new CrankSlider();
        var tight = slider.Default with { Crank = crank, Offset = offset, Rod = crank + offset + 2 };
        string refusal = slider.Make(tight, Printer.Default).Refusal!;
        Assert.StartsWith("The slider would run into the crank", refusal);

        float rod = float.Parse(System.Text.RegularExpressions.Regex.Match(refusal, @"at least (\d+)").Groups[1].Value);
        Assert.NotNull(slider.Make(tight with { Rod = rod - 1 }, Printer.Default).Refusal);
        var made = slider.Make(tight with { Rod = rod }, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);

        foreach (var pose in Films.Shoot(made).Frames.Where((_, i) => i % 10 == 0))
        {
            Mesh At(int part, Matrix4x4 moved) => MeshTransform.Transformed(made.Parts[part].Mesh, made.Parts[part].Assembled!.Value * moved);
            Assert.True(MeshDistance.Between(At(0, Matrix4x4.CreateRotationZ((float)pose[0])), At(2, Matrix4x4.CreateTranslation((float)pose[2], 0, 0)))!.Value.Distance > 0.1f);
        }
    }

    [Fact]
    public void AMateTooSmallForItsRingIsRefusedAsAPlanetIs()
    {
        var gear = new Gear();
        var pair = gear.Default with { Kind = GearKind.Ring, HasPartner = true, Bore = BoreShape.None, MateBoreSize = 2, MateBoreFlat = 1.8f };

        Assert.Contains("dig into a mate of 8", gear.Make(pair with { Teeth = 24, PartnerTeeth = 8, Module = 3 }, Printer.Default).Refusal);
        foreach (var s in new[] { pair with { Teeth = 24, PartnerTeeth = 8, Module = 1 }, pair with { Teeth = 48, PartnerTeeth = 16, Module = 3 } })
        {
            var made = gear.Make(s, Printer.Default);
            Assert.True(made.Refusal is null, made.Refusal);
            Assert.True(Films.Shoot(made).Clear);
        }
    }

    [Fact]
    public void AMoonNeverAsksForAFlameAndSaysWhenItsFootLeansTooFar()
    {
        var moon = new FastCraft3D.Generators.Lithophanes.Moon();
        var s = moon.Default with { Detail = 3 };
        var notes = moon.Make(s, Printer.Default).Notes;
        Assert.Contains(notes, n => n.Contains("LED tea light") && n.Contains("Never a candle"));

        // The opening it asks for is one it no longer remarks on.
        string lean = notes.Single(n => n.Contains("leans out 64 degrees"));
        float wider = float.Parse(System.Text.RegularExpressions.Regex.Match(lean, @"opening of (\d+) mm").Groups[1].Value);
        Assert.DoesNotContain(moon.Make(s with { Opening = wider }, Printer.Default).Notes, n => n.Contains("leans out"));
    }

    /// <summary>
    /// With no hole to go by, a gear was turned about the middle of its box, which for an odd count of
    /// teeth is not its axis: a pair that runs was said to jam a third of the way round.
    /// </summary>
    [Theory]
    [InlineData(GearKind.Gear, 15, 31, 3f)]
    [InlineData(GearKind.Gear, 17, 23, 3f)]
    [InlineData(GearKind.Ring, 45, 15, 4f)]
    [InlineData(GearKind.Rack, 30, 15, 3f)]
    public void AGearWithNoBoreTurnsAboutItsMiddle(GearKind kind, int teeth, int mate, float module)
    {
        var gear = new Gear();
        var s = gear.Default with { Kind = kind, Teeth = teeth, PartnerTeeth = mate, Module = module, HasPartner = true, Bore = BoreShape.None, MateBore = BoreShape.None };
        var made = gear.Make(s, Printer.Default);
        var film = Films.Shoot(made);
        Assert.True(film.Clear, film.Jam);

        // The same place as with a hole there to mark it.
        var bored = gear.Make(s with { Bore = BoreShape.Round, MateBore = BoreShape.Round }, Printer.Default);
        for (int i = 0; i < 2; i++) Assert.True(Vector3.Distance(made.Parts[i].Pivot, bored.Parts[i].Pivot) < 0.05f, $"part {i}: {made.Parts[i].Pivot} and {bored.Parts[i].Pivot}");
    }

    /// <summary>
    /// A tile's joint exactly along a dormer's cheek is an edge with four faces: these, and one roof in
    /// seventy of a random lot, went onto the plate open.
    /// </summary>
    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.LeanTo, 15f)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.HalfHip, 35f)]
    [InlineData(FastCraft3D.Generators.Buildings.RoofShape.HalfHip, 50f)]
    public void ARoofWhoseTilesMeetADormersCheekIsClosed(FastCraft3D.Generators.Buildings.RoofShape shape, float pitch)
    {
        var roof = new FastCraft3D.Generators.Buildings.Roof();
        var made = roof.Make(roof.Default with { Shape = shape, Pitch = pitch, Width = 90, Length = 60, Dormers = 2, DormerWidth = 10, DormerHeight = 7 }, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
        Assert.All(made.Parts, p => Assert.True(p.Mesh.Welded().CheckHealth().IsWatertight));
    }

    /// <summary>Filling its opening exactly, a dormer's glass shared the frame's corners, and the two grouped were not a solid.</summary>
    [Fact]
    public void ADormerAndItsGlassAreASolidOnceGrouped()
    {
        var dormer = new FastCraft3D.Generators.Buildings.Dormer();
        foreach (var s in dormer.Presets.Select(p => (FastCraft3D.Generators.Buildings.Dormer.Settings)p.Settings))
        {
            var made = dormer.Make(s, Printer.Default);
            Assert.Equal(2, made.Parts.Count);
            Assert.True(Mesh.Combine(made.Parts.Select(p => p.Mesh)).Welded().CheckHealth().IsWatertight);
        }
    }

    /// <summary>
    /// The inner corners of a straight flight are all in one line, and at some sizes the outline was given
    /// up half way: the stair came without its sides. The spiral's rail grazed its own posts.
    /// </summary>
    [Theory]
    [InlineData(FastCraft3D.Generators.Buildings.StairKind.Straight, 77.6f, 21.8f, 37.8f, 12, false, 1.7f)]
    [InlineData(FastCraft3D.Generators.Buildings.StairKind.Straight, 39.8f, 116.2f, 24.8f, 24, true, 4f)]
    [InlineData(FastCraft3D.Generators.Buildings.StairKind.Straight, 20.5f, 76.3f, 34.4f, 6, false, 2.7f)]
    [InlineData(FastCraft3D.Generators.Buildings.StairKind.Spiral, 69.5f, 39.3f, 9.2f, 13, false, 1.3f)]
    public void AStairHasItsSidesAtEverySize(FastCraft3D.Generators.Buildings.StairKind kind, float rise, float run, float width, int steps, bool solid, float soffit)
    {
        var stair = new FastCraft3D.Generators.Buildings.Stair();
        var made = stair.Make(stair.Default with
        {
            Kind = kind, Rise = rise, Run = run, Width = width, Steps = steps, Solid = solid, Thickness = soffit, Turn = 207.8f,
            Handrail = kind == FastCraft3D.Generators.Buildings.StairKind.Spiral ? FastCraft3D.Generators.Buildings.Handrail.Posts : FastCraft3D.Generators.Buildings.Handrail.None
        }, Printer.Default);

        Assert.True(made.Refusal is null, made.Refusal);
        Assert.True(made.Parts[0].Mesh.Welded().CheckHealth().IsWatertight);
    }
}
