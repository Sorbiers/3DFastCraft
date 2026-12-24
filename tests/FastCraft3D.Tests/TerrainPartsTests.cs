using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>A survey cut into tiles and into the kinds of things its points are marked as.</summary>
public class TerrainPartsTests
{
    private static readonly TerrainBounds Plot = new(0, 0, 200, 100);

    /// <summary>A hill with a road over it, a pond, a wood and two houses, one of them against the edge.</summary>
    private static IEnumerable<TerrainPoint> Village()
    {
        for (double y = 0; y <= 100; y += 0.5)
            for (double x = 0; x <= 200; x += 0.5)
            {
                double z = 100 + 12 * Math.Exp(-(Math.Pow(x - 90, 2) + Math.Pow(y - 60, 2)) / 900);
                bool pond = Math.Pow(x - 160, 2) + Math.Pow(y - 30, 2) < 200, road = Math.Abs(y - 45 - 6 * Math.Sin(x / 20)) < 3;
                yield return new(x, y, z, (byte)(pond ? 9 : road ? 11 : 2));
                if (x is > 40 and < 55 && y is > 60 and < 72 || x < 9 && y is > 10 and < 22) yield return new(x, y, z + 8, 6);
                if (Math.Pow(x - 120, 2) + Math.Pow(y - 80, 2) < 150) yield return new(x, y, z + 5 + 3 * Math.Sin(x) * Math.Cos(y), 5);
            }
    }

    private static TerrainSet Made(TerrainOptions o, IEnumerable<TerrainPoint>? points = null, TerrainBounds? bounds = null) =>
        TerrainParts.Build(Terrain.Grid(points ?? Village(), bounds ?? Plot, o)!, o);

    private static double Volume(IEnumerable<TerrainPart> parts) => parts.Sum(p => p.Mesh.ComputeSignedVolume());

    private static void Sound(TerrainSet set, string of)
    {
        foreach (var part in set.Parts)
        {
            var health = part.Mesh.CheckHealth();
            Assert.True(health.IsWatertight, $"{of}: {part.Matter} of {part.Column}, {part.Row}: {health}");
            Assert.True(part.Mesh.ComputeSignedVolume() > 0, $"{of}: {part.Matter} is inside out");
            Assert.True(part.Mesh.ComputeBounds().Min.Z >= -1e-4f, of);
        }

        Assert.All(set.Keys, k => Assert.True(k.CheckHealth().IsWatertight && k.ComputeSignedVolume() > 0, of));
    }

