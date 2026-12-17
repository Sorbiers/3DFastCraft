using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>
/// Reads the triangles out of a glTF model, .glb or .gltf - what the text-to-3D services (Meshy,
/// Tripo, Rodin, Hunyuan3D, TRELLIS) hand out. Only the shape is taken: materials, textures,
/// skins and animation are left behind, since none of them prints.
///
/// glTF is in metres with Y up; the plate is millimetres with Z up. The turn about X keeps the
/// triangles' winding, so the outside stays outside.
/// </summary>
public static class GltfReader
{
    private const uint Magic = 0x46546C67; // "glTF"
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinChunk = 0x004E4942;

    /// <summary>Whether the bytes start as a .glb does - for a download whose address has no ending.</summary>
    public static bool LooksLikeGlb(ReadOnlySpan<byte> start) =>
        start.Length >= 4 && BitConverter.ToUInt32(start[..4]) == Magic;

    /// <summary>One entry per node that has a mesh, its parts in place.</summary>
    public static List<(string Name, Mesh Mesh)> Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        JsonDocument json;
        byte[]? glbBinary = null;

        if (LooksLikeGlb(bytes))
        {
            int at = 12;
            json = null!;
            while (at + 8 <= bytes.Length)
            {
                int length = BitConverter.ToInt32(bytes, at);
                uint type = BitConverter.ToUInt32(bytes, at + 4);
                if (length < 0 || at + 8 + length > bytes.Length) throw new InvalidDataException("The .glb file is cut short.");
                if (type == JsonChunk) json = JsonDocument.Parse(bytes.AsMemory(at + 8, length));
                else if (type == BinChunk && glbBinary is null) glbBinary = bytes.AsSpan(at + 8, length).ToArray();
                at += 8 + length;
            }
            if (json is null) throw new InvalidDataException("The .glb file has no description of its contents.");
        }
        else json = JsonDocument.Parse(bytes);

