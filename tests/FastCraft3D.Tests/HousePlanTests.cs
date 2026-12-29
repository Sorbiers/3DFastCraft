using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using Xunit;
using Xunit.Abstractions;

namespace FastCraft3D.Tests;

public class HousePlanTests(ITestOutputHelper output)
{
    private static bool Box(Vector2 p, float x0, float y0, float x1, float y1) => p.X >= x0 && p.X < x1 && p.Y >= y0 && p.Y < y1;

    /// <summary>
    /// A house of 8 x 5 m, 20 mm to a sample: a front door with its swing (90 cm), a window with three lines (1.6 m),
    /// a hole in the outside wall 2.4 m wide with nothing drawn in it, and inside a wall with a sliding door in it
    /// (90 cm, a line along the wall) and a passage of 1.8 m.
    /// </summary>
    internal static Greyscale House(float askew = 0f)
    {
        const int w = 480, h = 330;
        var middle = new Vector2(w / 2f, h / 2f);
        var back = Matrix3x2.CreateRotation(-askew * MathF.PI / 180f, middle);
        static float Ink(Vector2 p)
        {
            bool shell = Box(p, 40, 40, 440, 290) && !Box(p, 55, 55, 425, 275);
            bool inside = Box(p, 230, 55, 238, 275);
            bool frontDoor = Box(p, 80, 275, 125, 290), window = Box(p, 100, 40, 180, 55), hole = Box(p, 425, 100, 440, 220);
            bool slide = Box(p, 230, 70, 238, 115), passage = Box(p, 230, 150, 238, 240);
            if (shell && !frontDoor && !window && !hole || inside && !slide && !passage) return 1f;
            if (window && (p.Y < 41.2f || p.Y >= 53.8f || MathF.Abs(p.Y - 47.5f) < 0.6f)) return 1f;
            if (slide && MathF.Abs(p.X - 234f) < 0.6f) return 1f;
            // The front door, open inward: its leaf, and the quarter circle it swings through.
            var swing = p - new Vector2(80, 275);
            if (swing.X >= 0 && swing.Y <= 0 && MathF.Abs(swing.Length() - 45) < 0.6f || Box(p, 80, 230, 81.2f, 275)) return 1f;
            return Box(p, 300, 150, 340, 151.2f) || Box(p, 300, 150, 301.2f, 190) ? 1f : 0f; // a table
        }

        var ink = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int v = 0; v < 4; v++)
                    for (int u = 0; u < 4; u++) sum += Ink(Vector2.Transform(new Vector2(x + (u + 0.5f) / 4, y + (v + 0.5f) / 4), back));
                ink[y * w + x] = sum / 16;
            }
        return new Greyscale(w, h, ink);
    }

    /// <summary>
    /// One room with a wall 16 thick, a window of 50 in it (a metre, no wider than a door) drawn one way or another,
    /// and an open door in the wall opposite. Across the wall is from nought at its outer face to 16.
    /// </summary>
    private static Greyscale OneWindow(Func<float, float, float> drawn, float askew = 0f)
    {
        const int w = 360, h = 300;
        var middle = new Vector2(w / 2f, h / 2f);
        var back = Matrix3x2.CreateRotation(-askew * MathF.PI / 180f, middle);
        float Ink(Vector2 p)
        {
            if (Box(p, 150, 25, 200, 70) && drawn(p.X - 150, p.Y - 40) is var ink and >= 0) return ink;
            return Box(p, 40, 40, 320, 260) && !Box(p, 56, 56, 304, 244) && !Box(p, 150, 40, 200, 56) && !Box(p, 150, 244, 196, 260) ? 1f : 0f;
        }
        var samples = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int v = 0; v < 4; v++)
                    for (int u = 0; u < 4; u++) sum += Ink(Vector2.Transform(new Vector2(x + (u + 0.5f) / 4, y + (v + 0.5f) / 4), back));
                samples[y * w + x] = sum / 16;
            }
        return new Greyscale(w, h, samples);
    }

    /// <summary>A line along the wall, so far in from its outer face.</summary>
    private static bool Line(float across, float at, float thick = 1.4f) => MathF.Abs(across - at) < thick / 2;

    public static TheoryData<string> WaysToDrawAWindow => new()
        { "one line", "two lines at the faces", "two lines in the middle", "three lines", "four lines", "a box", "a box in the middle", "gray", "pale gray", "gray with lines", "thick lines",
         "a sill outside", "a line with a post", "gray lines", "two panes" };

    private static float Window(string way, float along, float across)
    {
        bool within = across is >= 0 and < 16;
        bool ends = within && (along < 1.4f || along > 48.6f), faces = Line(across, 0.7f) || Line(across, 15.3f);
        bool box = across is >= 5 and < 11 && (Line(across, 5.7f) || Line(across, 10.3f) || along < 1.4f || along > 48.6f);
        return way switch
        {
            "one line" => Line(across, 8) ? 1 : 0,
            "two lines at the faces" => faces ? 1 : 0,
            "two lines in the middle" => Line(across, 6) || Line(across, 10) ? 1 : 0,
            "three lines" => faces || Line(across, 8) ? 1 : 0,
            "four lines" => faces || Line(across, 6) || Line(across, 10) ? 1 : 0,
            "a box" => faces || ends ? 1 : 0,
            "a box in the middle" => box ? 1 : 0,
            "gray" => within ? 0.4f : 0,
            "pale gray" => within ? 0.18f : 0,
            "gray with lines" => faces ? 1 : within ? 0.3f : 0,
            "thick lines" => Line(across, 1.5f, 3) || Line(across, 14.5f, 3) ? 1 : 0,
            "a sill outside" => faces || Line(across, -4) ? 1 : 0,
            "a line with a post" => Line(across, 8) || within && MathF.Abs(along - 25) < 1.5f ? 1 : 0,
            "gray lines" => faces || Line(across, 8) ? 0.45f : 0,
            _ => box || across is >= 5 and < 11 && MathF.Abs(along - 25) < 1 ? 1 : 0
        };
    }

    /// <summary>However it is drawn a window is one, and the way out is a door.</summary>
    [Theory]
    [MemberData(nameof(WaysToDrawAWindow))]
    public void AWindowIsAWindowHoweverItIsDrawn(string way)
    {
        foreach (float askew in new[] { 0f, 1.2f })
        {
            var plan = new HousePlan(OneWindow((along, across) => Window(way, along, across), askew));
            plan.Take(HousePlan.Look(plan.Ink));
            plan.Measure(new(40, 0), new(320, 0), 5600);
            string all = $"{way} {askew}, thinnest {plan.Now!.Thinnest}: " + string.Join("; ", plan.Openings().Select(o => $"{o.Kind} {o.Opening}"));
            output.WriteLine(all);
            Assert.True(plan.Openings().Count() == 2, all);
            Assert.True(plan.Openings().Single(o => o.Opening.Middle.Y < 150).Kind == OpeningKind.Window, all);
            Assert.True(plan.Openings().Single(o => o.Opening.Middle.Y > 150).Kind == OpeningKind.Door, all);
        }
    }

    private static HousePlan Read(float askew = 0f)
    {
        var plan = new HousePlan(House(askew));
        plan.Take(HousePlan.Look(plan.Ink));
        return plan;
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.5f)]
    [InlineData(-3f)]
    public void DoorsAndWindowsAreToldApart(float askew)
    {
        var plan = Read(askew);
        foreach (var (o, k) in plan.Openings()) output.WriteLine($"{k} {o}");
        var turn = Matrix3x2.CreateRotation(askew * MathF.PI / 180f, new(240, 165));
        OpeningKind At(float x, float y) => plan.Openings().Single(o => Vector2.Distance(o.Opening.Middle, Vector2.Transform(new(x, y), turn)) < 4).Kind;

        Assert.Equal(5, plan.Openings().Count());
        Assert.Equal(OpeningKind.Door, At(102.5f, 282.5f));
        Assert.Equal(OpeningKind.Window, At(140, 47.5f));
        Assert.Equal(OpeningKind.Window, At(432.5f, 160)); // nothing drawn, but wider than a door
        Assert.Equal(OpeningKind.Door, At(234, 92.5f)); // a line along the wall, but inside the house
        Assert.Equal(OpeningKind.Open, At(234, 195));

        // The door of 45 samples is taken to be 85 cm: 18.9 mm to a sample, where it is 20.
        Assert.True(plan.IsGuessed);
        Assert.InRange(plan.PerSample, 18.3f, 19.5f);
        plan.Measure(new(40, 20), new(440, 20), 8000);
        Assert.Equal(20f, plan.PerSample, 3);
        Assert.InRange(plan.Size.X, 7950f, askew == 0f ? 8050f : 8300f);
    }

    [Fact]
    public void ItStandsUpWithTheWallOverItsDoorsAndRoundItsWindows()
    {
        var plan = Read();
        plan.Measure(new(40, 0), new(440, 0), 8000);
        var house = plan.Build(50f, HouseHeights.Default, 2f, out bool open);
        Assert.False(open);
        Assert.True(house.CheckHealth().IsPrintable);
        var size = house.ComputeBounds().Size;
        Assert.Equal(160f, size.X, 0.5f);
        Assert.Equal(100f, size.Y, 0.5f);
        Assert.Equal(52f, size.Z, 2);

        // 0.4 mm of the model to a sample. Volumes, in cubic millimetres: the shell and the wall inside...
        static double M(double wide, double thick, double tall) => wide * 0.4 * thick * 0.4 * tall;
        double walls = M(400, 250, 50) - M(370, 220, 50) + M(8, 220, 50);
        // ...less the door openings to 41 mm, the windows from 18 to 42, and all of the passage; and the floor.
        double wanted = walls - M(45, 15, 41) - M(45, 8, 41) - M(80, 15, 24) - M(120, 15, 24) - M(90, 8, 50) + M(400, 250, 2);
        output.WriteLine($"{house.ComputeSignedVolume():0} for {wanted:0}");
        Assert.InRange(house.ComputeSignedVolume() / wanted, 0.99, 1.01);

        // Without a floor, and with doors to the ceiling: nothing over them.
        var bare = plan.Build(50f, HouseHeights.Default with { Door = 2500 }, 0f, out _);
        Assert.True(bare.CheckHealth().IsPrintable);
        Assert.InRange(bare.ComputeSignedVolume() / (wanted - M(400, 250, 2) - M(45, 15, 9) - M(45, 8, 9)), 0.99, 1.01);
    }

    [Fact]
    public void AClickMakesAnOpeningSomethingElseAndItStaysThatWhenTheWallsAreFoundAgain()
    {
        var plan = Read();
        PlanOpening Front() => plan.Openings().Single(o => Vector2.Distance(o.Opening.Middle, new(102.5f, 282.5f)) < 4).Opening;
        Assert.Equal(OpeningKind.Window, plan.Change(Front()));
        Assert.Equal(OpeningKind.Open, plan.Change(Front()));
        Assert.Equal(OpeningKind.Wall, plan.Change(Front()));

        plan.Take(HousePlan.Look(plan.Ink, plan.Now!.Dark, plan.Now.Thinnest + 0.8f));
        Assert.Equal(OpeningKind.Wall, plan.Openings().Single(o => o.Opening == Front()).Kind);
        Assert.True(plan.Build(100f, HouseHeights.Default, 1.2f, out _).CheckHealth().IsPrintable);
        Assert.Equal(OpeningKind.Door, plan.Change(Front()));
    }

    [Fact]
    public void WallsThatCloseRoundNothingHaveNoFloor()
    {
        var ink = new float[200 * 200];
        for (int y = 90; y < 100; y++) for (int x = 20; x < 180; x++) ink[y * 200 + x] = 1f;
        var plan = new HousePlan(new Greyscale(200, 200, ink));
        plan.Take(HousePlan.Look(plan.Ink, 0.5f, 6f));
        Assert.Empty(plan.Openings());
        var wall = plan.Build(50f, HouseHeights.Default, 2f, out bool open);
        Assert.True(open);
        Assert.Equal(50f, wall.ComputeBounds().Size.Z, 2);
    }

    /// <summary>Each goes in its opening with the gap round it, its face outdoors, and touches nothing on the way.</summary>
    [Theory]
    [InlineData(0f, 50f)]
    [InlineData(2f, 50f)]
    [InlineData(-3f, 25f)]
    [InlineData(0f, 87f)]
    public void EveryDoorAndWindowGoesInItsOpening(float askew, float scale)
    {
        var plan = Read(askew);
        plan.Measure(new(40, 0), new(440, 0), 8000);
        var printer = Printer.Default;
        var house = plan.Build(scale, HouseHeights.Default, 2f, out _);
        var fitted = plan.Fit(scale, HouseHeights.Default, 2f, printer, glass: true, flat: false, out int left);
        Assert.Equal(0, left);
        Assert.Equal([OpeningKind.Door, OpeningKind.Door, OpeningKind.Window, OpeningKind.Window], fitted.Select(f => f.Kind).Order());

        var middle = house.ComputeBounds().Center;
        foreach (var f in fitted)
        {
            var place = Matrix4x4.CreateRotationZ(f.Turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(f.At);
            foreach (var part in f.Made.Parts)
            {
                var stood = MeshTransform.Transformed(part.Mesh, place);
                var shared = FastCraft3D.Geometry.Csg.ManifoldCsg.Intersect(house, stood);
                Assert.True(shared is null || shared.ComputeSignedVolume() < 0.01, $"{f.Kind} {f.Turn}: {shared?.ComputeSignedVolume()} mm3 in the walls");
            }

            var frame = f.Made.Parts[0].Mesh.ComputeBounds();
            Assert.Equal((f.Kind == OpeningKind.Door ? 2050 : 1200) / scale - printer.XyClearance * (f.Kind == OpeningKind.Door ? 1 : 2), frame.Size.Z, 0.02f);
            Assert.Equal(f.Kind == OpeningKind.Door ? 2f : 2f + 900 / scale + printer.XyClearance, f.At.Z, 0.01f);

            // Its face is the way it is turned to, from its back: away from the middle of the house, for those in the outside walls.
            var facing = Vector3.TransformNormal(-Vector3.UnitY, place);
            bool inside = MathF.Abs(f.At.X - middle.X) < 40 * 50 / scale && MathF.Abs(f.At.Y - middle.Y) < 45 * 50 / scale;
            if (!inside) Assert.True(Vector3.Dot(facing, f.At - middle) > 0, $"{f.Kind} at {f.At} faces {facing}");
        }
        output.WriteLine(string.Join(Environment.NewLine, fitted.Select(f => f.Settings)));
    }

    /// <summary>
    /// Every window and door the Library ships, as the type of all of them in the house: each goes in, or on the wall
    /// round its opening, without cutting into the wall; and the house is closed with the wall made round the ones
    /// that are not square.
    /// </summary>
    [Fact]
    public void WhateverTypeIsChosenGoesInItsOpening()
    {
        var printer = Printer.Default;
        var wrong = new List<string>();
        foreach (var (kind, generator) in new (OpeningKind, Generator)[] { (OpeningKind.Window, new Window()), (OpeningKind.Door, new Door()) })
            Parallel.ForEach(generator.Presets.SelectMany(p => new[] { (Preset: p, Scale: 43f, Askew: 0f), (Preset: p, Scale: 60f, Askew: 2f) }), one =>
            {
                string name = $"{generator.Title} {one.Preset.Name} 1:{one.Scale}";
                var plan = Read(one.Askew);
                plan.Measure(new(40, 0), new(440, 0), 8000);
                var style = new HouseStyle(generator.SettingsOf(one.Preset, printer), 50f);
                var fitted = plan.Fit(one.Scale, HouseHeights.Default, 2f, printer, true, false, out int left, kind == OpeningKind.Window ? new(style) : new(null, style, style));
                var house = plan.Build(one.Scale, HouseHeights.Default, 2f, out _, fitted);
                lock (wrong)
                {
                    if (left > 0) wrong.Add($"{name}: {left} left open");
                    if (!house.CheckHealth().IsPrintable) wrong.Add($"{name}: the house is open");
                }
                foreach (var f in fitted.Where(f => f.Kind == kind))
                {
                    // What was asked for, and not what is made when that does not fit.
                    bool asked = (f.Settings, style.Settings) switch
                    {
                        (Window.Settings a, Window.Settings b) => (a.Type, a.Shape, a.Trim, a.Shutters) == (b.Type, b.Shape, b.Trim, b.Shutters),
                        (Door.Settings a, Door.Settings b) => (a.Leaf, a.Shape, a.Sidelights) == (b.Leaf, b.Shape, b.Sidelights),
                        _ => false
                    };
                    var place = Matrix4x4.CreateRotationZ(f.Turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(f.At);
                    double shared = f.Made.Parts.Sum(p => FastCraft3D.Geometry.Csg.ManifoldCsg.Intersect(house, MeshTransform.Transformed(p.Mesh, place))?.ComputeSignedVolume() ?? 0);
                    lock (wrong)
                    {
                        if (!asked) wrong.Add($"{name}: made as {f.Settings}");
                        if (shared > 0.02) wrong.Add($"{name}, turned {f.Turn:0}: {shared:0.00} mm3 in the wall");
                    }
                }
            });
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>The wall round an arched window has its shape: less than a square hole takes out, and nothing across the glass.</summary>
    [Fact]
    public void TheWallFollowsAnArch()
    {
        var plan = Read();
        plan.Measure(new(40, 0), new(440, 0), 8000);
        var style = new HouseStyle(((Window.Settings)new Window().Defaults()) with { Shape = WindowShape.Round, Sill = false }, 50f);
        var fitted = plan.Fit(50f, HouseHeights.Default, 0f, Printer.Default, true, false, out _, new(style));
        var square = plan.Build(50f, HouseHeights.Default, 0f, out _);
        var round = plan.Build(50f, HouseHeights.Default, 0f, out _, fitted);
        // Two openings 32 and 48 by 24, in a wall 6 thick, filled round a circle of 24.
        double filled = 6 * ((32 + 48) * 24 - 2 * Math.PI * 12 * 12);
        Assert.InRange((round.ComputeSignedVolume() - square.ComputeSignedVolume()) / filled, 0.97, 1.03);
        Assert.Null(plan.Fit(50f, HouseHeights.Default, 0f, Printer.Default, true, false, out _)[0].Round);
    }

    /// <summary>
    /// A preset chosen for a door that stands in its wall: French doors are 18 x 25 mm, and one of 19 x 47 came out as
    /// that, with a hole over it. Every preset, at the sizes doors and windows have in a house.
    /// </summary>
    [Fact]
    public void APresetChosenForOneInPlaceKeepsItsSize()
    {
        var printer = Printer.Default;
        var wrong = new List<string>();
        foreach (var (generator, sizes) in new (Generator, (float Wide, float Tall, float Deep)[])[]
                 {
                     (new Door(), [(19.318f, 47.474f, 1.2f), (24, 48, 4), (14, 32, 1.2f), (40, 50, 3)]),
                     (new Window(), [(26, 27.5f, 2.8f), (48, 24, 3), (14, 20, 1.6f), (18, 18, 1.2f)])
                 })
            foreach (var (wide, tall, deep) in sizes)
            {
                var shape = generator.Shape;
                var now = shape.With(shape.With(shape.With(generator.Defaults(), "Width", wide), "Height", tall), "Depth", deep);
                foreach (var preset in generator.Presets)
                {
                    var fitted = Looks.Fitted(generator, generator.SettingsOf(preset, printer), now, printer);
                    foreach (var (name, size) in new[] { ("Width", wide), ("Height", tall), ("Depth", deep) })
                        if ((float)shape.Read(fitted, name) != size) wrong.Add($"{preset.Name} at {wide} x {tall}: {name} is {shape.Read(fitted, name)}");
                    var made = generator.Make(fitted, printer);
                    // A round arch is half as tall as it is wide, and says so where there is no room for it.
                    bool noRoom = preset.Name.StartsWith("Arched", StringComparison.Ordinal) && tall < wide / 2 + 2;
                    if (made.IsRefused != noRoom) wrong.Add($"{preset.Name} at {wide} x {tall} x {deep}: {made.Refusal}");
                }
            }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));

        // In the panel: kept for one being edited, and the preset's own for a new one.
        foreach (bool kept in new[] { true, false })
        {
            object? seen = null;
            var thread = new Thread(() =>
            {
                var start = ((Door.Settings)new Door().Defaults()) with { Width = 15f, Height = 47f };
                var view = new GeneratorView(new Door(), start, GeneratorContext.Default, (_, _) => { }, kept ? "Apply" : "Insert", live: false, keepsSize: kept);
                view.ChoosePreset("French doors");
                view.Choose("Type", DoorType.Double);
                seen = view.Current;
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            var door = Assert.IsType<Door.Settings>(seen);
            Assert.Equal((2, kept ? 15f : 18f, kept ? 47f : 25f), (door.Leaves, door.Width, door.Height));
        }
    }

    [Fact]
    public void AnOpeningTooSmallForOneIsLeftOpenAndCounted()
    {
        var plan = Read();
        plan.Measure(new(40, 0), new(440, 0), 8000);
        // 90 cm is 2.25 mm at 1:400.
        var fitted = plan.Fit(400f, HouseHeights.Default, 1f, Printer.Default, true, false, out int left);
        Assert.Equal(4, left + fitted.Count);
        Assert.True(left >= 2);
    }

    /// <summary>At any scale and any heights, sensible or not, the house is closed.</summary>
    [Fact]
    public void TheHouseIsClosedWhateverItsHeights()
    {
        foreach (float askew in new[] { 0f, 2f })
        {
            var plan = Read(askew);
            foreach (float scale in new[] { 20f, 87f, 160f })
                foreach (var heights in new HouseHeights[] { new(2500, 2050, 900, 1200), new(2400, 2400, 0, 2400), new(2000, 2600, 1900, 900), new(3000, 100, 400, 50) })
                    foreach (float floor in new[] { 0f, 0.8f, 5f })
                        Assert.True(plan.Build(scale, heights, floor, out _).CheckHealth().IsPrintable, $"{askew} {scale} {heights} {floor}");
        }
    }
}
