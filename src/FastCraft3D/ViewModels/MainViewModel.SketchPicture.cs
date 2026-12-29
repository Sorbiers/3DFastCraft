using System.IO;
using System.Numerics;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Drawings;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Geometry.Sketches;
using FastCraft3D.Io;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>A picture as it lies on the plate: its middle, its size in millimetres, and how much of it is seen.</summary>
/// <param name="Png">The picture itself. The same array as long as it is the same picture.</param>
public sealed record PictureOnPlate(byte[] Png, Vector2 At, Vector2 Size, float Opacity);

/// <summary>
/// A picture under a sketch, to draw over: the plan of a home, a logo, a photo of a part. It is put to scale by
/// one length known on it, and what is dark in it can be traced into outlines.
///
/// It stays from one sketch to the next, as the sketch does, and is not kept in the project.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The scales people build models at, for the first at which a picture fits the plate.</summary>
    private static readonly float[] RoundScales =
        [1, 2, 4, 5, 6, 8, 10, 12, 16, 20, 24, 25, 32, 35, 43, 48, 50, 64, 72, 75, 87, 100, 120, 144, 150, 160, 200, 220, 250, 300, 400, 500, 750, 1000];

    private PictureReader.Shown? sketchPicture;
    private Vector2 sketchPictureAt;

    /// <summary>Millimetres on the plate to one sample of the picture as it is read for its ink.</summary>
    private float sketchPicturePer = 1f;
    private float sketchPictureOpacity = 0.6f;
    private bool sketchMovesPicture, sketchSizing;
    private readonly List<Vector2> sizeEnds = [];
    private Vector2? sizePointer;
    private string sketchRealLength = "";
    private float traceDarkness = 0.5f, traceThickest = 40f;

    /// <summary>The thinnest line kept, in samples: with straight lines, and with curves, where it starts at keeping all.</summary>
    private float thinnestStraight = 4f, thinnestCurved = 1f;
    private bool traceCurved, traceShapeOnly;
    private bool traceGuessed;

    /// <summary>The outlines traced from the picture, as they are in the sketch, and as they were put there.</summary>
    private List<List<Vector2>> traced = [], tracedAs = [];
    private CancellationTokenSource? traceWork;
    private ICommand? loadSketchPicture, removeSketchPicture, applySketchSize, traceSketch;

    public ICommand SketchLoadPictureCommand => loadSketchPicture ??= RelayCommand.Simple(() =>
    {
        if (FilePicker.Ask(PictureReader.Filter, "A picture to draw over") is [var file, ..]) LoadSketchPicture(file);
    });

    public ICommand SketchRemovePictureCommand => removeSketchPicture ??= RelayCommand.Simple(() =>
    {
        PutSketchPicture(null);
        SayOfSketch("Took the picture away. What was drawn over it stays.");
    }, () => HasSketchPicture);

    public ICommand SketchApplySizeCommand => applySketchSize ??= RelayCommand.Simple(ApplySketchSize, () => SizeAsked is not null);

    public ICommand SketchTraceCommand => traceSketch ??= RelayCommand.Simple(() => Traced = TracePicture(), () => HasSketchPicture);

    /// <summary>The last picture asked for and the last tracing, to be waited on.</summary>
    internal Task PictureRead { get; private set; } = Task.CompletedTask;
    internal Task Traced { get; private set; } = Task.CompletedTask;

    public bool HasSketchPicture => sketchPicture is not null;
    public string SketchPictureName => sketchPicture?.Name ?? "";

    /// <summary>The picture where it lies; null while there is none, or no sketch to lie under.</summary>
    public PictureOnPlate? SketchPicture =>
        isSketchMode && sketchPicture is { } p ? new(p.Png, sketchPictureAt, PictureSize(p), sketchPictureOpacity) : null;

    private Vector2 PictureSize(PictureReader.Shown p) => new Vector2(p.Ink.Width, p.Ink.Height) * sketchPicturePer;

    public float SketchPictureOpacity
    {
        get => sketchPictureOpacity;
        set
        {
            Set(ref sketchPictureOpacity, float.IsFinite(value) ? Math.Clamp(value, 0.05f, 1f) : 0.6f);
            Raise(nameof(SketchPicture));
        }
    }

    /// <summary>Reads a picture, away from the window since a photo takes a while, and lays it in the middle of the plate.</summary>
    public void LoadSketchPicture(string file) => PictureRead = ReadSketchPicture(file);

    private async Task ReadSketchPicture(string file)
    {
        string name = Path.GetFileName(file);
        SayOfSketch("Reading the picture...");
        try
        {
            var read = await Task.Run(() => PictureReader.Show(file));
            PutSketchPicture(read);
            SayOfSketch("Draw over the picture. To bring it to size, press Set the size; to have it drawn for you, Trace.");
            Status = $"Loaded {name} under the sketch";
        }
        catch (Exception ex)
        {
            string said = $"Could not read {name}: {ex.Message}";
            SayOfSketch(said);
            Warn(said);
        }
    }

    private void PutSketchPicture(PictureReader.Shown? picture)
    {
        traceWork?.Cancel();
        SketchMovesPicture = SketchSizing = false;
        // What was drawn from the last one is drawn, and nothing to do with this one.
        traced = [];
        tracedAs = [];
        traceGuessed = traceRefused = false;

        sketchPicture = picture;
        traceShapeOnly = picture?.Inks.ShapeFirst ?? false;
        sketchPictureAt = Vector2.Zero;
        if (picture is not null)
            sketchPicturePer = 0.9f * MathF.Min(plateWidth / picture.Ink.Width, plateDepth / picture.Ink.Height);
        RaiseSketchPicture();
        RaiseSketch();
    }

    private void RaiseSketchPicture()
    {
        Raise(nameof(HasSketchPicture));
        Raise(nameof(SketchPictureName));
        Raise(nameof(SketchPicture));
        RaiseSize();
        RaiseTrace();
    }

    // --- Where it lies -----------------------------------------------------------------------------

    /// <summary>While on, a drag on the plate moves the picture and draws nothing. Off, it stays where it is.</summary>
    public bool SketchMovesPicture
    {
        get => sketchMovesPicture;
        set
        {
            if (sketchMovesPicture == value || value && !HasSketchPicture) return;
            if (value) SketchMovesFace = SketchSizing = false;
            Set(ref sketchMovesPicture, value);
            sketchCursor = null;
            SayOfSketch(value ? "Drag on the plate to move the picture. Press the button again to draw." : "The picture stays where it is.");
        }
    }

    public Vector2 SketchPictureAt => sketchPictureAt;

    /// <summary>The picture dragged by from where it was, and the outlines traced from it with it.</summary>
    public void DragSketchPicture(Vector2 start, Vector2 from, Vector2 to) => LaySketchPicture(start + to - from, sketchPicturePer);

    private void LaySketchPicture(Vector2 at, float per)
    {
        if (sketchPicture is null || !float.IsFinite(at.X + at.Y + per)) return;
        at = Vector2.Clamp(at, new Vector2(-5000f), new Vector2(5000f));

        float grown = per / sketchPicturePer;
        foreach (var loop in traced.Where(IsInSketch).Concat(tracedAs))
            for (int i = 0; i < loop.Count; i++) loop[i] = at + (loop[i] - sketchPictureAt) * grown;

        (sketchPictureAt, sketchPicturePer) = (at, per);
        Raise(nameof(SketchPicture));
        Raise(nameof(TraceThinnestSaid));
        RaiseSketch();
    }

    private bool IsInSketch(List<Vector2> loop) => sketch.Loops.Any(l => ReferenceEquals(l, loop));

    // --- How large ---------------------------------------------------------------------------------

    /// <summary>
    /// While on, two clicks mark a length on the picture: a dimension printed on a plan, the side of a part. What it
    /// is in the world, and the scale the project is at, then say how large the picture is.
    /// </summary>
    public bool SketchSizing
    {
        get => sketchSizing;
        set
        {
            if (sketchSizing == value || value && !HasSketchPicture) return;
            if (value) SketchMovesFace = SketchMovesPicture = false;
            Set(ref sketchSizing, value);
            sizeEnds.Clear();
            sizePointer = null;
            sketchCursor = null;
            RaiseSize();
            SayOfSketch(value ? "Click one end of something on the picture whose length you know, then the other end." : "Click to place points.");
        }
    }

    /// <summary>A click while the length is being marked. A third one starts again.</summary>
    public void PlaceSizePoint(Vector2 onPlate)
    {
        if (!sketchSizing) return;
        if (sizeEnds.Count == 2) sizeEnds.Clear();
        if (sizeEnds.Count == 1 && Vector2.Distance(sizeEnds[0], onPlate) < sketchPicturePer * 2) return;
        sizeEnds.Add(onPlate);
        sizePointer = null;
        RaiseSize();
        SayOfSketch(sizeEnds.Count == 1 ? "Now the other end." : "Type how long that is in the world, and the scale of the model, then press Apply.");
    }

    public bool HasSizeLine => sizeEnds.Count == 2;

    /// <summary>The length being marked, with a cross at each end; null when none is.</summary>
    public IReadOnlyList<Line2>? SketchSizeLines
    {
        get
        {
            if (!isSketchMode || sketchPicture is not { } p || (sizeEnds.Count == 2 ? null : sizePointer) is var pointer && sizeEnds.Count == 0 && pointer is null) return null;
            var ends = pointer is { } at ? [.. sizeEnds, at] : sizeEnds;
            float arm = PictureSize(p).Length() * 0.012f;
            var lines = new List<Line2>();
            foreach (var end in ends)
            {
                lines.Add(new(end - new Vector2(arm, 0), end + new Vector2(arm, 0)));
                lines.Add(new(end - new Vector2(0, arm), end + new Vector2(0, arm)));
            }
            if (ends.Count == 2) lines.Add(new(ends[0], ends[1]));
            return lines;
        }
    }

    /// <summary>What was marked, as it is in the world: "7.2 m", "23' 6"", or a number in the app's unit.</summary>
    public string SketchRealLength
    {
        get => sketchRealLength;
        set { Set(ref sketchRealLength, value ?? ""); RaiseSize(); }
    }

    /// <summary>Millimetres to a sample as asked for; null while something of it is missing.</summary>
    private float? SizeAsked
    {
        get
        {
            if (!HasSizeLine || RealLength.Read(sketchRealLength, unit.Millimetres) is not { } real) return null;
            float per = (float)(real / modelScale / Vector2.Distance(sizeEnds[0], sizeEnds[1]) * sketchPicturePer);
            float wide = per * Math.Max(sketchPicture!.Ink.Width, sketchPicture.Ink.Height);
            return wide is >= 1f and <= 100000f ? per : null;
        }
    }

    /// <summary>What Apply would do, said before it is pressed: a length read as millimetres and meant as metres is seen here.</summary>
    public string SketchSizeSaid
    {
        get
        {
            if (!HasSizeLine) return "";
            if (RealLength.Read(sketchRealLength, unit.Millimetres) is not { } real) return "A length such as 7.2 m, 720 cm or 23' 6\".";
            if (SizeAsked is not { } per) return "The picture cannot be that size.";

            var size = new Vector2(sketchPicture!.Ink.Width, sketchPicture.Ink.Height) * per;
            string said = $"{real / modelScale:0.##} mm on the plate. The whole picture becomes {size.X:0} x {size.Y:0} mm.";
            if (size.X <= plateWidth && size.Y <= plateDepth) return said;

            float over = MathF.Max(size.X / plateWidth, size.Y / plateDepth) * modelScale;
            return ScaleThatFits(over) is { } fits ? $"{said} That is larger than the plate; at 1:{fits:0} it would fit." : said;
        }
    }

    private void ApplySketchSize()
    {
        if (SizeAsked is not { } per) return;
        LaySketchPicture(sketchPictureAt, per);
        SketchSizing = false;
        var size = PictureSize(sketchPicture!);
        string said = $"The picture is {size.X:0.#} x {size.Y:0.#} mm.";
        SayOfSketch(said);
        Status = said;
    }

    private void RaiseSize()
    {
        Raise(nameof(HasSizeLine));
        Raise(nameof(SketchSizeLines));
        Raise(nameof(SketchSizeSaid));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>The pointer over the picture while it is being moved or measured. False when it is neither, and the sketch has it.</summary>
    private bool PictureTakesPointer(Vector2 onPlate)
    {
        if (!sketchSizing) return sketchMovesPicture;
        if (sizeEnds.Count == 1)
        {
            sizePointer = onPlate;
            Raise(nameof(SketchSizeLines));
        }
        return true;
    }

    /// <summary>Escape: puts down whatever is being done to the picture, before it leaves the sketch.</summary>
    private bool PutPictureDown()
    {
        if (!sketchSizing && !sketchMovesPicture) return false;
        SketchSizing = SketchMovesPicture = false;
        return true;
    }

    // --- Traced ------------------------------------------------------------------------------------

    public bool HasSketchTrace => traced.Any(IsInSketch);

    /// <summary>
    /// The last tracing came to nothing or too much. The sliders are there then as well: they are what can be done
    /// about it, and with nothing traced yet there was nothing to be seen but the refusal.
    /// </summary>
    private bool traceRefused;

    public bool HasTraceSettings => HasSketchPicture && (traceRefused || HasSketchTrace);

    /// <summary>Drawn with a ruler: straight sides, square to one another where they nearly are. For plans and anything else of straight lines.</summary>
    public bool TraceStraight { get => !traceCurved; set { if (value) TraceAs(curved: false); } }

    /// <summary>By the edge as it is, for logos, letters and round shapes.</summary>
    public bool TraceCurved { get => traceCurved; set { if (value) TraceAs(curved: true); } }

    /// <summary>The picture has a see-through background, so there is a shape to take.</summary>
    public bool TraceHasShape => sketchPicture?.Inks.Shape is not null;

    /// <summary>All that is drawn in a cut-out picture as one shape, light and dark alike.</summary>
    public bool TraceShapeOnly
    {
        get => traceShapeOnly;
        set
        {
            if (traceShapeOnly == value) return;
            traceShapeOnly = value;
            // Another picture to all purposes: how dark a line is and how thin are guessed again.
            traceGuessed = false;
            RaiseTrace();
            TraceMeantOtherwise();
        }
    }

    private static Greyscale InkToTrace(PictureReader.Shown picture, bool shape) => shape && picture.Inks.Shape is { } whole ? whole : picture.Inks.Dark;

    private void TraceAs(bool curved)
    {
        if (traceCurved == curved) return;
        traceCurved = curved;
        RaiseTrace();
        TraceMeantOtherwise();
    }

    /// <summary>How dark is a line, from nothing to one. Moved, the picture is traced again.</summary>
    public float TraceDarkness
    {
        get => traceDarkness;
        set
        {
            if (!float.IsFinite(value) || MathF.Abs(value - traceDarkness) < 1e-4f) return;
            Set(ref traceDarkness, Math.Clamp(value, 0.05f, 0.95f));
            TraceMeantOtherwise();
        }
    }

    /// <summary>How thick is a line, in samples of the picture. Moved, the picture is traced again.</summary>
    public float TraceThinnest
    {
        get => traceCurved ? thinnestCurved : thinnestStraight;
        set
        {
            if (!float.IsFinite(value) || MathF.Abs(value - TraceThinnest) < 1e-4f) return;
            value = Math.Clamp(value, 1f, traceThickest);
            if (traceCurved) thinnestCurved = value;
            else thinnestStraight = value;
            Raise(nameof(TraceThinnest));
            Raise(nameof(TraceThinnestSaid));
            TraceMeantOtherwise();
        }
    }

    public float TraceThickest => traceThickest;

    public string TraceThinnestSaid => $"{TraceThinnest * sketchPicturePer:0.0} mm";

    private void RaiseTrace()
    {
        Raise(nameof(HasSketchTrace));
        Raise(nameof(HasTraceSettings));
        Raise(nameof(TraceHasShape));
        Raise(nameof(TraceShapeOnly));
        Raise(nameof(TraceStraight));
        Raise(nameof(TraceCurved));
        Raise(nameof(TraceDarkness));
        Raise(nameof(TraceThickest));
        Raise(nameof(TraceThinnest));
        Raise(nameof(TraceThinnestSaid));
    }

    private void TraceMeantOtherwise()
    {
        if (!HasTraceSettings) return;
        bool touched = traced.Zip(tracedAs).Any(w => !IsInSketch(w.First) || !w.First.SequenceEqual(w.Second));
        if (touched) SayOfSketch("The outlines have been changed by hand, so they are left alone. Press Trace to trace the picture again.");
        else Traced = TracePicture(TimeSpan.FromMilliseconds(120));
    }

    /// <summary>Traces the picture into the sketch, in place of what was traced before.</summary>
    /// <param name="after">How long to wait first: a slider asks many times a second, and only the last is worth doing.</param>
    private async Task TracePicture(TimeSpan after = default)
    {
        if (sketchPicture is not { } picture) return;
        traceWork?.Cancel();
        var work = traceWork = new CancellationTokenSource();
        SketchSizing = SketchMovesPicture = false;
        if (after == TimeSpan.Zero) SayOfSketch("Tracing the picture...");
        var ink = InkToTrace(picture, traceShapeOnly);
        try
        {
            if (after > TimeSpan.Zero) await Task.Delay(after, work.Token);
            if (!traceGuessed)
            {
                var (dark, thin) = await Task.Run(() =>
                {
                    float level = PictureTrace.Threshold(ink);
                    return (level, WallTrace.ThinnestLine(ink, level, work.Token));
                }, work.Token);
                if (work.IsCancellationRequested) return;
                (traceDarkness, thinnestStraight, thinnestCurved, traceThickest, traceGuessed) = (dark, thin, 1f, MathF.Max(24f, thin * 4f), true);
                RaiseTrace();
            }

            var (darkness, thinnest, curved) = (traceDarkness, TraceThinnest, traceCurved);
            var outlines = await Task.Run(() => curved ? WallTrace.Curves(ink, darkness, thinnest, work.Token)
                : WallTrace.Find(ink, darkness, thinnest, work.Token), work.Token);
            if (!work.IsCancellationRequested) DrawTrace(picture, outlines);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Warn($"The picture could not be traced: {ex.Message}");
        }
    }

    private void DrawTrace(PictureReader.Shown picture, List<List<Vector2>> outlines)
    {
        // What was traced before stays then, and its sliders with it, to be moved to where it can be done.
        if (outlines.Count > PictureImport.MostOutlines || outlines.Sum(l => l.Count) > PictureImport.MostPoints)
        {
            const string much = "There is too much detail in it to trace. Raise Thinnest line, or use a cleaner picture.";
            traceRefused = true;
            Raise(nameof(HasTraceSettings));
            SayOfSketch(much);
            Warn(much);
            return;
        }

        var middle = new Vector2(picture.Ink.Width, picture.Ink.Height) / 2f;
        var onPlate = outlines.ConvertAll(l => l.ConvertAll(p => sketchPictureAt + new Vector2(p.X - middle.X, middle.Y - p.Y) * sketchPicturePer));

        sketch.Remove(traced);
        int before = sketch.Loops.Count;
        // To a fifth of a sample: a hair on the picture, whatever size it has been given.
        var (added, leftOut) = sketch.AddOutlines(onPlate, sketchPicturePer * 0.2f);
        traced = sketch.Loops.GetRange(before, added);
        tracedAs = traced.ConvertAll(l => l.ToList());

        traceRefused = added == 0;
        RaiseTrace();
        if (added == 0)
        {
            const string none = "Nothing to trace: it takes dark lines or shapes, no thinner than Thinnest line.";
            SayOfSketch(none);
            Warn(none);
            return;
        }
        SayOfSketch((traceCurved ? $"Traced {added} outline(s). Type a height and press Extrude."
                : $"Traced {added} outline(s). Drag a point to correct them, then type a height and press Extrude.")
            + (leftOut > 0 ? $" {leftOut} left out for crossing what is already drawn." : ""));
    }
}
