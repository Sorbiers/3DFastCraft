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
    /// <summary>What Windows Imaging reads. For WebP, which half the pictures saved from a browser are, it needs an extension that Windows 11 comes with.</summary>
    public static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];

    /// <summary>The filter for an open dialog, in the order the box lists them.</summary>
    public const string Filter =
        "Pictures (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*";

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
    /// A picture's ink: how dark it is over white paper, and for one with see-through parts, its shape - all that is
    /// not see-through, whatever its color.
    /// </summary>
    /// <param name="Shape">Null for a picture with nothing see-through in it.</param>
    /// <param name="ShapeFirst">Whether the shape is what to take, until somebody says otherwise.</param>
    public sealed record Inks(Greyscale Dark, Greyscale? Shape, bool ShapeFirst)
    {
        public Greyscale Best => ShapeFirst && Shape is not null ? Shape : Dark;

        /// <summary>The one asked for, or what is not ink in it instead.</summary>
        public Greyscale Take(bool shape, bool invert)
        {
            var ink = shape && Shape is not null ? Shape : Dark;
            if (!invert) return ink;

            // The light parts of a cut-out are those in it, and not all the nothing round it as well.
            return Shape is { } whole && !ReferenceEquals(ink, whole)
                ? ink with { Samples = ink.Samples.Zip(whole.Samples, (v, s) => MathF.Max(0f, s - v)).ToArray() }
                : ink with { Samples = ink.Samples.Select(v => 1f - v).ToArray() };
        }
    }

    /// <summary>
    /// Where the picture has ink, from nothing to one, for stamping it. What is dark is ink, a drawing on white. A
    /// logo in one color on nothing is its shape instead, or a white one would not be there at all.
    /// </summary>
    public static Greyscale ReadInk(string file, int atMostWide = 500) => ReadInks(file, atMostWide).Best;

    /// <summary>The same with both of its inks.</summary>
    public static Inks ReadInks(string file, int atMostWide = 500)
    {
        using var stream = File.OpenRead(file);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var colours = new FormatConvertedBitmap(Upright(frame), PixelFormats.Bgra32, null, 0);

        int width = colours.PixelWidth, height = colours.PixelHeight;
        var pixels = new byte[width * height * 4];
        colours.CopyPixels(pixels, width * 4, 0);
        return InksOf(pixels, width, height, atMostWide);
    }

    /// <summary>A picture to draw over: a copy to show, and its ink to trace.</summary>
    public sealed record Shown(string Name, byte[] Png, Inks Inks)
    {
        public Greyscale Ink => Inks.Best;
    }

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
        return new Shown(Path.GetFileName(file), png.ToArray(), InksOf(pixels, width, height, longer > 1600 ? Math.Max(1, width * 1600 / longer) : width));
    }

    /// <summary>The same from pixels already in hand, which is what the tests use.</summary>
    public static Greyscale Ink(byte[] bgra, int width, int height, int atMostWide) => InksOf(bgra, width, height, atMostWide).Best;

    public static Inks InksOf(byte[] bgra, int width, int height, int atMostWide)
    {
        int clear = 0;
        for (int p = 3; p < bgra.Length; p += 4)
            if (bgra[p] < 128) clear++;

        // A few stray see-through pixels on a scan's edge do not make it a cut-out.
        bool cutOut = clear > width * height / 100;
        return new Inks(Sampled(shape: false), cutOut ? Sampled(shape: true) : null, cutOut && !HasLightAndDark(bgra));

        Greyscale Sampled(bool shape)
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
                            total += shape ? alpha : Darkness(bgra, p) * alpha;
                            counted++;
                        }

                    samples[y * wanted + x] = counted == 0 ? 0f : (float)(total / counted);
                }
            }

            return new Greyscale(wanted, tall, samples);
        }
    }

    private static double Darkness(byte[] bgra, int p) => 1.0 - (0.299 * bgra[p + 2] + 0.587 * bgra[p + 1] + 0.114 * bgra[p]) / 255.0;

    /// <summary>
    /// Whether what is solid in a cut-out picture is drawn in light and dark, as a face is, or is all much of a
    /// tone, as a logo is. Every cut-out was taken for its shape once, and a portrait came out as a shadow.
    /// Light alone is a pale logo, and has nothing dark to go by.
    /// </summary>
    private static bool HasLightAndDark(byte[] bgra)
    {
        var tones = new int[256];
        int solid = 0;
        for (int p = 0; p < bgra.Length; p += 4)
        {
            if (bgra[p + 3] < 250) continue;
            tones[Math.Clamp((int)(Darkness(bgra, p) * 255), 0, 255)]++;
            solid++;
        }

        // The hundredth at either end: a small eye in a black bird is a hole wanted, and a stray pixel is not.
        double At(double part)
        {
            double sum = 0;
            for (int i = 0; i < 256; i++) if ((sum += tones[i]) >= solid * part) return i / 255.0;
            return 1;
        }
        return solid > 0 && At(0.99) >= 0.5 && At(0.99) - At(0.01) > 0.3;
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
