using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.Io;

/// <param name="Label">What the user called this version.</param>
/// <param name="SavedUtc">When it was kept.</param>
/// <param name="ObjectCount">How many objects it holds, for the picker.</param>
/// <param name="Thumbnail">A small PNG of the scene as it was saved, or null for a version kept before they were.</param>
public readonly record struct SceneVersion(string Label, DateTime SavedUtc, int ObjectCount, byte[]? Thumbnail = null);

/// <summary>How the project is looked at and measured: none of it touches the geometry.</summary>
/// <param name="PlateWidth">The printable area across X, in millimetres.</param>
/// <param name="PlateDepth">Across Y.</param>
/// <param name="PlateHeight">How tall a part the printer takes.</param>
/// <param name="Unit">What the boxes read in - "mm", "in" and so on.</param>
/// <param name="ModelScale">87 for a model drawn at 1:87.</param>
/// <param name="Notes">What the Project page's notes say, or null for none.</param>
/// <param name="Filaments">The colour and name of each filament, from the first, or null while none is set.</param>
public readonly record struct ProjectSettings(float PlateWidth, float PlateDepth, float PlateHeight, string Unit, float ModelScale,
    string? Notes = null, IReadOnlyList<FilamentSlot>? Filaments = null);

/// <summary>
/// The project format: a 3MF with the project inside it, beside the model.
///
/// The 3MF's own model is the plate as it shows, with a thumbnail, so a slicer opens a project as
/// it stands and Explorer draws it. What only this app reads - the objects as they are edited,
/// their recipes and anchors, the settings and the kept versions - goes in a part of its own,
/// PartPath, which a slicer passes over. It was a file type of its own at first, .3dfc, for no
/// better reason than that dumping the scene was quickest, and nothing else could open it or show
/// it. A slicer that saves the project over itself drops that part: the file then opens as a model.
///
/// The project part is the old .3dfc JSON. A .3dfc is no longer a project - it opens by being
/// imported onto the plate - but the form is still written for the crash file, which wants no
/// thumbnail drawn every half minute, and read from it. Which one a file is, is read from its
/// first bytes, not its name.
///
/// Unlike an STL export, this keeps objects separate and their transforms live, so a scene can
/// be reopened and kept editing. Meshes are stored as flat float arrays - readable enough to
/// debug, and GZip removes the cost of the verbosity (mesh coordinates compress well).
///
/// A file holds the current scene plus any number of named versions kept alongside it, so a
/// model's history travels with the model instead of spreading across files named "v2 final".
/// Versions are deliberately named snapshots rather than a serialised undo stack: undo steps are
/// fine-grained - every drag is one - so persisting them would store hundreds of near-identical
/// scenes, and none of them would tell you which was the one worth going back to.
/// </summary>
public static class SceneSerializer
{
    public const string Extension = ".3mf";

    /// <summary>The project on its own, GZip JSON: the crash file, and projects from before 4.3, which are imported.</summary>
    public const string LegacyExtension = ".3dfc";

    /// <summary>Where a 3MF keeps the project - and a .3dfp its copy of it, so either reads as a project.</summary>
    internal const string PartPath = "3DFastCraft/project.json";

    /// <summary>Version 1 held only a scene; version 2 added the kept versions beside it.</summary>
    private const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    /// <summary>Writes the scene as the current state, leaving any kept versions untouched.</summary>
    /// <param name="versionsFrom">The project this was opened from, when it is saved under another
    /// name, so its versions go with it.</param>
    /// <param name="projectFile">The id of the .3dfp kept beside it, or null for none.</param>
    public static void Save(string path, Scene scene, ProjectSettings? settings = null, string? versionsFrom = null, string? projectFile = null)
    {
        var dto = ReadIfPresent(versionsFrom ?? path) ?? new SceneDto();
        dto.Version = CurrentVersion;
        dto.ProjectFile = projectFile;
        (dto.Objects, dto.Assemblies) = Contents(scene);
        Keep(dto, settings);
        Write(path, dto, scene);
    }

