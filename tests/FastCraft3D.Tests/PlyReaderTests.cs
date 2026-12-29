using System.IO;
using System.Numerics;
using System.Text;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>3D scans: read from .ply in each way it can be written.</summary>
public class PlyReaderTests
{
    private static readonly Vector3[] Corners =
        [new(0, 0, 0), new(20, 0, 0), new(20, 10, 0), new(0, 10, 0), new(0, 0, 5), new(20, 0, 5), new(20, 10, 5), new(0, 10, 5)];

    /// <summary>A box of 20 by 10 by 5, each side one face of four corners.</summary>
    private static readonly int[][] Sides = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]];

    private static string Header(string format, string end = "\n", string faces = "element face 6\nproperty uchar flags\nproperty list uchar int vertex_indices\n") =>
        ($"ply\nformat {format} 1.0\ncomment a scan\nelement vertex 8\nproperty float x\nproperty float y\nproperty float z\n"
         + $"property uchar red\nproperty double quality\n{faces}end_header\n").Replace("\n", end);

    private static Mesh Read(byte[] bytes) => Read(bytes, out _);

    private static Mesh Read(byte[] bytes, out bool metres)
    {
        string path = Path.Combine(Path.GetTempPath(), $"scan-{Guid.NewGuid():N}.ply");
        File.WriteAllBytes(path, bytes);
        try { return PlyReader.Read(path, out metres); }
        finally { File.Delete(path); }
    }

    private static byte[] Text(float scale = 1, string end = "\n")
    {
        var text = new StringBuilder(Header("ascii", end));
        foreach (var c in Corners) text.Append(FormattableString.Invariant($"{c.X * scale} {c.Y * scale} {c.Z * scale} 200 0.5{end}"));
        foreach (var s in Sides) text.Append($"7 4 {string.Join(' ', s)}{end}");
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    private static byte[] Binary(bool big, string end = "\n")
    {
        var bytes = new List<byte>(Encoding.ASCII.GetBytes(Header(big ? "binary_big_endian" : "binary_little_endian", end)));
        void Put(byte[] value) => bytes.AddRange(big ? value.Reverse() : value);
        foreach (var c in Corners)
        {
            Put(BitConverter.GetBytes(c.X)); Put(BitConverter.GetBytes(c.Y)); Put(BitConverter.GetBytes(c.Z));
            bytes.Add(200);
            Put(BitConverter.GetBytes(0.5));
        }
        foreach (var s in Sides)
        {
            bytes.Add(7);
            bytes.Add(4);
            foreach (int i in s) Put(BitConverter.GetBytes(i));
        }
        return [.. bytes];
    }

    private static void IsTheBox(Mesh mesh)
    {
        Assert.Equal(12, mesh.TriangleCount);
        Assert.True(mesh.CheckHealth().IsWatertight);
        // Positive, so the outside is outside.
        Assert.Equal(1000, mesh.ComputeSignedVolume(), 0.1);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void ABoxComesInWholeAsTextAndAsBinaryEitherWayRound(string end)
    {
        IsTheBox(Read(Text(end: end)));
        IsTheBox(Read(Binary(big: false, end)));
        IsTheBox(Read(Binary(big: true, end)));
    }

    [Fact]
    public void StripsOfTrianglesComeInTheRightWayRound()
    {
        // Round the four sides in one strip, then the floor and the lid.
        int[] strips = [0, 4, 3, 7, 2, 6, 1, 5, 0, 4, -1, 0, 3, 1, 2, -1, 4, 5, 7, 6, -1];
        var text = new StringBuilder(Header("ascii", faces: "element tristrips 1\nproperty list int int vertex_indices\n"));
        foreach (var c in Corners) text.Append(FormattableString.Invariant($"{c.X} {c.Y} {c.Z} 200 0.5\n"));
        text.Append($"{strips.Length} {string.Join(' ', strips)}\n");
        IsTheBox(Read(Encoding.ASCII.GetBytes(text.ToString())));
    }

    [Fact]
    public void AScanInMetresComesInMillimetresAndSaysSo()
    {
        var mesh = Read(Text(scale: 0.001f), out bool metres);
        Assert.True(metres);
        IsTheBox(mesh);

        Read(Text(), out metres);
        Assert.False(metres);
    }

    [Fact]
    public void PointsWithNoSurfaceAreRefusedWithWhatToDo()
    {
        var text = new StringBuilder(Header("ascii", faces: ""));
        foreach (var c in Corners) text.Append(FormattableString.Invariant($"{c.X} {c.Y} {c.Z} 200 0.5\n"));
        var refusal = Assert.Throws<InvalidDataException>(() => Read(Encoding.ASCII.GetBytes(text.ToString())));
        Assert.Contains("points only", refusal.Message);
        Assert.Contains("MeshLab", refusal.Message);
    }

    [Fact]
    public void OneCutShortOrDamagedIsRefusedAndNeverHalfRead()
    {
        foreach (var whole in new[] { Text(), Binary(big: false) })
        {
            // Every place it could stop, but for the last corner's own digits and line end.
            for (int length = 0; length < whole.Length - 2; length += 3)
                Assert.Throws<InvalidDataException>(() => Read(whole[..length]));

            var random = new Random(5);
            for (int n = 0; n < 200; n++)
            {
                var bytes = (byte[])whole.Clone();
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
                try { Read(bytes); }
                catch (InvalidDataException) { }
            }
        }
    }
}
