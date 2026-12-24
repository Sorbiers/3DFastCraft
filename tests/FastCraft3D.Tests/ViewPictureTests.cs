using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The picture a model is given of the parts over MCP: to one scale, and with smooth edges.</summary>
public class ViewPictureTests
{
    private static readonly Vector3 Red = new(0.9f, 0.1f, 0.1f);

    private static (byte[] Pixels, int Size) Draw(Vector3? background, Vector3 from, params Mesh[] parts)
    {
        var png = MeshThumbnail.Render(parts.Select(p => (p, Red)).ToList(), 300, from, background)!;
        var frame = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        Assert.Equal((300, 300), (frame.PixelWidth, frame.PixelHeight));
        return (pixels, frame.PixelWidth);
    }

    private static Mesh Box(float x, float y, float turn = 0) => MeshTransform.Transformed(
        Primitives.Box(10, 10, 10), Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(x, y, 0));

    /// <summary>Two alike, one 200 mm behind the other, seen from the front: perspective would make the far one smaller.</summary>
    [Fact]
    public void NearAndFarAreToOneScale()
    {
        var (pixels, size) = Draw(Vector3.One, -Vector3.UnitY, Box(-10, 0), Box(10, 200));

        var row = Enumerable.Range(0, size).Select(x => pixels[(size / 2 * size + x) * 4 + 1] < 128).ToList();
        int left = row.Take(size / 2).Count(inked => inked), right = row.Skip(size / 2).Count(inked => inked);
        Assert.InRange(left, 80, 90);
        Assert.Equal(left, right);
    }

    [Fact]
    public void SlantedEdgesAreSmoothAndOnClearGroundHaveNoDarkRim()
    {
        var (paper, size) = Draw(Vector3.One, -Vector3.UnitY, Box(0, 0, turn: 0.4f));
        int between = Enumerable.Range(0, size * size).Count(i => paper[i * 4 + 1] is > 60 and < 230);
        Assert.InRange(between, 200, 3000);

        var (clear, _) = Draw(null, -Vector3.UnitY, Box(0, 0, turn: 0.4f));
        var edge = Enumerable.Range(0, size * size).Where(i => clear[i * 4 + 3] is > 0 and < 255).ToList();
        var inside = clear[(size / 2 * size + size / 2) * 4 + 2];
        Assert.NotEmpty(edge);
        Assert.All(edge, i => Assert.InRange(clear[i * 4 + 2], inside - 2, inside + 2));
    }
}
