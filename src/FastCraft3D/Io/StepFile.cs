using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text;
using FastCraft3D.Geometry;

namespace FastCraft3D.Io;

/// <param name="Assembly">What the file has it in; empty for a part by itself.</param>
/// <param name="Colour">Null when the file gives none.</param>
public sealed record StepPart(string Name, string Assembly, Vector3? Colour, Mesh Mesh);

/// <summary>
/// STEP files, the exact shapes CAD programs exchange, read as triangles by a program of its own:
/// StepConverter.exe in the Step folder beside the app, made of Open CASCADE from tools/step.
///
/// Not inside the app, for three reasons. It would make the download a good deal larger for what many
/// never open; a file that brings it down would take the plate with it; and its license, the LGPL,
/// wants it to be replaceable. So the app without that folder does everything but this.
/// </summary>
public static class StepFile
{
    public static bool IsStep(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".step" or ".stp";

    internal static string Converter => Path.Combine(AppContext.BaseDirectory, "Step", "StepConverter.exe");

    public static bool CanRead => File.Exists(Converter);

    /// <summary>How far a flat may stand off the curve it is for, in millimetres, and the most two flats next to each other may turn, in degrees.</summary>
    private const string Linear = "0.05", Angle = "12";

    public static async Task<List<StepPart>> Read(string path, CancellationToken token)
    {
        if (!CanRead)
            throw new InvalidDataException("STEP files are read by a program of its own, in the Step folder beside 3DFastCraft.exe, and it is not there. "
                                           + "Download the whole app again, or have your slicer save the file as an STL.");

        string made = Path.Combine(Path.GetTempPath(), $"3dfastcraft-{Guid.NewGuid():N}.parts");
        try
        {
            var start = new ProcessStartInfo(Converter)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                WorkingDirectory = Path.GetDirectoryName(Converter)
            };
            foreach (string given in new[] { Path.GetFullPath(path), made, Linear, Angle }) start.ArgumentList.Add(given);

            using var converter = Process.Start(start) ?? throw new InvalidDataException("The STEP converter did not start.");
            // Both are read while it runs: a program whose output nobody takes stops when it has said enough.
            var said = converter.StandardError.ReadToEndAsync(CancellationToken.None);
            var progress = converter.StandardOutput.ReadToEndAsync(CancellationToken.None);
            try { await converter.WaitForExitAsync(token); }
            catch (OperationCanceledException)
            {
                try { converter.Kill(entireProcessTree: true); await converter.WaitForExitAsync(CancellationToken.None); }
                catch (InvalidOperationException) { /* it was done just then */ }
                throw;
            }
            await Task.WhenAll(said, progress);

            string name = Path.GetFileName(path);
            if (converter.ExitCode != 0)
                throw new InvalidDataException(converter.ExitCode switch
                {
                    3 => $"{name} could not be read as a STEP file.",
                    4 => $"{name} has no solid parts in it.",
                    _ => $"The STEP converter stopped on {name}. A slicer may still open it: save it there as an STL."
                });
            return Parse(File.OpenRead(made));
        }
        finally
        {
            try { File.Delete(made); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Windows clears its temporary folder */ }
        }
    }

    /// <summary>
    /// Each face came with points of its own, the same ones along an edge two faces share - as far as the
    /// program that wrote the file was exact. A screw's thread missed itself by hundredths. So wider and
    /// wider, up to what a printer cannot show, and only for a part that closes by it and stays the size it was.
    /// </summary>
    internal static Mesh Joined(Mesh loose)
    {
        var joined = loose.Welded();
        if (joined.CheckHealth().IsWatertight) return joined;

        double volume = Math.Abs(joined.ComputeSignedVolume());
        foreach (float reach in new[] { 0.001f, 0.005f, 0.02f })
        {
            var closer = loose.Welded(reach);
            if (closer.CheckHealth().IsWatertight && Math.Abs(Math.Abs(closer.ComputeSignedVolume()) - volume) <= volume * 0.005) return closer;
        }
        return joined;
    }

    /// <summary>What tools/step/main.cpp writes.</summary>
    internal static List<StepPart> Parse(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        try
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FCST" || reader.ReadInt32() != 1)
                throw new InvalidDataException("The STEP converter beside the app is of another version. Download the whole app again.");

            var parts = new List<StepPart>();
            for (int left = Count(1 << 20); left > 0; left--)
            {
                string name = Text(), assembly = Text();
                bool coloured = reader.ReadByte() != 0;
                var rgb = reader.ReadBytes(3);

                var points = new Vector3[Count(1 << 28)];
                for (int i = 0; i < points.Length; i++) points[i] = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var corners = new int[3 * Count(1 << 28)];
                for (int i = 0; i < corners.Length; i++)
                    if ((corners[i] = reader.ReadInt32()) < 0 || corners[i] >= points.Length) throw new InvalidDataException("The STEP converter's answer makes no sense.");

                parts.Add(new(name.Trim(), assembly.Trim(), coloured ? new Vector3(rgb[0], rgb[1], rgb[2]) / 255f : null, Joined(new Mesh(points, corners))));
            }
            return parts;
        }
        catch (EndOfStreamException) { throw new InvalidDataException("The STEP converter's answer is cut short."); }

        int Count(int most) => reader.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException("The STEP converter's answer makes no sense.");
        string Text() => Encoding.UTF8.GetString(reader.ReadBytes(Count(1 << 16)));
    }
}
