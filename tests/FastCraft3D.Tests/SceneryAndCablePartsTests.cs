using System.IO;
using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Clips;
using FastCraft3D.Generators.Electrical;
using FastCraft3D.Generators.Scenery;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Poles, lamps and signs for a model railroad, the junction box, and what keeps cables in order. The sweep holds them to the rules of every part; here is what each is for.</summary>
public class SceneryAndCablePartsTests
{
    private static Mesh Stood(GeneratedPart part) => part.Assembled is { } at ? MeshTransform.Transformed(part.Mesh, at) : part.Mesh;

    private static Bounds Together(Generated made) => made.Parts.Select(p => Stood(p).ComputeBounds()).Aggregate((a, b) => a.Union(b));

    /// <summary>Nought for a solid with one hole through it, two less for every other.</summary>
    private static int Holes(Mesh mesh)
    {
        var one = mesh.Welded();
        return 1 - (one.Indices.Distinct().Count() - one.TriangleCount * 3 / 2 + one.TriangleCount) / 2;
    }

    [Theory]
    [InlineData(PoleKind.Telegraph)]
    [InlineData(PoleKind.Street)]
    [InlineData(PoleKind.Double)]
    [InlineData(PoleKind.Lantern)]
    public void APoleIsPrintedLyingAndStandsUprightInItsFoot(PoleKind kind)
    {
        var pole = new Pole();
        var made = pole.Make(pole.Default with { Kind = kind }, Printer.Default);
        Assert.False(made.IsRefused, made.Refusal);
        Assert.Equal(["pole", "foot"], made.Parts.Select(p => p.Role));
        Assert.True(made.Parts[0].Mesh.ComputeBounds().Size.Z < 8, "it is printed standing");

        var stood = Stood(made.Parts[0]).ComputeBounds();
        Assert.Equal(0, stood.Min.Z, 1e-3f);
        Assert.InRange(stood.Max.Z, 84, 96);
        Assert.InRange(MathF.Abs(stood.Min.Y + stood.Max.Y), 0, 6);
        Assert.Equal(0, Stood(made.Parts[1]).ComputeBounds().Center.X, 1e-2f);
    }

    [Fact]
    public void ASpikeGoesBelowTheGroundAndTakesTheFootsPlace()
    {
        var pole = new Pole();
        var made = pole.Make(pole.Default with { Foot = FootKind.Spike, Spike = 12 }, Printer.Default);
        Assert.Equal(98, Assert.Single(made.Parts).Mesh.ComputeBounds().Size.Y, 3f);
    }

    /// <summary>The channel is open to the back from end to end: a wire laid in it has to reach the lamp.</summary>
    [Theory]
    [InlineData(PoleKind.Street)]
    [InlineData(PoleKind.Lantern)]
    public void AWireChannelTakesMaterialOutAndLeavesOnePiece(PoleKind kind)
    {
        var pole = new Pole();
        var solid = pole.Default with { Kind = kind, Thickness = 3, Lamp = 7 };
        var with = pole.Make(solid with { Channel = 1 }, Printer.Default);
        Assert.False(with.IsRefused, with.Refusal);
        Assert.True(with.Parts[0].Mesh.ComputeSignedVolume() < pole.Make(solid, Printer.Default).Parts[0].Mesh.ComputeSignedVolume() - 60);
        Assert.Single(MeshComponents.Split(with.Parts[0].Mesh));
    }

    [Theory]
    [InlineData(SignKind.Stop, 2)]
    [InlineData(SignKind.Yield, 2)]
    [InlineData(SignKind.SpeedRound, 3)]
    [InlineData(SignKind.SpeedRectangular, 2)]
    [InlineData(SignKind.WarningTriangle, 3)]
    [InlineData(SignKind.WarningDiamond, 2)]
    [InlineData(SignKind.NoEntry, 2)]
    [InlineData(SignKind.Crossing, 1)]
    [InlineData(SignKind.Blank, 2)]
    public void EachColorOfASignIsAPartInAFilamentOfItsOwnUnlessItIsToBePainted(SignKind kind, int colors)
    {
        var sign = new RoadSign();
        var made = sign.Make(sign.Default with { Sign = kind, Foot = FootKind.None }, Printer.Default);
        Assert.Equal(colors, made.Parts.Count);
        Assert.Equal(colors - 1, made.Parts.Count(p => p.Filament > 1));
        // What is raised lies on the sign and nowhere past its edge.
        var face = made.Parts[0].Mesh.ComputeBounds();
        foreach (var raised in made.Parts.Skip(1).Select(p => p.Mesh.ComputeBounds()))
        {
            Assert.Equal(1.2f, raised.Min.Z, 1e-3f);
            Assert.True(raised.Min.X >= face.Min.X && raised.Max.X <= face.Max.X && raised.Max.Y <= face.Max.Y);
        }

        var painted = Assert.Single(sign.Make(sign.Default with { Sign = kind, Foot = FootKind.None, Colours = false }, Printer.Default).Parts);
        Assert.Single(MeshComponents.Split(painted.Mesh));
    }

