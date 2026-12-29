using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The shapes behind Shape... on the Insert tab.</summary>
public class ReadyShapesTests
{
    public static TheoryData<ReadyShape> Shapes()
    {
        var shapes = new TheoryData<ReadyShape>();
        foreach (var shape in ReadyShapes.All) shapes.Add(shape);
        return shapes;
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void EveryShapeIsAClosedSolidStandingOnThePlate(ReadyShape shape)
    {
        var mesh = ReadyShapes.Create(shape);
        var health = mesh.CheckHealth();
        var box = mesh.ComputeBounds();

        Assert.True(health.IsPrintable, $"{shape}: {health.Describe()}");
        Assert.Equal(0, box.Min.Z, 1e-3f);
        Assert.InRange(box.Size.Length(), 20f, 250f);
        Assert.InRange(mesh.TriangleCount, 8, 25_000);
        Assert.Single(MeshComponents.Split(mesh));
        Assert.NotEqual("", ReadyShapes.About(shape));
        if (Environment.GetEnvironmentVariable("FC_SHAPES") is { } folder)
            File.WriteAllBytes(Path.Combine(folder, $"{(int)shape:00}-{shape}.png"), FastCraft3D.Io.MeshThumbnail.Png([(mesh, new Vector3(0.3f, 0.55f, 0.85f))], 176)!);
    }

    /// <summary>A mesh can be closed and still pass through itself, which a slicer fills in or leaves out as it likes.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void NoShapePassesThroughItself(ReadyShape shape)
    {
        // Through itself, the volume joined up differs from the volume the skin says it has.
        var mesh = ReadyShapes.Create(shape);
        var joined = FastCraft3D.Geometry.Csg.ManifoldCsg.UnionAll([mesh, MeshTransform.Transformed(Primitives.Box(1, 1, 1), Matrix4x4.CreateTranslation(200, 0, 0))])!;
        Assert.Equal(mesh.ComputeSignedVolume() + 1, joined.ComputeSignedVolume(), mesh.ComputeSignedVolume() * 0.002);
    }

    [Theory]
    [InlineData("Egg", ReadyShape.Egg)]
    [InlineData("flared cone", ReadyShape.FlaredCone)]
    [InlineData("FlaredCone", ReadyShape.FlaredCone)]
    [InlineData("Möbius strip", ReadyShape.MobiusStrip)]
    [InlineData("mobius strip", ReadyShape.MobiusStrip)]
    public void AShapeIsFoundByItsNameHoweverItIsWritten(string text, ReadyShape shape) => Assert.Equal(shape, ReadyShapes.Find(text));

    [Fact]
    public void AWordThatIsNoShapeFindsNone()
    {
        Assert.Null(ReadyShapes.Find("Cube"));
        Assert.Null(ReadyShapes.Find(" "));
        Assert.Equal(ReadyShapes.All.Count, ReadyShapes.All.Select(ReadyShapes.Name).Distinct().Count());
        Assert.All(ReadyShapes.All, s => Assert.Equal(s, ReadyShapes.Find(ReadyShapes.Name(s))));
    }

    [Fact]
    public void ABrilliantHasItsFiftySevenFacetsAndAGirdle()
    {
        var mesh = ReadyShapes.Create(ReadyShape.Brilliant);
        var normals = new HashSet<(int, int, int)>();
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]], c = mesh.Positions[mesh.Indices[i + 2]];
            var n = 200f * Vector3.Normalize(Vector3.Cross(b - a, c - a));
            normals.Add(((int)MathF.Round(n.X), (int)MathF.Round(n.Y), (int)MathF.Round(n.Z)));
        }
        Assert.InRange(normals.Count, 57 + 16, 57 + 16 + 4);
    }

    /// <summary>It rested on the one point its wire begins at, however flat that was cut.</summary>
    /// <summary>Somebody will make a holder round it, so it has to be the size of one.</summary>
    [Fact]
    public void ACanIsTheSizeOfARealOneAndAVaseIsOpenAtTheTop()
    {
        var can = ReadyShapes.Create(ReadyShape.SodaCan).ComputeBounds().Size;
        Assert.Equal(66.2f, can.X, 0.1f);
        Assert.Equal(122.2f, can.Z, 0.1f);

        // What it holds: a rod down its neck to just over the floor meets nothing, and to the plate it meets the floor.
        var vase = ReadyShapes.Create(ReadyShape.Vase);
        Mesh Rod(float low) => MeshTransform.Transformed(Primitives.Prism(15, 200, 48), Matrix4x4.CreateTranslation(0, 0, low + 100));
        Assert.Equal(0, FastCraft3D.Geometry.Csg.ManifoldCsg.Intersect(vase, Rod(3.1f))?.TriangleCount ?? 0);
        Assert.InRange(FastCraft3D.Geometry.Csg.ManifoldCsg.Intersect(vase, Rod(-10))!.ComputeSignedVolume(), 1900, 2300);
    }

    [Fact]
    public void TheSpringStandsOnACoilAndNotOnItsEnd()
    {
        var low = ReadyShapes.Create(ReadyShape.Spring).Positions.Where(p => p.Z < 1e-3f).ToList();
        var all = Enumerable.Range(0, 8).Select(i => new Vector3(MathF.Cos(i * MathF.PI / 4f), MathF.Sin(i * MathF.PI / 4f), 0));
        Assert.All(all, way => Assert.True(low.Max(p => Vector3.Dot(p, way)) > 1f, $"nothing under it towards {way}"));
    }

    // --- What the Library makes of the same two --------------------------------------------------

    [Fact]
    public void ASpringIsAsWideAndAsTallAsItIsTyped()
    {
        var spring = new FastCraft3D.Generators.Mechanisms.Spring();
        var made = spring.Make(spring.Default with { Diameter = 30, Length = 55, Wire = 3, Turns = 5.5f }, Printer.Default);
        var box = made.Parts.Single().Mesh.ComputeBounds();
        Assert.Equal(30, box.Size.X, 0.1f);
        Assert.Equal(30, box.Size.Y, 0.1f);
        Assert.Equal(55, box.Size.Z, 0.01f);
    }

    /// <summary>What the refusal says is the most is taken, and a little more is not.</summary>
    [Fact]
    public void ASpringThatIsRefusedSaysHowManyTurnsWouldDo()
    {
        var spring = new FastCraft3D.Generators.Mechanisms.Spring();
        var tight = spring.Default with { Length = 30, Wire = 3, Turns = 12 };
        string refusal = spring.Make(tight, Printer.Default).Refusal!;
        float most = float.Parse(System.Text.RegularExpressions.Regex.Match(refusal, @"At most ([\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(spring.Make(tight with { Turns = most }, Printer.Default).IsRefused);
        Assert.True(spring.Make(tight with { Turns = most + 0.2f }, Printer.Default).IsRefused);
    }

    [Fact]
    public void AHandlesHoleTakesTheTangAndNoMore()
    {
        var handle = new FastCraft3D.Generators.Fasteners.ToolHandle();
        Mesh Made(FastCraft3D.Generators.Fasteners.TangShape tang) => handle.Make(handle.Default with { Tang = tang, Fit = 0 }, Printer.Default).Parts.Single().Mesh;
        double solid = Made(FastCraft3D.Generators.Fasteners.TangShape.None).ComputeSignedVolume();
        double round = Made(FastCraft3D.Generators.Fasteners.TangShape.Round).ComputeSignedVolume();
        double flat = Made(FastCraft3D.Generators.Fasteners.TangShape.Flat).ComputeSignedVolume();

        Assert.Equal(Math.PI * 2.5 * 2.5 * 45, solid - round, 15.0);
        Assert.Equal((8 + 3) / 2.0 * 3 * 45, solid - flat, 2.0);
    }

    // --- The panel -------------------------------------------------------------------------------

    private static void WithModel(Action<MainViewModel> body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            // A collection of its own: the real one is somebody's Documents.
            string folder = Path.Combine(Path.GetTempPath(), "3dfc-shapes-" + Guid.NewGuid().ToString("N"));
            try { body(new MainViewModel { Collection = new ShapeCollection(folder, File.Delete) }); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void AClickOnAShapePutsItOnThePlateAndGivesThePanelBack() => WithModel(model =>
    {
        model.OpenShapesCommand.Execute(null);
        var panel = Assert.IsType<ShapesPanel>(model.OpenPanel);
        var tiles = ((WrapPanel)panel.FindName("Tiles")).Children.OfType<Button>().ToList();
        Assert.Equal(ReadyShapes.All.Count, tiles.Count);

        Press(tiles[(int)ReadyShape.Heart]);

        Assert.Null(model.OpenPanel);
        var heart = Assert.Single(model.Scene.Objects);
        Assert.Equal("Heart", heart.Name);
        Assert.True(heart.IsSelected);
        Assert.Equal(0, heart.WorldBounds.Min.Z, 1e-3f);

        model.UndoCommand.Execute(null);
        Assert.Empty(model.Scene.Objects);
    });

    [Fact]
    public void ASecondShapeGoesBesideTheFirst() => WithModel(model =>
    {
        model.InsertCommand.Execute(ReadyShape.Egg);
        model.InsertCommand.Execute("Spring");
        var (egg, spring) = (model.Scene.Objects[0].WorldBounds, model.Scene.Objects[1].WorldBounds);
        Assert.True(egg.Max.X < spring.Min.X || spring.Max.X < egg.Min.X || egg.Max.Y < spring.Min.Y || spring.Max.Y < egg.Min.Y);
    });

    [Fact]
    public void TheShapesLeadOnToTheLibraryAndTheLibraryMakesWayForThem() => WithModel(model =>
    {
        model.OpenShapesCommand.Execute(null);
        Press((Button)((ShapesPanel)model.OpenPanel!).FindName("LibraryButton"));
        Assert.IsType<LibraryView>(model.OpenPanel!.Content);

        model.OpenShapesCommand.Execute(null);
        Assert.IsType<ShapesPanel>(model.OpenPanel);

        model.OpenLibraryCommand.Execute(null);
        Assert.IsType<LibraryView>(model.OpenPanel!.Content);
    });

    /// <summary>They only list things, and the numbers of what is selected were out of reach until they were closed.</summary>
    [Fact]
    public void AnObjectsPropertiesStayBesideTheShapesAndTheLibrary() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        foreach (var open in new[] { model.OpenShapesCommand, model.OpenLibraryCommand })
        {
            open.Execute(null);
            Assert.True(model.PropertiesVisible);
            Assert.True(model.NothingInHand);
            Assert.Same(model.OpenPanel, model.BrowsePanel);
            Assert.Null(model.HeldPanel);
        }

        model.ShowPanel(new ToolPanel { Title = "Smooth" });
        Assert.False(model.PropertiesVisible);
        Assert.Same(model.OpenPanel, model.HeldPanel);
        Assert.Null(model.BrowsePanel);
    });

    // --- The collection ----------------------------------------------------------------------------

    private static List<Button> Kept(MainViewModel model) => ((WrapPanel)((ShapesPanel)model.OpenPanel!).FindName("Kept")).Children.OfType<Button>().ToList();

    [Fact]
    public void AnObjectAddedToTheCollectionComesBackAsItWasInAnyProject() => WithModel(model =>
    {
        var box = new SceneObject("My box", Primitives.Box(10, 20, 30)) { Colour = new Vector3(1, 0, 0), Scale = new Vector3(2, 1, 1), Position = new Vector3(40, 40, 60) };
        model.Scene.Objects.Add(box);
        box.IsSelected = true;
        model.AddToCollectionCommand.Execute(null);
        Assert.Contains("My box", model.Status);
        model.Scene.Objects.Clear();

        model.OpenShapesCommand.Execute(null);
        Press(Assert.Single(Kept(model)));

        Assert.Null(model.OpenPanel);
        var back = Assert.Single(model.Scene.Objects);
        Assert.Equal("My box", back.Name);
        Assert.Equal(new Vector3(1, 0, 0), back.Colour);
        Assert.Equal(20, back.WorldBounds.Size.X, 0.01f);
        Assert.Equal(0, back.WorldBounds.Min.Z, 0.01f);
        Assert.NotEqual(box.Id, back.Id);

        model.UndoCommand.Execute(null);
        Assert.Empty(model.Scene.Objects);
    });

    [Fact]
    public void ASecondOfTheSameNameIsKeptBesideTheFirstAndEitherCanBeRemoved() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        model.AddToCollectionCommand.Execute(null);
        model.AddToCollectionCommand.Execute(null);
        Assert.Equal(["Cube", "Cube 2"], model.Collection.Files().Select(ShapeCollection.NameOf));

        model.OpenShapesCommand.Execute(null);
        var remove = Kept(model)[0].ContextMenu!.Items.OfType<MenuItem>().Single();
        remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Equal(["Cube 2"], model.Collection.Files().Select(ShapeCollection.NameOf));
        Assert.Single(Kept(model));
    });

    [Fact]
    public void AnAssemblyIsKeptWholeAndComesBackAsOne() => WithModel(model =>
    {
        model.InsertCommand.Execute("Cube");
        model.InsertCommand.Execute(ReadyShape.Star);
        model.SelectAllCommand.Execute(null);
        model.AssembleCommand.Execute(null);
        string name = Assert.Single(model.Scene.Assemblies).Name;
        model.AddToCollectionCommand.Execute(null);
        Assert.Equal(name, ShapeCollection.NameOf(Assert.Single(model.Collection.Files())));

        model.OpenShapesCommand.Execute(null);
        Press(Assert.Single(Kept(model)));
        Assert.Equal(2, model.Scene.Assemblies.Count());
        Assert.Equal(4, model.Scene.Objects.Count);
    });

    [Theory]
    [InlineData("a/b: c?", "a_b_ c_")]
    [InlineData("  end. ", "end")]
    [InlineData("...", "Shape")]
    public void ANameWindowsWillNotHaveIsMadeOneItWill(string given, string kept)
    {
        string folder = Path.Combine(Path.GetTempPath(), "3dfc-shapes-" + Guid.NewGuid().ToString("N"));
        try
        {
            var collection = new ShapeCollection(folder, File.Delete);
            Assert.Equal(kept, collection.Add(given, [new SceneObject("x", Primitives.Box(1, 1, 1))]));
            Assert.Equal(kept, ShapeCollection.NameOf(Assert.Single(collection.Files())));
            Assert.NotNull(ShapeCollection.Picture(collection.Files()[0]));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
