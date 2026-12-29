using System.IO;
using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>A house from a picture of its floor plan, out of the Library: asks for the picture, shows the plan, and puts the house on the plate.</summary>
public sealed partial class MainViewModel
{
    private HouseOptions lastHouse = HouseOptions.Default;

    /// <summary>The first scale people build models at that is no larger than 1 to so much; null past the smallest of them.</summary>
    internal static float? ScaleThatFits(float needed) => RoundScales.Where(s => s >= needed).Select(s => (float?)s).FirstOrDefault();

    private void InsertHousePlan()
    {
        if (!IsBusy && FilePicker.Ask(PictureReader.Filter, "A picture of a floor plan") is [var file, ..]) InsertHousePlan(file);
    }

    private void InsertHousePlan(string file)
    {
        PictureReader.Shown picture;
        try
        {
            using (new Hourglass()) picture = PictureReader.Show(file);
        }
        catch (Exception ex)
        {
            Warn($"Could not read {Path.GetFileName(file)}: {ex.Message}");
            return;
        }

        var dialog = new HousePlanDialog(picture, lastHouse, modelScale, ModelScales, (plateWidth, plateDepth), CurrentPrinter) { Owner = System.Windows.Application.Current?.MainWindow };
        if (dialog.ShowDialog() == true) AddHouse(dialog);
    }

    internal void AddHouse(HousePlanDialog made)
    {
        if (made.House is not { } house) return;
        lastHouse = made.Options;
        UsedFromLibrary("building.plan");
        // Its sizes are read in metres from here on, as everything else drawn to go with it.
        ModelScale = made.ModelScale;

        string name = made.PlanName.Length > 0 ? made.PlanName : "House";
        // Where the house's own origin is, on the bottom of it: the fittings are placed from there.
        var o = new SceneObject(Scene.UniqueName(name), house) { Colour = NextAutomaticColour() }.CentredOn(Vector3.Zero);
        o.Position = Vector3.Zero;

        static string Called(HouseFitting f) => f.Kind == OpeningKind.Window ? "Window" : f.Outside ? "Outside door" : "Inside door";
        var fitted = made.Fittings.Select((f, i) => Fitted(f, $"{Called(f)} {made.Fittings.Take(i + 1).Count(g => Called(g) == Called(f))}")).ToList();
        if (fitted.Count > 0)
        {
            if (made.Options.Filling == HouseFilling.Flat) LayInFront(fitted, o);
            // The house, and in it each window with its glass.
            var whole = new Assembly(Scene.UniqueAssemblyName(name));
            Membership.AtHome(whole, o).ApplyTo(o);
            foreach (var (called, parts) in fitted)
            {
                var into = whole;
                if (parts.Count > 1) into = new Assembly(Scene.UniqueAssemblyName(called)) { Parent = whole, IsExpanded = false };
                foreach (var part in parts) Membership.AtHome(into, part).ApplyTo(part);
            }
        }

        List<SceneObject> all = [o, .. fitted.SelectMany(f => f.Parts)];
        Undo.Execute(Added("Insert house", all));
        if (o.Assembly is { } assembly) Scene.SelectAssembly(assembly);
        else Scene.SelectOnly(o);
        RefreshSelection();

        var size = o.WorldBounds.Size;
        Status = $"Added {name}: {size.X:0} x {size.Y:0} x {size.Z:0} mm, at 1:{made.ModelScale:0.##}"
            + (made.HasNoFloor ? ". It has no floor: the walls do not close round any room."
                : made.LeftOpen > 0 ? $". {made.LeftOpen} opening(s) are too small at this scale for a door or a window, and were left open." : "");
    }

    /// <summary>A door or a window as objects, standing where it goes or as it lies to print, with its settings kept to be changed by.</summary>
    private (string Name, List<SceneObject> Parts) Fitted(HouseFitting fitting, string name)
    {
        bool door = fitting.Kind == OpeningKind.Door;
        string? set = fitting.Made.Parts.Count > 1 ? Guid.NewGuid().ToString("N") : null;
        var parts = Objects(fitting.Made, assembled: false, _ => door ? DoorColour : FrameColour, part => Recipes.For(fitting.Generator, fitting.Settings, part.Role, set));
        for (int i = 0; i < parts.Count; i++)
        {
            parts[i].Name = Scene.UniqueName(i == 0 ? name : $"{name} glass");
            parts[i].Rotation = new Vector3(0, 0, fitting.Turn);
            Keep(parts[i], parts[i].Recipe!.Origin, fitting.At);
        }
        return (name, parts);
    }

    private static readonly Vector3 DoorColour = new(0.62f, 0.43f, 0.27f), FrameColour = new(0.93f, 0.93f, 0.9f);

    /// <summary>
    /// Lays the doors and windows out in rows in front of the house, on the plate after its own, and on the next
    /// when that is full.
    /// </summary>
    private void LayInFront(List<(string Name, List<SceneObject> Parts)> fitted, SceneObject house)
    {
        const float gap = 5f;
        float wide = PlateWidth - 2 * gap, deep = PlateDepth - 2 * gap, front = house.WorldBounds.Min.Y - 15f;
        float x = 0, y = 0, row = 0;
        int plate = 0;
        foreach (var (_, parts) in fitted.OrderByDescending(f => Lying(f.Parts).Size.Y))
        {
            var box = Lying(parts);
            if (x > 0 && x + box.Size.X > wide) (x, y, row) = (0, y + row + gap, 0);
            if (y > 0 && y + box.Size.Y > deep) (x, y, row, plate) = (0, 0, 0, plate + 1);
            foreach (var part in parts)
            {
                part.Position += new Vector3(plate * (PlateWidth + 10) - wide / 2 + x - box.Min.X, front - y - box.Max.Y, -box.Min.Z);
                part.Plate = house.Plate + 1 + plate;
            }
            x += box.Size.X + gap;
            row = MathF.Max(row, box.Size.Y);
        }

        Bounds Lying(List<SceneObject> parts)
        {
            foreach (var part in parts)
            {
                part.Rotation = Vector3.Zero;
                Keep(part, part.Recipe!.Origin, Vector3.Zero);
            }
            return BedPlacement.Reach(parts);
        }
    }
}