    [Fact]
    public void LettersFinerThanTheNozzleAreLeftOutAndThatIsSaid()
    {
        var sign = new RoadSign();
        var made = sign.Make(sign.Default with { Size = 5, Post = 1, Foot = FootKind.None }, Printer.Default);
        Assert.False(made.IsRefused);
        Assert.Contains(made.Notes, n => n.Contains("finer than your nozzle"));
        Assert.DoesNotContain(sign.Make(sign.Default, Printer.Default).Notes, n => n.Contains("finer"));
    }

    [Theory]
    [InlineData(2, 1, 0, 3)]
    [InlineData(0, 0, 0, 0)]
    public void AnOpenEntryGoesThroughTheWallAndAKnockoutDoesNot(int left, int right, int front, int back)
    {
        var box = new ElectricalBox();
        var plain = box.Default with { Left = left, Right = right, Front = front, Back = back, Diameter = 9, Mounting = BoxMounting.None, Entry = CableEntry.Open };
        Assert.Equal(left + right + front + back, Holes(box.Make(plain, Printer.Default).Parts[0].Mesh));
        Assert.Equal(0, Holes(box.Make(plain with { Entry = CableEntry.Knockout }, Printer.Default).Parts[0].Mesh));
    }

    /// <summary>Said where it is chosen and to a program that makes it, and only of what wants it.</summary>
    [Fact]
    public async Task TheJunctionBoxSaysItIsNotForHouseWiring()
    {
        Assert.Contains("Never for house wiring", new ElectricalBox().Caution);
        Assert.Equal(["electrical.box"], GeneratorRegistry.All.Where(g => g.Caution is not null).Select(g => g.Id));
        await McpAnswerTests.With(async tools =>
        {
            Assert.Contains("Never for house wiring", (string)(await tools.PartSettings("electrical.box"))!["caution"]!);
            Assert.Contains("Never for house wiring", (string)(await tools.Make("electrical.box"))!["caution"]!);
            Assert.Null((await tools.PartSettings("clip.organizer"))!["caution"]);
        });
    }

    [Fact]
    public void ACombHasASlotForEveryCable()
    {
        var organizer = new CableOrganizer();
        float five = organizer.Make(organizer.Default, Printer.Default).Parts[0].Mesh.ComputeBounds().Size.X, eight = organizer.Make(organizer.Default with { Count = 8 }, Printer.Default).Parts[0].Mesh.ComputeBounds().Size.X;
        Assert.Equal(3 * (5.3f + 2.4f), eight - five, 1e-2f);
    }

    /// <summary>Pictures to look at, in the folder FC_RIBBON names: every preset, as it goes together.</summary>
    [Fact]
    public void Pictures()
    {
        if (Environment.GetEnvironmentVariable("FC_RIBBON") is not { Length: > 0 } folder) return;
        foreach (var g in new Generator[] { new Pole(), new RoadSign(), new ElectricalBox(), new CableOrganizer() })
            foreach (var p in g.Presets.Concat(g is RoadSign ? Enum.GetValues<SignKind>().Select(k => new Preset($"{k}", new RoadSign().Default with { Sign = k })) : g is Pole ? [new Preset("Double", new Pole().Default with { Kind = PoleKind.Double })] : []))
            {
                var made = g.Make(p.Settings, Printer.Default);
                var parts = made.Parts.Select(x => (Stood(x), x.Colour ?? new Vector3(0.45f, 0.55f, 0.7f))).ToList();
                byte[]? png = null;
                var drawn = new Thread(() => png = FastCraft3D.View.StudioShot.Png(parts, 400, 400, 28, 22));
                drawn.SetApartmentState(ApartmentState.STA);
                drawn.Start();
                drawn.Join();
                if (png is not null) File.WriteAllBytes(Path.Combine(folder, $"{g.Id}-{string.Concat(p.Name.Where(char.IsLetterOrDigit))}.png"), png);
            }
    }
}