    [Fact]
    public void EachKindIsAPartOfItsOwnAndTogetherTheyAreTheWhole()
    {
        var o = new TerrainOptions { Width = 200, Detail = 201, Base = 3 };
        var set = Made(o with { Separate = true });
        Sound(set, "village");

        Assert.Equal([TerrainMatter.Ground, TerrainMatter.Water, TerrainMatter.Road, TerrainMatter.Plants, TerrainMatter.Building], set.Parts.Select(p => p.Matter));

        // Nothing is made twice and nothing left out.
        double whole = Terrain.Build(Terrain.Grid(Village(), Plot, o)!, o).ComputeSignedVolume();
        Assert.Equal(whole, Volume(set.Parts), whole * 0.001);

        // A house goes down to its ground, so its walls are its own color; a road only skin deep.
        var house = set.Parts.Single(p => p.Matter == TerrainMatter.Building).Mesh.ComputeBounds();
        Assert.True(house.Size.Z > 8, $"{house.Size.Z}");
        var road = set.Parts.Single(p => p.Matter == TerrainMatter.Road).Mesh;
        Assert.True(road.ComputeSignedVolume() < 200 * 9 * TerrainParts.Skin * 1.2);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TilesFitThePlateAndMakeUpTheWhole(bool separate, bool keys)
    {
        var o = new TerrainOptions { Width = 400, Detail = 201, Base = 3, Separate = separate, Tile = (150, 120), Keys = keys };
        var set = Made(o);
        Sound(set, $"{separate} {keys}");

        Assert.Equal((3, 2), (set.Columns, set.Rows));
        Assert.Equal(6, set.Parts.Count(p => p.Matter == TerrainMatter.Ground));
        Assert.All(set.Parts, p => Assert.True(p.Mesh.ComputeBounds().Size is { X: <= 150.01f, Y: <= 120.01f }));

        double whole = Volume(Made(o with { Tile = null, Keys = false }).Parts);
        if (!keys)
        {
            Assert.Empty(set.Keys);
            Assert.Equal(whole, Volume(set.Parts), whole * 0.001);
            return;
        }

        // Two keys on each of the four upright seams' lengths of about 100, and on each of the three others.
        Assert.Equal(4 * 1 + 3 * 2, set.Keys.Count);
        double pockets = whole - Volume(set.Parts), solid = set.Keys.Sum(k => k.ComputeSignedVolume());
        Assert.InRange(pockets, solid * 1.05, solid * 1.6);
        Assert.All(set.Keys, k => Assert.True(k.ComputeBounds().Size.Z >= 0.8f));
    }

    [Fact]
    public void ASizeOfItsOwnCropsTheMiddleAndStretchesNothing()
    {
        var o = new TerrainOptions { Width = 120, Crop = (120, 90.5f), Detail = 150, Base = 2, Tile = (1000, 1000) };
        var frame = Terrain.Frame(Plot, o);
        Assert.Equal(100, frame.Along, 3);
        Assert.Equal(120 / 90.5 * 100, frame.Across, 3);
        Assert.Equal(100, (frame.MinX + frame.MaxX) / 2, 3);

        var box = Made(o).Parts.Single().Mesh.ComputeBounds();
        Assert.Equal(120f, box.Size.X, 0.01f);
        Assert.Equal(90.5f, box.Size.Y, 0.01f);

        // In degrees too, where a unit is not the same length each way.
        var degrees = new TerrainBounds(7, 46, 7.004, 46.001, 77_000, 111_000);
        var cropped = Terrain.Frame(degrees, o with { Crop = (100, 100), Width = 100 });
        Assert.Equal(cropped.Across, cropped.Along, 3);
        Assert.Equal(111, cropped.Along, 0.5);
    }

    /// <summary>Kinds scattered cell by cell, touching at corners and at the edge, which no real survey is as bad as.</summary>
    [Fact]
    public void WhateverLiesNextToWhateverEveryPartIsClosed()
    {
        var random = new Random(11);
        byte[] classes = [2, 2, 2, 5, 6, 9, 10, 11, 17, 1];
        for (int n = 0; n < 60; n++)
        {
            int grain = random.Next(1, 7);
            var patches = new Dictionary<(int, int), byte>();
            byte At(int x, int y) => patches.TryGetValue((x / grain, y / grain), out byte c) ? c : patches[(x / grain, y / grain)] = classes[random.Next(classes.Length)];
            var points = new List<TerrainPoint>();
            for (int y = 0; y <= 60; y++)
                for (int x = 0; x <= 80; x++)
                {
                    if (random.NextDouble() < 0.1) continue;
                    byte c = At(x, y);
                    double ground = 5 * Math.Sin(x / 9.0) + 4 * Math.Cos(y / 7.0);
                    points.Add(new(x, y, ground + (c is 5 or 6 or 17 ? 2 + 6 * random.NextDouble() : 0), c));
                }

            var o = new TerrainOptions
            {
                Width = 160, Detail = random.Next(30, 90), Base = 3, Separate = true, Exaggeration = 0.3f + 2 * (float)random.NextDouble(),
                Tile = n % 3 == 0 ? null : (50 + random.Next(60), 50 + random.Next(60)), Keys = n % 3 == 2
            };
            var (columns, rows, _) = Terrain.Shape(new(0, 0, 80, 60), o);
            if (TerrainParts.Problem(columns, rows, o) is not null) o = o with { Keys = false };
            Sound(Made(o, points, new(0, 0, 80, 60)), $"{n}: grain {grain}, {o}");
        }
    }

    [Fact]
    public void WhatCannotBeMadeSaysWhy()
    {
        var o = new TerrainOptions { Width = 300, Base = 1 };
        Assert.Contains("1.2 mm", TerrainParts.Problem(201, 101, o with { Separate = true }));
        Assert.Contains("2 mm", TerrainParts.Problem(201, 101, o with { Tile = (100, 100), Keys = true }));
        Assert.Contains("3 mm", TerrainParts.Problem(201, 101, o with { Base = 2, Tile = (100, 100), Keys = true, Separate = true }));
        Assert.Contains("40 mm", TerrainParts.Problem(201, 101, o with { Base = 3, Tile = (30, 100), Keys = true }));
        Assert.Contains("most", TerrainParts.Problem(201, 101, o with { Tile = (12, 12) }));
        Assert.Null(TerrainParts.Problem(201, 101, o with { Tile = (100, 100) }));
    }

    [Fact]
    public void BareGroundKeepsItsRoads()
    {
        Assert.True(Terrain.Keeps(11, TerrainSurface.GroundOnly) && Terrain.Keeps(10, TerrainSurface.GroundOnly));
        Assert.False(Terrain.Keeps(5, TerrainSurface.GroundOnly) || Terrain.Keeps(6, TerrainSurface.GroundOnly));
    }

    [Fact]
    public void TheTilesGoOnPlatesOfTheirOwnAndTheKindsInFilamentsOfTheirOwn() => Sta(() =>
    {
        var model = new MainViewModel();
        var laid = model.Laid(Made(new TerrainOptions { Width = 400, Detail = 101, Base = 3, Separate = true, Tile = (250, 250), Keys = true }), "Village", true);

        Assert.Equal([1, 2, 3], laid.Select(o => o.Plate).Distinct().Order());
        Assert.Equal("Village keys", laid.Single(o => o.Plate == 3).Name);
        // Each kind by its own name, over all the tiles it is on; one on a single tile, and the keys, by themselves.
        Assert.Equal(["Village ground", "Village roads"], laid.Where(o => o.Assembly is not null).Select(o => o.Assembly!.Name).Distinct().Order());
        Assert.All(laid.Where(o => o.Assembly is not null), o => Assert.EndsWith(o.Assembly!.Name["Village".Length..], o.Name));

        var water = laid.Where(o => o.Name.EndsWith("water")).ToList();
        Assert.Equal(["Village B1 water"], water.Select(o => o.Name));
        Assert.Equal((2, TerrainWords.Of(TerrainMatter.Water).Colour), (water[0].Filament, water[0].Colour));
        Assert.All(laid, o => Assert.Equal(0f, o.WorldBounds.Min.Z < 0 ? o.WorldBounds.Min.Z : 0f, 3));
        // A road lies in its own tile, wherever that was moved to.
        var tile = laid.Single(o => o.Name == "Village B1 ground").WorldBounds;
        Assert.InRange(water[0].WorldBounds.Center.X, tile.Min.X, tile.Max.X);
    });

    [Fact]
    public void ManyKeysGoOnAsManyPlatesAsTheyTakeAndAPlainTileSetIsOneAssembly() => Sta(() =>
    {
        var model = new MainViewModel();
        var set = Made(new TerrainOptions { Width = 1400, Detail = 201, Base = 3, Tile = (180, 180), Keys = true });
        var laid = model.Laid(set, "Valley", false);

        var keys = laid.Where(o => o.Name.StartsWith("Valley keys")).ToList();
        Assert.True(set.Keys.Count > 60 && keys.Count > 0, $"{set.Keys.Count} keys");
        Assert.All(keys, k => Assert.True(k.WorldBounds.Size.X <= model.PlateWidth && k.WorldBounds.Size.Y <= model.PlateDepth, $"{k.WorldBounds.Size}"));
        Assert.Equal(keys.Count, keys.Select(k => k.Plate).Distinct().Count());
        Assert.Equal(set.Keys.Sum(k => k.ComputeSignedVolume()), keys.Sum(k => k.Mesh.ComputeSignedVolume()), 1.0);
        Assert.Equal("Valley", Assert.Single(laid.Where(o => o.Assembly is not null).Select(o => o.Assembly!).Distinct()).Name);
    });

    [Fact]
    public void TheDialogKeepsTheShapeUntilToldNotTo() => Sta(() =>
    {
        var survey = new LasSurvey("village.las", "1.4", 6, 1000, Plot, 100, 120, true, true, true, false) { Kinds = [TerrainMatter.Ground, TerrainMatter.Road] };
        var dialog = new TerrainImportDialog(survey, TerrainOptions.Default with { Width = 300 }, (250, 210));
        Assert.Equal(("300", "150"), (dialog.WidthBox.Text, dialog.DepthBox.Text));
        Assert.Equal(("240", "200"), (dialog.TileWidthBox.Text, dialog.TileDepthBox.Text));

        dialog.DepthBox.Text = "250";
        Assert.Equal("500", dialog.WidthBox.Text);
        dialog.ShapeCheck.IsChecked = false;
        dialog.WidthBox.Text = "400";
        Assert.Equal("250", dialog.DepthBox.Text);
        Assert.Contains("Cropped to 160 x 100 m", dialog.SummaryText.Text);

        dialog.TileCheck.IsChecked = dialog.KeysCheck.IsChecked = dialog.SeparateCheck.IsChecked = true;
        Assert.Contains("2 x 2 tiles", dialog.SummaryText.Text);
        dialog.BaseBox.Text = "2";
        Assert.Contains("at least 3 mm", dialog.SummaryText.Text);
    });

    private static void Sta(Action body)
    {
        Exception? fault = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { fault = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }
}
