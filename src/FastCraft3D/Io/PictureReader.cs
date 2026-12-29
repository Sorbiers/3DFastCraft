using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>
/// Reads a photograph as brightness, for a lithophane to carry as thickness.
///
/// Brought down to the size it is wanted at by averaging whole blocks of pixels rather than
/// picking one out of each: a photograph has noise in it, and a picture sampled by picking turns
/// that noise into bumps on a printed surface that has no business showing it.
///
/// Anything see-through is read as white, which is the thin end: a logo on a transparent
/// background comes out as the logo, not as the logo on a black field.
/// </summary>
public static class PictureReader
{
    /// <summary>What Windows Imaging reads without anything else installed.</summary>
    public static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    /// <summary>The filter for an open dialog, in the order the box lists them.</summary>
    public const string Filter =
        "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*";

    public static bool Reads(string file) =>
        Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The picture as brightness, no wider than <paramref name="atMostWide"/>. A photograph is
    /// far finer than any nozzle can lay down, so there is nothing to gain by carrying all of it.
    /// </summary>
    public static Greyscale Read(string file, int atMostWide = 1600)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var colours = new FormatConvertedBitmap(Upright(frame), PixelFormats.Bgra32, null, 0);

        int width = colours.PixelWidth, height = colours.PixelHeight;
        var pixels = new byte[width * height * 4];
        colours.CopyPixels(pixels, width * 4, 0);

