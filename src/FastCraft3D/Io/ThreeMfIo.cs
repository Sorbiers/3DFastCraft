using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Xml;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <summary>
/// 3MF, the 3D Manufacturing Format: 3D Builder's own format, and the one every current slicer
/// prefers because it carries units, separate parts and colours, all of which STL throws away.
///
/// A 3MF is a zip. The model is XML inside it - by default at 3D/3dmodel.model - holding objects
/// made of vertices and triangles, a build list saying which objects are on the plate and where,
/// and optionally colours. Slicers that save assemblies (Bambu Studio, PrusaSlicer) put the
/// meshes in further .model files and point at them from components, so those are followed too.
/// </summary>
public static class ThreeMf
{
    private const string CoreNamespace = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
    private const string ProductionNamespace = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
    private const string DefaultModelPath = "3D/3dmodel.model";
    private const string XmlLang = "http://www.w3.org/XML/1998/namespace";

    /// <summary>What every file this app has written says its language is, and what tells them from others'.</summary>
    private const string OurLanguage = "en-GB";

    /// <summary>Where the package keeps its picture, by convention.</summary>
    private const string ThumbnailPath = "Metadata/thumbnail.png";

    /// <summary>
    /// The package's picture, read without reading the model: the Recent list shows one for
    /// each project, and opening every project to draw it would take as long as opening them.
    /// Null for a file without one or that will not open.
    /// </summary>
    public static byte[]? ReadThumbnail(string path)
    {
        try
        {
            // Shared even for deleting: a picture is read in the background, and a file somebody removes from their
            // collection meanwhile could not be.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.GetEntry(ThumbnailPath) is not { } entry) return null;

            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Where a slicer of the PrusaSlicer family keeps what the core format has no place for.
    ///
    /// Which filament prints a part is one of those. The core format carries a colour per object
    /// and nothing else, and a colour is not a filament - a slicer cannot tell whether two parts
    /// the same shade of grey are meant to come off the same spool. PrusaSlicer, and the slicers
    /// grown from it, write this sidecar instead, and read it back when they open a file.
    ///
    /// Written only when there is something to say, so an ordinary single-material export is
    /// exactly the file it was before. A slicer that does not know the part ignores it - it is
    /// just another entry in the zip.
    /// </summary>
    private const string SlicerConfigPath = "Metadata/Slic3r_PE_model.config";

    /// <summary>
    /// The same for Bambu Studio and OrcaSlicer, which do not read PrusaSlicer's. Written with blocks
    /// alone: without it the parts of one all go by the block's name.
    /// </summary>
    private const string BambuConfigPath = "Metadata/model_settings.config";

    // --- reading ---------------------------------------------------------------------------------

    /// <summary>One part per item on the build plate, in millimetres, named, coloured and given its filament if the file says; the first filament otherwise.</summary>
    public static List<(string Name, Mesh Mesh, Vector3? Colour, int Filament)> Read(string path) => Read(path, out _);

    /// <param name="ours">Whether this app wrote it, and so placed its parts from the middle of the plate.</param>
    public static List<(string Name, Mesh Mesh, Vector3? Colour, int Filament)> Read(string path, out bool ours)
    {
        using var zip = ZipFile.OpenRead(path);

        string root = RootModelPath(zip);
        var models = new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);

        ModelPart Load(string part)
        {
            string key = part.TrimStart('/');
            if (models.TryGetValue(key, out var loaded)) return loaded;

            var entry = zip.GetEntry(key)
                ?? throw new InvalidDataException($"The 3MF points at {key}, which is not in the file.");

            using var stream = entry.Open();
            loaded = ModelPart.Parse(stream);
            models[key] = loaded;
            return loaded;
        }

        var main = Load(root);
        ours = main.IsOurs;
        var parts = new List<(string, Mesh, Vector3?, int)>();
        var filaments = Filaments(zip);

        // What is on the plate is the build list. A file with no build list is unusual, but every
        // object with a mesh is then the most useful reading of it.
        var items = main.Build.Count > 0
            ? main.Build
            : main.Objects.Values.Where(o => o.Mesh is not null)
                .Select(o => new BuildItem(o.Id, Matrix4x4.Identity, null)).ToList();

        int unnamed = 0;
        foreach (var item in items)
        {
            var model = item.Path is null ? main : Load(item.Path);
            if (!model.Objects.TryGetValue(item.ObjectId, out var obj)) continue;

            var mesh = new Mesh();
            Vector3? colour = null;
            Flatten(model, obj, item.Transform, mesh, ref colour, Load, depth: 0);

            if (mesh.TriangleCount == 0) continue;

            // Everything is converted to millimetres here and nowhere else.
            float toMillimetres = main.MillimetresPerUnit;
            if (toMillimetres != 1f)
                mesh = MeshTransform.Transformed(mesh, Matrix4x4.CreateScale(toMillimetres));

            string name = string.IsNullOrWhiteSpace(obj.Name) ? $"Object {++unnamed}" : obj.Name!;
            parts.Add((name, mesh, colour, Filament(obj)));
        }

        return parts;

        // The object's own word first, then the slicers', then the first of the parts it is made of.
        int Filament(ModelObject of)
        {
            if (of.Filament > 0) return of.Filament;
            if (filaments.TryGetValue(of.Id, out int told)) return told;
            foreach (var component in of.Components)
                if (component.Path is null && main.Objects.TryGetValue(component.ObjectId, out var child) && child.Components.Count == 0
                    && (child.Filament > 0 ? child.Filament : filaments.GetValueOrDefault(child.Id)) is > 0 and var first) return first;
            return 1;
        }
    }

    /// <summary>
    /// Which filament each object is printed in, as the slicers write it: PrusaSlicer in one file, Bambu
    /// Studio and OrcaSlicer in another, both by the object's number in the model and both as an
    /// "extruder". Nought there is "whatever the printer has", which is the first here.
    /// </summary>
    private static Dictionary<string, int> Filaments(ZipArchive zip)
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string file in new[] { SlicerConfigPath, BambuConfigPath })
        {
            if (zip.GetEntry(file) is not { } entry) continue;
            try
            {
                using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit });
                string? id = null;
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    // A volume is a stretch of the object it is in, with no number of its own in the model.
                    if (reader.LocalName is "object" or "part") id = reader.GetAttribute("id");
                    else if (reader.LocalName == "volume") id = null;
                    else if (reader.LocalName == "metadata" && id is not null && reader.GetAttribute("key") == "extruder"
                             && int.TryParse(reader.GetAttribute("value"), out int filament) && filament > 0)
                        found.TryAdd(id, filament);
                }
            }
            // The model is what the file is for: a slicer's notes that cannot be read cost it nothing.
            catch (XmlException) { }
        }
        return found;
    }

    /// <summary>
    /// An object's triangles in plate coordinates, following components into whatever they point at.
    ///
    /// Components nest, and a malformed file could make them point back at themselves, so the
    /// depth is capped rather than trusted.
    /// </summary>
    private static void Flatten(
        ModelPart model, ModelObject obj, Matrix4x4 transform, Mesh into, ref Vector3? colour,
        Func<string, ModelPart> load, int depth)
    {
        if (depth > 16) return;

        colour ??= model.ColourOf(obj);

        if (obj.Mesh is { } mesh)
        {
            int start = into.Positions.Count;
            foreach (var p in mesh.Positions) into.Positions.Add(Vector3.Transform(p, transform));
            foreach (int i in mesh.Indices) into.Indices.Add(start + i);
        }

        foreach (var component in obj.Components)
        {
            var target = component.Path is null ? model : load(component.Path);
            if (!target.Objects.TryGetValue(component.ObjectId, out var child)) continue;

            // Row vectors, as in System.Numerics: the component's own transform applies first.
            Flatten(target, child, component.Transform * transform, into, ref colour, load, depth + 1);
        }
    }

    private static string RootModelPath(ZipArchive zip)
    {
        var rels = zip.GetEntry("_rels/.rels");
        if (rels is null) return DefaultModelPath;

        using var stream = rels.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreComments = true });

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship") continue;

            string? type = reader.GetAttribute("Type");
            string? target = reader.GetAttribute("Target");
            if (target is not null && type is not null && type.EndsWith("/3dmodel", StringComparison.Ordinal))
                return target.TrimStart('/');
        }

        return DefaultModelPath;
    }

    private sealed record BuildItem(string ObjectId, Matrix4x4 Transform, string? Path);

    private sealed class ModelObject(string id)
    {
        public string Id { get; } = id;
        public string? Name { get; set; }
        public string? MaterialId { get; set; }
        public int MaterialIndex { get; set; }
        /// <summary>Nought where the object does not say.</summary>
        public int Filament { get; set; }
        public Mesh? Mesh { get; set; }
        public List<BuildItem> Components { get; } = [];
    }

    /// <summary>One .model part of the package, read as a stream rather than loaded as a document.</summary>
    private sealed class ModelPart
    {
        public float MillimetresPerUnit { get; private set; } = 1f;
        public bool IsOurs { get; private set; }
        public Dictionary<string, ModelObject> Objects { get; } = new(StringComparer.Ordinal);
        public List<BuildItem> Build { get; } = [];
        private readonly Dictionary<string, List<Vector3>> materials = new(StringComparer.Ordinal);

        public Vector3? ColourOf(ModelObject obj) =>
            obj.MaterialId is { } id && materials.TryGetValue(id, out var colours)
                && obj.MaterialIndex >= 0 && obj.MaterialIndex < colours.Count
                ? colours[obj.MaterialIndex]
                : null;

        /// <summary>
        /// Streamed, because a scan saved as 3MF is tens of megabytes of XML, and loading that as a
        /// document holds several times its size in memory for no gain.
        /// </summary>
        public static ModelPart Parse(Stream stream)
        {
            var part = new ModelPart();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                IgnoreComments = true,
                IgnoreWhitespace = true,
                DtdProcessing = DtdProcessing.Prohibit
            });

            ModelObject? current = null;
            string? currentMaterials = null;
            bool inBuild = false;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    switch (reader.LocalName)
                    {
                        case "object": current = null; break;
                        case "basematerials": currentMaterials = null; break;
                        case "build": inBuild = false; break;
                    }
                    continue;
                }

                if (reader.NodeType != XmlNodeType.Element) continue;

                switch (reader.LocalName)
                {
                    case "model":
                        part.MillimetresPerUnit = UnitScale(reader.GetAttribute("unit"));
                        part.IsOurs = reader.GetAttribute("lang", XmlLang) == OurLanguage;
                        break;

                    case "basematerials":
                        currentMaterials = reader.GetAttribute("id");
                        if (currentMaterials is not null) part.materials[currentMaterials] = [];
                        break;

                    case "base" when currentMaterials is not null:
                        part.materials[currentMaterials].Add(ParseColour(reader.GetAttribute("displaycolor")));
                        break;

                    case "object":
                        current = new ModelObject(reader.GetAttribute("id") ?? "")
                        {
                            Name = reader.GetAttribute("name"),
                            MaterialId = reader.GetAttribute("pid"),
                            MaterialIndex = int.TryParse(reader.GetAttribute("pindex"), out int pi) ? pi : 0
                        };
                        part.Objects[current.Id] = current;
                        if (reader.IsEmptyElement) current = null;
                        break;

                    case "metadata" when current is not null && !reader.IsEmptyElement && reader.GetAttribute("name") == "extruder":
                        if (reader.Read() && reader.NodeType == XmlNodeType.Text && int.TryParse(reader.Value, out int filament)) current.Filament = filament;
                        break;

                    case "mesh" when current is not null:
                        current.Mesh = ReadMesh(reader, current);
                        break;

                    case "component" when current is not null:
                        current.Components.Add(new BuildItem(
                            reader.GetAttribute("objectid") ?? "",
                            ParseTransform(reader.GetAttribute("transform")),
                            reader.GetAttribute("path", ProductionNamespace)));
                        break;

                    case "build":
                        inBuild = !reader.IsEmptyElement;
                        break;

                    case "item" when inBuild:
                        part.Build.Add(new BuildItem(
                            reader.GetAttribute("objectid") ?? "",
                            ParseTransform(reader.GetAttribute("transform")),
                            reader.GetAttribute("path", ProductionNamespace)));
                        break;
                }
            }

            return part;
        }

        /// <summary>The vertices and triangles of one mesh, leaving the reader just past it.</summary>
        private static Mesh ReadMesh(XmlReader reader, ModelObject owner)
        {
            var mesh = new Mesh();
            if (reader.IsEmptyElement) return mesh;

            int depth = reader.Depth;
            bool colourTaken = owner.MaterialId is not null;

            while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
            {
                if (reader.NodeType != XmlNodeType.Element) continue;

                if (reader.LocalName == "vertex")
                {
                    mesh.Positions.Add(new Vector3(
                        Number(reader.GetAttribute("x")),
                        Number(reader.GetAttribute("y")),
                        Number(reader.GetAttribute("z"))));
                }
                else if (reader.LocalName == "triangle")
                {
                    if (!int.TryParse(reader.GetAttribute("v1"), out int a)
                        || !int.TryParse(reader.GetAttribute("v2"), out int b)
                        || !int.TryParse(reader.GetAttribute("v3"), out int c))
                        continue;

                    int count = mesh.Positions.Count;
                    if (a < 0 || b < 0 || c < 0 || a >= count || b >= count || c >= count) continue;

                    mesh.Indices.Add(a);
                    mesh.Indices.Add(b);
                    mesh.Indices.Add(c);

                    // A colour given on the triangles rather than the object: the first one is
                    // taken for the whole part, since a part here has one colour.
                    if (!colourTaken && reader.GetAttribute("pid") is { } pid)
                    {
                        owner.MaterialId = pid;
                        owner.MaterialIndex = int.TryParse(reader.GetAttribute("p1"), out int p1) ? p1 : 0;
                        colourTaken = true;
                    }
                }
            }

            return mesh;
        }

        private static float UnitScale(string? unit) => unit?.ToLowerInvariant() switch
        {
            "micron" => 0.001f,
            "centimeter" => 10f,
            "inch" => 25.4f,
            "foot" => 304.8f,
            "meter" => 1000f,
            _ => 1f // millimeter, and the spec's default when the attribute is missing
        };
    }

    private static float Number(string? text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v : 0f;

    /// <summary>"m00 m01 m02 m10 m11 m12 m20 m21 m22 m30 m31 m32" - row vectors, last column implied.</summary>
    private static Matrix4x4 ParseTransform(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Matrix4x4.Identity;

        var v = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
        if (v.Length != 12) return Matrix4x4.Identity;

        return new Matrix4x4(
            v[0], v[1], v[2], 0f,
            v[3], v[4], v[5], 0f,
            v[6], v[7], v[8], 0f,
            v[9], v[10], v[11], 1f);
    }

    /// <summary>"#RRGGBB" or "#RRGGBBAA", into 0..1 components. Grey if it cannot be read.</summary>
    private static Vector3 ParseColour(string? text)
    {
        if (text is { Length: >= 7 } && text[0] == '#'
            && int.TryParse(text.AsSpan(1, 2), NumberStyles.HexNumber, null, out int r)
            && int.TryParse(text.AsSpan(3, 2), NumberStyles.HexNumber, null, out int g)
            && int.TryParse(text.AsSpan(5, 2), NumberStyles.HexNumber, null, out int b))
            return new Vector3(r / 255f, g / 255f, b / 255f);

        return new Vector3(0.6f, 0.6f, 0.6f);
    }

    // --- writing ---------------------------------------------------------------------------------

    /// <summary>
    /// One object per part, in millimetres, each with its own colour, all on the build plate
    /// where they stand.
    /// </summary>
    /// <param name="extra">Parts of the package beside the model, such as a project's own data:
    /// a slicer passes over what it does not know.</param>
    /// <param name="blocks">
    /// Parts to be written as one object made of several, by number, with a name for it; the rest are
    /// objects by themselves. For Bambu Studio, which puts each object of a file that is not its own
    /// down on the bed by itself - a roof beside its walls - and asks whether it is all in inches when
    /// any one of them is under 8 mm3, as the hands of a clock are.
    /// </param>
    public static void Write(string path, IReadOnlyList<ObjObject> parts, IReadOnlyList<(string Name, byte[] Data)>? extra = null,
                             IReadOnlyList<(string Name, IReadOnlyList<int> Parts)>? blocks = null)
    {
        extra ??= [];
        var joined = (blocks ?? []).Where(b => b.Parts.Count > 1).ToList();
        var inBlock = joined.SelectMany(b => b.Parts).ToHashSet();

        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);

        // The picture Explorer shows on the file. Drawn before the package is laid out, since what
        // it declares depends on whether there is one.
        var thumbnail = MeshThumbnail.Png(parts.Select(part => (part.Mesh, part.Colour)).ToList());

        // Nothing to say about filaments unless something is not on the first one.
        bool filaments = parts.Any(part => part.Filament > 1);

        WriteEntry(zip, "[Content_Types].xml", w =>
        {
            w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
            w.WriteStartElement("Default");
            w.WriteAttributeString("Extension", "rels");
            w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml");
            w.WriteEndElement();
            w.WriteStartElement("Default");
            w.WriteAttributeString("Extension", "model");
            w.WriteAttributeString("ContentType", "application/vnd.ms-package.3dmanufacturing-3dmodel+xml");
            w.WriteEndElement();

            if (thumbnail is not null)
            {
                w.WriteStartElement("Default");
                w.WriteAttributeString("Extension", "png");
                w.WriteAttributeString("ContentType", "image/png");
                w.WriteEndElement();
            }

            if (filaments || joined.Count > 0)
            {
                w.WriteStartElement("Default");
                w.WriteAttributeString("Extension", "config");
                w.WriteAttributeString("ContentType", "text/xml");
                w.WriteEndElement();
            }

            // Every part of a package has to have a type, or a strict reader refuses the lot.
            if (extra.Any(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                w.WriteStartElement("Default");
                w.WriteAttributeString("Extension", "json");
                w.WriteAttributeString("ContentType", "application/json");
                w.WriteEndElement();
            }

            w.WriteEndElement();
        });

        WriteEntry(zip, "_rels/.rels", w =>
        {
            w.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
            w.WriteStartElement("Relationship");
            w.WriteAttributeString("Target", "/" + DefaultModelPath);
            w.WriteAttributeString("Id", "rel0");
            w.WriteAttributeString("Type", "http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel");
            w.WriteEndElement();

            if (thumbnail is not null)
            {
                // The package thumbnail relationship, which is what Explorer and 3D Viewer look for.
                w.WriteStartElement("Relationship");
                w.WriteAttributeString("Target", "/" + ThumbnailPath);
                w.WriteAttributeString("Id", "rel1");
                w.WriteAttributeString("Type", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail");
                w.WriteEndElement();
            }

            w.WriteEndElement();
        });

        if (thumbnail is not null)
        {
            var picture = zip.CreateEntry(ThumbnailPath, CompressionLevel.Optimal);
            using var stream = picture.Open();
            stream.Write(thumbnail, 0, thumbnail.Length);
        }

        foreach (var (name, data) in extra)
        {
            using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            stream.Write(data, 0, data.Length);
        }

        WriteEntry(zip, DefaultModelPath, w =>
        {
            w.WriteStartElement("model", CoreNamespace);
            w.WriteAttributeString("unit", "millimeter");
            w.WriteAttributeString("xml", "lang", null, OurLanguage);

            w.WriteStartElement("resources", CoreNamespace);

            // One colour per part, all in one table: id 1, indexed in part order.
            w.WriteStartElement("basematerials", CoreNamespace);
            w.WriteAttributeString("id", "1");
            foreach (var part in parts)
            {
                w.WriteStartElement("base", CoreNamespace);
                w.WriteAttributeString("name", part.Name);
                w.WriteAttributeString("displaycolor", Hex(part.Colour));
                w.WriteEndElement();
            }
            w.WriteEndElement();

            for (int i = 0; i < parts.Count; i++)
            {
                var mesh = parts[i].Mesh;

                w.WriteStartElement("object", CoreNamespace);
                w.WriteAttributeString("id", (i + 2).ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("type", "model");
                w.WriteAttributeString("name", parts[i].Name);
                w.WriteAttributeString("pid", "1");
                w.WriteAttributeString("pindex", i.ToString(CultureInfo.InvariantCulture));

                // Some slicers read this off the object and some read the sidecar; it costs one
                // element to say it both ways, and a reader that knows neither skips it.
                if (parts[i].Filament > 1)
                {
                    w.WriteStartElement("metadatagroup", CoreNamespace);
                    w.WriteStartElement("metadata", CoreNamespace);
                    w.WriteAttributeString("name", "extruder");
                    w.WriteString(parts[i].Filament.ToString(CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                    w.WriteEndElement();
                }

                w.WriteStartElement("mesh", CoreNamespace);

                w.WriteStartElement("vertices", CoreNamespace);
                foreach (var p in mesh.Positions)
                {
                    w.WriteStartElement("vertex", CoreNamespace);
                    w.WriteAttributeString("x", Text(p.X));
                    w.WriteAttributeString("y", Text(p.Y));
                    w.WriteAttributeString("z", Text(p.Z));
                    w.WriteEndElement();
                }
                w.WriteEndElement();

                w.WriteStartElement("triangles", CoreNamespace);
                for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
                {
                    w.WriteStartElement("triangle", CoreNamespace);
                    w.WriteAttributeString("v1", mesh.Indices[t].ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("v2", mesh.Indices[t + 1].ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("v3", mesh.Indices[t + 2].ToString(CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                }
                w.WriteEndElement();

                w.WriteEndElement(); // mesh
                w.WriteEndElement(); // object
            }

            // After the parts they are made of, which the format asks for.
            for (int k = 0; k < joined.Count; k++)
            {
                w.WriteStartElement("object", CoreNamespace);
                w.WriteAttributeString("id", BlockId(k));
                w.WriteAttributeString("type", "model");
                w.WriteAttributeString("name", joined[k].Name);
                w.WriteStartElement("components", CoreNamespace);
                foreach (int i in joined[k].Parts)
                {
                    w.WriteStartElement("component", CoreNamespace);
                    w.WriteAttributeString("objectid", PartId(i));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            }

            w.WriteEndElement(); // resources

            w.WriteStartElement("build", CoreNamespace);
            foreach (string id in Enumerable.Range(0, parts.Count).Where(i => !inBlock.Contains(i)).Select(PartId)
                         .Concat(Enumerable.Range(0, joined.Count).Select(BlockId)))
            {
                w.WriteStartElement("item", CoreNamespace);
                w.WriteAttributeString("objectid", id);
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteEndElement(); // model
        });

        if (joined.Count > 0)
            WriteEntry(zip, BambuConfigPath, w =>
            {
                w.WriteStartElement("config");
                for (int k = 0; k < joined.Count; k++) BambuObject(w, BlockId(k), joined[k].Name, joined[k].Parts);
                for (int i = 0; i < parts.Count; i++)
                    if (!inBlock.Contains(i)) BambuObject(w, PartId(i), parts[i].Name, [i]);
                w.WriteEndElement();
            });

        if (!filaments) return;

        WriteEntry(zip, SlicerConfigPath, w =>
        {
            w.WriteStartElement("config");

            for (int i = 0; i < parts.Count; i++)
            {
                w.WriteStartElement("object");
                w.WriteAttributeString("id", (i + 2).ToString(CultureInfo.InvariantCulture));

                Setting(w, "object", "name", parts[i].Name);
                Setting(w, "object", "extruder", parts[i].Filament.ToString(CultureInfo.InvariantCulture));

                // One part per object, which is what a scene object is. The slicer wants the
                // filament on the part as well: an object's own setting is the default for the
                // parts under it, and the part is what actually gets printed.
                w.WriteStartElement("volume");
                w.WriteAttributeString("firstid", "0");
                w.WriteAttributeString("lastid",
                    (parts[i].Mesh.TriangleCount - 1).ToString(CultureInfo.InvariantCulture));

                Setting(w, "volume", "name", parts[i].Name);
                Setting(w, "volume", "volume_type", "ModelPart");
                Setting(w, "volume", "extruder", parts[i].Filament.ToString(CultureInfo.InvariantCulture));

                w.WriteEndElement(); // volume
                w.WriteEndElement(); // object
            }

            w.WriteEndElement(); // config
        });

        static string PartId(int i) => (i + 2).ToString(CultureInfo.InvariantCulture);
        string BlockId(int k) => (parts.Count + 2 + k).ToString(CultureInfo.InvariantCulture);

        void BambuObject(XmlWriter w, string id, string name, IReadOnlyList<int> of)
        {
            w.WriteStartElement("object");
            w.WriteAttributeString("id", id);
            Pair(w, "name", name);
            Pair(w, "extruder", of.Min(i => Math.Max(1, parts[i].Filament)).ToString(CultureInfo.InvariantCulture));
            foreach (int i in of)
            {
                w.WriteStartElement("part");
                w.WriteAttributeString("id", PartId(i));
                w.WriteAttributeString("subtype", "normal_part");
                Pair(w, "name", parts[i].Name);
                Pair(w, "extruder", Math.Max(1, parts[i].Filament).ToString(CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }

        static void Pair(XmlWriter w, string key, string value)
        {
            w.WriteStartElement("metadata");
            w.WriteAttributeString("key", key);
            w.WriteAttributeString("value", value);
            w.WriteEndElement();
        }
    }

    private static void Setting(XmlWriter w, string type, string key, string value)
    {
        w.WriteStartElement("metadata");
        w.WriteAttributeString("type", type);
        w.WriteAttributeString("key", key);
        w.WriteAttributeString("value", value);
        w.WriteEndElement();
    }

    private static void WriteEntry(ZipArchive zip, string name, Action<XmlWriter> body)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new System.Text.UTF8Encoding(false),
            Indent = false
        });

        writer.WriteStartDocument();
        body(writer);
        writer.WriteEndDocument();
    }

    private static string Text(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Hex(Vector3 colour)
    {
        static int Byte(float c) => (int)MathF.Round(Math.Clamp(c, 0f, 1f) * 255f);
        return $"#{Byte(colour.X):X2}{Byte(colour.Y):X2}{Byte(colour.Z):X2}";
    }
}
