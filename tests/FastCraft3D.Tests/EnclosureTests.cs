using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Boxes;
using FastCraft3D.Geometry;
using Xunit;
using Settings = FastCraft3D.Generators.Boxes.Enclosure.Settings;

namespace FastCraft3D.Tests;

/// <summary>The electronics enclosure's openings: each where it was asked for, right through, and nothing else cut.</summary>
public class EnclosureTests
{
    private static readonly Enclosure Maker = new();

    /// <summary>The box alone, in its own place: its middle at nought and its floor on the plate.</summary>
    private static (Mesh Box, Vector3 Size, Generated Made) Box(Settings s)
    {
        var made = Maker.Make(s, Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
        var part = made.Parts.Single(p => p.Role == "box");
        var bounds = part.Mesh.ComputeBounds();
        return (Shapes.Moved(part.Mesh, -bounds.Center.X, -bounds.Center.Y, 0), bounds.Size, made);
    }

    private static double Volume(Settings s, string role = "box") => Maker.Make(s, Printer.Default).Parts.Single(p => p.Role == role).Mesh.ComputeSignedVolume();

    /// <summary>In the middle of a side's wall, so far to the right as one faces it and so high above the plate.</summary>
    private static Vector3 InWall(Vector3 size, float wall, BoxSide side, float along, float up) => side switch
    {
        BoxSide.Front => new(along, -size.Y / 2f + wall / 2f, up),
        BoxSide.Back => new(-along, size.Y / 2f - wall / 2f, up),
        BoxSide.Right => new(size.X / 2f - wall / 2f, along, up),
        _ => new(-size.X / 2f + wall / 2f, -along, up)
    };

    [Theory]
    [InlineData(BoxSide.Front)]
    [InlineData(BoxSide.Back)]
    [InlineData(BoxSide.Left)]
    [InlineData(BoxSide.Right)]
    public void AnOpeningIsWhereItWasAskedForAndOfItsSize(BoxSide side)
    {
        var plain = new Settings(Board.Custom, Bevel: 0f, Room: 0.5f);
        var s = plain with { Opening1 = OpeningFor.Rectangle, Side1 = side, Along1 = 7f, Up1 = 14f, Width1 = 9f, Tall1 = 5f };
        var (box, size, _) = Box(s);
        var solid = new SolidLookup(box);
        bool Wall(float along, float up) => solid.Contains(InWall(size, s.Wall, side, along, s.Floor + up));

        Assert.False(Wall(7f, 14f));
        foreach (var (x, y) in new[] { (-4.7f, 0f), (4.7f, 0f), (0f, 2.8f), (0f, -2.8f) }) Assert.False(Wall(7f + x, 14f + y));
        foreach (var (x, y) in new[] { (-5.4f, 0f), (5.4f, 0f), (0f, 3.4f), (0f, -3.4f), (-14f, 0f) }) Assert.True(Wall(7f + x, 14f + y));

        // As much is gone as the hole is large, its corners being rounded a little, and nothing anywhere else.
        double gone = Volume(plain) - Volume(s);
        Assert.InRange(gone, 10 * 6 * s.Wall - 2.5, 10 * 6 * s.Wall + 0.01);
    }

    /// <summary>
    /// The places written out again from the drawings, and not read from the code: a figure mistyped there
    /// would otherwise be compared with itself.
    /// </summary>
    [Theory]
    [InlineData(Board.RaspberryPi, "bottom", new[] { 11.2f, 26.0f, 39.5f, 54.0f }, "right", new[] { 9f, 27f, 45.75f })]
    [InlineData(Board.RaspberryPi5, "bottom", new[] { 11.2f, 25.8f, 39.2f }, "right", new[] { 10.2f, 29.1f, 47f })]
    [InlineData(Board.RaspberryPiZero, "bottom", new[] { 12.4f, 41.4f, 54f }, "left", new[] { 16.9f })]
    [InlineData(Board.ArduinoUno, "left", new[] { 7.4f, 38f }, "left", new[] { 7.4f, 38f })]
    public void TheBoardsSocketsAreWhereTheDrawingHasThem(Board board, string edge, float[] at, string other, float[] otherAt)
    {
        foreach (var lid in Enum.GetValues<EnclosureLid>())
        {
            var s = new Settings(board, Sockets: true, Lid: lid, Wall: 2.4f, Gap: 4f);
            var (box, size, _) = Box(s);
            var spec = Enclosure.Spec(board, s);
            var solid = new SolidLookup(box);

            foreach (var (which, places) in new[] { (edge, at), (other, otherAt) })
                foreach (float place in places)
                {
                    float up = s.Floor + s.Standoff + 1.6f + 1.5f;
                    var wall = which switch
                    {
                        "bottom" => new Vector3(place - spec.Width / 2f, -size.Y / 2f + s.Wall / 2f, up),
                        "right" => new Vector3(size.X / 2f - s.Wall / 2f, place - spec.Depth / 2f, up),
                        _ => new Vector3(-size.X / 2f + s.Wall / 2f, place - spec.Depth / 2f, up)
                    };
                    Assert.False(solid.Contains(wall), $"{board} {which} {place}: closed");

                    // In the middle of its opening, too: as far to one side of it as to the other.
                    var along = which == "bottom" ? Vector3.UnitX : Vector3.UnitY;
                    float Reach(int way) => Enumerable.Range(1, 200).Select(i => i * 0.1f).First(d => solid.Contains(wall + along * (way * d)));
                    Assert.InRange(Reach(1) - Reach(-1), -0.25f, 0.25f);
                }
        }
    }

    [Fact]
    public void TheTwoRaspberryPisDifferAndABoxWithNoneIsTheSameForBoth()
    {
        Assert.Equal(Volume(new Settings(Board.RaspberryPi)), Volume(new Settings(Board.RaspberryPi5)), 3);
        Assert.NotEqual(Volume(new Settings(Board.RaspberryPi, Sockets: true)), Volume(new Settings(Board.RaspberryPi5, Sockets: true)), 0);
    }

    [Fact]
    public void AThickerWallOrALargerBoxKeepsAnOpeningAtItsSocket()
    {
        foreach (var s in new[] { new Settings(Sockets: true), new Settings(Sockets: true, Wall: 3f, Gap: 8f, Standoff: 9f, InsideHeight: 45f) })
        {
            var (box, size, _) = Box(s);
            Assert.False(new SolidLookup(box).Contains(new Vector3(11.2f - 42.5f, -size.Y / 2f + s.Wall / 2f, s.Floor + s.Standoff + 3.2f)));
        }
    }

    [Theory]
    [InlineData(OpeningFor.UsbC, 0f, 12f, 0f, 12f, "runs into opening 1")]
    [InlineData(OpeningFor.UsbC, 28f, 12f, null, null, "runs into the corner")]
    [InlineData(OpeningFor.UsbC, 0f, 2f, null, null, "below the floor")]
    [InlineData(OpeningFor.UsbC, 0f, 25f, null, null, "reaches the lid's lip")]
    [InlineData(OpeningFor.Rectangle, 0f, 12f, null, null, "wider than")]
    public void WhatCannotBeIsRefusedWithTheReason(OpeningFor what, float along, float up, float? along2, float? up2, string says)
    {
        var s = new Settings(Board.Custom, Opening1: what, Along1: along, Up1: up, Width1: 90f, Tall1: 5f);
        if (along2 is { } a) s = s with { Opening2 = what, Along2 = a, Up2 = up2!.Value };

        var made = Maker.Make(s, Printer.Default);
        Assert.Contains(says, made.Refusal);

        // The reason has the number that would do: a panel that only says no is a guessing game.
        if (says is "runs into the corner" or "below the floor" or "reaches the lid's lip")
        {
            var number = System.Text.RegularExpressions.Regex.Match(made.Refusal!, @"(\d+(\.\d+)?) mm");
            float value = float.Parse(number.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Null(Maker.Make(says == "runs into the corner" ? s with { Along1 = value - 0.1f } : s with { Up1 = value + (says == "below the floor" ? 0.1f : -0.1f) }, Printer.Default).Refusal);
        }
    }

    [Fact]
    public void OneAfterAnotherEachNewOpeningFindsAFreePlaceAndTheNextRowAppears()
    {
        var s = Maker.Default with { Sockets = true };
        bool Shown(Settings of, string name) => Maker.Shows(of, Maker.Parameters.Single(p => p.Name == name));
        Assert.True(Shown(s, "Opening1") && !Shown(s, "Opening2") && !Shown(s, "Side1") && !Shown(s, "Width1"));
        Assert.True(!Shown(Maker.Default, "Room") && Shown(s, "Room"));

        for (int k = 1; k <= 6; k++)
        {
            string name = $"Opening{k}";
            s = (Settings)Maker.Adjusted(s, Maker.Shape.With(s, name, k % 2 == 0 ? OpeningFor.UsbA : OpeningFor.UsbC), name);
            Assert.Null(Maker.Make(s, Printer.Default).Refusal);
            if (k < 6) Assert.True(Shown(s, $"Opening{k + 1}"));
        }
        Assert.True(Shown(s, "Side6") && !Shown(s, "Width6"));

        // One already set by hand is left where it was put.
        var moved = s with { Up1 = 15f };
        Assert.Equal(moved, Maker.Adjusted(s, moved, "Up1"));
    }

    [Theory]
    [InlineData(VentPattern.Slots)]
    [InlineData(VentPattern.Honeycomb)]
    public void VentsLetAirThroughAndKeepClearOfTheOpenings(VentPattern pattern)
    {
        var s = new Settings(Sockets: true, Bevel: 0f, Pattern: pattern);
        var vented = s with { Vents = VentsIn.LidAndSides };
        Assert.True(Volume(vented, "lid") < Volume(s, "lid") * 0.8);
        Assert.True(Volume(vented) < Volume(s) - 500);
        Assert.Equal(Volume(s with { Vents = VentsIn.Lid }), Volume(s), 3);

        // Round each opening the wall is whole.
        var (box, size, _) = Box(vented);
        var solid = new SolidLookup(box);
        foreach (var o in EnclosureOpenings.Of(vented))
            foreach (var (x, y) in new[] { (o.Left - 1f, o.Up), (o.Right + 1f, o.Up), (o.Along, o.Top + 1f), (o.Along, o.Bottom - 1f) })
                if (y > s.Floor && !EnclosureOpenings.Of(vented).Any(p => p.Side == o.Side && x > p.Left && x < p.Right && y > p.Bottom && y < p.Top))
                    Assert.True(solid.Contains(InWall(size, s.Wall, o.Side, x, y)), $"{o.Name} on the {o.Side}");
    }

    [Fact]
    public void WhatIsWorthKnowingIsSaid()
    {
        Assert.Contains(Box(new Settings(Board.ArduinoUno, Sockets: true)).Made.Notes, n => n.Contains("slant"));
        Assert.DoesNotContain(Box(new Settings(Sockets: true)).Made.Notes, n => n.Contains("slant"));
        Assert.Contains(Box(new Settings(Sockets: true)).Made.Notes, n => n.Contains("2 x HDMI"));
        Assert.Contains(Box(new Settings(Board.Custom, BoardWidth: 10f, BoardDepth: 10f, HoleInset: 2f, InsideHeight: 13f, Vents: VentsIn.Sides)).Made.Notes, n => n.Contains("no room for vents"));
    }

    /// <summary>Saved before there were openings: read as it was, and made as it was.</summary>
    [Fact]
    public void AnEnclosureSavedBeforeIsStillTheSame()
    {
        var old = Maker.Shape.From(Maker.Parameters.Select(p => p.Name is "Board" ? Board.RaspberryPi : p.Default).ToArray());
        Assert.Equal(new Settings(), old);
        var made = Maker.Make(old, Printer.Default);
        Assert.Equal(2, made.Parts.Count);
        Assert.Single(made.Notes);
    }
}