        return Reduce(pixels, width, height, Math.Max(1, Math.Min(width, atMostWide)));
    }

    /// <summary>
    /// The picture the way up it was taken. A phone stores every photograph as its sensor saw it and
    /// writes beside it which way to turn it; Windows Imaging reads the pixels and leaves the turning
    /// to whoever asked. Left out, every portrait came in lying on its side.
    /// </summary>
    private static BitmapSource Upright(BitmapFrame frame)
    {
        int turned;
        try
        {
            turned = (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort way ? way : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or IOException)
        {
            // A kind of picture that carries no such thing, or one whose notes are damaged.
            return frame;
        }

        // The eight ways a picture may be stored: as it is, mirrored, and each of those turned.
        var (degrees, mirrored) = turned switch
        {
            2 => (0, true),
            3 => (180, false),
            4 => (180, true),
            5 => (270, true),
            6 => (90, false),
            7 => (90, true),
            8 => (270, false),
            _ => (0, false)
        };
        if (degrees == 0 && !mirrored) return frame;

        var how = new TransformGroup();
        if (mirrored) how.Children.Add(new ScaleTransform(-1, 1));
        if (degrees != 0) how.Children.Add(new RotateTransform(degrees));
        return new TransformedBitmap(frame, how);
    }

    /// <summary>
    /// Where the picture has ink, from nothing to one, for stamping it: what is see-through is
    /// empty when the picture has see-through parts at all - a logo on nothing - and otherwise
    /// what is dark is ink, a drawing on white.
    /// </summary>
    public static Greyscale ReadInk(string file, int atMostWide = 500)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var colours = new FormatConvertedBitmap(Upright(frame), PixelFormats.Bgra32, null, 0);

        int width = colours.PixelWidth, height = colours.PixelHeight;
        var pixels = new byte[width * height * 4];
        colours.CopyPixels(pixels, width * 4, 0);
        return Ink(pixels, width, height, atMostWide);
    }

    /// <summary>A picture to draw over: a copy to show, and its ink to find walls in.</summary>
    public sealed record Shown(string Name, byte[] Png, Greyscale Ink);

    /// <summary>
    /// Reads one to lay under a sketch. The copy shown is no more than 2048 on its longer side: a graphics card has
    /// a limit, and a photo of forty megapixels held up every move of the pointer.
    /// </summary>
    public static Shown Show(string file)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var colours = new FormatConvertedBitmap(Upright(frame), PixelFormats.Bgra32, null, 0);
        int width = colours.PixelWidth, height = colours.PixelHeight, longer = Math.Max(width, height);

        BitmapSource copy = longer > 2048 ? new TransformedBitmap(colours, new ScaleTransform(2048.0 / longer, 2048.0 / longer)) : colours;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(copy));
        using var png = new MemoryStream();
        encoder.Save(png);

        var pixels = new byte[width * height * 4];
        colours.CopyPixels(pixels, width * 4, 0);
        return new Shown(Path.GetFileName(file), png.ToArray(), Ink(pixels, width, height, longer > 1600 ? Math.Max(1, width * 1600 / longer) : width));
    }

    /// <summary>The same from pixels already in hand, which is what the tests use.</summary>
    public static Greyscale Ink(byte[] bgra, int width, int height, int atMostWide)
    {
        int clear = 0;
        for (int p = 3; p < bgra.Length; p += 4)
            if (bgra[p] < 128) clear++;

        // A few stray see-through pixels on a scan's edge do not make it a cut-out.
        bool cutOut = clear > width * height / 100;

        int wanted = Math.Max(1, Math.Min(width, atMostWide));
        int tall = Math.Max(1, (int)MathF.Round(height * (float)wanted / width));
        var samples = new float[wanted * tall];

        for (int y = 0; y < tall; y++)
        {
            int from = y * height / tall, to = Math.Max(from + 1, (y + 1) * height / tall);
            for (int x = 0; x < wanted; x++)
            {
                int left = x * width / wanted, right = Math.Max(left + 1, (x + 1) * width / wanted);
                double total = 0;
                int counted = 0;

                for (int sy = from; sy < to && sy < height; sy++)
                    for (int sx = left; sx < right && sx < width; sx++)
                    {
                        int p = (sy * width + sx) * 4;
                        float alpha = bgra[p + 3] / 255f;
                        if (cutOut)
                        {
                            total += alpha;
                        }
                        else
                        {
                            double grey = (0.299 * bgra[p + 2] + 0.587 * bgra[p + 1] + 0.114 * bgra[p]) / 255.0;
                            total += 1.0 - (grey * alpha + (1f - alpha));
                        }
                        counted++;
                    }

                samples[y * wanted + x] = counted == 0 ? 0f : (float)(total / counted);
            }
        }

        return new Greyscale(wanted, tall, samples);
    }

    /// <summary>The same from pixels already in hand, which is what the tests use.</summary>
    public static Greyscale Reduce(byte[] bgra, int width, int height, int atMostWide)
    {
        int wanted = Math.Max(1, Math.Min(width, atMostWide));
        int tall = Math.Max(1, (int)MathF.Round(height * (float)wanted / width));
        var samples = new float[wanted * tall];

        for (int y = 0; y < tall; y++)
        {
            int from = y * height / tall, to = Math.Max(from + 1, (y + 1) * height / tall);

            for (int x = 0; x < wanted; x++)
            {
                int left = x * width / wanted, right = Math.Max(left + 1, (x + 1) * width / wanted);
                double total = 0;
                int counted = 0;

                for (int sy = from; sy < to && sy < height; sy++)
                    for (int sx = left; sx < right && sx < width; sx++)
                    {
                        int p = (sy * width + sx) * 4;
                        float alpha = bgra[p + 3] / 255f;

                        // Over white, so what is see-through reads as the thin end rather than
                        // as whatever colour happened to be left behind it.
                        float blue = bgra[p] * alpha + 255f * (1f - alpha);
                        float green = bgra[p + 1] * alpha + 255f * (1f - alpha);
                        float red = bgra[p + 2] * alpha + 255f * (1f - alpha);

                        total += (0.299 * red + 0.587 * green + 0.114 * blue) / 255.0;
                        counted++;
                    }

                samples[y * wanted + x] = counted == 0 ? 1f : (float)(total / counted);
            }
        }

        return new Greyscale(wanted, tall, samples);
    }
}
