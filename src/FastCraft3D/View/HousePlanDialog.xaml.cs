using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Buildings;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Io;
using FastCraft3D.ViewModels;
using Window = System.Windows.Window;

namespace FastCraft3D.View;

/// <summary>What the last house was made to, for the next to start from. Lengths of the house in its own millimetres.</summary>
/// <param name="Floor">On the model; nought for none.</param>
/// <param name="Styles">What the windows and the doors are like; null for plain ones.</param>
public sealed record HouseOptions(HouseHeights Heights, float WidestDoor, float Floor, HouseFilling Filling = HouseFilling.InPlace, bool Glass = true,
    HouseStyles? Styles = null)
{
    public static HouseOptions Default { get; } = new(HouseHeights.Default, 1300f, 2f);
}

/// <summary>A house as it goes on the plate, with what it was made to.</summary>
/// <param name="LeftOpen">How many openings were too small for a door or a window.</param>
/// <param name="HasNoFloor">A floor was asked for and there is none, since the walls close round no room.</param>
public sealed record HouseMade(Mesh House, IReadOnlyList<HouseFitting> Fittings, int LeftOpen, bool HasNoFloor, HouseOptions Options, float Scale, string Name)
{
    /// <summary>Takes a while. Throws a <see cref="Refusal"/> saying why where nothing can be made.</summary>
    public static HouseMade Of(HousePlan plan, HouseOptions asked, float scale, Printer printer, string name)
    {
        int left = 0;
        // The doors and windows first: the wall round an arched one is part of the house.
        List<HouseFitting> fitted = asked.Filling == HouseFilling.None ? []
            : plan.Fit(scale, asked.Heights, asked.Floor > 0f && plan.HasRooms ? asked.Floor : 0f, printer, asked.Glass, asked.Filling == HouseFilling.Flat, out left, asked.Styles);
        var house = plan.Build(scale, asked.Heights, asked.Floor, out bool open, fitted);
        return new HouseMade(house, fitted, left, open, asked, scale, name);
    }
}

/// <summary>What has a type of its own in a house.</summary>
public enum HousePart { Window, OutsideDoor, InsideDoor }

/// <summary>
/// A floor plan made into a house: the plan with the walls, doors and windows found on it, each of which a click
/// makes something else, beside how high and how large it is all to be.
/// </summary>
public partial class HousePlanDialog : Window
{
    private readonly (float Width, float Depth) plate;
    private readonly IReadOnlyList<string> scales;
    private readonly Printer printer;
    private HousePlan plan;
    private HouseStyles styles;
    private int drawing;
    private CancellationTokenSource? work;
    private bool loading = true, ownScale, building;

