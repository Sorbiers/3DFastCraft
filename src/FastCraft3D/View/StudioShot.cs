using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using FastCraft3D.Geometry;

namespace FastCraft3D.View;

/// <summary>
/// A picture of the parts for people to look at, as a product is photographed: in perspective, standing on
/// a pale floor that runs up into the background, with soft light and soft shadows.
///
/// Not for measuring by - the flat view the MCP server has is. Drawn in software, since a server started by an AI client has no
/// window and may have no graphics card.
///
/// The softness is the whole of it, and is made in the plainest way: many lamps, each with a shadow map of
/// its own. A cluster of them round one direction is a large lamp close by, and the rest spread over the sky
/// darken what is boxed in - under eaves, between a part and the floor - which a single lamp with an even
/// light added to it does not, and which is what makes a picture look like a thing and not like a drawing.
/// </summary>
public static class StudioShot
{
    private const int KeyLamps = 28, SkyLamps = 52, MapSize = 1024;
    private const float Fov = 26f;

    /// <summary>The floor and the background, brightest in the middle.</summary>
    private static readonly Vector3 Backdrop = Linear(new(0.90f, 0.91f, 0.925f));

    /// <param name="azimuth">Degrees round from the front towards the right.</param>
    /// <param name="elevation">Degrees up from level. From below there is no floor.</param>
    /// <returns>A PNG, or null when there is nothing to draw.</returns>
    public static byte[]? Png(IReadOnlyList<(Mesh Mesh, Vector3 Colour)> parts, int width, int height, float azimuth, float elevation, CancellationToken token = default)
    {
        if (Render(parts, width, height, azimuth, elevation, token) is not { } pixels) return null;
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>The same as RGB bytes, row by row from the top.</summary>
    internal static byte[]? Render(IReadOnlyList<(Mesh Mesh, Vector3 Colour)> parts, int width, int height, float azimuth, float elevation, CancellationToken token = default)
    {
        var shapes = parts.Where(p => p.Mesh.TriangleCount > 0).AsParallel().AsOrdered().Select(p => new Shape(p.Mesh, Linear(p.Colour))).ToList();
        if (shapes.Count == 0) return null;

        var bounds = shapes.Select(s => s.Mesh.ComputeBounds()).Aggregate((a, b) => a.Union(b));
        float floor = bounds.Min.Z;

        // Two and two samples to a pixel, or fewer in a large picture: that is for the edges.
        const int finer = 2;
        int w = width * finer, h = height * finer;
        var camera = new Camera(shapes, bounds, azimuth, elevation, w, h);
        token.ThrowIfCancellationRequested();

        var seen = Seen(shapes, camera, w, h, floor, token);
        var (key, sky) = Lit(shapes, bounds, camera, seen, w, h, token);
        return Developed(shapes, camera, seen, key, sky, width, height, finer);
    }

    private static Vector3 Linear(Vector3 c) => new(MathF.Pow(Math.Clamp(c.X, 0, 1), 2.2f), MathF.Pow(Math.Clamp(c.Y, 0, 1), 2.2f), MathF.Pow(Math.Clamp(c.Z, 0, 1), 2.2f));

    /// <summary>A part, with the way its surface looks at each corner of each triangle: smoothed over a gentle crease and not over a sharp one.</summary>
    private sealed class Shape
    {
        public Mesh Mesh { get; }
        public Vector3 Colour { get; }
        public Vector3[] At { get; }
        public int[] Corner { get; }
        public Vector3[] Normal { get; }

        public Shape(Mesh mesh, Vector3 colour)
        {
            // By place, not by number: a mesh read from an STL shares no corners, and was all facets.
            Mesh = mesh.Welded();
            Colour = colour;
            At = [.. Mesh.Positions];
            Corner = [.. Mesh.Indices];
            Normal = new Vector3[Corner.Length];

            int count = Corner.Length / 3;
            var face = new Vector3[count];
            var start = new int[At.Length + 1];
            for (int t = 0; t < count; t++)
            {
                var a = At[Corner[3 * t]];
                face[t] = Vector3.Cross(At[Corner[3 * t + 1]] - a, At[Corner[3 * t + 2]] - a);
                for (int k = 0; k < 3; k++) start[Corner[3 * t + k] + 1]++;
            }
            for (int v = 0; v < At.Length; v++) start[v + 1] += start[v];
            var around = new int[Corner.Length];
            var next = (int[])start.Clone();
            for (int i = 0; i < Corner.Length; i++) around[next[Corner[i]]++] = i / 3;

            float crease = MathF.Cos(32f * MathF.PI / 180f);
            Parallel.For(0, count, t =>
            {
                float area = face[t].Length();
                if (area < 1e-12f) return;
                var own = face[t] / area;
                for (int k = 0; k < 3; k++)
                {
                    int v = Corner[3 * t + k];
                    var sum = Vector3.Zero;
                    for (int i = start[v]; i < start[v + 1]; i++)
                    {
                        float size = face[around[i]].Length();
                        if (size > 1e-12f && Vector3.Dot(face[around[i]] / size, own) > crease) sum += face[around[i]];
                    }
                    Normal[3 * t + k] = sum.LengthSquared() > 1e-16f ? Vector3.Normalize(sum) : own;
                }
            });
        }
    }

    /// <summary>Where it is taken from: as near as has everything in, with a margin round it.</summary>
    private sealed class Camera
    {
        public Vector3 Eye { get; }
        public Vector3 Right { get; }
        public Vector3 Up { get; }
        public Vector3 Forward { get; }

        /// <summary>
        /// Towards the large lamp: high on the photographer's left, wherever that is, and a little behind
        /// them. From over the shoulder every shadow fell behind the model, where nobody sees it, and
        /// from the far side the model is a silhouette.
        /// </summary>
        public Vector3 Lamp => Vector3.Normalize(Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, Right)) * -0.38f - Right * 0.80f + Vector3.UnitZ * 1.0f);