        using (json)
        {
            var root = json.RootElement;
            Refuse(root);

            var buffers = Array(root, "buffers").Select(b => Buffer(b, path, glbBinary)).ToList();
            var views = Array(root, "bufferViews").ToList();
            var accessors = Array(root, "accessors").ToList();
            var meshes = Array(root, "meshes").ToList();
            var nodes = Array(root, "nodes").ToList();

            var found = new List<(string, Mesh)>();
            string fileName = Path.GetFileNameWithoutExtension(path);

            void Walk(int index, Matrix4x4 parent, int depth)
            {
                if (index < 0 || index >= nodes.Count || depth > 64) return;
                var node = nodes[index];
                var world = Local(node) * parent;

                if (node.TryGetProperty("mesh", out var m) && m.GetInt32() is var mi && mi >= 0 && mi < meshes.Count)
                {
                    var mesh = Build(meshes[mi], world, accessors, views, buffers);
                    if (mesh.TriangleCount > 0)
                    {
                        string name = Name(node) ?? Name(meshes[mi]) ?? fileName;
                        found.Add((name, mesh));
                    }
                }
                if (node.TryGetProperty("children", out var children))
                    foreach (var c in children.EnumerateArray()) Walk(c.GetInt32(), world, depth + 1);
            }

            // Metres to millimetres, then Y up to Z up: (x, y, z) -> (x, -z, y).
            var toPlate = Matrix4x4.CreateScale(1000f) * new Matrix4x4(
                1, 0, 0, 0,
                0, 0, 1, 0,
                0, -1, 0, 0,
                0, 0, 0, 1);

            foreach (int top in TopNodes(root, nodes.Count)) Walk(top, toPlate, 0);

            // Several pieces of one model are one object: a generated figure split by material
            // would otherwise land as a dozen parts to select and fuse.
            if (found.Count > 1)
            {
                var all = new Mesh();
                foreach (var (_, piece) in found) Append(all, piece);
                return [(fileName, all)];
            }
            return found;
        }
    }

    private static void Refuse(JsonElement root)
    {
        if (!root.TryGetProperty("extensionsRequired", out var required)) return;
        foreach (var e in required.EnumerateArray())
        {
            string name = e.GetString() ?? "";
            if (name is "KHR_draco_mesh_compression" or "EXT_meshopt_compression" or "KHR_meshopt_compression")
                throw new InvalidDataException(
                    "This model's shape is compressed (" + name + "), which 3DFastCraft cannot read. "
                    + "Download it again without compression, or as OBJ or STL.");
        }
    }

    private static IEnumerable<int> TopNodes(JsonElement root, int count)
    {
        if (root.TryGetProperty("scenes", out var scenes) && scenes.GetArrayLength() > 0)
        {
            int which = root.TryGetProperty("scene", out var s) ? s.GetInt32() : 0;
            if (which >= 0 && which < scenes.GetArrayLength() && scenes[which].TryGetProperty("nodes", out var list))
                return list.EnumerateArray().Select(n => n.GetInt32()).ToList();
        }

        // No scene: every node that is nobody's child.
        var children = new HashSet<int>();
        if (root.TryGetProperty("nodes", out var nodes))
            foreach (var n in nodes.EnumerateArray())
                if (n.TryGetProperty("children", out var c))
                    foreach (var i in c.EnumerateArray()) children.Add(i.GetInt32());
        return Enumerable.Range(0, count).Where(i => !children.Contains(i));
    }

    private static IEnumerable<JsonElement> Array(JsonElement root, string name) =>
        root.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Name(JsonElement e) =>
        e.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } s ? s : null;

    private static byte[] Buffer(JsonElement buffer, string path, byte[]? glbBinary)
    {
        if (!buffer.TryGetProperty("uri", out var u))
            return glbBinary ?? throw new InvalidDataException("The model's data is missing from the file.");

        string uri = u.GetString() ?? "";
        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = uri.IndexOf(',');
            if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The model's data is embedded in a way 3DFastCraft cannot read.");
            return Convert.FromBase64String(uri[(comma + 1)..]);
        }

        // Only a file beside the model: a path that climbs out of its folder, or an address on the
        // web, is not followed.
        string file = Path.GetFileName(Uri.UnescapeDataString(uri));
        string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", file);
        if (!File.Exists(beside))
            throw new InvalidDataException($"The model keeps its data in {file}, which is not beside it. Use the .glb version, which holds everything in one file.");
        return File.ReadAllBytes(beside);
    }

    private static Matrix4x4 Local(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var m) && m.GetArrayLength() == 16)
        {
            var v = m.EnumerateArray().Select(x => x.GetSingle()).ToArray();
            // glTF is column-major with column vectors; System.Numerics is row vectors, so the
            // same sixteen numbers in order are already the right matrix.
            return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7],
                                 v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
        }

        var scale = node.TryGetProperty("scale", out var s) ? Vector(s) : Vector3.One;
        var rotation = node.TryGetProperty("rotation", out var r) && r.GetArrayLength() == 4
            ? new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle())
            : Quaternion.Identity;
        var translation = node.TryGetProperty("translation", out var t) ? Vector(t) : Vector3.Zero;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    private static Vector3 Vector(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

    private static Mesh Build(JsonElement mesh, Matrix4x4 world, List<JsonElement> accessors, List<JsonElement> views, List<byte[]> buffers)
    {
        var result = new Mesh();
        // A mirroring transform turns every triangle inside out; swapping two corners puts it back.
        bool flip = world.GetDeterminant() < 0;

        foreach (var primitive in Array(mesh, "primitives"))
        {
            int mode = primitive.TryGetProperty("mode", out var md) ? md.GetInt32() : 4;
            if (mode != 4) continue; // points, lines and strips are not solid surfaces
            if (!primitive.TryGetProperty("attributes", out var attributes) || !attributes.TryGetProperty("POSITION", out var p)) continue;

            var positions = ReadFloats(accessors[p.GetInt32()], views, buffers, 3);
            int count = positions.Length / 3;
            int baseIndex = result.Positions.Count;
            for (int i = 0; i < count; i++)
                result.Positions.Add(Vector3.Transform(new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]), world));

            int[] indices = primitive.TryGetProperty("indices", out var ix)
                ? ReadIndices(accessors[ix.GetInt32()], views, buffers)
                : Enumerable.Range(0, count).ToArray();

            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                if (a >= count || b >= count || c >= count || a == b || b == c || a == c) continue;
                result.Indices.Add(baseIndex + a);
                result.Indices.Add(baseIndex + (flip ? c : b));
                result.Indices.Add(baseIndex + (flip ? b : c));
            }
        }
        return result;
    }

    private static (byte[] Data, int Offset, int Stride) View(JsonElement accessor, List<JsonElement> views, List<byte[]> buffers, int elementSize)
    {
        if (!accessor.TryGetProperty("bufferView", out var bv))
            throw new InvalidDataException("The model has a part with no data behind it.");
        var view = views[bv.GetInt32()];
        var data = buffers[view.GetProperty("buffer").GetInt32()];
        int offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0)
                   + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
        int stride = view.TryGetProperty("byteStride", out var st) && st.GetInt32() > 0 ? st.GetInt32() : elementSize;
        return (data, offset, stride);
    }

    private static float[] ReadFloats(JsonElement accessor, List<JsonElement> views, List<byte[]> buffers, int components)
    {
        int count = accessor.GetProperty("count").GetInt32();
        int type = accessor.GetProperty("componentType").GetInt32();
        int size = type switch { 5126 => 4, 5123 or 5122 => 2, 5121 or 5120 => 1, _ => throw new InvalidDataException("The model's points are stored in a way 3DFastCraft cannot read.") };
        bool normalised = accessor.TryGetProperty("normalized", out var nz) && nz.GetBoolean();
        var (data, offset, stride) = View(accessor, views, buffers, size * components);

        var values = new float[count * components];
        for (int i = 0; i < count; i++)
        for (int c = 0; c < components; c++)
        {
            int at = offset + i * stride + c * size;
            if (at + size > data.Length) throw new InvalidDataException("The model's data is cut short.");
            float raw = type switch
            {
                5126 => BitConverter.ToSingle(data, at),
                5123 => BitConverter.ToUInt16(data, at),
                5122 => BitConverter.ToInt16(data, at),
                5121 => data[at],
                _ => (sbyte)data[at],
            };
            // Quantised points (KHR_mesh_quantization) are whole numbers unless marked normalised.
            if (normalised) raw = type switch { 5123 => raw / 65535f, 5122 => Math.Max(raw / 32767f, -1), 5121 => raw / 255f, 5120 => Math.Max(raw / 127f, -1), _ => raw };
            values[i * components + c] = raw;
        }
        return values;
    }

    private static int[] ReadIndices(JsonElement accessor, List<JsonElement> views, List<byte[]> buffers)
    {
        int count = accessor.GetProperty("count").GetInt32();
        int type = accessor.GetProperty("componentType").GetInt32();
        int size = type switch { 5125 => 4, 5123 => 2, 5121 => 1, _ => throw new InvalidDataException("The model's triangles are stored in a way 3DFastCraft cannot read.") };
        var (data, offset, stride) = View(accessor, views, buffers, size);

        var indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            int at = offset + i * stride;
            if (at + size > data.Length) throw new InvalidDataException("The model's data is cut short.");
            indices[i] = type switch
            {
                5125 => (int)Math.Min(BitConverter.ToUInt32(data, at), int.MaxValue),
                5123 => BitConverter.ToUInt16(data, at),
                _ => data[at],
            };
        }
        return indices;
    }

    private static void Append(Mesh into, Mesh piece)
    {
        int offset = into.Positions.Count;
        into.Positions.AddRange(piece.Positions);
        into.Indices.AddRange(piece.Indices.Select(i => i + offset));
    }
}