    /// <summary>
    /// The objects and the assemblies they are in. Each object names its assembly by where it
    /// stands in the list beside them, since that is where membership is kept in the scene too.
    /// </summary>
    private static (List<ObjectDto> Objects, List<AssemblyDto>? Assemblies) Contents(Scene scene)
    {
        var assemblies = scene.Assemblies;
        var objects = scene.Objects.Select(o => ToDto(o, assemblies)).ToList();
        return (objects, ToDtos(assemblies));
    }

    /// <summary>
    /// Whether this opens as a project rather than a model: a 3MF from a slicer, or one of this
    /// app's projects a slicer has saved over, is not, and nor is a .3dfc from before 4.3.
    /// </summary>
    public static bool IsProject(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var file = File.OpenRead(path);
            switch (Kind(file))
            {
                case Packed.Zip:
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                        return zip.GetEntry(PartPath) is not null;
                default:
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the scene on its own, without reading back whatever is at the path already.
    ///
    /// For the crash file, which is rewritten over and over as the work goes on and has no kept
    /// versions to preserve. The ordinary save reads the file first precisely so that it cannot
    /// lose them; reading half a megabyte back every half minute to preserve nothing is work for
    /// nothing.
    /// </summary>
    public static void SaveSnapshot(string path, Scene scene, ProjectSettings? settings = null)
    {
        var dto = new SceneDto { Version = CurrentVersion };
        (dto.Objects, dto.Assemblies) = Contents(scene);
        Keep(dto, settings);
        Write(path, dto, scene);
    }

    /// <summary>
    /// How big the picture kept with a version is, a side. Twice what the list shows it at, so it
    /// is sharp on a high-resolution screen, and small enough that a project with dozens of
    /// versions does not grow by more than a few hundred kilobytes.
    /// </summary>
    private const int VersionPicturePx = 144;

    /// <summary>Keeps a labelled snapshot in the file, and saves the scene as current.</summary>
    public static void SaveVersion(string path, Scene scene, string label, ProjectSettings? settings = null)
    {
        var dto = ReadIfPresent(path) ?? new SceneDto();
        dto.Version = CurrentVersion;
        (dto.Objects, dto.Assemblies) = Contents(scene);
        Keep(dto, settings);

        (dto.Versions ??= []).Add(new VersionDto
        {
            Label = string.IsNullOrWhiteSpace(label) ? "Version" : label.Trim(),
            SavedUtc = DateTime.UtcNow,
            Objects = dto.Objects, // the snapshot is the state being saved
            Assemblies = dto.Assemblies,

            // What is on the plate, drawn small, so a version can be told from the next by looking
            // at it rather than by the time it was kept. The same picture the project's 3MF carries.
            Thumbnail = MeshThumbnail.Png(
                ExportComposer.ComposeForObj(scene.Shown).Select(part => (part.Mesh, part.Colour)).ToList(),
                VersionPicturePx)
        });

        Write(path, dto, scene);
    }

    public static List<SceneObject> Load(string path) => Load(path, out _);

    /// <summary>
    /// The scene, and the bed, unit and scale it was saved with - null for a file from before
    /// they were kept, which then opens with whatever is set now.
    /// </summary>
    public static List<SceneObject> Load(string path, out ProjectSettings? settings)
    {
        var dto = Read(path);
        settings = Settings(dto);
        return Objects(dto.Objects, dto.Assemblies);
    }

    private static ProjectSettings? Settings(SceneDto dto)
    {
        // A file from before the printable area had a depth and a height kept one square bed size.
        float? width = dto.PlateWidth ?? dto.PlateSize;
        float? depth = dto.PlateDepth ?? dto.PlateSize;
        return width is { } w && depth is { } d && dto.Unit is { } unit && dto.ModelScale is { } scale
            ? new ProjectSettings(w, d, dto.PlateHeight ?? Scene.PrintHeight, unit, scale, dto.Notes,
                dto.Filaments?.Select(f => new FilamentSlot(f.Colour is { Length: 3 } c ? ToVector(c) : Vector3.One, f.Name ?? "")).ToList())
            : null;
    }

    /// <summary>The objects back, each in the assembly it names.</summary>
    private static List<SceneObject> Objects(List<ObjectDto>? objects, List<AssemblyDto>? assemblies, Func<string, Mesh>? meshes = null)
    {
        var made = assemblies?.Select(FromDto).ToList() ?? [];
        for (int i = 0; i < made.Count; i++)
            // One within itself, by way of others or not, is a broken file and would be gone round for ever.
            if (assemblies![i].Within is { } around && around >= 0 && around < made.Count && !made[around].IsWithin(made[i]))
                made[i].Parent = made[around];
        return objects?.Select(o => FromDto(o, made, meshes)).ToList() ?? [];
    }

    /// <summary>
    /// The scene as one step of a session: all of it but the meshes, which are named by
    /// <paramref name="key"/> and kept once each beside the steps - see <see cref="ProjectSession"/>.
    /// A move then costs the few hundred bytes of the numbers that changed rather than another
    /// copy of the model.
    /// </summary>
    internal static byte[] WriteStep(Scene scene, ProjectSettings? settings, Func<Mesh, string> key)
    {
        var assemblies = scene.Assemblies;
        var dto = new SceneDto
        {
            Version = CurrentVersion,
            Objects = scene.Objects.Select(o => ToDto(o, assemblies, key)).ToList(),
            Assemblies = ToDtos(assemblies)
        };
        Keep(dto, settings);
        return JsonSerializer.SerializeToUtf8Bytes(dto, Options);
    }

    /// <summary>A step written by <see cref="WriteStep"/> back as objects, its meshes fetched by key.</summary>
    internal static List<SceneObject> ReadStep(Stream json, Func<string, Mesh> meshes, out ProjectSettings? settings)
    {
        var dto = JsonSerializer.Deserialize<SceneDto>(json, Options) ?? throw new InvalidDataException("The step is empty.");
        if (dto.Version > CurrentVersion)
            throw new InvalidDataException("This step was kept by a newer version of 3DFastCraft.");
        settings = Settings(dto);
        return Objects(dto.Objects, dto.Assemblies, meshes);
    }

    /// <summary>One object in a step, without its mesh, to tell one version of it from the next; null when it is not there.</summary>
    internal static ObjectState? ReadStepState(Stream json, Guid id) => Find(json, id) is { } o
        ? new ObjectState(o.Name ?? "Object", o.Mesh,
            [.. o.Position ?? [], .. o.Rotation ?? [], .. o.Scale ?? []],
            o.Colour ?? [], o.Filament ?? 1, o.Plate ?? 1, o.Hidden == true)
        : null;

    /// <summary>One object as a step kept it, mesh and all, without the rest of the plate; null when it is not there.</summary>
    internal static SceneObject? ReadStepObject(Stream json, Guid id, Func<string, Mesh> meshes) =>
        Find(json, id) is { } o ? FromDto(o, meshes) : null;

    private static ObjectDto? Find(Stream json, Guid id)
    {
        var dto = JsonSerializer.Deserialize<SceneDto>(json, Options);
        string key = id.ToString("N");
        return dto?.Objects?.FirstOrDefault(o => o.Id == key);
    }

    /// <summary>Settings given are written; none given leaves what the file already held.</summary>
    private static void Keep(SceneDto dto, ProjectSettings? settings)
    {
        if (settings is not { } s) return;
        dto.PlateSize = null;
        dto.PlateWidth = s.PlateWidth;
        dto.PlateDepth = s.PlateDepth;
        dto.PlateHeight = s.PlateHeight;
        dto.Unit = s.Unit;
        dto.ModelScale = s.ModelScale;
        dto.Notes = string.IsNullOrWhiteSpace(s.Notes) ? null : s.Notes;
        dto.Filaments = s.Filaments?.Select(f => new FilamentDto
        {
            Colour = ToArray(f.Colour),
            Name = string.IsNullOrEmpty(f.Name) ? null : f.Name
        }).ToList();
    }

    /// <summary>The id of the .3dfp a project is kept with, or null for one kept without, or no project at all.</summary>
    public static string? ReadProjectFileId(string path) => ReadIfPresent(path)?.ProjectFile;

    /// <summary>The picture saved in a project, for the Recent list, or null for a file without one.</summary>
    public static byte[]? ReadThumbnail(string path) => ThreeMf.ReadThumbnail(path);

    /// <summary>The versions kept in a file, oldest first.</summary>
    public static List<SceneVersion> ReadVersions(string path)
    {
        var dto = ReadIfPresent(path);
        if (dto?.Versions is null) return [];

        return dto.Versions
            .Select(v => new SceneVersion(v.Label ?? "Version", v.SavedUtc, v.Objects?.Count ?? 0, v.Thumbnail))
            .ToList();
    }

    /// <summary>Reads one kept version back out, by its position in <see cref="ReadVersions"/>.</summary>
    public static List<SceneObject> LoadVersion(string path, int index)
    {
        var dto = Read(path);
        if (dto.Versions is null || index < 0 || index >= dto.Versions.Count)
            throw new ArgumentOutOfRangeException(nameof(index), "That version is not in this file.");

        return Objects(dto.Versions[index].Objects, dto.Versions[index].Assemblies);
    }

    /// <summary>Forgets a kept version. The current scene is never touched.</summary>
    public static void DeleteVersion(string path, int index)
    {
        var dto = Read(path);
        if (dto.Versions is null || index < 0 || index >= dto.Versions.Count) return;

        dto.Versions.RemoveAt(index);
        Write(path, dto, scene: null);
    }

    /// <summary>
    /// Objects as bytes, in the project file's own form, for the Windows clipboard - so a copy in
    /// one window of the app pastes in another, as it did in 3D Builder.
    /// </summary>
    public static byte[] ToBytes(IEnumerable<SceneObject> objects)
    {
        // With the assemblies they carry - a copy of a whole assembly pastes as one. A part copied
        // without the rest of its assembly carries none.
        var parts = objects.ToList();
        var assemblies = parts.SelectMany(o => o.Assembly?.Outward.Reverse() ?? []).Distinct().ToList();
        var dto = new SceneDto
        {
            Version = CurrentVersion,
            Objects = parts.Select(o => ToDto(o, assemblies)).ToList(),
            Assemblies = ToDtos(assemblies)
        };
        using var memory = new MemoryStream();
        using (var gzip = new GZipStream(memory, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(gzip, dto, Options);
        return memory.ToArray();
    }

    public static List<SceneObject> FromBytes(byte[] data)
    {
        using var memory = new MemoryStream(data);
        using var gzip = new GZipStream(memory, CompressionMode.Decompress);
        var dto = JsonSerializer.Deserialize<SceneDto>(gzip, Options)
                  ?? throw new InvalidDataException("There is nothing readable on the clipboard.");
        if (dto.Version > CurrentVersion)
            throw new InvalidDataException("These were copied from a newer version of 3DFastCraft.");
        return Objects(dto.Objects, dto.Assemblies);
    }

    // --- Plumbing ---------------------------------------------------------------------

    private enum Packed { Other, GZip, Zip }

    // By the first bytes: a 3MF is a zip whatever it is called, and a .3dfc GZip.
    private static Packed Kind(Stream file)
    {
        int first = file.ReadByte(), second = file.ReadByte();
        file.Position = 0;
        return (first, second) switch
        {
            (0x1F, 0x8B) => Packed.GZip,
            ('P', 'K') => Packed.Zip,
            _ => Packed.Other
        };
    }

    private static SceneDto Read(string path)
    {
        using var file = File.OpenRead(path);
        SceneDto? dto;
        switch (Kind(file))
        {
            case Packed.Zip:
            {
                using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                var part = zip.GetEntry(PartPath)
                           ?? throw new InvalidDataException("This 3MF holds a model but no 3DFastCraft project. Import it to put it on the plate.");
                using var stream = part.Open();
                dto = JsonSerializer.Deserialize<SceneDto>(stream, Options);
                break;
            }
            case Packed.GZip:
            {
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                dto = JsonSerializer.Deserialize<SceneDto>(gzip, Options);
                break;
            }
            default:
                throw new InvalidDataException("This is not a 3DFastCraft project.");
        }

        if (dto is null) throw new InvalidDataException("The project file is empty or unreadable.");

        if (dto.Version > CurrentVersion)
            throw new InvalidDataException(
                $"This project was saved by a newer version of 3DFastCraft (format {dto.Version}).");

        return dto;
    }

    /// <summary>Reads a file if it exists and is readable; used to preserve versions on save.</summary>
    private static SceneDto? ReadIfPresent(string path)
    {
        if (!File.Exists(path)) return null;
        try { return Read(path); }
        catch { return null; } // a corrupt or foreign file is replaced rather than blocking the save
    }

    /// <param name="scene">What the 3MF's own model shows. Null keeps the model already in the
    /// file, for a change to the versions alone.</param>
    private static void Write(string path, SceneDto dto, Scene? scene)
    {
        // Written to a temporary file first: a save interrupted halfway would otherwise destroy
        // both the current scene and every version kept with it.
        string temporary = path + ".tmp";

        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            using var file = File.Create(temporary);
            using var gzip = new GZipStream(file, CompressionLevel.Optimal);
            JsonSerializer.Serialize(gzip, dto, Options);
        }
        else
        {
            byte[] project = JsonSerializer.SerializeToUtf8Bytes(dto, Options);
            if (scene is not null) ThreeMf.Write(temporary, ExportComposer.ComposeForObj(scene.Shown), [(PartPath, project)]);
            else Repack(path, temporary, project);
        }

        File.Move(temporary, path, overwrite: true);
    }

    // The package as it was, with the project part put back in its new form.
    private static void Repack(string path, string temporary, byte[] project)
    {
        using var source = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read);
        using var target = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create);

        foreach (var entry in source.Entries)
        {
            if (entry.FullName == PartPath) continue;
            using var from = entry.Open();
            using var to = target.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
            from.CopyTo(to);
        }

        using var part = target.CreateEntry(PartPath, CompressionLevel.Optimal).Open();
        part.Write(project);
    }

    private static ObjectDto ToDto(SceneObject o, IReadOnlyList<Assembly>? assemblies, Func<Mesh, string>? meshKey = null)
    {
        var dto = ToDto(o, meshKey);
        int index = o.Assembly is { } a && assemblies is not null ? IndexOf(assemblies, a) : -1;
        if (index < 0) return dto;

        dto.Assembly = index;
        dto.Home = ToArray(o.HomePosition);
        dto.HomeRotation = ToArray(o.HomeRotation);
        return dto;
    }

    private static int IndexOf(IReadOnlyList<Assembly> assemblies, Assembly assembly)
    {
        for (int i = 0; i < assemblies.Count; i++)
            if (ReferenceEquals(assemblies[i], assembly)) return i;
        return -1;
    }

    private static List<AssemblyDto>? ToDtos(IReadOnlyList<Assembly> assemblies) =>
        assemblies.Count > 0 ? assemblies.Select(a => ToDto(a, assemblies)).ToList() : null;

    private static AssemblyDto ToDto(Assembly a, IReadOnlyList<Assembly> among) => new()
    {
        Name = a.Name,
        Within = a.Parent is { } around && IndexOf(among, around) is var at && at >= 0 ? at : null,
        Colour = a.Colour is { } c ? ToArray(c) : null,
        Collapsed = a.IsExpanded ? null : true
    };

    private static Assembly FromDto(AssemblyDto a) => new(a.Name ?? "Assembly")
    {
        Colour = a.Colour is { Length: 3 } ? ToVector(a.Colour) : null,
        IsExpanded = a.Collapsed != true
    };

    private static SceneObject FromDto(ObjectDto o, IReadOnlyList<Assembly> assemblies, Func<string, Mesh>? meshes = null)
    {
        var made = FromDto(o, meshes);
        if (o.Assembly is { } index && index >= 0 && index < assemblies.Count)
        {
            made.Assembly = assemblies[index];
            made.HomePosition = o.Home is { Length: 3 } ? ToVector(o.Home) : made.Position;
            made.HomeRotation = o.HomeRotation is { Length: 3 } ? ToVector(o.HomeRotation) : made.Rotation;
        }

        return made;
    }

    private static ObjectDto ToDto(SceneObject o, Func<Mesh, string>? meshKey = null) => new()
    {
        Id = o.Id.ToString("N"),
        Name = o.Name,
        Position = ToArray(o.Position),
        Rotation = ToArray(o.Rotation),
        Scale = ToArray(o.Scale),
        Colour = ToArray(o.Colour),
        Filament = o.Filament > 1 ? o.Filament : null,
        Plate = o.Plate > 1 ? o.Plate : null,
        Anchors = o.Anchors.Count > 0 ? o.Anchors.Select(ToDto).ToArray() : null,
        Pivot = o.PivotIsOwn ? true : null,
        Origin = o.Origin?.ToString(),
        Pristine = o.IsPristine,
        PiecesTakeClearance = o.PiecesTakeClearance,
        Hidden = o.IsHidden ? true : null,
        Locked = o.IsLocked ? true : null,
        Recipe = o.Recipe is { } r
            ? new RecipeDto { Generator = r.Generator, Version = r.Version, Settings = r.Settings, Role = r.Role, Set = r.Set, Origin = ToArray(r.Origin) }
            : null,
        Mesh = meshKey?.Invoke(o.Mesh),
        Vertices = meshKey is null ? Flatten(o.Mesh.Positions) : null,
        Triangles = meshKey is null ? o.Mesh.Indices.ToArray() : null
    };

    private static SceneObject FromDto(ObjectDto o, Func<string, Mesh>? meshes = null)
    {
        var mesh = o.Mesh is { } key && meshes is not null ? meshes(key) : new Mesh(Unflatten(o.Vertices), o.Triangles ?? []);
        PrimitiveKind? origin = Enum.TryParse<PrimitiveKind>(o.Origin, out var kind) ? kind : null;

        return new SceneObject(o.Name ?? "Object", mesh)
        {
            Id = Guid.TryParse(o.Id, out var id) ? id : Guid.NewGuid(),
            Position = ToVector(o.Position),
            Rotation = ToVector(o.Rotation),
            Scale = o.Scale is { Length: 3 } ? ToVector(o.Scale) : Vector3.One,
            Colour = o.Colour is { Length: 3 } ? ToVector(o.Colour) : new Vector3(0.3f, 0.55f, 0.85f),
            Filament = o.Filament ?? 1,
            Plate = o.Plate ?? 1,
            Anchors = o.Anchors?.Select(FromDto).ToList() ?? [],
            PivotIsOwn = o.Pivot == true,
            Origin = origin,
            IsPristine = origin is not null && (o.Pristine ?? IsConvex(mesh)),
            PiecesTakeClearance = o.PiecesTakeClearance,
            IsHidden = o.Hidden == true,
            IsLocked = o.Locked == true,
            Recipe = o.Recipe is { Generator: { } generator, Settings: { } settings } r
                ? new Recipe(generator, r.Version, settings, r.Role, r.Set, r.Origin is { Length: 3 } ? ToVector(r.Origin) : Vector3.Zero)
                : null
        };
    }

    /// <summary>
    /// A guess at whether a file written before the pristine flag still holds the primitive.
    ///
    /// Such a file kept the origin on a cylinder with a hole subtracted from it, and nothing else
    /// says whether the hole is there. Every shape that can be rounded is convex, rounded or not,
    /// and a hole or a notch is not - so a convex mesh is taken as untouched. Turning everything
    /// old into "not roundable" would have been safe, and would have taken Round away from every
    /// plain cube in every existing project.
    /// </summary>
    private static bool IsConvex(Mesh mesh)
    {
        var positions = mesh.Positions;
        var indices = mesh.Indices;
        if (indices.Count < 12) return false;

        float tolerance = 1e-4f * mesh.ComputeBounds().Size.Length() + 1e-5f;

        for (int t = 0; t + 2 < indices.Count; t += 3)
        {
            Vector3 a = positions[indices[t]];
            Vector3 normal = Vector3.Cross(positions[indices[t + 1]] - a, positions[indices[t + 2]] - a);
            float length = normal.Length();
            if (length < 1e-9f) continue;
            normal /= length;

            foreach (var p in positions)
                if (Vector3.Dot(p - a, normal) > tolerance) return false;
        }

        return true;
    }

    private static float[] ToArray(Vector3 v) => [v.X, v.Y, v.Z];

    private static Vector3 ToVector(float[]? a) =>
        a is { Length: 3 } ? new Vector3(a[0], a[1], a[2]) : Vector3.Zero;

    private static float[] Flatten(List<Vector3> positions)
    {
        var result = new float[positions.Count * 3];
        for (int i = 0; i < positions.Count; i++)
        {
            result[i * 3] = positions[i].X;
            result[i * 3 + 1] = positions[i].Y;
            result[i * 3 + 2] = positions[i].Z;
        }
        return result;
    }

    private static List<Vector3> Unflatten(float[]? values)
    {
        if (values is null) return [];
        var result = new List<Vector3>(values.Length / 3);
        for (int i = 0; i + 2 < values.Length; i += 3)
            result.Add(new Vector3(values[i], values[i + 1], values[i + 2]));
        return result;
    }

    private sealed class SceneDto
    {
        public int Version { get; set; }
        public List<ObjectDto>? Objects { get; set; }
        public List<VersionDto>? Versions { get; set; }

        /// <summary>Null when there are none, so a file without them reads as it did, and the other way round.</summary>
        public List<AssemblyDto>? Assemblies { get; set; }

        // Added without a format bump: a file without them still reads, and an older copy of
        // the app skips names it does not know.
        public float? PlateSize { get; set; }
        public float? PlateWidth { get; set; }
        public float? PlateDepth { get; set; }
        public float? PlateHeight { get; set; }
        public string? Unit { get; set; }
        public float? ModelScale { get; set; }
        public string? Notes { get; set; }

        /// <summary>The colour and name of each filament, from the first. Null while every one is blank.</summary>
        public List<FilamentDto>? Filaments { get; set; }

        /// <summary>The id of the .3dfp kept beside the file. Dropped, like all of this, by a slicer that saves over it.</summary>
        public string? ProjectFile { get; set; }
    }

    private sealed class VersionDto
    {
        public string? Label { get; set; }
        public DateTime SavedUtc { get; set; }
        public List<ObjectDto>? Objects { get; set; }
        public List<AssemblyDto>? Assemblies { get; set; }

        /// <summary>A PNG, as base64 in the JSON. Added without a format bump: a version without one still reads.</summary>
        public byte[]? Thumbnail { get; set; }
    }

    private sealed class FilamentDto
    {
        public float[]? Colour { get; set; }
        public string? Name { get; set; }
    }

    private sealed class AssemblyDto
    {
        public string? Name { get; set; }

        /// <summary>Null for one that leaves its parts their own colours while selected.</summary>
        public float[]? Colour { get; set; }

        /// <summary>The assembly it stands in, by position; null for one that stands in none. An app from before 5.0 passes over it, and lists them side by side.</summary>
        public int? Within { get; set; }

        /// <summary>Folded up in the list. Written only when it is.</summary>
        public bool? Collapsed { get; set; }
    }

    private sealed class ObjectDto
    {
        /// <summary>The object's id, as 32 hex digits. A file written before it gets new ones.</summary>
        public string? Id { get; set; }

        public string? Name { get; set; }
        public float[]? Position { get; set; }
        public float[]? Rotation { get; set; }
        public float[]? Scale { get; set; }
        public float[]? Colour { get; set; }

        /// <summary>Written only when it is not the first filament, so old files read as they did.</summary>
        public int? Filament { get; set; }

        /// <summary>Written only when it is not the first plate, as the filament is.</summary>
        public int? Plate { get; set; }

        /// <summary>What a tool marked on the part. Null for everything nothing was marked on.</summary>
        public AnchorDto[]? Anchors { get; set; }

        /// <summary>Written only when the origin was chosen, so an ordinary object reads as it did.</summary>
        public bool? Pivot { get; set; }

        public string? Origin { get; set; }

        /// <summary>Null in files written before it existed, which are then judged by shape.</summary>
        public bool? Pristine { get; set; }

        /// <summary>A group every piece of which can be grown by a clearance.</summary>
        public bool PiecesTakeClearance { get; set; }

        /// <summary>Written only when set, so a file with nothing hidden or locked reads as it did.</summary>
        public bool? Hidden { get; set; }

        public bool? Locked { get; set; }

        /// <summary>How a generator made it. Null for everything else, so older files read as they did.</summary>
        public RecipeDto? Recipe { get; set; }

        /// <summary>Which of the file's assemblies it is in, by position. Null for a part on its own.</summary>
        public int? Assembly { get; set; }

        /// <summary>Where Reassemble puts it, with <see cref="HomeRotation"/>. Written only with an assembly.</summary>
        public float[]? Home { get; set; }

        public float[]? HomeRotation { get; set; }

        /// <summary>In a session step, the key of the mesh kept beside it, in place of the two below.</summary>
        public string? Mesh { get; set; }

        public float[]? Vertices { get; set; }
        public int[]? Triangles { get; set; }
    }

    /// <summary>See <see cref="Geometry.Recipe"/>. Field by field, as the anchors are, so a field added later reads back as its default.</summary>
    private sealed class RecipeDto
    {
        public string? Generator { get; set; }
        public int Version { get; set; }
        public string? Settings { get; set; }
        public string? Role { get; set; }
        public string? Set { get; set; }
        public float[]? Origin { get; set; }
    }

    /// <summary>
    /// One marked feature. Written out field by field rather than as the record itself so that a
    /// field added later reads back as its default instead of making the file unreadable.
    /// </summary>
    private sealed class AnchorDto
    {
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public float[]? At { get; set; }
        public float[]? Along { get; set; }
        public float[]? Across { get; set; }
        public float Size { get; set; }
        public float Length { get; set; }
        public string? Shape { get; set; }
        public float Flat { get; set; }
    }

    private static AnchorDto ToDto(Anchor a) => new()
    {
        Kind = a.Kind.ToString(),
        Name = a.Name,
        At = ToArray(a.At),
        Along = ToArray(a.Along),
        Across = ToArray(a.Across),
        Size = a.Size,
        Length = a.Length,
        Shape = a.Shape.ToString(),
        Flat = a.Flat
    };

    private static Anchor FromDto(AnchorDto a) => new(
        Enum.TryParse<AnchorKind>(a.Kind, out var kind) ? kind : AnchorKind.Bore,
        a.Name ?? "Feature",
        ToVector(a.At),
        a.Along is { Length: 3 } ? ToVector(a.Along) : Vector3.UnitZ,
        ToVector(a.Across),
        a.Size,
        a.Length,
        Enum.TryParse<BoreShape>(a.Shape, out var shape) ? shape : BoreShape.Round,
        a.Flat);
}

/// <summary>One object in one step as far as telling its versions apart needs: everything but the mesh, which its key stands for.</summary>
/// <param name="Place">Position, turn and scale, one after another.</param>
internal sealed record ObjectState(string Name, string? Mesh, float[] Place, float[] Colour, int Filament, int Plate, bool Hidden);
