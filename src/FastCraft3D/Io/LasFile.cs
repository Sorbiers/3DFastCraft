using System.Buffers.Binary;
using System.IO;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>What the header of a LAS file says, and what a look through its points found.</summary>
public sealed record LasSurvey(
    string File, string Version, int Format, long Points, TerrainBounds Bounds,
    double LowestZ, double HighestZ, bool Classified, bool HasGround, bool HasBuildings, bool Geographic)
{
    /// <summary>What its points are marked as, of the kinds that can be made into parts of their own.</summary>
    public IReadOnlyList<TerrainMatter> Kinds { get; init; } = [];
}

/// <summary>
/// Reads LiDAR point clouds in the ASPRS LAS format, versions 1.0 to 1.4, every point format.
///
/// LAZ, the compressed form, is refused with what to do about it: its decoder is a large piece of
/// work of its own, and every tool that writes LAZ writes LAS as well.
/// </summary>
public static class LasFile
{
    private const int HeaderLeast = 227;

    private sealed record Header(
        string Version, int Format, int RecordLength, long Points, long Offset,
        double ScaleX, double ScaleY, double ScaleZ, double OffsetX, double OffsetY, double OffsetZ,
        double MinX, double MaxX, double MinY, double MaxY, double MinZ, double MaxZ);

    private static Header Read(string path)
    {
        if (Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase))
            throw Compressed(path);

        using var stream = File.OpenRead(path);
        var b = new byte[Math.Min(375, (int)Math.Min(stream.Length, 375))];
        stream.ReadExactly(b);

        if (b.Length < HeaderLeast || b[0] != 'L' || b[1] != 'A' || b[2] != 'S' || b[3] != 'F')
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a LAS point cloud: it does not start as one.");

        int format = b[104];
        // LASzip marks a compressed file by setting the top bits of the point format.
        if ((format & 0xC0) != 0) throw Compressed(path);
        if (format > 10)
            throw new InvalidDataException($"{Path.GetFileName(path)} has points of format {format}, which LAS does not define.");