    /// <param name="scale">The project's: 50 for 1:50. At 1:1, which no house is built at, one that fits the plate is chosen.</param>
    public HousePlanDialog(PictureReader.Shown picture, HouseOptions start, float scale, IReadOnlyList<string> scales, (float Width, float Depth) plate, Printer printer)
    {
        (this.plate, this.scales, this.printer) = (plate, [.. scales.Select(Lang.Of)], printer);
        InitializeComponent();
        DoorSwatch.Background = PlanView.BrushOf(OpeningKind.Door);
        WindowSwatch.Background = PlanView.BrushOf(OpeningKind.Window);
        OpenSwatch.Background = PlanView.BrushOf(OpeningKind.Open);
        WallSwatch.Background = PlanView.BrushOf(OpeningKind.Wall);

        WallBox.Text = Said(start.Heights.Wall);
        DoorBox.Text = Said(start.Heights.Door);
        SillBox.Text = Said(start.Heights.Sill);
        WindowBox.Text = Said(start.Heights.Window);
        WidestBox.Text = Said(start.WidestDoor);
        FloorCheck.IsChecked = start.Floor > 0f;
        FloorBox.Put(start.Floor > 0f ? start.Floor : HouseOptions.Default.Floor);
        FloorRow.Visibility = start.Floor > 0f ? Visibility.Visible : Visibility.Collapsed;
        styles = start.Styles ?? HouseStyles.Plain;
        FillBox.SelectedIndex = (int)start.Filling;
        StylePart.Visibility = start.Filling == HouseFilling.None ? Visibility.Collapsed : Visibility.Visible;
        GlassCheck.IsChecked = start.Glass;
        GlassCheck.Visibility = start.Filling == HouseFilling.None ? Visibility.Collapsed : Visibility.Visible;
        ScaleBox.ItemsSource = scales;
        ownScale = scale > 1.001f;
        if (ownScale) PutScale(scale);
        ScaleBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => ScaleTyped()));
        ScaleBox.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(ScaleTyped);

        Plan.Clicked += opening =>
        {
            plan.Change(opening);
            Tell();
        };
        Plan.Marked += Measured;
        Closed += (_, _) => work?.Cancel();
        loading = false;
        plan = null!;
        Take(picture);
    }

    /// <summary>The house, once it has been added.</summary>
    public HouseMade? Made { get; private set; }

    private string name = "";

    /// <summary>The last search or the last build, to be waited on.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;
    internal HousePlan Shown => plan;

    // --- The picture and what is found in it --------------------------------------------------------

    private void Take(PictureReader.Shown picture)
    {
        plan = new HousePlan(picture.Ink) { WidestDoor = Length(WidestBox) ?? HouseOptions.Default.WidestDoor };
        name = Path.GetFileNameWithoutExtension(picture.Name);
        NameText.Text = picture.Name;
        MeasureCheck.IsChecked = false;

        var copy = new BitmapImage();
        copy.BeginInit();
        copy.CacheOption = BitmapCacheOption.OnLoad;
        copy.StreamSource = new MemoryStream(picture.Png);
        copy.EndInit();
        copy.Freeze();
        Plan.Show(copy, plan);
        Work = Look(null, null, TimeSpan.Zero);
    }

    private async void OnChoose(object sender, RoutedEventArgs e)
    {
        if (FilePicker.Ask(PictureReader.Filter, "A picture of a floor plan") is not [var file, ..]) return;
        try
        {
            Take(await Task.Run(() => PictureReader.Show(file)));
        }
        catch (Exception ex)
        {
            NoteText.Text = $"Could not read {Path.GetFileName(file)}: {ex.Message}";
        }
    }

    private async Task Look(float? dark, float? thinnest, TimeSpan after)
    {
        work?.Cancel();
        var mine = work = new CancellationTokenSource();
        var its = plan;
        FoundText.Text = "Looking for the walls...";
        AddButton.IsEnabled = false;
        try
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, mine.Token);
            var found = await Task.Run(() => HousePlan.Look(its.Ink, dark, thinnest, mine.Token), mine.Token);
            if (mine.IsCancellationRequested || !ReferenceEquals(its, plan)) return;

            plan.Take(found);
            loading = true;
            if (thinnest is null) ThinnestSlider.Maximum = Math.Max(24, found.Thinnest * 4);
            ThinnestSlider.Value = found.Thinnest;
            DarkSlider.Value = found.Dark;
            loading = false;
            Plan.InvalidateVisual();
            Tell();
            // Next to nothing found, or a thumbnail: what would do better is said without being asked for.
            if (found.Walls.Count == 0 || found.Openings.Count == 0 || Math.Max(its.Ink.Width, its.Ink.Height) < 600) TipsPart.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            FoundText.Text = $"The walls could not be found: {ex.Message}";
        }
    }

    private void OnSlide(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading || plan?.Now is null) return;
        Work = Look((float)DarkSlider.Value, (float)ThinnestSlider.Value, TimeSpan.FromMilliseconds(120));
    }

    private void OnTips(object sender, RoutedEventArgs e) =>
        TipsPart.Visibility = TipsPart.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    // --- Size ----------------------------------------------------------------------------------------

    private void OnMeasuring(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        Plan.Measuring = MeasureCheck.IsChecked == true;
        LengthRow.Visibility = Visibility.Collapsed;
        Hint();
    }

    private void Measured()
    {
        LengthRow.Visibility = Plan.Marks.Count == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (Plan.Marks.Count == 2)
        {
            // What it comes to now, to be corrected: with a guess that is near, that says which way to go.
            loading = true;
            LengthBox.Text = Said(System.Numerics.Vector2.Distance(Plan.Marks[0], Plan.Marks[1]) * plan.PerSample);
            loading = false;
            LengthBox.Focus();
            LengthBox.SelectAll();
        }
        Hint();
    }

    private void OnLengthTyped(object sender, TextChangedEventArgs e)
    {
        if (loading || Plan.Marks.Count != 2 || Length(LengthBox) is not { } real) return;
        plan.Measure(Plan.Marks[0], Plan.Marks[1], real);
        Plan.InvalidateVisual();
        Tell();
    }

    private void ScaleTyped()
    {
        if (loading) return;
        ownScale = true;
        Tell();
    }

    private void PutScale(float scale)
    {
        bool was = loading;
        loading = true;
        ScaleBox.Text = scales.FirstOrDefault(s => ScaleOf(s) == scale) ?? scale.ToString("0.##", CultureInfo.CurrentCulture);
        loading = was;
    }

    private static float? ScaleOf(string? text)
    {
        if (text is null) return null;
        int bracket = text.IndexOf('(');
        if (bracket >= 0) text = text[..bracket];
        return (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out float scale)
                || float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale)) && scale >= 1f && scale <= 5000f ? scale : null;
    }

    // --- Lengths of the house ------------------------------------------------------------------------

    /// <summary>In metres, or in feet for who works in inches: nobody says how high a ceiling is in millimetres.</summary>
    private static MeasureUnit.Big Real => LengthConverter.Unit.Real;

    private static string Said(float millimetres) =>
        $"{(millimetres / Real.Millimetres).ToString("0.##", CultureInfo.CurrentCulture)} {Real.Label}";

    private static float? Length(TextBox box) =>
        box.Text.Trim() is "0" or "0 m" or "0 ft" ? 0f : (float?)RealLength.Read(box.Text, Real.Millimetres);

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        if (loading || plan is null) return;
        if (Length(WidestBox) is { } widest) plan.WidestDoor = widest;
        Plan.InvalidateVisual();
        Tell();
    }

    private void OnFloor(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        FloorRow.Visibility = FloorCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Tell();
    }

    private void OnFill(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        GlassCheck.Visibility = StylePart.Visibility = FillBox.SelectedIndex == (int)HouseFilling.None ? Visibility.Collapsed : Visibility.Visible;
        Tell();
    }

    /// <summary>What has been asked for; null while something of it cannot be read.</summary>
    private HouseOptions? Asked()
    {
        if (Length(WallBox) is not (> 0f and var wall) || Length(DoorBox) is not (> 0f and var door) || Length(SillBox) is not { } sill
            || Length(WindowBox) is not (> 0f and var window) || Length(WidestBox) is not { } widest) return null;
        float floor = 0f;
        if (FloorCheck.IsChecked == true && (!FloorBox.TryRead(out floor) || floor is < 0.1f or > 50f)) return null;
        return new HouseOptions(new HouseHeights(wall, door, sill, window), widest, floor, (HouseFilling)Math.Max(0, FillBox.SelectedIndex), GlassCheck.IsChecked == true, styles);
    }

    // --- What it comes to ------------------------------------------------------------------------------

    private void Hint() => HintText.Text =
        !Plan.Measuring ? "Click a door or a window to make it something else. The wheel zooms, and the right button drags the plan."
        : Plan.Marks.Count == 1 ? "Now the other end."
        : Plan.Marks.Count == 2 ? "Type how long that is in the real house."
        : "Click one end of something on the plan whose length you know, then the other end.";

    private void Tell()
    {
        if (building || plan?.Now is not { } found) return;
        Hint();
        NoteText.Text = "";
        if (found.Walls.Count == 0)
        {
            FoundText.Text = "No walls found: they have to be thick, filled lines.";
            SizeText.Text = "";
            AddButton.IsEnabled = false;
            return;
        }

        var kinds = plan.Openings().Select(o => o.Kind).ToList();
        FoundText.Text = $"Doors: {kinds.Count(k => k == OpeningKind.Door)}. Windows: {kinds.Count(k => k == OpeningKind.Window)}.";

        var size = plan.Size;
        float over = MathF.Max(size.X / plate.Width, size.Y / plate.Depth);
        if (!ownScale) PutScale(MainViewModel.ScaleThatFits(over) ?? 100f);

        var asked = Asked();
        var scale = ScaleOf(ScaleBox.Text);
        AddButton.IsEnabled = asked is not null && scale is not null;
        if (asked is null || scale is not { } by)
        {
            SizeText.Text = "Some of the numbers cannot be read.";
            return;
        }

        SizeText.Text = $"{size.X / by:0} x {size.Y / by:0} x {asked.Heights.Wall / by + asked.Floor:0} mm on the plate.";
        var notes = new List<string>();
        if (over > by + 0.001f && MainViewModel.ScaleThatFits(over) is { } fits) notes.Add(Lang.Of($"That is larger than the plate; at 1:{fits:0} it would fit."));
        if (!plan.IsMeasured) notes.Add(Lang.Of(plan.IsGuessed ? "The size is guessed from the width of the doors. Measure something on the plan to be sure." : "The size is not known. Measure something on the plan."));
        NoteText.Text = string.Join(Environment.NewLine, notes);
        Styles = DrawStyles(by, asked);
    }

    // --- What the doors and windows are like -----------------------------------------------------------

    /// <summary>The last drawing of them, to be waited on.</summary>
    internal Task Styles { get; private set; } = Task.CompletedTask;

    /// <summary>Draws a window and the two doors, each of the size most of them here are, once the numbers have stopped moving.</summary>
    private async Task DrawStyles(float scale, HouseOptions asked)
    {
        int mine = ++drawing;
        if (asked.Filling == HouseFilling.None) return;
        var its = plan;
        try
        {
            await Task.Delay(120);
            if (mine != drawing || !ReferenceEquals(its, plan)) return;
            var kinds = Enum.GetValues<HousePart>().Select(p => (Part: p, Settings: Typical(p, scale, asked))).ToList();
            var fronts = await Task.Run(() => kinds.ConvertAll(k => k.Settings is null ? null : Front.Of(Of(k.Part), k.Settings, printer)));
            if (mine != drawing) return;
            for (int i = 0; i < kinds.Count; i++)
            {
                var (room, view) = kinds[i].Part switch
                {
                    HousePart.Window => (WindowPart, WindowFront),
                    HousePart.OutsideDoor => (OutsidePart, OutsideFront),
                    _ => (InsidePart, InsideFront)
                };
                view.Show(fronts[i], Units_, scale);
                room.IsEnabled = kinds[i].Settings is not null;
            }
        }
        catch (Exception)
        {
            // Pictures only: Add says what is wrong, if anything is.
        }
    }

    private static DisplayUnit Units_ => new(LengthConverter.Unit.Label, LengthConverter.Unit.Millimetres);

    private static Generator Of(HousePart part) => part == HousePart.Window ? new FastCraft3D.Generators.Buildings.Window() : new Door();

    private object? Typical(HousePart part, float scale, HouseOptions asked) => part switch
    {
        HousePart.Window => plan.Typical(OpeningKind.Window, true, scale, asked.Heights, printer, asked.Glass, styles.Windows),
        HousePart.OutsideDoor => plan.Typical(OpeningKind.Door, true, scale, asked.Heights, printer, true, styles.OutsideDoors),
        _ => plan.Typical(OpeningKind.Door, false, scale, asked.Heights, printer, true, styles.InsideDoors)
    };

    private void OnWindowType(object sender, RoutedEventArgs e) => ChooseStyle(HousePart.Window);
    private void OnOutsideDoorType(object sender, RoutedEventArgs e) => ChooseStyle(HousePart.OutsideDoor);
    private void OnInsideDoorType(object sender, RoutedEventArgs e) => ChooseStyle(HousePart.InsideDoor);

    private void ChooseStyle(HousePart part)
    {
        if (StyleDialog(part) is not { } dialog) return;
        dialog.Owner = this;
        if (dialog.ShowDialog() == true && dialog.Result is { } chosen) Take(part, chosen);
    }

    /// <summary>The Library's settings, opened on what one of them is now; null while there is none to open them on.</summary>
    internal PartStyleDialog? StyleDialog(HousePart part)
    {
        if (Asked() is not { } asked || ScaleOf(ScaleBox.Text) is not { } scale || Typical(part, scale, asked) is not { } start) return null;
        return new PartStyleDialog(Of(part), start, new GeneratorContext(printer, Units_, plate.Width, plate.Depth, LibraryMemory.Shared, scale), part switch
        {
            HousePart.Window => "For all the windows of the house. Each takes its width and height from its own opening.",
            HousePart.OutsideDoor => "For the doors in the outside walls. Each takes its width and height from its own opening.",
            _ => "For the doors inside the house. Each takes its width and height from its own opening."
        });
    }

    internal void Take(HousePart part, object chosen)
    {
        if (ScaleOf(ScaleBox.Text) is not { } scale) return;
        var style = new HouseStyle(chosen, scale);
        styles = part switch
        {
            HousePart.Window => styles with { Windows = style },
            HousePart.OutsideDoor => styles with { OutsideDoors = style },
            _ => styles with { InsideDoors = style }
        };
        if (part == HousePart.Window)
        {
            loading = true;
            GlassCheck.IsChecked = chosen is FastCraft3D.Generators.Buildings.Window.Settings { Glass: true };
            loading = false;
        }
        Tell();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => Work = Build();

    private async Task Build()
    {
        if (building || Asked() is not { } asked || ScaleOf(ScaleBox.Text) is not { } scale) return;
        building = true;
        IsEnabled = false;
        FoundText.Text = "Building the house...";
        try
        {
            var its = plan;
            Made = await Task.Run(() => HouseMade.Of(its, asked, scale, printer, name));
            if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) DialogResult = true;
        }
        catch (Exception ex)
        {
            building = false;
            Tell();
            NoteText.Text = $"The house could not be built: {ex.Message}";
        }
        finally
        {
            building = false;
            IsEnabled = true;
        }
    }
}
