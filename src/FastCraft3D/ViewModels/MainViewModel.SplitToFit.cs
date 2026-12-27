using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>Split to fit: a part too big for the printer cut into pieces that fit, with pins, each on its plate.</summary>
public sealed partial class MainViewModel
{
    private ICommand? splitToFit;
    private FitPieces? lastFit;

    public ICommand SplitToFitCommand => splitToFit ??= Track(AsyncRelayCommand.Simple(SplitToFitPrinter, () => Scene.Selection.Count == 1));

    /// <summary>Air between two plates, laid side by side.</summary>
    private const float BetweenPlates = 20f;

    private async Task SplitToFitPrinter()
    {
        if (IsBusy || Scene.Selection.Count != 1) return;

        var source = Scene.Selection.First();
        if (source.IsLocked)
        {
            Status = $"{source.Name} is locked - unlock it to split it";
            return;
        }

        var world = source.ToWorldMesh();
        if (!world.CheckHealth().IsWatertight)
        {
            Status = $"{source.Name} is not closed, so its pieces would not be either - use Repair first";
            return;
        }

        // Five millimetres in from the edge all round, unless the plate has changed since.
        var room = new Vector3(PlateWidth - 10, PlateDepth - 10, PlateHeight);
        var start = lastFit is { } last && last.Largest.X <= PlateWidth && last.Largest.Y <= PlateDepth && last.Largest.Z <= PlateHeight ? last
            : new FitPieces(room, Clearance: CurrentPrinter.PressFit);

        // The part itself stays in view, with a sheet through it wherever it would be cut.
        var sheets = new SceneObject("Cuts", new Mesh()) { Colour = new Vector3(0.88f, 0.25f, 0.22f) };
        void Clear()
        {
            Scene.Objects.Remove(sheets);
            PreviewOnly = null;
        }

        var dialog = new SplitToFitDialog(source.Name, world, start, plan =>
        {
            if (plan is null)
            {
                Clear();
                return;
            }

            sheets.Mesh = Sheets(plan, world.ComputeBounds());
            if (!Scene.Objects.Contains(sheets)) Scene.Objects.Add(sheets);
            PreviewOnly = [source, sheets];
        });

        bool accepted;
        try { accepted = dialog.ShowDialog() == true; }
        finally { Clear(); }
        if (!accepted || dialog.Result is not { } options || dialog.Plan is not { } cuts) return;
        lastFit = options;

        var token = StartWork($"Splitting {source.Name}");
        try
        {
            var made = await Task.Run(() => SplitToFit.Cut(world, cuts, options, token), token);
            LayOut(source, made, options);
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = "Split to fit stopped - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"Nothing was split: {ex.Message}";
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>A thin sheet for each cut, a little past the part all round.</summary>
    private static Mesh Sheets(FitPlan plan, Bounds bounds)
    {
        const float past = 4f;
        var sheets = new List<Mesh>();
        foreach (var (axis, cuts) in new[] { (0, plan.X), (1, plan.Y), (2, plan.Z) })
            foreach (float cut in cuts[1..^1])
            {
                var size = bounds.Size + new Vector3(2 * past);
                var middle = bounds.Center;
                size[axis] = 0.4f;
                middle[axis] = cut;
                sheets.Add(MeshTransform.Transformed(Primitives.Box(size.X, size.Y, size.Z), Matrix4x4.CreateTranslation(middle)));
            }

        return Mesh.Combine(sheets);
    }

    /// <summary>
    /// The pieces in place of the part, each standing on a plate as it prints and numbered with it. They are
    /// an assembly, at home where they go together: Reassemble puts the part back up, to see it or to know
    /// which piece is which. The first plate is the one in view, and the others follow it to the right.
    /// </summary>
    internal void LayOut(SceneObject source, FitResult made, FitPieces options)
    {
        string At(FitPiece p) => $"{(char)('A' + p.Column % 26)}{p.Row + 1}{(made.Pieces.Any(q => q.Level > 0) ? $" level {p.Level + 1}" : "")}";
        SceneObject Made(string name, Mesh mesh) =>
            new SceneObject(Scene.UniqueName(name), mesh) { Colour = source.Colour, Filament = source.Filament }.Centred();

        var pieces = made.Pieces.Select(p => Made($"{source.Name} {At(p)}", p.Mesh)).ToList();
        var parts = pieces.ToList();
        if (made.Pins > 0) parts.Add(Made($"{source.Name} pins", LyingPins(made.Pins, options)));
        if (source.Assembly is null) AssembleNew(source.Name, parts);

        var places = PlatePacking.Lay(parts.Select(o => new Vector2(o.WorldBounds.Size.X, o.WorldBounds.Size.Y)).ToList(),
            new Vector2(MathF.Max(PlateWidth - 4, options.Largest.X), MathF.Max(PlateDepth - 4, options.Largest.Y)));
        for (int i = 0; i < parts.Count; i++)
        {
            var o = parts[i];
            o.Plate = places[i].Plate + 1;
            if (places[i].Turned) o.Rotation = new Vector3(0, 0, 90);
            var box = o.WorldBounds;
            o.Position += new Vector3(places[i].Middle.X + places[i].Plate * (PlateWidth + BetweenPlates) - box.Center.X, places[i].Middle.Y - box.Center.Y, -box.Min.Z);
        }

        Undo.Execute(new ReplaceObjectsCommand("Split to fit", [source], parts));
        // By its name, which is what Reassemble works on.
        if (parts[0].Assembly is { } whole) Scene.SelectAssembly(whole);
        RefreshSelection();
        ZoomExtentsRequested?.Invoke();

        // Counted and not the highest number: on a plate of its own, plate 3, it said three.
        int plates = parts.Select(o => o.Plate).Distinct().Count();
        Status = $"Split {source.Name} into {pieces.Count} pieces on {(plates > 1 ? $"{plates} plates" : parts[0].Plate > 1 ? $"plate {parts[0].Plate}" : "one plate")}"
            + (!options.Pins ? "" : made.Bare == 0 ? $", with {made.Pins} pins"
                : made.Pins == 0 ? " - no pin fits: the part is too thin at the cuts" : $", with {made.Pins} pins; {made.Bare} of {made.Seams} seams had no room for one")
            + (plates > 1 ? ". Export offers One file per plate" : "");
    }

    /// <summary>Pins on their sides in rows, so that the layers run along them.</summary>
    private static Mesh LyingPins(int count, FitPieces options)
    {
        int across = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(count * options.Diameter / (2 * options.Depth)) * 1.2f));
        var pin = MeshTransform.Transformed(Primitives.Prism(options.Diameter / 2, 2 * options.Depth, 32), Matrix4x4.CreateRotationY(MathF.PI / 2));
        return Mesh.Combine(Enumerable.Range(0, count).Select(i => MeshTransform.Transformed(pin, Matrix4x4.CreateTranslation(
            i % across * (2 * options.Depth + 4), i / across * (options.Diameter + 4), options.Diameter / 2))).ToList());
    }
}