        int headerSize = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(94));
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(96));
        int length = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(105));
        long count = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(107));
        if (count == 0 && headerSize >= 375 && b.Length >= 255)
            count = (long)BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(247));

        if (length < (format >= 6 ? 30 : 20))
            throw new InvalidDataException($"{Path.GetFileName(path)} says its points are {length} bytes each, too short for format {format}.");

        // The header's own count is not always right; what the file holds is.
        count = Math.Min(count, Math.Max(0, (stream.Length - offset) / length));

        double D(int at) => BinaryPrimitives.ReadDoubleLittleEndian(b.AsSpan(at));

        return new Header($"{b[24]}.{b[25]}", format, length, count, offset,
            D(131), D(139), D(147), D(155), D(163), D(171),
            D(187), D(179), D(203), D(195), D(219), D(211));
    }

    private static InvalidDataException Compressed(string path) => new(
        $"{Path.GetFileName(path)} is compressed (LAZ), which 3DFastCraft does not read yet.\n\n"
        + "Save it as plain LAS first: CloudCompare does it with Save as, and LAStools with las2las -i file.laz -o file.las.");

    /// <summary>
    /// The header, checked against a sample of the points: which classes there are, and the
    /// heights. A sample, because a survey can be gigabytes and this is asked before anything is
    /// built; a hundred thousand points spread through the file tell the classes as well as all.
    /// </summary>
    public static LasSurvey Survey(string path, int samples = 100_000)
    {
        var h = Read(path);
        if (h.Points == 0) throw new InvalidDataException($"{Path.GetFileName(path)} has no points in it.");

        long step = Math.Max(1, h.Points / samples);
        var record = new byte[h.RecordLength];
        bool ground = false, buildings = false, classified = false;
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        double minZ = double.MaxValue, maxZ = double.MinValue;
        var kinds = new SortedSet<TerrainMatter>();

        using (var handle = File.OpenHandle(path))
            for (long n = 0; n < h.Points; n += step)
            {
                if (RandomAccess.Read(handle, record, h.Offset + n * h.RecordLength) < record.Length) break;
                var p = Point(record, h);
                if (Terrain.IsNoise(p.Class)) continue;
                ground |= Terrain.IsGround(p.Class);
                buildings |= Terrain.IsBuilding(p.Class);
                classified |= p.Class > 1;
                kinds.Add(TerrainParts.Of(p.Class));
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
                minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
            }

        // The header's box, unless it is empty or plainly not this file's: some writers leave it
        // at nothing, and then the sample's box is the best there is.
        bool headerFits = h.MaxX > h.MinX && h.MaxY > h.MinY
                          && minX >= h.MinX - 1 && maxX <= h.MaxX + 1 && minY >= h.MinY - 1 && maxY <= h.MaxY + 1;
        double x0 = headerFits ? h.MinX : minX, x1 = headerFits ? h.MaxX : maxX;
        double y0 = headerFits ? h.MinY : minY, y1 = headerFits ? h.MaxY : maxY;

        if (x1 <= x0 || y1 <= y0)
            throw new InvalidDataException($"{Path.GetFileName(path)} has all its points in one place, so there is no ground to make.");

        // Longitude and latitude in degrees: a box no bigger than a degree or two, inside the
        // globe's numbers. Projected surveys are in metres or feet and run to thousands. A scan of a
        // room or a garden has numbers as small, in metres from its own corner, and was laid out
        // hundreds of kilometres wide and flat as a sheet; what tells them apart is how fine a step
        // the file counts in, for a hundredth of a degree is a kilometre.
        bool geographic = h.ScaleX < 1e-5 && h.ScaleY < 1e-5 && x0 >= -180 && x1 <= 180 && y0 >= -90 && y1 <= 90 && x1 - x0 < 5 && y1 - y0 < 5;
        double latitude = (y0 + y1) / 2 * Math.PI / 180;
        var bounds = geographic
            ? new TerrainBounds(x0, y0, x1, y1, 111_320 * Math.Cos(latitude), 110_540)
            : new TerrainBounds(x0, y0, x1, y1);

        return new LasSurvey(path, h.Version, h.Format, h.Points, bounds,
            minZ, maxZ, classified, ground, buildings, geographic) { Kinds = classified ? [.. kinds] : [] };
    }

    /// <summary>Every point, read through in order, a block at a time.</summary>
    public static IEnumerable<TerrainPoint> Points(string path)
    {
        var h = Read(path);
        const int perBlock = 65_536;
        var block = new byte[perBlock * h.RecordLength];

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        stream.Position = h.Offset;

        long left = h.Points;
        while (left > 0)
        {
            int n = (int)Math.Min(perBlock, left);
            int bytes = n * h.RecordLength;
            int got = stream.ReadAtLeast(block.AsSpan(0, bytes), bytes, throwOnEndOfStream: false);
            n = got / h.RecordLength;
            if (n == 0) yield break;

            for (int r = 0; r < n; r++)
                yield return Point(block.AsSpan(r * h.RecordLength, h.RecordLength), h);

            left -= n;
        }
    }

    private static TerrainPoint Point(ReadOnlySpan<byte> r, Header h)
    {
        double x = BinaryPrimitives.ReadInt32LittleEndian(r) * h.ScaleX + h.OffsetX;
        double y = BinaryPrimitives.ReadInt32LittleEndian(r[4..]) * h.ScaleY + h.OffsetY;
        double z = BinaryPrimitives.ReadInt32LittleEndian(r[8..]) * h.ScaleZ + h.OffsetZ;
        // Formats 6 and up moved the class to a byte of its own; before, it shares one with flags.
        byte c = h.Format >= 6 ? r[16] : (byte)(r[15] & 0x1F);
        return new TerrainPoint(x, y, z, c);
    }
}
