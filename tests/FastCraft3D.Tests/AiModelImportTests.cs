using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Models from text-to-3D services: read from .glb, then made printable.</summary>
public class AiModelImportTests
{
    /// <summary>A .glb as the services write it: one mesh, metres, Y up, the node moved and turned.</summary>
    private static string WriteGlb(Mesh mesh, string nodeJson)
    {
        var bin = new MemoryStream();
        foreach (var p in mesh.Positions) { bin.Write(BitConverter.GetBytes(p.X)); bin.Write(BitConverter.GetBytes(p.Y)); bin.Write(BitConverter.GetBytes(p.Z)); }
        int positionBytes = (int)bin.Length;
        foreach (int i in mesh.Indices) bin.Write(BitConverter.GetBytes((uint)i));
        while (bin.Length % 4 != 0) bin.WriteByte(0);
        var b = mesh.ComputeBounds();

        string json = JsonSerializer.Serialize(new
        {
            asset = new { version = "2.0" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            buffers = new[] { new { byteLength = bin.Length } },
            bufferViews = new object[]
            {
                new { buffer = 0, byteOffset = 0, byteLength = positionBytes },
                new { buffer = 0, byteOffset = positionBytes, byteLength = mesh.Indices.Count * 4 },
            },
            accessors = new object[]
            {
                new { bufferView = 0, componentType = 5126, count = mesh.VertexCount, type = "VEC3",
                      min = new[] { b.Min.X, b.Min.Y, b.Min.Z }, max = new[] { b.Max.X, b.Max.Y, b.Max.Z } },
                new { bufferView = 1, componentType = 5125, count = mesh.Indices.Count, type = "SCALAR" },
            },
            meshes = new[] { new { name = "figure", primitives = new[] { new { attributes = new { POSITION = 0 }, indices = 1 } } } },
        });
        // The node's transform goes in by hand: anonymous types cannot leave a property out.
        json = json.Replace("\"scene\":0", "\"scene\":0,\"nodes\":[" + nodeJson + "]");
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        int jsonLength = (jsonBytes.Length + 3) / 4 * 4;

        string path = Path.Combine(Path.GetTempPath(), $"fc3d-{Guid.NewGuid():N}.glb");
        using var file = new BinaryWriter(File.Create(path));
        file.Write(0x46546C67u); file.Write(2u); file.Write((uint)(12 + 8 + jsonLength + 8 + bin.Length));
        file.Write((uint)jsonLength); file.Write(0x4E4F534Au); file.Write(jsonBytes);
        for (int i = jsonBytes.Length; i < jsonLength; i++) file.Write((byte)' ');
        file.Write((uint)bin.Length); file.Write(0x004E4942u); file.Write(bin.ToArray());
        return path;
    }

    [Fact]
    public void AGlbInMetresWithYUpComesInMillimetresStandingUpTheRightWayOut()
    {
        // 0.02 x 0.04 x 0.01 m: tall along glTF's Y, which is the plate's Z.
        var box = Primitives.Box(0.02f, 0.04f, 0.01f);
        string path = WriteGlb(box, "{\"mesh\":0,\"translation\":[1,0,0]}");
        try
        {
            var (name, mesh) = Assert.Single(GltfReader.Read(path));
            Assert.Equal("figure", name);
            var size = mesh.ComputeBounds().Size;
            Assert.Equal(20f, size.X, 0.01f);
            Assert.Equal(10f, size.Y, 0.01f);
            Assert.Equal(40f, size.Z, 0.01f);
            Assert.Equal(1000f, mesh.ComputeBounds().Center.X, 0.01f);
            Assert.Equal(20 * 10 * 40, mesh.ComputeSignedVolume(), 1.0);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AMirroringNodeStillGivesAnOutsideThatFacesOut()
    {
        string path = WriteGlb(Primitives.Box(0.01f, 0.01f, 0.01f), "{\"mesh\":0,\"scale\":[-1,1,1]}");
        try
        {
            var (_, mesh) = Assert.Single(GltfReader.Read(path));
            Assert.True(mesh.ComputeSignedVolume() > 0);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ACompressedGlbIsRefusedWithAWayOut()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fc3d-{Guid.NewGuid():N}.gltf");
        File.WriteAllText(path, "{\"asset\":{\"version\":\"2.0\"},\"extensionsRequired\":[\"KHR_draco_mesh_compression\"]}");
        try
        {
            var refused = Assert.Throws<InvalidDataException>(() => GltfReader.Read(path));
            Assert.Contains("without compression", refused.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AFloorCutsARoundBottomFlat()
    {
        var made = WindingMerge.Union([Primitives.Sphere(15, 48, 24)], 100, floorZ: -12f);

        Assert.NotNull(made);
        Assert.True(made.Mesh.CheckHealth().IsWatertight);
        var bounds = made.Mesh.ComputeBounds();
        Assert.Equal(-12f, bounds.Min.Z, made.VoxelMm);

        // A flat face to stand on: the cut circle at z = -12 has a radius of 9 mm, far more than a
        // round bottom's single point.
        float lowest = bounds.Min.Z;
        var onFloor = made.Mesh.Positions.Where(p => p.Z < lowest + 0.05f).ToList();
        float reach = onFloor.Max(p => MathF.Sqrt(p.X * p.X + p.Y * p.Y));
        Assert.InRange(reach, 7f, 9.5f);
    }
}
