using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>
/// Reads PLY, the format of 3D scans: as text or binary, either way round, with faces of any number of
/// corners or the triangle strips of the old scans. Only the shape is taken; colors, normals and what
/// else a scanner writes at each point are left behind.
///
/// The file describes itself: its header lists what each point and each face is made of, in the order it
/// is stored, so everything has to be read to get past it.
/// </summary>
public static class PlyReader
{
    private enum Kind { Text, Little, Big }

    /// <param name="Count">The type a list's length is given in, for a property that is a list.</param>
    private readonly record struct Property(string Name, string Type, string? Count);

    private sealed record Element(string Name, long Count, List<Property> Properties);

    /// <param name="metres">Whether it was in metres, as scanners give, and was made millimetres.</param>
    public static Mesh Read(string path, out bool metres)
    {
        var bytes = File.ReadAllBytes(path);
        var (kind, elements, start) = Header(bytes);
        var source = new Source(bytes, start, kind);

        var points = new List<Vector3>();
        var corners = new List<int>();
        foreach (var element in elements)
        {
            // A row of nothing takes no room, so a wrong count of them could go on for ever.
            if (element.Properties.Count == 0) continue;
            int x = Find(element, "x"), y = Find(element, "y"), z = Find(element, "z");
            bool places = element.Name == "vertex";
            if (places && (x < 0 || y < 0 || z < 0)) throw new InvalidDataException("The points of this PLY file have no place given.");

            int list = element.Name switch
            {
                "face" or "tristrips" => element.Properties.FindIndex(p => p.Count is not null && p.Name is "vertex_indices" or "vertex_index"),
                _ => -1
            };

            var row = new double[element.Properties.Count];
            var face = new List<int>();
            for (long n = 0; n < element.Count; n++)
            {
                for (int k = 0; k < row.Length; k++)
                {
                    var property = element.Properties[k];
                    if (property.Count is null) { row[k] = source.Next(property.Type); continue; }

                    double length = source.Next(property.Count);
                    if (!(length >= 0 && length <= bytes.Length)) throw Senseless();
                    if (k == list) face.Clear();
                    for (int i = 0; i < (int)length; i++)
                    {
                        double value = source.Next(property.Type);
                        if (k == list) face.Add((int)value);
                    }
                }

                if (places) points.Add(new Vector3((float)row[x], (float)row[y], (float)row[z]));
                else if (list >= 0 && element.Name == "face") Fan(face, corners);
                else if (list >= 0) Strips(face, corners);
            }
        }

        if (corners.Count == 0)
            throw new InvalidDataException(points.Count > 0
                ? "This PLY file has points only, with no surface between them. Make a mesh of them first: MeshLab and CloudCompare can, and so can the program that came with the scanner."
                : "There are no triangles in this PLY file.");
        // The faces may come before the points, so they are looked at once all is read.
        if (corners.Any(c => c < 0 || c >= points.Count) || corners.Any(c => !float.IsFinite(points[c].X + points[c].Y + points[c].Z))) throw Senseless();

        // PLY does not say what it measures in, and scanners mostly work in metres. Nothing under a
        // millimetre across is made to be printed, so that is what such a file must be. Before the corners
        // are joined: at that size the near ones are near enough to be taken for one.
        var size = Bounds.FromPoints(corners.Select(c => points[c])).Size;
        metres = MathF.Max(size.X, MathF.Max(size.Y, size.Z)) is > 0f and < 1f;
        if (metres)
            for (int i = 0; i < points.Count; i++) points[i] *= 1000f;

        return new Mesh(points, corners).Welded();
    }

    private static int Find(Element element, string name) => element.Properties.FindIndex(p => p.Name == name && p.Count is null);

    private static void Fan(List<int> face, List<int> corners)
    {
        for (int i = 1; i + 1 < face.Count; i++) corners.AddRange([face[0], face[i], face[i + 1]]);
    }

