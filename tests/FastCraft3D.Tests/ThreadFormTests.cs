using System.Globalization;
using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Calibration;
using FastCraft3D.Generators.Fasteners;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The inch and trapezoidal sizes, the thread that prints without supports, and left-hand ones.</summary>
public class ThreadFormTests
{
    private static ThreadOptions Of(MetricSize m, ThreadKind kind, float clearance = 0.2f) =>
        new(kind, m.Diameter, m.Pitch, 3 * m.Diameter, clearance, NutBody.Hexagon, m.AcrossFlats, m.NutHeight) { HeadHeight = m.HeadHeight, Form = m.Form };

    /// <summary>Every size there is, the ones with a standard thread as printable ones too, both ways round.</summary>
    private static IEnumerable<ThreadOptions> All(ThreadKind kind)
    {
        foreach (var m in Threads.Metric.Concat(Threads.Inch).Concat(Threads.Trapezoidal))
            foreach (bool left in new[] { false, true })
            {
                yield return Of(m, kind) with { LeftHand = left };
                if (m.Form == ThreadForm.Standard) yield return Of(m, kind) with { LeftHand = left, Form = ThreadForm.Printable };
            }
    }

    [Theory]
    [InlineData(ThreadKind.Rod)]
    [InlineData(ThreadKind.Bolt)]
    [InlineData(ThreadKind.Nut)]
    [InlineData(ThreadKind.HoleCutter)]
    public void EverySizeAndFormIsOneSoundSolid(ThreadKind kind)
    {
        foreach (var o in All(kind))
        {
            var mesh = Threads.Build(o);
            var health = mesh.CheckHealth();
            Assert.True(health.IsWatertight && health.SignedVolume > 0, $"{o.Name}: {health}");
        }
    }

    [Fact]
    public void OddNumbersCloseUpToo()
    {
        var random = new Random(8);
        for (int n = 0; n < 400; n++)
        {
            float d = 2 + 60 * (float)random.NextDouble();
            var o = new ThreadOptions((ThreadKind)random.Next(4), d, 0.3f + d / 3f * (float)random.NextDouble(), 1 + 50 * (float)random.NextDouble(),
                (float)random.NextDouble(), (NutBody)random.Next(2), 0, 1 + 30 * (float)random.NextDouble())
                { Form = (ThreadForm)random.Next(3), LeftHand = random.Next(2) == 0 };
            var health = Threads.Build(o).CheckHealth();
            Assert.True(health.IsWatertight && health.SignedVolume > 0, $"{o}: {health}");
        }
    }

    private static double Shared(Mesh a, Mesh b) => Math.Abs(ManifoldCsg.Intersect(a, b)!.ComputeSignedVolume());

    /// <summary>A rod goes into the nut made for it without touching, and into one of the other hand not at all.</summary>
    [Fact]
    public void EveryRodGoesIntoItsOwnNutAndNotIntoOneOfTheOtherHand()
    {
        foreach (var nut in All(ThreadKind.Nut).Where(o => o.Diameter >= 4))
        {
            var rod = Threads.Build(nut with { Kind = ThreadKind.Rod, Length = nut.NutHeight + 2 * nut.Pitch });
            var body = Threads.Build(nut);
            Assert.True(nut.Engages, nut.Name);

            double overlap = Shared(rod, body), wrong = Shared(rod, Threads.Build(nut with { LeftHand = !nut.LeftHand }));
            Assert.True(overlap < 0.01, $"{nut.Name}: {overlap:0.###} mm3 shared");
            Assert.True(wrong > 0.002 * Math.Pow(nut.Diameter, 3), $"{nut.Name} goes into the other hand: {wrong:0.###} mm3");
        }
    }

    [Fact]
    public void APrintableThreadGoesIntoNoStandardNut()
    {
        var m = Threads.Metric.Single(m => m.Name == "M12");
        var rod = Threads.Build(Of(m, ThreadKind.Rod) with { Form = ThreadForm.Printable, Length = m.NutHeight + 2 * m.Pitch });
        Assert.True(Shared(rod, Threads.Build(Of(m, ThreadKind.Nut))) > 5);
    }

