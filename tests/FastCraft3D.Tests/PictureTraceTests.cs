using System.IO;
using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

public class PictureTraceTests
{
    /// <summary>Ink where the test says, soft at the edge over a sample as a real picture is.</summary>
    private static Greyscale Picture(int w, int h, Func<float, float, float> inside)
    {
        var samples = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                samples[y * w + x] = Math.Clamp(0.5f - inside(x + 0.5f, y + 0.5f), 0f, 1f);
        return new Greyscale(w, h, samples);
    }

    [Fact]
    public void ARingTracesToOneRoundOutlineWithOneHoleTheHeightAsked()
    {
        var ring = Picture(100, 100, (x, y) =>
        {
            float r = Vector2.Distance(new(x, y), new(50, 50));
            return MathF.Max(r - 40f, 20f - r);
        });

        var shape = Assert.Single(PictureTrace.Outlines(ring, 0.5f, 30f));
        Assert.Single(shape.Holes);

        var min = shape.Outline.Aggregate(new Vector2(float.MaxValue), Vector2.Min);
        var max = shape.Outline.Aggregate(new Vector2(float.MinValue), Vector2.Max);
        Assert.Equal(30f, max.Y - min.Y, 1);
        Assert.Equal(30f, max.X - min.X, 1);

        // Round, not a staircase of pixels: every corner the same distance from the middle.
        foreach (var p in shape.Outline) Assert.InRange(p.Length(), 14.8f, 15.2f);
    }

    [Fact]
    public void TwoBlobsAreTwoShapesAndEachStampsClosed()
    {
        var blobs = Picture(120, 60, (x, y) => MathF.Min(Vector2.Distance(new(x, y), new(30, 30)) - 20f, MathF.Max(MathF.Abs(x - 90) - 18f, MathF.Abs(y - 30) - 25f)));

        var shapes = PictureTrace.Outlines(blobs, 0.5f, 20f);
        Assert.Equal(2, shapes.Count);

        var solid = TextSolid.Extrude(shapes, 0, 2);
        Assert.True(solid.CheckHealth().IsWatertight, solid.CheckHealth().Describe());
    }

    [Fact]
    public void TheThresholdFallsBetweenTheInkAndThePaper()
    {
        var two = new Greyscale(10, 10, Enumerable.Range(0, 100).Select(i => i < 30 ? 0.9f : 0.1f).ToArray());
        Assert.InRange(PictureTrace.Threshold(two), 0.15f, 0.85f);
    }

    [Fact]
    public void ACutOutPictureIsInkWhereItIsNotSeeThroughWhateverItsColour()
    {
        // White on nothing: dark would read it as no ink at all.
        var bgra = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
        {
            bgra[i * 4] = bgra[i * 4 + 1] = bgra[i * 4 + 2] = 255;
            bgra[i * 4 + 3] = (byte)(i % 4 < 2 ? 255 : 0);
        }

        var ink = PictureReader.Ink(bgra, 4, 4, 4);
        Assert.Equal(1f, ink.Samples[0], 3);
        Assert.Equal(0f, ink.Samples[3], 3);
    }

    /// <summary>A picture 100 square: on nothing, a disc of 40 in one tone with a smaller one of 15 in the middle in another.</summary>
    internal static byte[] Disc(byte outer, byte inner)
    {
        var bgra = new byte[100 * 100 * 4];
        for (int y = 0; y < 100; y++)
            for (int x = 0; x < 100; x++)
            {
                float r = System.Numerics.Vector2.Distance(new(x + 0.5f, y + 0.5f), new(50, 50));
                int p = (y * 100 + x) * 4;
                bgra[p] = bgra[p + 1] = bgra[p + 2] = r < 15 ? inner : outer;
                bgra[p + 3] = (byte)(r < 40 ? 255 : 0);
            }
        return bgra;
    }

    /// <summary>
    /// A portrait cut out of its background is drawn in light and dark, and came out as a shadow of itself. A logo in
    /// one color, or a pale one, has nothing but its shape.
    /// </summary>
    [Theory]
    [InlineData(20, 230, false)] // a dark ring round a light face
    [InlineData(230, 20, false)]
    [InlineData(255, 255, true)] // white
    [InlineData(0, 0, true)]
    [InlineData(255, 190, true)] // pale, and paler
    [InlineData(60, 100, true)] // dark, and a little less
    public void ACutOutIsItsShapeUnlessItIsDrawnInLightAndDark(byte outer, byte inner, bool shape)
    {
        var inks = PictureReader.InksOf(Disc(outer, inner), 100, 100, 100);
        Assert.NotNull(inks.Shape);
        Assert.Equal(shape, inks.ShapeFirst);

        var traced = PictureTrace.Outlines(inks.Best, PictureTrace.Threshold(inks.Best), 40);
        if (shape) Assert.Empty(Assert.Single(traced).Holes);
        else Assert.True(traced.Sum(s => s.Holes.Count) == (outer < inner ? 1 : 0));
        Assert.Single(PictureTrace.Outlines(inks.Shape!, 0.5f, 40));
    }

    [Fact]
    public void AnEyeInABlackBirdStaysAHole()
    {
        var bird = Disc(0, 0);
        for (int y = 40; y < 48; y++) for (int x = 40; x < 48; x++) bird[(y * 100 + x) * 4] = bird[(y * 100 + x) * 4 + 1] = bird[(y * 100 + x) * 4 + 2] = 255;
        var inks = PictureReader.InksOf(bird, 100, 100, 100);
        Assert.False(inks.ShapeFirst);
        Assert.Single(Assert.Single(PictureTrace.Outlines(inks.Best, 0.5f, 40)).Holes);
    }

    [Fact]
    public void APictureWithNothingSeeThroughHasNoShapeToTake()
    {
        var bgra = Disc(20, 230);
        for (int p = 3; p < bgra.Length; p += 4) bgra[p] = 255;
        Assert.Null(PictureReader.InksOf(bgra, 100, 100, 100).Shape);
    }

    /// <summary>In Emboss: the switch is there for a cut-out only, starts where the picture says, and what is light is stamped without the nothing round it.</summary>
    [Fact]
    public void EmbossTakesTheShapeOrTheDarkAsAsked()
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            string file = Path.Combine(Path.GetTempPath(), $"face-{Guid.NewGuid():N}.png");
            try
            {
                SaveCutOut(Disc(20, 230), file);
                FastCraft3D.View.FilePicker.Elsewhere = (_, _) => [file];
                var model = new FastCraft3D.ViewModels.MainViewModel { LeavesTheComputerAlone = true };
                Assert.False(model.EmbossHasShape);
                model.LoadDrawingCommand.Execute(null);
                Assert.True(model.EmbossHasShape);
                Assert.False(model.EmbossShapeOnly);
                Assert.Single(Assert.Single(model.Lettering()).Holes);

                model.EmbossShapeOnly = true;
                Assert.Empty(Assert.Single(model.Lettering()).Holes);
                model.EmbossShapeOnly = false;

                // The light middle alone: 15 across to the 40 it had round it, and no frame of nothing.
                model.EmbossInvert = true;
                var light = Assert.Single(model.Lettering());
                Assert.Empty(light.Holes);
            }
            catch (Exception ex) { fault = ex; }
            finally { FastCraft3D.View.FilePicker.Elsewhere = null; File.Delete(file); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }

    internal static void SaveCutOut(byte[] bgra, string file)
    {
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
            100, 100, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, bgra, 400)));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
