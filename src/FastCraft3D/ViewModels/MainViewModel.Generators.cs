using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>
/// The app's whole side of the generator library: list what is there, open one in the side
/// panel, put what it makes on the plate or cut it into the part selected, and open it again on a
/// part it made. Everything else - the settings, the panel, the preview's timing, the printer, the
/// parts themselves - lives in FastCraft3D.Generators, so the library can grow without this file
/// growing with it.
/// </summary>
public sealed partial class MainViewModel
{
    private System.Windows.Input.ICommand? openLibrary;
    private System.Windows.Input.ICommand? insertGenerated;
    private System.Windows.Input.ICommand? editGenerated;
    private Printer? printer;

    /// <summary>What each generator was last left at this session, so the next starts from it.</summary>
    private readonly Dictionary<string, object> lastGenerated = [];

    /// <summary>
    /// The next part opened starts from its defaults, and what it is left at is not kept: for a model
    /// that says all it wants, and a person in the same window whose own numbers are to be there after.
    /// </summary>
    internal bool NextPartFresh { get; set; }

    public IReadOnlyList<Generator> Generators => GeneratorRegistry.All;

    /// <summary>
    /// Puts an entry that opens a tool of its own under Recently used. Those do not come through InsertGenerated,
    /// which does it for all the others, and so were never there however often they were used.
    /// </summary>
    private void UsedFromLibrary(string id)
    {
        if (!LeavesTheComputerAlone) LibraryMemory.Shared.Used(id);
    }

    /// <summary>Opens the catalogue in the side panel, and the generator chosen from it.</summary>
    public System.Windows.Input.ICommand OpenLibraryCommand =>
        openLibrary ??= Track(RelayCommand.Simple(OpenLibrary));


    /// <summary>What a click on a face means while a cutter's panel is open: where to put the cutter. Null otherwise.</summary>
    public Func<SceneObject, Vector3, Vector3, bool>? GeneratorFacePick { get; private set; }

    /// <summary>The face a cutter was put on, shown picked.</summary>
    public FacePatch? GeneratorFace { get; private set; }

    public event Action? GeneratorFaceChanged;

    /// <summary>Opens the generator given as the parameter.</summary>
    public System.Windows.Input.ICommand InsertGeneratedCommand =>
        insertGenerated ??= Track(new RelayCommand(p =>
        {
            // An entry for a tool of the app's own opens the tool, not a panel of numbers.
            if (p is FastCraft3D.Generators.Lithophanes.IOpensTool { Tool: "lithophane" }) InsertLithophaneCommand.Execute(null);
            else if (p is FastCraft3D.Generators.Lithophanes.IOpensTool { Tool: "terrain" }) ChooseTerrain();
            else if (p is FastCraft3D.Generators.Lithophanes.IOpensTool { Tool: "house-plan" }) InsertHousePlan();
            else if (p is Generator generator) InsertGenerated(generator);
        }));

    /// <summary>Opens the generator that made the selected part, filled in as it was made.</summary>
    public System.Windows.Input.ICommand EditGeneratedCommand =>
        editGenerated ??= RelayCommand.Simple(EditGenerated, () => EditablePart is not null);

    /// <summary>
    /// The part whose settings Edit settings opens: the one selected, or a part of the assembly
    /// picked by its name - a set goes down as an assembly, and its heading is how it is picked.
    /// </summary>
    private SceneObject? EditablePart =>
        Selected?.Recipe is not null ? Selected
        : SelectedAssembly is { } assembly ? MadeParts(assembly).FirstOrDefault(o => o.Recipe is not null)
        : null;

    /// <summary>
    /// The settings of one part, whatever it stands in. A click on a door picks the house it is in, and from there
    /// the door itself was only to be had by finding it in the list.
    /// </summary>
    internal void EditSettingsOf(SceneObject part)
    {
        if (part.Recipe is null || IsBusy) return;
        Scene.SelectOnly(part);
        RefreshSelection();
        EditGeneratedCommand.Execute(null);
    }

    internal Printer CurrentPrinter => printer ??= PrinterProfile.Load();

    /// <summary>
    /// Shows the catalogue and leaves it open rather than waiting on it: it only lists things, so
    /// the plate stays workable beside it. It held the scene as a tool's panel does, for no reason
    /// but that it was shown the way they are. Any tool taken up puts it away.
    /// </summary>
    private void OpenLibrary()
    {
        if (openPanel is { Content: LibraryView }) return;
        if (openPanel is { HoldsScene: false } other) other.Close();

        var view = new LibraryView(GeneratorRegistry.All.Where(g => g.Listed).ToList(), LibraryMemory.Shared, LibraryPictures.Shared)
        {
            IsOnCustomTab = g => HasCustomButton(LibraryButton(g))
        };
        view.CustomTabWanted += (g, wanted) =>
        {
            if (wanted) AddCustomButton(LibraryButton(g));
            else RemoveCustomButton(LibraryButton(g));
        };
        var panel = new ToolPanel { Title = "Library", IsBeta = true, HoldsScene = false, Content = view };

        panel.Closed += (_, _) => { if (openPanel == panel) ShowPanel(null); };
        view.Closed += panel.Close;
        view.Chosen += generator =>
        {
            panel.Close();
            // Through the command, so the repeat key opens this generator again rather than the catalogue.
            InsertGeneratedCommand.Execute(generator);
        };

        ShowPanel(panel);
    }