    /// <summary>All of it, the lead-in at each end too, which leans the flanks out further than they lean by themselves.</summary>
    [Theory]
    [InlineData(ThreadKind.Rod)]
    [InlineData(ThreadKind.Bolt)]
    [InlineData(ThreadKind.Nut)]
    public void ThePrintableThreadLeansOutNoMoreThanFortyFiveDegrees(ThreadKind kind)
    {
        double Steepest(ThreadOptions o)
        {
            var mesh = Threads.Build(o);
            float bed = mesh.ComputeBounds().Min.Z;
            double most = 0;
            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]], c = mesh.Positions[mesh.Indices[i + 2]];
                var n = Vector3.Cross(b - a, c - a);
                // Slivers a layer would never show have no lean worth the name.
                if (n.Length() < 2e-4f || MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) < bed + 1e-3f) continue;
                most = Math.Max(most, Math.Asin(Math.Clamp(-n.Z / n.Length(), -1, 1)) * 180 / Math.PI);
            }
            return most;
        }

        foreach (var m in Threads.Metric.Concat(Threads.Inch).Where(m => m.Diameter >= 6))
        {
            var o = Of(m, kind) with { Form = ThreadForm.Printable };
            Assert.True(Steepest(o) < 45.5, $"{o.Name}: {Steepest(o):0.0} degrees");
            Assert.True(Steepest(o with { Form = ThreadForm.Standard }) > 55);
        }
    }

    /// <summary>
    /// Moved in by its clearance alone, a trapezoid's steep flank came half as near its nut's as a standard
    /// one does, and a lead screw bound at a clearance that a bolt turned with.
    /// </summary>
    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.4f)]
    [InlineData(0.8f)]
    public void ATrapezoidalScrewHasAsMuchRoomAsABolt(float clearance)
    {
        double Room(MetricSize m)
        {
            var nut = Of(m, ThreadKind.Nut, clearance);
            return MeshDistance.Between(Threads.Build(nut with { Kind = ThreadKind.Rod, Length = nut.NutHeight + 2 * nut.Pitch }), Threads.Build(nut))!.Value.Distance;
        }

        double bolt = Room(Threads.Metric.Single(m => m.Name == "M12")), screw = Room(Threads.Trapezoidal.Single(m => m.Name == "Tr12 x 3"));
        Assert.True(bolt > 0.15 * clearance, $"{bolt}");
        Assert.True(screw > 0.95 * bolt, $"{screw} mm against {bolt}");
    }

    [Fact]
    public void TheInchSizesAreWhatTheirNamesSay()
    {
        foreach (var m in Threads.Inch)
        {
            var parts = m.Name.Split('-');
            double inches = parts[0].StartsWith('#') ? 0.060 + 0.013 * int.Parse(parts[0][1..], CultureInfo.InvariantCulture)
                : double.Parse(parts[0].Split('/')[0], CultureInfo.InvariantCulture) / double.Parse(parts[0].Split('/')[1], CultureInfo.InvariantCulture);
            Assert.Equal(inches * 25.4, m.Diameter, 0.002);
            Assert.Equal(25.4 / int.Parse(parts[1], CultureInfo.InvariantCulture), m.Pitch, 0.001);
            Assert.True(m.AcrossFlats > 1.4 * m.Diameter && m.NutHeight > 0.6 * m.Diameter && m.HeadHeight < m.NutHeight, m.Name);
        }

        foreach (var m in Threads.Trapezoidal)
            Assert.Equal(m.Name, string.Create(CultureInfo.InvariantCulture, $"Tr{m.Diameter:0.##} x {m.Pitch:0.##}"));
    }

    private static readonly ScrewThread Tool = new();

    [Fact]
    public void AShallowPrintableThreadSaysWhatWouldHoldBetter()
    {
        bool Told(ThreadSize size, float pitch = 1) => Tool.Make(Tool.Default with { Size = size, Diameter = 8, Pitch = pitch, Profile = ThreadProfile.Printable }, Printer.Default)
            .Notes.Any(n => n.Contains("deep"));
        Assert.True(Told(ThreadSize.M8));
        Assert.False(Told(ThreadSize.M10));
        Assert.False(Told(ThreadSize.Custom, 2.5f));
    }

    [Fact]
    public void EachSizeInTheListIsTheOneItSays()
    {
        var sizes = Tool.Parameters.Single(p => p.Name == "Size").Choices;
        foreach (var (value, label) in sizes.Where(c => (ThreadSize)c.Value != ThreadSize.Custom))
        {
            var chosen = (ScrewThread.Settings)Tool.Adjusted(Tool.Default with { Size = ThreadSize.Custom }, Tool.Default with { Size = (ThreadSize)value }, "Size");
            var o = ScrewThread.Options(chosen);
            Assert.Equal(label, o.SizeName);
            Assert.Equal((chosen.Diameter, chosen.Pitch), (o.Diameter, o.Pitch));
            Assert.Null(Tool.Make(chosen, Printer.Default).Refusal);
        }
    }

    [Fact]
    public void TheProfileGoesWithTheSizeAndTheSizeWithTheProfile()
    {
        ScrewThread.Settings Set(ScrewThread.Settings was, ScrewThread.Settings now, string what) => (ScrewThread.Settings)Tool.Adjusted(was, now, what);

        var lead = Set(Tool.Default, Tool.Default with { Size = ThreadSize.Tr16 }, "Size");
        Assert.Equal((ThreadProfile.Trapezoidal, 4f, 27f), (lead.Profile, lead.Pitch, lead.AcrossFlats));
        Assert.Equal(ThreadProfile.Standard, Set(lead, lead with { Size = ThreadSize.M8 }, "Size").Profile);

        var printable = Tool.Default with { Profile = ThreadProfile.Printable };
        Assert.Equal((ThreadSize.M8, ThreadProfile.Printable), (Set(Tool.Default, printable, "Profile").Size, Set(Tool.Default, printable, "Profile").Profile));
        Assert.Equal(ThreadProfile.Printable, Set(printable, printable with { Size = ThreadSize.Quarter }, "Size").Profile);

        // There is no trapezoidal M8: its numbers are kept, and it is no longer called that.
        var odd = Set(Tool.Default, Tool.Default with { Profile = ThreadProfile.Trapezoidal }, "Profile");
        Assert.Equal((ThreadSize.Custom, 8f, 1.25f), (odd.Size, odd.Diameter, odd.Pitch));
        Assert.Equal("Tr8 x 1.25", ScrewThread.Options(odd).SizeName);

        // Both given at once, as over MCP, whichever comes last.
        Assert.Equal(ThreadForm.Trapezoidal, ScrewThread.Options(Tool.Default with { Size = ThreadSize.Tr8 }).Form);
        Assert.Equal("M8 45-degree LH nut", ScrewThread.Options(printable with { LeftHand = true, Kind = ThreadKind.Nut }).Name);
    }

    [Fact]
    public void AThreadSavedBeforeThereWereProfilesIsWhatItWas()
    {
        var old = (ScrewThread.Settings)Recipes.Read(Tool, """{"Kind":"Bolt","Size":"M10","Diameter":10,"Pitch":1.5,"Length":25,"Clearance":0.3,"Body":"Round","AcrossFlats":16,"NutHeight":8.4,"HeadHeight":6.4}""");
        Assert.Equal((ThreadSize.M10, ThreadProfile.Standard, false), (old.Size, old.Profile, old.LeftHand));
        Assert.Equal("M10 x 25 bolt", Tool.Make(old, Printer.Default).Parts[0].Name);
    }

    [Theory]
    [InlineData(ThreadSize.Tr12, ThreadProfile.Trapezoidal, "Tr12 x 3 bolt 0.1")]
    [InlineData(ThreadSize.Half, ThreadProfile.Printable, "1/2-13 bolt 0.1")]
    public void TheFitTestIsMadeInTheProfileAskedFor(ThreadSize size, ThreadProfile profile, string first)
    {
        var test = new ThreadFitTest();
        var made = test.Make(test.Default with { Size = size, Profile = profile, Pairs = 2 }, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
        Assert.Contains(made.Parts, p => p.Name == first);
        var standard = test.Make(test.Default with { Size = ThreadSize.Half, Pairs = 2 }, Printer.Default);
        Assert.NotEqual(standard.Parts[0].Mesh.ComputeSignedVolume(), made.Parts[0].Mesh.ComputeSignedVolume(), 1);
    }
}
