using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>
/// A small picture of what is being written, for Windows to show as the file's icon.
///
/// Drawn here rather than captured from the viewport: an export runs off the UI thread and may
/// have no window to photograph. It is a depth buffer and a flat shade, which is all a 256 pixel
/// icon needs; WPF is asked only to pack the result into a PNG.
///
/// A 3MF without one gets the blank page icon in Explorer, which is why every file from a slicer
/// or from 3D Builder shows a picture of the model and ours did not.
///
/// Kept in the generator library, under the namespace it had in the app, because the library's
/// catalogue draws its pictures with it and the library cannot reach into the app; the app's 3MF
/// writer reaches it here instead.
/// </summary>
public static class MeshThumbnail
{
    /// <summary>Which way the camera lies from the model: over the front right corner, as the app opens.</summary>
    private static readonly Vector3 From = Vector3.Normalize(new Vector3(0.62f, -0.78f, 0.52f));

    /// <summary>Where the light comes from - a little above the camera, so the top faces are brightest.</summary>
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.40f, -0.55f, 0.73f));

    /// <summary>What lines are drawn in.</summary>
    private static readonly Vector3 Ink = new(0.12f, 0.13f, 0.15f);

    /// <summary>How much of the picture the model fills, leaving a margin so nothing touches the edge.</summary>
    private const float Fills = 0.86f;

    /// <summary>
    /// The parts as a PNG, or null when there is nothing to draw or the machine will not encode one
    /// - the file is then written without a picture rather than not written at all.
    /// </summary>
    public static byte[]? Png(IReadOnlyList<(Mesh Mesh, Vector3 Colour)> parts, int size = 256) =>
        Png(parts, size, From, Light, null);

    /// <summary>
    /// The parts seen from <paramref name="from"/> - a direction from the model towards the camera -
    /// lit from a little above and to the left of the camera, so whichever side is shown is lit
    /// as the front is in the icon. On <paramref name="background"/> when given, else transparent.
    /// For a model asking to see what it made: the shading is flat on purpose, so facets, steps and
    /// rings show as they are rather than being smoothed over as the app's view would.
    /// </summary>
    public static byte[]? Render(IReadOnlyList<(Mesh Mesh, Vector3 Colour)> parts, int size, Vector3 from, Vector3? background)
    {
        from = Vector3.Normalize(from);
        var side = Vector3.Cross(from, Vector3.UnitZ);
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        var above = Vector3.Normalize(Vector3.Cross(side, from));
        var light = Vector3.Normalize(from + 0.6f * above + 0.35f * side);
        return Png(parts, size, from, light, background, Finer);
    }

    /// <summary>
    /// Drawn at this many times the size and averaged down. Without it every slope is a staircase, and
    /// a window's bars or the joints between bricks come and go from one pixel to the next.
    /// </summary>
    private const int Finer = 2;

    /// <summary>
    /// The parts seen square on from <paramref name="from"/>, with no perspective, on a sheet cut to
    /// fit them: a drawing of a section rather than an icon. Those that are not <c>Lit</c> are in
    /// their own colour whichever way they face, so a cut face is one flat colour all over.
    /// Null when nothing of them is to be seen from there.
    /// </summary>
    /// <param name="longest">Pixels along the longer side.</param>
    /// <param name="lines">Drawn over all of it, dark, a hair thick.</param>
    public static byte[]? Flat(IReadOnlyList<(Mesh Mesh, Vector3 Colour, bool Lit)> parts, int longest, Vector3 from, Vector3 background,
                               IReadOnlyList<(Vector3 From, Vector3 To)>? lines = null)
    {
        from = Vector3.Normalize(from);
        var right = Vector3.Cross(-from, Vector3.UnitZ);
        right = right.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(right);
        var up = Vector3.Normalize(Vector3.Cross(right, -from));
        var light = Vector3.Normalize(from + 0.6f * up - 0.35f * right);

        var facing = new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Colour)>();
        var low = new Vector2(float.MaxValue);
        var high = new Vector2(float.MinValue);
        foreach (var (mesh, colour, lit) in parts)
            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var a = mesh.Positions[mesh.Indices[i]];
                var b = mesh.Positions[mesh.Indices[i + 1]];
                var c = mesh.Positions[mesh.Indices[i + 2]];
                var normal = Vector3.Cross(b - a, c - a);
                if (normal.LengthSquared() < 1e-12f) continue;
                normal = Vector3.Normalize(normal);
                if (lit && Vector3.Dot(normal, from) <= 0f) continue;

                float bright = lit ? 0.32f + 0.68f * MathF.Max(0f, Vector3.Dot(normal, light)) : 1f;
                facing.Add((Eye(a), Eye(b), Eye(c), colour * bright));
            }
        if (facing.Count == 0) return null;

        foreach (var (a, b, c, _) in facing)
            foreach (var p in new[] { a, b, c })
            {
                low = Vector2.Min(low, new Vector2(p.X, p.Y));
                high = Vector2.Max(high, new Vector2(p.X, p.Y));
            }

        const int fine = Finer;
        var reach = high - low;
        float scale = longest * fine * Fills / MathF.Max(MathF.Max(reach.X, reach.Y), 1e-3f);
        int margin = (int)(longest * (1f - Fills) / 2f);
        int width = Math.Max(1, (int)MathF.Ceiling(reach.X * scale / fine)) + 2 * margin;
        int height = Math.Max(1, (int)MathF.Ceiling(reach.Y * scale / fine)) + 2 * margin;

        int across = width * fine, down = height * fine;
        var large = new byte[across * down * 4];
        var paper = new[] { Tone(background.Z), Tone(background.Y), Tone(background.X), (byte)255 };
        for (int at = 0; at < large.Length; at++) large[at] = paper[at & 3];
        var depth = new float[across * down];
        Array.Fill(depth, float.MaxValue);

        foreach (var (a, b, c, colour) in facing) Fill(large, depth, across, down, Sheet(a), Sheet(b), Sheet(c), colour);

        float half = MathF.Max(longest / 800f, 1f) * fine / 2f;
        foreach (var (start, end) in lines ?? [])
        {
            Vector3 a = Sheet(Eye(start)) with { Z = float.MinValue }, b = Sheet(Eye(end)) with { Z = float.MinValue };
            var along = new Vector3(b.X - a.X, b.Y - a.Y, 0);
            if (along.LengthSquared() < 1e-6f) continue;

            // Longer by half its thickness at both ends, or there is a notch at every corner.
            along = Vector3.Normalize(along) * half;
            var aside = new Vector3(-along.Y, along.X, 0);
            (a, b) = (a - along, b + along);
            Fill(large, depth, across, down, a - aside, b - aside, b + aside, Ink);
            Fill(large, depth, across, down, a - aside, b + aside, a + aside, Ink);
        }

        return Encode(Averaged(large, width, height, fine), width, height);

        Vector3 Eye(Vector3 p) => new(Vector3.Dot(p, right), Vector3.Dot(p, up), -Vector3.Dot(p, from));
        Vector3 Sheet(Vector3 eye) => new(margin * fine + (eye.X - low.X) * scale, margin * fine + (high.Y - eye.Y) * scale, eye.Z);
        static byte Tone(float value) => (byte)Math.Clamp((int)(value * 255f + 0.5f), 0, 255);
    }

    private static byte[]? Png(IReadOnlyList<(Mesh Mesh, Vector3 Colour)> parts, int size, Vector3 From, Vector3 Light, Vector3? background, int finer = 1)
    {
        if (parts.Count == 0 || size < 8) return null;
        size *= finer;

        try
        {
            var bounds = Bounds.Empty;
            foreach (var (mesh, _) in parts) bounds = bounds.Union(mesh.ComputeBounds());
            if (bounds.IsEmpty) return null;

            var forward = -From;
            var right = Vector3.Cross(forward, Vector3.UnitZ);
            right = right.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(right);
            var up = Vector3.Normalize(Vector3.Cross(right, forward));
            var centre = bounds.Center;

            // Projected first, so the scale is read off what is actually in the picture rather than
            // guessed from the box's diagonal - a long part seen end-on is not its own length wide.
            var facing = new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Colour)>();
            float reach = 1e-4f;

            foreach (var (mesh, colour) in parts)
                for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
                {
                    var a = mesh.Positions[mesh.Indices[i]];
                    var b = mesh.Positions[mesh.Indices[i + 1]];
                    var c = mesh.Positions[mesh.Indices[i + 2]];

                    var normal = Vector3.Cross(b - a, c - a);
                    if (normal.LengthSquared() < 1e-12f) continue;
                    normal = Vector3.Normalize(normal);

                    // The far side of a closed model is never seen, and drawing it only gives the
                    // depth buffer more to reject.
                    if (Vector3.Dot(normal, From) <= 0f) continue;

                    float lit = 0.32f + 0.68f * MathF.Max(0f, Vector3.Dot(normal, Light));
                    facing.Add((Eye(a), Eye(b), Eye(c), colour * lit));
                }

            if (facing.Count == 0) return null;

            foreach (var (a, b, c, _) in facing)
                foreach (var p in new[] { a, b, c })
                    reach = MathF.Max(reach, MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)));

            float scale = size * Fills / (2f * reach);
            float middle = size / 2f;

            var pixels = new byte[size * size * 4];
            if (background is { } paper)
                for (int at = 0; at < size * size; at++)
                {
                    pixels[at * 4 + 0] = (byte)Math.Clamp((int)(paper.Z * 255f + 0.5f), 0, 255);
                    pixels[at * 4 + 1] = (byte)Math.Clamp((int)(paper.Y * 255f + 0.5f), 0, 255);
                    pixels[at * 4 + 2] = (byte)Math.Clamp((int)(paper.X * 255f + 0.5f), 0, 255);
                    pixels[at * 4 + 3] = 255;
                }
            var depth = new float[size * size];
            Array.Fill(depth, float.MaxValue);

            foreach (var (a, b, c, colour) in facing)
                Fill(pixels, depth, size, size, Screen(a), Screen(b), Screen(c), colour);

            return finer == 1 ? Encode(pixels, size, size) : Encode(Averaged(pixels, size / finer, size / finer, finer), size / finer, size / finer);

            Vector3 Eye(Vector3 point)
            {
                var offset = point - centre;
                return new Vector3(Vector3.Dot(offset, right), Vector3.Dot(offset, up), Vector3.Dot(offset, forward));
            }

            Vector3 Screen(Vector3 eye) => new(middle + eye.X * scale, middle - eye.Y * scale, eye.Z);
        }
        catch (Exception)
        {
            // A picture is a nicety; the file itself matters.
            return null;
        }
    }

    /// <summary>
    /// A picture drawn too large, brought down to its size. Colours count for as much as they cover:
    /// the clear pixels round a part are black underneath, and would give it a dark rim.
    /// </summary>
    private static byte[] Averaged(byte[] large, int width, int height, int times)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int blue = 0, green = 0, red = 0, cover = 0;
                for (int row = 0; row < times; row++)
                    for (int column = 0; column < times; column++)
                    {
                        int from = ((y * times + row) * width * times + x * times + column) * 4, alpha = large[from + 3];
                        blue += large[from] * alpha;
                        green += large[from + 1] * alpha;
                        red += large[from + 2] * alpha;
                        cover += alpha;
                    }

                if (cover == 0) continue;
                int to = (y * width + x) * 4;
                pixels[to] = (byte)((blue + cover / 2) / cover);
                pixels[to + 1] = (byte)((green + cover / 2) / cover);
                pixels[to + 2] = (byte)((red + cover / 2) / cover);
                pixels[to + 3] = (byte)((cover + times * times / 2) / (times * times));
            }

        return pixels;
    }

    /// <summary>One triangle into the buffer, nearest to the camera wins.</summary>
    private static void Fill(byte[] pixels, float[] depth, int width, int height,
                             Vector3 a, Vector3 b, Vector3 c, Vector3 colour)
    {
        int left = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        int right = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int top = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        int bottom = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));

        float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;

        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;

                // The three barycentric weights, each the share of the corner it faces.
                float wa = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                float wb = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                float wc = ((a.X - px) * (b.Y - py) - (a.Y - py) * (b.X - px)) / area;
                if (wa < 0 || wb < 0 || wc < 0) continue;

                float z = wa * a.Z + wb * b.Z + wc * c.Z;
                int at = y * width + x;
                if (z >= depth[at]) continue;

                depth[at] = z;
                pixels[at * 4 + 0] = Byte(colour.Z);
                pixels[at * 4 + 1] = Byte(colour.Y);
                pixels[at * 4 + 2] = Byte(colour.X);
                pixels[at * 4 + 3] = 255;
            }

        static byte Byte(float value) => (byte)Math.Clamp((int)(value * 255f + 0.5f), 0, 255);
    }

    private static byte[] Encode(byte[] pixels, int width, int height)
    {
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