        /// <summary>Pixels to the unit at a distance of one.</summary>
        public float Scale { get; }
        private readonly int w, h;

        public Camera(List<Shape> shapes, Bounds bounds, float azimuth, float elevation, int w, int h)
        {
            (this.w, this.h) = (w, h);
            float a = azimuth * MathF.PI / 180f, e = Math.Clamp(elevation, -85f, 85f) * MathF.PI / 180f;
            var from = new Vector3(MathF.Sin(a) * MathF.Cos(e), -MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e));
            Forward = -from;
            Right = Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitZ));
            Up = Vector3.Cross(Right, Forward);

            float half = MathF.Tan(Fov * MathF.PI / 360f);
            Scale = MathF.Min(w, h) / 2f / half;
            float wide = w / 2f / Scale * 0.86f, tall = h / 2f / Scale * 0.84f;

            // Moved until as much is left over on the left as on the right, and above as below: what is
            // near looks larger, so the middle of the parts is not the middle of the picture.
            var middle = bounds.Center;
            float away = 0;
            for (int turn = 0; turn < 6; turn++)
            {
                float left = float.MinValue, right = float.MinValue, below = float.MinValue, above = float.MinValue;
                foreach (var shape in shapes)
                    foreach (var p in shape.At)
                    {
                        var q = p - middle;
                        float x = Vector3.Dot(q, Right), y = Vector3.Dot(q, Up), z = Vector3.Dot(q, Forward);
                        right = MathF.Max(right, x / wide - z);
                        left = MathF.Max(left, -x / wide - z);
                        above = MathF.Max(above, y / tall - z);
                        below = MathF.Max(below, -y / tall - z);
                    }
                away = MathF.Max(MathF.Max(left, right), MathF.Max(below, above));
                middle += Right * (right - left) / 2 * wide + Up * (above - below) / 2 * tall;
            }

            Eye = middle - Forward * MathF.Max(away, bounds.Size.Length() * 0.05f);
        }

        public Vector3 Project(Vector3 p)
        {
            var q = p - Eye;
            float z = Vector3.Dot(q, Forward);
            return new(w / 2f + Vector3.Dot(q, Right) / z * Scale, h / 2f - Vector3.Dot(q, Up) / z * Scale, z);
        }

        public Vector3 Ray(float x, float y) => Vector3.Normalize(Forward + Right * ((x - w / 2f) / Scale) - Up * ((y - h / 2f) / Scale));
    }

    private const int Nothing = -1, Floor = -2;

    /// <summary>What each sample sees, where that is and which way it faces.</summary>
    private sealed record Sight(int[] What, Vector3[] At, Vector3[] Normal);

    private static Sight Seen(List<Shape> shapes, Camera camera, int w, int h, float floor, CancellationToken token)
    {
        var what = new int[w * h];
        Array.Fill(what, Nothing);
        var at = new Vector3[w * h];
        var normal = new Vector3[w * h];
        var near = new float[w * h];   // One over the distance, which is even across the picture where the distance is not.

        var screens = shapes.Select(s => { var on = new Vector3[s.At.Length]; Parallel.For(0, on.Length, i => on[i] = camera.Project(s.At[i])); return on; }).ToList();
        int bands = Math.Max(1, Environment.ProcessorCount);
        Parallel.For(0, bands, band =>
        {
            int top = h * band / bands, bottom = h * (band + 1) / bands;
            for (int s = 0; s < shapes.Count; s++)
            {
                token.ThrowIfCancellationRequested();
                var (shape, on) = (shapes[s], screens[s]);
                for (int t = 0; t + 2 < shape.Corner.Length; t += 3)
                {
                    Vector3 a = on[shape.Corner[t]], b = on[shape.Corner[t + 1]], c = on[shape.Corner[t + 2]];
                    if (a.Z < 1e-3f || b.Z < 1e-3f || c.Z < 1e-3f) continue;
                    int y0 = Math.Max(top, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(bottom - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                    if (y0 > y1) continue;
                    int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                    float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                    if (MathF.Abs(area) < 1e-9f) continue;

                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f, py = y + 0.5f;
                            float l0 = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / area, l1 = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / area, l2 = 1 - l0 - l1;
                            if (l0 < -1e-5f || l1 < -1e-5f || l2 < -1e-5f) continue;
                            (l0, l1, l2) = (l0 / a.Z, l1 / b.Z, l2 / c.Z);
                            float one = l0 + l1 + l2;
                            int k = y * w + x;
                            if (one <= near[k]) continue;

                            near[k] = one;
                            what[k] = s;
                            at[k] = (shape.At[shape.Corner[t]] * l0 + shape.At[shape.Corner[t + 1]] * l1 + shape.At[shape.Corner[t + 2]] * l2) / one;
                            normal[k] = shape.Normal[t] * l0 + shape.Normal[t + 1] * l1 + shape.Normal[t + 2] * l2;
                        }
                }
            }

            for (int y = top; y < bottom; y++)
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    var ray = camera.Ray(x + 0.5f, y + 0.5f);
                    if (what[k] != Nothing)
                    {
                        // The inside of an open part, seen through the hole, is lit as what it is: a surface.
                        var n = Vector3.Normalize(normal[k]);
                        normal[k] = Vector3.Dot(n, ray) > 0.2f ? -n : n;
                    }
                    else if (camera.Eye.Z > floor && ray.Z < -1e-4f)
                    {
                        what[k] = Floor;
                        at[k] = camera.Eye + ray * ((floor - camera.Eye.Z) / ray.Z);
                        normal[k] = Vector3.UnitZ;
                    }
                }
        });

        return new(what, at, normal);
    }

    /// <summary>How much of the large lamp and of the sky reaches each sample.</summary>
    private static (float[] Key, float[] Sky) Lit(List<Shape> shapes, Bounds bounds, Camera camera, Sight seen, int w, int h, CancellationToken token)
    {
        var key = camera.Lamp;

        var lamps = new List<(Vector3 Way, float Key, float Sky)>();
        var across = Vector3.Normalize(Vector3.Cross(key, Vector3.UnitZ));
        var over = Vector3.Cross(across, key);
        float golden = MathF.PI * (3 - MathF.Sqrt(5));
        for (int i = 0; i < KeyLamps; i++)
        {
            float r = 0.17f * MathF.Sqrt((i + 0.5f) / KeyLamps), turn = i * golden;
            lamps.Add((Vector3.Normalize(key + across * (r * MathF.Cos(turn)) + over * (r * MathF.Sin(turn))), 1f / KeyLamps, 0));
        }
        for (int i = 0; i < SkyLamps; i++)
        {
            // As many where it is high as there is sky to see from a level floor there.
            float up = MathF.Sqrt(1 - (i + 0.5f) / SkyLamps * 0.985f), flat = MathF.Sqrt(1 - up * up), turn = i * golden;
            lamps.Add((new(flat * MathF.Cos(turn), flat * MathF.Sin(turn), up), 0, 1f / SkyLamps));
        }

        var centre = bounds.Center;
        float reach = bounds.Size.Length() / 2 * 1.02f, texel = 2 * reach / MapSize;
        var keyed = new float[w * h];
        var skied = new float[w * h];

        // A few lamps at a time: a map is four megabytes, and eighty of them at once are not wanted.
        int together = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        var maps = Enumerable.Range(0, together).Select(_ => new float[MapSize * MapSize]).ToArray();
        for (int first = 0; first < lamps.Count; first += together)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(together, lamps.Count - first);
            var frames = new (Vector3 U, Vector3 V, Vector3 W)[count];
            Parallel.For(0, count, i =>
            {
                var way = lamps[first + i].Way;
                var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(way.Z) < 0.95f ? Vector3.UnitZ : Vector3.UnitX, way));
                frames[i] = (u, Vector3.Cross(way, u), way);
                Shadow(shapes, maps[i], frames[i], centre, reach);
            });

            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    if (seen.What[k] == Nothing) continue;
                    var n = seen.Normal[k];
                    // A little out of the surface, or it lies in its own shadow; and a little to the side,
                    // each sample its own way, which blurs the steps of the map into grain too fine to see.
                    var p = seen.At[k] + n * (texel * 1.6f) - centre;
                    uint noise = (uint)(k * 1103515245 + first * 12345);
                    noise ^= noise >> 15;
                    float jx = (noise & 255) / 255f - 0.5f, jy = (noise >> 8 & 255) / 255f - 0.5f;
                    for (int i = 0; i < count; i++)
                    {
                        var (u, v, way) = frames[i];
                        float facing = Vector3.Dot(n, way);
                        if (facing <= 0) continue;
                        int mx = (int)((Vector3.Dot(p, u) / reach * 0.5f + 0.5f) * MapSize + jx * 1.5f), my = (int)((Vector3.Dot(p, v) / reach * 0.5f + 0.5f) * MapSize + jy * 1.5f);
                        bool open = mx < 0 || my < 0 || mx >= MapSize || my >= MapSize || maps[i][my * MapSize + mx] <= Vector3.Dot(p, way) + texel;
                        if (!open) continue;
                        var lamp = lamps[first + i];
                        keyed[k] += lamp.Key * facing;
                        // The lamps are already spread as a floor sees the sky, so each counts by how much more or less this surface sees of it.
                        skied[k] += lamp.Sky * MathF.Min(facing / MathF.Max(way.Z, 0.12f), 2.5f);
                    }
                }
            });
        }

        return (keyed, skied);
    }

    /// <summary>How high the parts stand towards a lamp, over every point of a square facing it.</summary>
    private static void Shadow(List<Shape> shapes, float[] map, (Vector3 U, Vector3 V, Vector3 W) frame, Vector3 centre, float reach)
    {
        Array.Fill(map, float.MinValue);
        foreach (var shape in shapes)
        {
            var on = new Vector3[shape.At.Length];
            for (int i = 0; i < on.Length; i++)
            {
                var p = shape.At[i] - centre;
                on[i] = new((Vector3.Dot(p, frame.U) / reach * 0.5f + 0.5f) * MapSize, (Vector3.Dot(p, frame.V) / reach * 0.5f + 0.5f) * MapSize, Vector3.Dot(p, frame.W));
            }

            for (int t = 0; t + 2 < shape.Corner.Length; t += 3)
            {
                Vector3 a = on[shape.Corner[t]], b = on[shape.Corner[t + 1]], c = on[shape.Corner[t + 2]];
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (MathF.Abs(area) < 1e-9f) continue;
                int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = Math.Min(MapSize - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
                int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = Math.Min(MapSize - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float l0 = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / area, l1 = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / area, l2 = 1 - l0 - l1;
                        if (l0 < 0 || l1 < 0 || l2 < 0) continue;
                        float z = l0 * a.Z + l1 * b.Z + l2 * c.Z;
                        int k = y * MapSize + x;
                        if (z > map[k]) map[k] = z;
                    }
            }
        }
    }

    private static byte[] Developed(List<Shape> shapes, Camera camera, Sight seen, float[] key, float[] sky, int width, int height, int finer)
    {
        int w = width * finer;
        const float lamp = 1.42f, daylight = 0.50f;
        var towards = camera.Lamp;
        float level = lamp * towards.Z + daylight;
        var pixels = new byte[width * height * 3];

        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                float rx = (x + 0.5f) / width - 0.5f, ry = (y + 0.5f) / height - 0.5f;
                var behind = Backdrop * (1.04f - 0.55f * (rx * rx + ry * ry));
                var sum = Vector3.Zero;
                for (int dy = 0; dy < finer; dy++)
                    for (int dx = 0; dx < finer; dx++)
                    {
                        int k = (y * finer + dy) * w + x * finer + dx, what = seen.What[k];
                        if (what == Nothing) { sum += Shown(behind); continue; }

                        float light = lamp * key[k] + daylight * sky[k];
                        if (what == Floor)
                        {
                            // The floor in full light is the background, so there is no line where one becomes the other.
                            sum += Shown(behind * MathF.Min(light / level, 1f));
                            continue;
                        }

                        var n = seen.Normal[k];
                        // From below, off the floor.
                        light += 0.16f * (0.5f - 0.5f * n.Z) + 0.05f;
                        var eye = Vector3.Normalize(camera.Eye - seen.At[k]);
                        float shine = MathF.Pow(MathF.Max(Vector3.Dot(n, Vector3.Normalize(eye + towards)), 0), 38) * 0.10f * MathF.Min(key[k] * 1.4f, 1);
                        sum += Shown(shapes[what].Colour * light * 0.80f + new Vector3(shine));
                    }

                sum *= 255f / (finer * finer);
                int at = (y * width + x) * 3;
                (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)Math.Clamp(sum.X + 0.5f, 0, 255), (byte)Math.Clamp(sum.Y + 0.5f, 0, 255), (byte)Math.Clamp(sum.Z + 0.5f, 0, 255));
            }
        });

        return pixels;
    }

    /// <summary>As a screen shows it, with what is brighter than white rolled off rather than cut.</summary>
    private static Vector3 Shown(Vector3 light)
    {
        static float One(float v)
        {
            if (v > 0.8f) v = 0.8f + 0.2f * (1 - MathF.Exp(-(v - 0.8f) / 0.2f));
            return MathF.Pow(MathF.Max(v, 0), 1 / 2.2f);
        }
        return new(One(light.X), One(light.Y), One(light.Z));
    }
}