    /// <summary>Strips one after another, each ended by -1. Every other triangle of a strip runs the other way round.</summary>
    private static void Strips(List<int> list, List<int> corners)
    {
        int start = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] < 0) { start = i + 1; continue; }
            if (i - start < 2) continue;
            var (a, b, c) = (list[i - 2], list[i - 1], list[i]);
            // Two the same is how a strip turns a corner, not a triangle.
            if (a == b || b == c || a == c) continue;
            corners.AddRange((i - start) % 2 == 0 ? [a, b, c] : [b, a, c]);
        }
    }

    private static InvalidDataException Short() => new("This PLY file is cut short. Download or export it again.");

    private static InvalidDataException Senseless() => new("This PLY file is damaged: what it says makes no sense.");

    private static InvalidDataException NotOne() => new("This is not a PLY file: it does not start as one.");

    private static (Kind Kind, List<Element> Elements, int Start) Header(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 'p' || bytes[1] != 'l' || bytes[2] != 'y' || bytes[3] is not ((byte)'\r' or (byte)'\n')) throw NotOne();

        // How the first line ends is how they all do. It has to be known, for the first byte of what follows
        // the header can be the same as the end of a line.
        string end = bytes[3] == '\n' ? "\n" : bytes.Length > 4 && bytes[4] == '\n' ? "\r\n" : "\r";
        int at = 3 + end.Length;

        Kind? kind = null;
        var elements = new List<Element>();
        while (true)
        {
            int stop = bytes.AsSpan(at).IndexOf((byte)end[0]);
            if (stop < 0) throw Short();
            string[] words = Encoding.Latin1.GetString(bytes, at, stop).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            at += stop + end.Length;

            switch (words)
            {
                case ["end_header", ..]:
                    return (kind ?? throw Senseless(), elements, at);
                case ["format", var how, ..]:
                    kind = how switch { "ascii" => Kind.Text, "binary_little_endian" => Kind.Little, "binary_big_endian" => Kind.Big, _ => throw Senseless() };
                    break;
                case ["element", var name, var many, ..]:
                    if (!long.TryParse(many, NumberStyles.None, CultureInfo.InvariantCulture, out long count)) throw Senseless();
                    elements.Add(new Element(name, count, []));
                    break;
                case ["property", "list", var length, var type, var name, ..] when elements.Count > 0:
                    elements[^1].Properties.Add(new Property(name, type, length));
                    break;
                case ["property", var type, var name, ..] when elements.Count > 0:
                    elements[^1].Properties.Add(new Property(name, type, null));
                    break;
            }
        }
    }

    /// <summary>The numbers after the header, one at a time.</summary>
    private sealed class Source(byte[] bytes, int at, Kind kind)
    {
        public double Next(string type)
        {
            if (kind == Kind.Text) return Word();

            int size = type switch
            {
                "char" or "int8" or "uchar" or "uint8" => 1,
                "short" or "int16" or "ushort" or "uint16" => 2,
                "int" or "int32" or "uint" or "uint32" or "float" or "float32" => 4,
                "double" or "float64" => 8,
                _ => throw Senseless()
            };
            if (at + size > bytes.Length) throw Short();
            var b = bytes.AsSpan(at, size);
            at += size;

            bool big = kind == Kind.Big;
            return type switch
            {
                "char" or "int8" => (sbyte)b[0],
                "uchar" or "uint8" => b[0],
                "short" or "int16" => big ? BinaryPrimitives.ReadInt16BigEndian(b) : BinaryPrimitives.ReadInt16LittleEndian(b),
                "ushort" or "uint16" => big ? BinaryPrimitives.ReadUInt16BigEndian(b) : BinaryPrimitives.ReadUInt16LittleEndian(b),
                "int" or "int32" => big ? BinaryPrimitives.ReadInt32BigEndian(b) : BinaryPrimitives.ReadInt32LittleEndian(b),
                "uint" or "uint32" => big ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt32LittleEndian(b),
                "float" or "float32" => big ? BinaryPrimitives.ReadSingleBigEndian(b) : BinaryPrimitives.ReadSingleLittleEndian(b),
                _ => big ? BinaryPrimitives.ReadDoubleBigEndian(b) : BinaryPrimitives.ReadDoubleLittleEndian(b)
            };
        }

        private double Word()
        {
            while (at < bytes.Length && bytes[at] <= ' ') at++;
            int from = at;
            while (at < bytes.Length && bytes[at] > ' ') at++;
            if (at == from) throw Short();
            // Some writers put nan for a point the scanner missed; only one that is used matters.
            return double.TryParse(bytes.AsSpan(from, at - from), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN;
        }
    }
}