    /// <summary>
    /// Opens a generator and puts what it makes on the plate. A single part is shown where it will
    /// go and can be moved while the numbers are chosen, as the stair and the thread always could;
    /// a set is shown on its own, as it goes together, and put down side by side as it prints. A
    /// cutter, with one part selected, starts sunk into that part's top and can be Cut straight in.
    /// </summary>
    private void InsertGenerated(Generator generator)
    {
        if (IsBusy) return;

        var selection = Scene.Selection.ToList();
        var target = selection.Count == 1 ? selection[0] : null;

        // What is already on the plate, for the new part to go clear of.
        var taken = Scene.Objects.Where(o => !o.IsHidden).Select(o => o.WorldBounds).ToList();
        Vector2 ClearOf(Bounds footprint) =>
            BedPlacement.Clear(new Vector2(footprint.Size.X, footprint.Size.Y), taken, PlateWidth, PlateDepth);

        var colours = new List<Vector3>();
        Vector3 ColourOf(int part)
        {
            while (colours.Count <= part) colours.Add(NextAutomaticColour());
            return colours[part];
        }

        // The single part being shown: the same object throughout, so wherever it is moved to is
        // where it stays as it is rebuilt - it grows about its own origin - and where it is put down.
        SceneObject? held = null;
        bool heldCuts = false;
        Vector3? heldFace = null;

        // A face clicked on the part a cutter is going into: where it goes, and which way is up it.
        (Vector3 Middle, Vector3 Normal)? picked = null;
        var heldPivot = Vector3.Zero;
        Vector3 OriginOf(SceneObject o) => Vector3.Transform(-heldPivot, o.Transform);

        // The rest of a set put down together - a window's glass - following the part that is held:
        // moved, turned and stretched with it, about the set's one origin, so the handles and the
        // bar under the view move the set as one. Shown loose instead, a set had no handles at
        // all, and a door that gained its glass kept a bar that moved nothing.
        var following = new List<(SceneObject Object, Vector3 Pivot)>();
        void Follow()
        {
            if (held is null) return;

            var origin = OriginOf(held);
            foreach (var (o, pivot) in following)
            {
                o.Rotation = held.Rotation;
                o.Scale = held.Scale;
                Keep(o, -pivot, origin);
            }
        }

        void Followed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SceneObject.Transform)) Follow();
        }

        void PutTogether()
        {
            if (held is null) return;

            held.Rotation = Vector3.Zero;
            held.Position = Vector3.Zero;
            Follow();

            var reach = BedPlacement.Reach([held, .. following.Select(f => f.Object)]);
            var clear = ClearOf(reach);
            held.Position += new Vector3(clear.X - reach.Center.X, clear.Y - reach.Center.Y, -reach.Min.Z);
            Follow();
        }

        void Put(SceneObject o, bool cutter, Vector3? face = null)
        {
            o.Rotation = Vector3.Zero;
            if (cutter && target is not null && picked is { } chosen)
            {
                Square(o, chosen.Middle + chosen.Normal * HoleCutter.Overshoot, chosen.Normal);
            }
            else if (cutter && target is not null && face is { } n)
            {
                var part = target.WorldBounds;
                Square(o, part.Center + n * (MathF.Abs(Vector3.Dot(part.Size, n)) / 2f + HoleCutter.Overshoot), n);
            }
            else if (cutter && target is not null)
            {
                // Upright in the middle of the part's top, its mouth a little proud of the surface
                // so the hole opens cleanly rather than leaving a skin.
                var part = target.WorldBounds;
                o.Position = new Vector3(part.Center.X, part.Center.Y, part.Max.Z + HoleCutter.Overshoot);
            }
            else
            {
                o.Position = Vector3.Zero;
                Stand(o, ClearOf(o.WorldBounds));
            }
        }

        bool fresh = NextPartFresh;
        NextPartFresh = false;
        object? start = null;
        if (!fresh) lastGenerated.TryGetValue(generator.Id, out start);

        // While the panel is open, a click on a flat face of the part places the cutter on it.
        if (target is not null)
            GeneratorFacePick = (clicked, point, normal) =>
            {
                if (clicked != target || held is null || !heldCuts) return false;
                if (EngraveState.FaceAt(target.ToWorldMesh(), point, normal) is not { } face)
                {
                    Status = "That is not a flat face - pick one of the flat sides";
                    return true;
                }

                picked = (face.ToLocal((face.Min + face.Max) / 2f), face.Normal);
                GeneratorFace = face;
                GeneratorFaceChanged?.Invoke();
                Put(held, true);
                return true;
            };

        var (inserted, view) = OpenGenerator(generator, start, "Insert", null, target?.Name, made =>
        {
            bool together = Held(made);

            // A cutter with parts beside it - a wall mount's studs - is shown as its cutter alone.
            if (made.Parts.Count != 1 && !made.Parts[0].Cutter && !together)
            {
                var objects = Objects(made, assembled: true, ColourOf);
                BedPlacement.Fit(objects, 1f);
                return (objects, true, null);
            }

            // Put together, each part as it goes in the set.
            (Mesh Mesh, Vector3 Pivot) Shown(GeneratedPart p) =>
                together && p.Assembled is { } at ? (MeshTransform.Transformed(p.Mesh, at), Vector3.Transform(p.Pivot, at)) : (p.Mesh, p.Pivot);

            var part = made.Parts[0];
            var (mesh, pivot) = Shown(part);
            bool fresh = held is null;
            if (held is null)
            {
                held = new SceneObject(part.Name, mesh) { Colour = part.Colour ?? ColourOf(0), Anchors = part.Anchors?.ToList() ?? [] }
                    .CentredOn(pivot);
                heldPivot = pivot;
                held.PropertyChanged += Followed;
                if (!together) Put(held, part.Cutter, part.CutFace);
            }
            else
            {
                var origin = OriginOf(held);
                held.Mesh = mesh;
                held.Anchors = part.Anchors?.ToList() ?? [];
                held.CentredOn(pivot);
                heldPivot = pivot;
                held.Name = part.Name;
                Keep(held, -heldPivot, origin);

                // A cutter goes into the part it is for, and anything else comes back out of it.
                if ((part.Cutter != heldCuts || part.CutFace != heldFace) && target is not null) Put(held, part.Cutter, part.CutFace);
            }

            heldCuts = part.Cutter;
            heldFace = part.CutFace;

            following.Clear();
            if (together)
            {
                for (int i = 1; i < made.Parts.Count; i++)
                {
                    var (m, p) = Shown(made.Parts[i]);
                    following.Add((new SceneObject(made.Parts[i].Name, m)
                    {
                        Colour = made.Parts[i].Colour ?? ColourOf(i),
                        Anchors = made.Parts[i].Anchors?.ToList() ?? []
                    }.CentredOn(p), p));
                }

                Follow();
                if (fresh) PutTogether();
            }

            // A cutter is shown with the part it is going into; anything else on its own.
            return ([held, .. following.Select(f => f.Object)], false, part.Cutter ? target : null);
        });

        if (held is not null) held.PropertyChanged -= Followed;

        GeneratorFacePick = null;
        GeneratorFace = null;
        GeneratorFaceChanged?.Invoke();

        if (!inserted || view.Result is not { } settings || view.Made is not { Parts.Count: > 0 } result)
        {
            Scene.SelectOnly(target);
            RefreshSelection();
            return;
        }

        if (!fresh) lastGenerated[generator.Id] = settings;
        LibraryMemory.Shared.Used(generator.Id);

        string? set = result.Parts.Count > 1 ? Guid.NewGuid().ToString("N") : null;
        var parts = Objects(result, assembled: !result.LaidOut, ColourOf, part => Recipes.For(generator, settings, part.Role, set));
        foreach (var o in parts) o.Name = Scene.UniqueName(o.Name);

        var beside = new List<SceneObject>();
        if (held is not null && Held(result))
        {
            // Every part where the preview stood, turned and sized with it about the set's origin.
            foreach (var o in parts)
            {
                o.Rotation = held.Rotation;
                o.Scale = held.Scale;
                Keep(o, o.Recipe!.Origin, OriginOf(held));
            }
        }
        else if (held is not null && (result.Parts.Count == 1 || result.Parts[0].Cutter))
        {
            parts[0].Rotation = held.Rotation;
            parts[0].Scale = held.Scale;
            Keep(parts[0], parts[0].Recipe!.Origin, OriginOf(held));

            // The rest of the set - a wall mount's studs - onto the plate, clear of what is there.
            beside = parts.Skip(1).ToList();
            if (beside.Count > 0)
            {
                BedPlacement.Fit(beside, 1f);
                var around = BedPlacement.Reach(beside);
                var free = ClearOf(around);
                foreach (var o in beside) o.Position += new Vector3(free.X - around.Center.X, free.Y - around.Center.Y, 0);
            }
        }
        else
        {
            // As the generator laid the set out to print, the lot moved together onto the plate,
            // clear of what is there already.
            BedPlacement.Fit(parts, 1f);
            var reach = BedPlacement.Reach(parts);

            // A set laid out in one row can be wider than the plate when it would fit in two: a
            // cabinet and its drawers, a four-bar's links and pins all ran off a 200 mm plate,
            // empty as it was. Packed into rows instead, as Distribute packs them, when the row
            // does not fit; heights kept, since each already stands as it prints.
            if (parts.Count > 1 && (reach.Size.X > PlateWidth || reach.Size.Y > PlateDepth))
            {
                BedPlacement.Distribute(parts, 5f, PlateWidth, drop: false);
                reach = BedPlacement.Reach(parts);
            }

            var clear = ClearOf(reach);
            foreach (var o in parts) o.Position += new Vector3(clear.X - reach.Center.X, clear.Y - reach.Center.Y, 0);
        }

        if (view.Cuts && target is not null && result.Parts[0].Cutter)
        {
            _ = CutInto(target, parts[0], beside);
            return;
        }

        // A set of parts is an assembly, at home where it stands - laid out or together. Its parts
        // are joined to it before they reach the plate, so undoing the insert takes the lot.
        Assembly? assembly = null;
        if (InOne(result))
        {
            assembly = new Assembly(Scene.UniqueAssemblyName(generator.Title));
            foreach (var o in parts) Membership.AtHome(assembly, o).ApplyTo(o);
        }

        Undo.Execute(Added($"Insert {generator.Title.ToLowerInvariant()}", parts));
        if (assembly is not null) Scene.SelectAssembly(assembly);
        RefreshSelection();
        Status = assembly is not null ? $"Inserted {assembly.Name}: {parts.Count} parts in an assembly - click its name in the list to select them all"
               : parts.Count == 1 ? $"Inserted {parts[0].Name}"
               : $"Inserted {parts.Count} parts: {string.Join(", ", parts.Select(o => o.Name))}";
    }

    /// <summary>
    /// Takes a cutter out of the part it was sunk into, as one undo step. Refused rather than kept
    /// if the part comes back with holes in its surface.
    /// </summary>
    private async Task CutInto(SceneObject target, SceneObject cutter, IReadOnlyList<SceneObject>? beside = null)
    {
        Scene.SelectOnly(target);
        RefreshSelection();

        var token = StartWork($"Cutting the {cutter.Name}");
        try
        {
            var world = target.ToWorldMesh();
            var cutterWorld = cutter.ToWorldMesh();
            var result = await Task.Run(() =>
            {
                var made = LocalCsg.Subtract(world, cutterWorld, token);
                return Joining.Missed(world, cutterWorld, made, token) ? null : MeshHealer.Heal(made, token: token).Mesh;
            });

            if (result is null)
            {
                Status = $"The {cutter.Name} does not reach {target.Name} - nothing was changed";
                return;
            }

            if (result.TriangleCount == 0 || !result.CheckHealth().IsWatertight)
            {
                Status = $"The {cutter.Name} would not cut cleanly into {target.Name} - nothing was changed";
                return;
            }

            var cut = new SceneObject(target.Name, result) { Colour = target.Colour }.Centred();
            Undo.Execute(new ReplaceObjectsCommand($"Cut {cutter.Name}", [target], [cut, .. beside ?? []]));
            RefreshSelection();
            Status = $"Cut the {cutter.Name} into {target.Name}";
        }
        catch (Exception abort) when (WasAborted(abort))
        {
            Status = $"{busyTitle} aborted - nothing was changed";
        }
        catch (Exception ex)
        {
            Status = $"The {cutter.Name} could not be cut: {ex.Message}";
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>
    /// Makes the selected part again with other numbers: its generator reopens filled in as it
    /// was made, and Apply puts the new part where the old one stood, as one undo step. For a set,
    /// every part of it is made again, since one part's size is usually another's fit.
    /// </summary>
    private void EditGenerated()
    {
        if (EditablePart is not { Recipe: { } recipe } picked) return;

        if (GeneratorRegistry.Find(recipe.Generator) is not { } generator)
        {
            Status = $"{picked.Name} was made by a generator this version does not have ({recipe.Generator})";
            return;
        }

        var members = recipe.Set is null
            ? [picked]
            : Scene.Objects.Where(o => o.Recipe?.Set == recipe.Set && o.Recipe.Generator == recipe.Generator).ToList();

        string? notice = recipe.Version == generator.Version ? null
            : recipe.Version < generator.Version
                ? $"Made with an earlier version of {generator.Title}. Applying makes it again with this one, which may come out a little different."
                : $"Made with a later version of {generator.Title} than this app has. Applying makes it again with this one.";

        var start = Recipes.Read(generator, recipe.Settings);
        bool grouped = recipe.Role == WholeSet;
        var (applied, view) = OpenGenerator(generator, start, "Apply", notice, null,
            made => (grouped ? Apart(picked, generator, made) : Remade(members, generator, settings: null, made, NextAutomaticColour), true, null));

        if (!applied || view.Result is not { } settings || view.Made is not { Parts.Count: > 0 } result) return;

        var produced = grouped && !result.LaidOut && InOne(result)
            ? [Regrouped(picked, generator, settings, result)]
            : Remade(members, generator, settings, result, NextAutomaticColour);
        foreach (var o in produced.Where(o => members.All(m => m.Name != o.Name))) o.Name = Scene.UniqueName(o.Name);

        // One part on its own that comes back as a set put down together - a door from before its
        // glass was a part of its own - is an assembly from now on, as it would be inserted.
        if (!grouped && members is [{ Assembly: null }] && produced.Count > 1 && InOne(result))
        {
            var assembly = new Assembly(Scene.UniqueAssemblyName(generator.Title));
            foreach (var o in produced) Membership.AtHome(assembly, o).ApplyTo(o);
        }

        Undo.Execute(new ReplaceObjectsCommand($"Edit {generator.Title.ToLowerInvariant()}", members, produced, carryFilament: false));
        RefreshSelection();
        Status = produced.Count == 1 ? $"Made {produced[0].Name} again with the new settings" : $"Made the {produced.Count} parts of the set again";
    }

    /// <summary>
    /// The generator's panel in the side panel, with its preview on the plate while it is open.
    ///
    /// Only the preview is drawn while the panel is open, and whatever it is being cut into:
    /// everything else on the plate stands aside, as it does for the gear. A single part among
    /// the rest was tried first, as the stair and the thread always were, and a new part previewed
    /// in the middle of the plate sat inside whatever was already there. A single part is still
    /// held, selected, so it can be moved to where it is going; a set, or a part being edited, is
    /// shown as it goes together. Returns whether it was finished rather than cancelled, and the
    /// panel for its result.
    /// </summary>
    private (bool Finished, GeneratorView View) OpenGenerator(
        Generator generator, object? start, string action, string? notice, string? target,
        Func<Generated, (List<SceneObject> Objects, bool Alone, SceneObject? Beside)> preview)
    {
        var shown = new List<SceneObject>();
        GeneratorView? panelView = null;
        var turning = new Turning();

        void Clear()
        {
            // The objects are about to go, so nothing is put back; the button stops offering to stop.
            if (turning.Playing) panelView?.Turning(false);
            turning.Stop(restore: false);
            PreviewOnly = null;
            foreach (var o in shown) Scene.Objects.Remove(o);
            shown.Clear();
        }

        var context = new GeneratorContext(
            CurrentPrinter, new DisplayUnit(Unit.Label, Unit.Millimetres), PlateWidth, PlateDepth,
            LibraryMemory.Shared, modelScale, target);

        var view = new GeneratorView(generator, start, context, (_, made) =>
        {
            Clear();
            if (made is null) return;

            var (objects, alone, beside) = preview(made);
            foreach (var o in objects)
            {
                Scene.Objects.Add(o);
                shown.Add(o);
            }

            PreviewOnly = beside is null ? shown.ToList() : [.. shown, beside];

            // The first object is the one held, with the handles on it; a preview laid out loose has
            // none, and the bar under the view goes with them rather than staying on to move nothing.
            if (!alone) HoldPreview(shown[0], panelView is { Resizable: true } && action == "Insert");
            else ReleasePreview();
        }, action, notice, keepsSize: action == "Apply");
        panelView = view;
        sizing = view;

        // Only while inserting: then the preview is the set put together, which is what turns.
        view.OffersTurning = action == "Insert";
        view.TurnPressed += made =>
        {
            if (turning.Playing)
            {
                turning.Stop(restore: true);
                view.Turning(false);
                view.SayMotion(null, false);
                return;
            }

            turning.Play(made, shown, view);
        };

        var panel = new ToolPanel { Title = generator.Title, IsBeta = generator.IsBeta, Content = view };
        view.Finished += finished =>
        {
            // Record's "before" shot, taken while the panel and its preview are still on screen;
            // the step the insert makes pairs it with its "after".
            if (finished) Applying?.Invoke();
            panel.DialogResult = finished;
        };
        panel.Closed += (_, _) => view.Stop();

        bool done = panel.ShowDialog() == true;
        sizing = null;
        turning.Stop(restore: true);
        view.Stop();
        Clear();
        ReleasePreview();

        if (view.Printer != CurrentPrinter)
        {
            UsePrinter(view.Printer);
            if (!LeavesTheComputerAlone) PrinterProfile.Save(view.Printer);
        }

        return (done, view);
    }

    /// <summary>
    /// A set's preview turning on the plate: the motion check's run played pose by pose as it is
    /// worked out, on a background thread, so it starts at once however long the whole turn
    /// takes. A jam stops it where it happened, with the two parts that met shown red and the
    /// reason said in the panel. Everything is put back as it was when it is stopped, or when the
    /// settings change and the preview is made again.
    /// </summary>
    private sealed class Turning
    {
        private static readonly Vector3 Jammed = new(0.86f, 0.18f, 0.14f);

        private System.Windows.Threading.DispatcherTimer? timer;
        private CancellationTokenSource? cancel;
        private readonly List<(SceneObject Object, Vector3 Position, Vector3 Rotation, Vector3 Colour)> home = [];

        public bool Playing => timer is not null;

        public void Play(Generated made, IReadOnlyList<SceneObject> shown, GeneratorView view)
        {
            Stop(restore: true);
            if (made.Motion is not { } mechanism || shown.Count != made.Parts.Count) return;

            // Where the set was moved to on the plate: each object stands on its part's pivot, as
            // the set goes together, and the lot was then moved as one.
            var first = made.Parts[0];
            var pivot = Vector3.Transform(first.Pivot, first.Assembled ?? Matrix4x4.Identity);
            var moved = shown[0].Position - pivot;
            var shift = new Vector2(moved.X, moved.Y);

            foreach (var o in shown) home.Add((o, o.Position, o.Rotation, o.Colour));

            var steps = new System.Collections.Concurrent.ConcurrentQueue<FilmStep>();
            bool finished = false;
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            _ = Task.Run(() =>
            {
                try
                {
                    foreach (var step in Films.Roll(made, token)) steps.Enqueue(step);
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    finished = true;
                }
            }, CancellationToken.None);

            view.Turning(true);
            view.SayMotion("Turning...", false);

            // Two steps a frame: a turn of the driver in about three seconds.
            timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            timer.Tick += (_, _) =>
            {
                FilmStep? latest = null;
                for (int i = 0; i < 2 && steps.TryDequeue(out var step); i++) latest = step;

                if (latest is { } pose) Pose(mechanism, pose.Pose, pose.Shifts, shift);

                if (latest is { Jammed: var (a, b) })
                {
                    shown[a].Colour = Jammed;
                    shown[b].Colour = Jammed;
                    timer?.Stop();
                    timer = null;
                    view.Turning(false);
                    view.SayMotion(latest.Jam, true);
                    return;
                }

                if (latest is null && finished && steps.IsEmpty)
                {
                    timer?.Stop();
                    timer = null;
                    view.Turning(false);
                    view.SayMotion("Turned a whole turn without a jam.", false);
                }
            };
            timer.Start();
        }

        private void Pose(Mechanism mechanism, double[] pose, Vector2[]? moves, Vector2 shift)
        {
            // A shaft or a crank turns about the same centre as the gear it is keyed to.
            var all = mechanism.Moving.Concat((mechanism.Riders ?? [])
                .Select(r => mechanism.Moving.FirstOrDefault(m => m.Part == r.With) is { } rode ? rode with { Part = r.Part } : null)
                .OfType<MovingPart>());

            foreach (var m in all)
            {
                var (o, position, rotation, _) = home[m.Part];
                double at = pose[m.Part];

                if (m.Joint == Geometry.Motion.Joint.Revolute)
                {
                    var centre = m.Centre + shift;
                    float cos = (float)Math.Cos(at), sin = (float)Math.Sin(at);
                    var from = new Vector2(position.X, position.Y) - centre;
                    var to = centre + new Vector2(cos * from.X - sin * from.Y, sin * from.X + cos * from.Y);
                    o.Rotation = rotation + new Vector3(0, 0, (float)(at * 180.0 / Math.PI));
                    o.Position = new Vector3(to + (moves?[m.Part] ?? Vector2.Zero), position.Z);
                }
                else
                {
                    o.Position = position + new Vector3(Vector2.Normalize(m.Direction) * (float)at + (moves?[m.Part] ?? Vector2.Zero), 0);
                }
            }
        }

        /// <summary>Stops turning, and with <paramref name="restore"/> puts everything back where it started.</summary>
        public void Stop(bool restore)
        {
            timer?.Stop();
            timer = null;
            cancel?.Cancel();
            cancel = null;

            if (restore)
                foreach (var (o, position, rotation, colour) in home)
                {
                    o.Position = position;
                    o.Rotation = rotation;
                    o.Colour = colour;
                }

            home.Clear();
        }
    }

    /// <summary>
    /// The parts as objects, each with its pivot where the part says - the point it turns and grows
    /// about - and its recipe, if given, remembering where the generator's own origin is. As the set
    /// goes together where a part says so, for the preview; as it prints otherwise.
    /// </summary>
    private static List<SceneObject> Objects(
        Generated made, bool assembled, Func<int, Vector3> colour, Func<GeneratedPart, Recipe>? recipe = null) =>
        made.Parts.Select((part, i) =>
        {
            var at = assembled ? part.Assembled : null;
            var o = new SceneObject(part.Name, at is { } m ? MeshTransform.Transformed(part.Mesh, m) : part.Mesh)
            {
                Colour = part.Colour ?? colour(i),
                Filament = part.Filament > 0 ? part.Filament : 1,
                Anchors = part.Anchors is not { Count: > 0 } marked ? []
                    : at is { } moved ? marked.Select(a => a.Through(moved)).ToList() : marked
            };

            // Before the pivot is moved, which carries the recipe's origin with it.
            if (recipe is not null) o.Recipe = recipe(part);
            return o.CentredOn(at is { } shown ? Vector3.Transform(part.Pivot, shown) : part.Pivot);
        }).ToList();

    /// <summary>The Library's panel while one is open, for resizing its preview to change its settings.</summary>
    private GeneratorView? sizing;

    /// <summary>
    /// The held preview resized on the plate, taken back off it and handed to the panel as its
    /// sizes grown by as much, so the part is made again at that size rather than stretched: a
    /// roof made longer keeps its tiles, a box made taller keeps its walls. Called once a handle
    /// is let go - during the drag the stretch is the preview - and after a size box is set.
    /// </summary>
    public void SettleHeldSize()
    {
        if (sizing is null || heldForSizing is not { } held) return;

        var factor = held.Scale;
        if (Vector3.DistanceSquared(factor, Vector3.One) < 1e-8f) return;

        held.Scale = Vector3.One;
        if (!sizing.Resize(factor))
            Status = $"None of {held.Name}'s settings is made that way - set its size in the panel";
    }
    private const string WholeSet = "(set)";

    /// <summary>
    /// Whether a set goes down as an assembly: any with more than one part, put down together or
    /// laid out for printing - a box and its lid side by side are still one box, and put down
    /// loose they were moved, copied and deleted one at a time. Each part can still be picked and
    /// moved on its own. A set cut into a part - a thread's cutter, a wall mount's keyholes - goes
    /// its own ways, the cutter used up.
    ///
    /// An assembly rather than one grouped object, as it was before there were assemblies. Put down in loose parts, a
    /// working model came apart the first time anything in it was moved; grouped, no part of it
    /// could be moved, painted or cut on its own without taking it apart for good. An assembly is
    /// picked whole by its name, keeps each part separate, and Reassemble puts it back together.
    /// </summary>
    private static bool InOne(Generated made) => made.Parts.Count > 1 && !made.Parts.Any(p => p.Cutter || p.CutOnly);

    /// <summary>
    /// Whether a set put down together is held while its panel is open, as a single part is: the
    /// first part takes the handles and the rest follow it. Not a set that moves - turning it moves
    /// its parts each its own way, which following the first would undo.
    /// </summary>
    private static bool Held(Generated made) => !made.LaidOut && InOne(made) && made.Motion is null;

    /// <summary>
    /// Every part of an assembled set as one object, as Group makes one: not fused, so Ungroup
    /// takes them apart again. Only for a set saved grouped before sets went down as assemblies,
    /// made again with new settings the way it was made.
    /// </summary>
    private static SceneObject Together(Generator generator, Generated made, Vector3 colour, Recipe recipe)
    {
        bool assembled = !made.LaidOut;
        Matrix4x4? At(GeneratedPart part) => assembled ? part.Assembled : null;

        return new SceneObject(generator.Title, Mesh.Combine(made.Parts.Select(p => At(p) is { } m ? MeshTransform.Transformed(p.Mesh, m) : p.Mesh)))
        {
            Colour = made.Parts[0].Colour ?? colour,
            Filament = made.Parts[0].Filament > 0 ? made.Parts[0].Filament : 1,
            Anchors = made.Parts.SelectMany(p => p.Anchors is not { Count: > 0 } marked ? []
                : At(p) is { } moved ? marked.Select(a => a.Through(moved)) : marked).ToList(),
            Recipe = recipe
        }.Centred();
    }

    /// <summary>A grouped set made again, where the old one stood, with its name, colour, turn and scale.</summary>
    private static SceneObject Regrouped(SceneObject old, Generator generator, object settings, Generated made)
    {
        var o = Together(generator, made, old.Colour, Recipes.For(generator, settings, WholeSet));
        o.Name = old.Name;
        o.Colour = old.Colour;
        o.Filament = old.Filament;
        o.Plate = old.Plate;
        o.IsHidden = old.IsHidden;
        o.IsLocked = old.IsLocked;
        o.Rotation = old.Rotation;
        o.Scale = old.Scale;
        Keep(o, o.Recipe!.Origin, Vector3.Transform(old.Recipe?.Origin ?? Vector3.Zero, old.Transform));
        return o;
    }

    /// <summary>
    /// A grouped set's preview while its settings are edited: the parts apart and put together,
    /// on the group's origin, so Turn it can move them.
    /// </summary>
    private static List<SceneObject> Apart(SceneObject group, Generator generator, Generated made)
    {
        var origin = Vector3.Transform(group.Recipe?.Origin ?? Vector3.Zero, group.Transform);
        var parts = Objects(made, assembled: true, _ => group.Colour, part => Recipes.For(generator, generator.Defaults(), part.Role));
        foreach (var o in parts) Keep(o, o.Recipe!.Origin, origin);
        return parts;
    }

    /// <summary>
    /// Moves an object, without turning it, so the point <paramref name="inMesh"/> of its mesh -
    /// the generator's origin - lands at <paramref name="origin"/> on the plate.
    /// </summary>
    private static void Keep(SceneObject o, Vector3 inMesh, Vector3 origin) =>
        o.Position += origin - Vector3.Transform(inMesh, o.Transform);

    /// <summary>
    /// A set made again: each new part where the part with the same role stood, with its name,
    /// colour, filament, turn and scale, and its origin on the old one's. A part the set did not
    /// have before goes beside the rest.
    ///
    /// Placed by the generator's origin rather than by the bounding box, because the box moves
    /// when the part changes size: a box made 5 mm wider, centred where the old one was centred,
    /// would have slid half of that sideways off whatever it was lined up with.
    /// </summary>
    /// <param name="settings">What goes in the new recipes; null for a preview, which keeps none.</param>
    public static List<SceneObject> Remade(
        IReadOnlyList<SceneObject> members, Generator generator, object? settings, Generated made, Func<Vector3> nextColour)
    {
        var unused = members.ToList();
        var produced = new List<SceneObject>();
        var loose = new List<SceneObject>();
        // A part that was alone and comes back as several is a set from now on.
        string? set = members.Select(m => m.Recipe?.Set).FirstOrDefault(s => s is not null)
                      ?? (made.Parts.Count > 1 ? Guid.NewGuid().ToString("N") : null);

        // A set put down as it goes together is made again the same way, and moved as one: every
        // part's origin is the set's, so one place for it keeps the lot together. Each put where
        // its own old part stood, a gear pair made further apart would have come apart.
        var first = made.LaidOut ? null
            : made.Parts.Select(p => members.FirstOrDefault(m => m.Recipe?.Role == p.Role)).FirstOrDefault(m => m is not null);
        Vector3? together = first is null ? null : Vector3.Transform(first.Recipe?.Origin ?? Vector3.Zero, first.Transform);

        // What the set gains is printed where the set is. The glass of a door laid flat went to the first plate, off
        // the door's own, and was left out when that plate was printed.
        int plate = (first ?? members.FirstOrDefault())?.Plate ?? 1;

        for (int i = 0; i < made.Parts.Count; i++)
        {
            var part = made.Parts[i];
            var old = unused.FirstOrDefault(m => m.Recipe?.Role == part.Role)
                      ?? (part.Role is null && unused.Count > 0 ? unused[0] : null);
            // Put down together, a part with nowhere else to go goes where it prints: a window's
            // glass, in its frame. Taken as laid out instead, a part the set gained went beside
            // the rest - the glass of a door made before it was a part of its own, on its edit.
            Matrix4x4? at = made.LaidOut ? null : part.Assembled ?? Matrix4x4.Identity;

            var o = new SceneObject(old?.Name ?? part.Name, at is { } m ? MeshTransform.Transformed(part.Mesh, m) : part.Mesh)
            {
                Colour = old?.Colour ?? part.Colour ?? nextColour(),
                Plate = plate,
                Filament = part.Filament > 0 ? part.Filament : 1,
                Anchors = part.Anchors is not { Count: > 0 } marked ? []
                    : at is { } moved ? marked.Select(a => a.Through(moved)).ToList() : marked.ToList(),

                // Always, so the generator's origin is known through the pivot's move; a preview's
                // is thrown away with it.
                Recipe = Recipes.For(generator, settings ?? generator.Defaults(), part.Role, set)
            }.CentredOn(at is { } shown ? Vector3.Transform(part.Pivot, shown) : part.Pivot);

            if (at is not null)
            {
                if (old is not null)
                {
                    unused.Remove(old);
                    o.Filament = old.Filament;
                    o.Plate = old.Plate;
                    o.IsHidden = old.IsHidden;
                    o.IsLocked = old.IsLocked;
                }

                if (together is { } origin)
                {
                    // Turned and sized as the set stood, every part alike, so it comes back
                    // together and facing the way it faced - a door turned into its wall.
                    o.Rotation = first!.Rotation;
                    o.Scale = first.Scale;
                    Keep(o, o.Recipe!.Origin, origin);
                }
                else loose.Add(o);
            }
            else if (old is not null)
            {
                unused.Remove(old);
                o.Filament = old.Filament;
                o.Plate = old.Plate;
                o.IsHidden = old.IsHidden;
                o.IsLocked = old.IsLocked;
                o.Rotation = old.Rotation;
                o.Scale = old.Scale;
                Keep(o, o.Recipe!.Origin, Vector3.Transform(old.Recipe?.Origin ?? Vector3.Zero, old.Transform));
            }
            else
            {
                loose.Add(o);
            }

            produced.Add(o);
        }

        // Beside everything else in the set, standing on the plate.
        float right = produced.Except(loose).Select(o => o.WorldBounds.Max.X).DefaultIfEmpty(0f).Max();
        foreach (var o in loose)
        {
            Stand(o, new Vector2(right + 5f + o.WorldBounds.Size.X / 2f, 0f));
            right = o.WorldBounds.Max.X;
        }

        return produced;
    }

    /// <summary>Moves an object so the middle of its footprint is at <paramref name="centre"/> and it stands on the plate.</summary>
    private static void Stand(SceneObject o, Vector2 centre)
    {
        var bounds = o.WorldBounds;
        o.Position += new Vector3(centre - new Vector2(bounds.Center.X, bounds.Center.Y), -bounds.Min.Z);
    }

    /// <summary>
    /// Stands a cutter square to a surface at a point on it, its own +Y up the face - or, on a face lying
    /// flat, along +Y: a wall mount's keyholes in the back of a part standing as it stands, slots running up.
    /// </summary>
    private static void Square(SceneObject o, Vector3 at, Vector3 n)
    {
        var up = MathF.Abs(n.Z) > 0.9f ? Vector3.Normalize(Vector3.UnitY - n * n.Y) : Vector3.Normalize(Vector3.UnitZ - n * n.Z);
        var across = Vector3.Cross(up, n);
        o.Rotation = MeshTransform.EulerFrom(new Matrix4x4(
            across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, n.X, n.Y, n.Z, 0, 0, 0, 0, 1));
        o.Position = at;
    }
}
