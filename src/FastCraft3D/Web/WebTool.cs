using System.Globalization;
using System.Numerics;
using System.Text.Json.Serialization;
using FastCraft3D.Geometry.Drawings;
using System.Windows.Input;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Geometry.Sketches;
using FastCraft3D.Model;
using FastCraft3D.Render;
using FastCraft3D.ViewModels;

namespace FastCraft3D.Web;

/// <summary>
/// A tool's panel as the server describes it, for a client to draw however it likes.
///
/// A client that knows only these kinds of field needs no change when a tool gains a setting, or
/// when there is a new tool. A panel written by hand in every client would, in every client.
/// </summary>
/// <param name="Apply">What its button says. Nothing for a tool that has none of its own here.</param>
/// <param name="Picks">What a click in the view is for: "face", "point", "table" for drawing on it, or null when it means nothing to the tool.</param>
/// <param name="Wide">Whether it has too much in it for the bar, and goes at the side.</param>
internal sealed record WebTool(
    string Id, string Title, string Apply, string Summary, string? Picks, bool Ready, bool Wide, IReadOnlyList<WebField> Fields);

/// <param name="Kind">length, angle, number, text, choice, check, radio, slider, button, note or hidden.</param>
/// <param name="Row">Those with the same row, other than nought, belong on one line.</param>
/// <param name="Picture">What is drawn on a check or a radio, as on the app's own: the solid part and the lines, by their names in Icons.xaml without "Pic", or "-" for none.</param>
internal sealed record WebField(string Id, string Label, string Kind, object? Value, IReadOnlyList<WebChoice>? Choices = null,
    string? Unit = null, int Row = 0, bool Enabled = true, string? Tip = null, double Min = 0, double Max = 0, double Step = 0, string? Picture = null)
{
    /// <summary>Takes what a client put in it. Null for one only to be read.</summary>
    [JsonIgnore] public Action<string>? Take { get; init; }
}

internal sealed record WebChoice(string Id, string Label, string? Picture = null);

/// <summary>The tools whose panels are written into the app's window. The rest have one of their own - see WebPanel.</summary>
internal static class WebTools
{
    /// <summary>Null when nothing is in hand, or when what is has no panel here yet.</summary>
    public static WebTool? InHand(MainViewModel model)
    {
        if (model.IsSubtractMode)
            return new("subtract", "Subtract", "Subtract", model.SubtractSummary, null, model.Scene.Selection.Count >= 2, false,
            [
                Length("tolerance", "Clearance", model.SubtractTolerance, v => model.SubtractTolerance = v),
                Check("keep", "Keep the cutter", model.SubtractKeepsCutter, v => model.SubtractKeepsCutter = v)
            ]);
        if (model.IsSplitMode) return Split(model);
        if (model.IsExtrudeMode)
            return new("extrude", "Extrude down", "Extrude", "Everything below the plane goes straight down to the plate.", null, true, false,
                [Length("offset", "Height", model.ExtrudeHeightMillimetres, v => model.ExtrudeHeightMillimetres = v)]);
        if (model.IsMeasureMode)
            return new("measure", "Measure", "", model.MeasureSummary, "point", false, false,
            [
                Check("several", "Several points", model.MeasureMultipoint, v => model.MeasureMultipoint = v),
                Check("legs", "Legs and angles", model.MeasureLegs, v => model.MeasureLegs = v),
                Check("keep", "Keep each", model.MeasureKeep, v => model.MeasureKeep = v),
                new("clear", "Clear", "button", null) { Take = _ => model.ClearMeasureCommand.Execute(null) }
            ]);
        if (model.IsEmbossMode) return Emboss(model);
        if (model.IsLayMode)
            return new("lay", "Place on face", "", "Click the face the part should stand on.", "face", false, false, []);
        if (model.IsPivotMode)
            return new("pivot", "Set pivot", "", "Click the point the part should turn about.", "point", false, false, []);
        if (model.IsAlignFaceMode) return AlignToFace(model);
        if (model.IsCentreFaceMode) return CentreFaces(model);
        if (model.IsSketchMode) return Sketch(model);
        if (model.IsConnectMode)
            return new("connect", "Connect objects", "Connect", model.ConnectSummary, null, model.ApplyConnectCommand.CanExecute(null), true, Connectors(model));
        if (model.IsEngraveMode) return Studs(model);
        if (model.IsSurfaceInfoMode) return Surface(model);
        if (model.IsEditHoleMode) return EditHole(model);
        return model.IsWallMountMode ? Keyholes(model) : null;
    }

    /// <summary>False when the tool in hand has no such field, or the value is not one it takes.</summary>
    public static bool Set(WebTool? tool, string id, string value)
    {
        if (tool?.Fields.FirstOrDefault(f => f.Id == id) is not { Take: { } take, Enabled: true } field) return false;
        if (field.Choices is { } choices && choices.All(c => c.Id != value)) return false;
        take(value);
        return true;
    }

    private static WebTool Split(MainViewModel model) => new("split", model.SplitWithConnectors ? "Split with connectors" : "Split", "Split",
        "Drag the arrows to slide the plane and the rings to tilt it, or click a face to cut along it.", "face", true, model.SplitWithConnectors,
        [
            Choice("axis", "Across", model.SplitAxis, [Axis.X, Axis.Y, Axis.Z], a => a.ToString(), v => model.SplitAxis = v).With("PlaneX Block", "PlaneY Block", "PlaneZ Block"),
            Length("offset", "At", model.SplitOffset, v => model.SplitOffset = v) with
                { Tip = "How far along its own facing the plane sits, from the middle of the plate" },
            // The app's slider, from one end of what is selected to the other.
            Number("slide", "", model.SplitOffset, v => model.SplitOffset = v) with
                { Kind = "slider", Min = model.SplitMinimum, Max = model.SplitMaximum, Step = 0.1 },
            .. model.SplitKeepChoosable ? [Choice("keep", "Keep", model.SplitKeep, [SplitKeep.Both, SplitKeep.Front, SplitKeep.Back],
                k => k switch { SplitKeep.Front => Capital(model.KeepFrontLabel), SplitKeep.Back => Capital(model.KeepBackLabel), _ => "Both" },
                v => model.SplitKeep = v).With(Halves(model))] : (WebField[])[],
            .. model.SplitOffcutApplies && model.SplitKeepChoosable
                ? [Choice("offcut", "Discarded", model.SplitOffcut, [SplitOffcut.Shown, SplitOffcut.Faded, SplitOffcut.Hidden],
                    o => o switch { SplitOffcut.Shown => "Show", SplitOffcut.Faded => "Fade", _ => "Hide" }, v => model.SplitOffcut = v)
                    .With("Whole CutZ", "HalfBottom FadedTop", "HalfBottom HiddenTop")]
                : (WebField[])[],
            .. model.SplitCutFaceApplies
                ? [Check("fills", "Show solid parts as solid", model.SplitFillsCut, v => model.SplitFillsCut = v) with
                    { Tip = "Fills the cut wherever there is material. Off shows only the outer skin, so a solid part looks like an empty shell - for seeing what is inside" }]
                : (WebField[])[],
            Angle("roll", "Turn X", model.SplitRoll, v => model.SplitRoll = v),
            Angle("pitch", "Y", model.SplitPitch, v => model.SplitPitch = v),
            Angle("yaw", "Z", model.SplitYaw, v => model.SplitYaw = v),
            // For a ring being dragged, which turns the plane about the world's axis from where it is:
            // "Y 12.5". The three angles are taken in order, and cannot say that.
            new("turn", "", "hidden", null)
            {
                Take = text =>
                {
                    if (text.Split(' ') is [var about, var by] && Enum.TryParse<Axis>(about, out var axis)
                        && float.TryParse(by, NumberStyles.Float, CultureInfo.InvariantCulture, out float degrees) && float.IsFinite(degrees))
                        model.TurnSplitPlane(axis, degrees);
                }
            },
            .. model.SplitWithConnectors ? Connectors(model) : []
        ]);

    /// <summary>What holds two halves together, for a split and for two parts that stand against each other.</summary>
    private static List<WebField> Connectors(MainViewModel model)
    {
        var fields = new List<WebField>
        {
            new("connectors", "Connectors", "note", "heading"),
            new("style", "Kind", "choice", model.ConnectorsArePins ? "pins" : model.ConnectorsArePegs ? "pegs" : model.ConnectorsAreScrew ? "screw" : "bricks",
                [new("pins", "Separate pins", "Pins PinsBlocks"), new("pegs", "Pegs on one half", "Pegs PegsBlocks"), new("screw", "Screw", "Stud StudBlocks"), new("bricks", "Brick studs", "Bricks BricksBlocks")])
            {
                Take = v =>
                {
                    if (v == "pins") model.ConnectorsArePins = true;
                    else if (v == "pegs") model.ConnectorsArePegs = true;
                    else if (v == "screw") model.ConnectorsAreScrew = true;
                    else model.ConnectorsAreBricks = true;
                }
            }
        };
        if (model.ConnectorsArePegs)
            fields.Add(new("pegs", "Peg shape", "choice", model.ConnectorPegSquare ? "square" : "round", [new("round", "Round", "Round Round"), new("square", "Square", "Square Square")])
                { Take = v => { if (v == "square") model.ConnectorPegSquare = true; else model.ConnectorPegRound = true; } });
        if (model.ConnectorsAreBricks)
        {
            fields.Add(Length("brickfit", "Fit", model.ConnectorBrickFit, v => model.ConnectorBrickFit = v));
            fields.Add(new("bricknote", "Print the Brick fit test from the Library twice to find your Fit.", "note", null));
            return fields;
        }
        fields.Add(new("way", "Direction", "choice", model.ConnectorsVertical ? "v" : model.ConnectorsHorizontal ? "h" : "p",
            [new("p", "Square to cut", "Across TiltedCut"), new("v", "Vertical", "Upright TiltedCut"), new("h", "Horizontal", "Level TiltedCut")])
        {
            Take = v =>
            {
                if (v == "v") model.ConnectorsVertical = true;
                else if (v == "h") model.ConnectorsHorizontal = true;
                else model.ConnectorsPerpendicular = true;
            }
        });
        if (model.ConnectorsCountable) fields.Add(Number("many", "How many", model.ConnectorCount, v => model.ConnectorCount = (int)v));
        fields.Add(Length("across", model.ConnectorSizeLabel, model.ConnectorDiameter, v => model.ConnectorDiameter = v));
        fields.Add(Length("deep", model.ConnectorDepthLabel, model.ConnectorDepth, v => model.ConnectorDepth = v));
        fields.Add(Length("clearance", "Clearance", model.ConnectorClearance, v => model.ConnectorClearance = v));
        if (model.ConnectorsKeepFromEdge) fields.Add(Length("edge", "From edge", model.ConnectorEdgeDistance, v => model.ConnectorEdgeDistance = v));
        return fields;
    }

    private static WebTool Studs(MainViewModel model)
    {
        var fields = new List<WebField>
        {
            new("pattern", "Pattern", "choice", model.EngravePattern.ToString(),
                model.EngravePatterns.Select(p => new WebChoice(p.Kind.ToString(), p.Label)).ToList())
                { Take = v => model.EngravePattern = Enum.Parse<PatternKind>(v) }
        };
        if (model.EngraveDepthApplies) fields.Add(Length("depth", model.EngraveDepthLabel, model.EngraveDepth, v => model.EngraveDepth = v));
        fields.Add(Length("fit", "Fit", model.EngraveStudFit, v => model.EngraveStudFit = v));
        fields.Add(Length("shift", "Shift across", model.EngraveOffsetU, v => model.EngraveOffsetU = v));
        fields.Add(Length("along", "Shift along", model.EngraveOffsetV, v => model.EngraveOffsetV = v));
        if (model.HasEngraveAdvice) fields.Add(new("advice", model.EngraveAdvice, "note", null));
        return new("studs", "Studs", "Apply", model.HasEngraveFace ? model.EngraveSummary : "Click the flat face they go on.", "face",
            model.ApplyEngraveCommand.CanExecute(null), true, fields);
    }

    private static WebTool Surface(MainViewModel model) => new("surface", "Surface", "",
        model.HasSurfaceInfo ? $"Face of {model.SurfaceOf}: {model.SurfaceMeasure}. {model.SurfaceFacing}." : "Click a face on any object.", "face", false, true,
        !model.HasSurfaceInfo ? [] :
        [
            Choice("job", "Do", model.SurfaceJob, Enum.GetValues<SurfaceJob>(), j => j == SurfaceJob.Move ? "Pull / Push" : $"{j}", v => model.SurfaceJob = v)
                .With("PullPush PullPushLines", "Pencil PencilLines", "CloneFace CloneFaceLines", "FewFaces FewFacesLines"),
            .. SurfaceSettings(model),
            Check("details", "Details", model.ShowSurfaceDetails, v => model.ShowSurfaceDetails = v),
            .. !model.ShowSurfaceDetails ? [] : model.SurfaceDetails.Select((f, i) => new WebField($"fact{i}", $"{f.Label}: {f.Value}", "note", null))
        ]);

    private static WebField[] SurfaceSettings(MainViewModel model) => model.SurfaceJob switch
    {
        SurfaceJob.Sketch =>
        [
            new("about", "Lays the face flat on the plate to draw on. What you extrude or revolve goes onto the part.", "note", null),
            Press("sketch", "Sketch", model.SketchSurfaceCommand)
        ],
        SurfaceJob.Clone =>
        [
            new("about", "Makes a thin object in the shape of the face, standing on it.", "note", null),
            Length("thick", "Thickness", model.CloneThickness, v => model.CloneThickness = v),
            Length("grow", "Grow outline", model.CloneGrow, v => model.CloneGrow = v),
            Press("make", "Clone", model.CloneSurfaceCommand)
        ],
        SurfaceJob.Rebuild =>
        [
            new("about", "Lays the face again with as few triangles as its outline needs. The shape stays the same.", "note", null),
            Press("rebuild", "Rebuild face", model.RebuildFaceCommand)
        ],
        _ =>
        [
            new("about", "Pull moves the face out of the part, Push into it.", "note", null),
            Length("by", "Distance", model.MoveSurfaceBy, v => model.MoveSurfaceBy = v),
            Length("grow", "Grow outline", model.MoveSurfaceGrow, v => model.MoveSurfaceGrow = v),
            Press("pull", "Pull", model.PullSurfaceCommand) with { Row = 1 },
            Press("push", "Push", model.PushSurfaceCommand) with { Row = 1 }
        ]
    };

    /// <summary>The face a sketch is on, and where it lies under it.</summary>
    private static IEnumerable<WebField> SketchFace(MainViewModel model) => !model.HasSketchFace ? [] :
    [
        new("on", $"On a face of {model.SketchFaceName}. The green outline is the face; what is extruded or revolved goes onto it.", "note", null),
        Length("facex", "Face X", model.SketchFaceX, v => model.SketchFaceX = v),
        Length("facey", "Face Y", model.SketchFaceY, v => model.SketchFaceY = v),
        Angle("faceturn", "Turn", model.SketchFaceTurn, v => model.SketchFaceTurn = (float)v),
        Press("face90", "Turn 90°", model.TurnSketchFaceCommand) with { Row = 2 },
        Press("facecenter", "Back to center", model.CentreSketchFaceCommand) with { Row = 2 }
    ];

    private static WebTool Sketch(MainViewModel model) => new("sketch", "Sketch", "", model.SketchMessage, "table", false, true,
    [
        .. SketchFace(model),
        new("tool", "Draw", "choice", model.CurrentSketchTool.ToString(),
            new[] { SketchTool.Line, SketchTool.Arc, SketchTool.Curve, SketchTool.Freehand, SketchTool.Rectangle, SketchTool.Circle }
                .Select(k => new WebChoice(k.ToString(), k.ToString(), k switch
                {
                    SketchTool.Rectangle => "Box Box",
                    SketchTool.Circle => "Round Round",
                    _ => $"{k} {k}Lines"
                })).ToList())
        {
            Take = v =>
            {
                switch (Enum.Parse<SketchTool>(v))
                {
                    case SketchTool.Line: model.SketchLine = true; break;
                    case SketchTool.Arc: model.SketchArc = true; break;
                    case SketchTool.Curve: model.SketchCurve = true; break;
                    case SketchTool.Freehand: model.SketchFreehand = true; break;
                    case SketchTool.Rectangle: model.SketchRectangle = true; break;
                    case SketchTool.Circle: model.SketchCircle = true; break;
                }
            }
        },
        new("snap", "Snap", "choice", $"{model.SketchSnapIndex}", [new("0", "Off"), new("1", "0.5 mm"), new("2", "1 mm"), new("3", "5 mm")])
            { Take = v => model.SketchSnapIndex = int.Parse(v, CultureInfo.InvariantCulture) },
        Press("close", "Close outline", model.SketchCloseCommand) with { Row = 1 },
        Press("undo", "Undo", model.SketchUndoCommand) with { Row = 1 },
        Press("clear", "Clear", model.SketchClearCommand) with { Row = 1 },
        new("drawing", "From a drawing", "note", "heading"),
        Length("width", "Width", model.SketchDrawingWidth, v => model.SketchDrawingWidth = v),
        Press("svg", "Load SVG", model.SketchLoadDrawingCommand),
        new("up", "Extrude", "note", "heading"),
        Length("height", "Height", model.SketchHeight, v => model.SketchHeight = v),
        Press("extrude", "Extrude", model.SketchExtrudeCommand),
        new("round", "Revolve", "note", "heading"),
        new("half", "Draw half the outline, to one side of the axis.", "note", null),
        new("axis", "About", "choice", model.RevolveAboutY ? "y" : "x", [new("y", "Y (becomes Z in the scene)"), new("x", "X (stays X in the scene)")])
            { Take = v => { if (v == "y") model.RevolveAboutY = true; else model.RevolveAboutX = true; } },
        Angle("angle", "Angle", model.RevolveAngle, v => model.RevolveAngle = (float)v),
        Number("segments", "Segments", model.RevolveSegments, v => model.RevolveSegments = (int)v),
        Press("revolve", "Revolve", model.SketchRevolveCommand)
    ]);

    /// <summary>How the sketch stands, for the browser drawing it.</summary>
    public static object SketchNow(MainViewModel model)
    {
        var sketch = model.CurrentSketch;
        static float[] At(Vector2 p) => [p.X, p.Y];
        return new
        {
            tool = model.CurrentSketchTool.ToString(),
            loops = sketch.Loops.Select(l => l.Select(At)),
            face = model.SketchFaceLines?.Select(l => new[] { l.A.X, l.A.Y, l.B.X, l.B.Y }),
            surface = model.SketchFaceSurface?.Select(At),
            surfaceColour = Palette.ToHex(model.SketchFaceColour),
            chain = sketch.Chain.Select(At),
            pending = sketch.Pending(model.SketchCursor, model.CurrentSketchTool).Select(s => new[] { s.A.X, s.A.Y, s.B.X, s.B.Y }),
            handles = model.SketchHandles().Select(h => new[] { h.Loop, h.Index, h.At.X, h.At.Y }),
            lengths = model.SketchDimensions().Select(d => new
            {
                from = At(d.From),
                to = At(d.To),
                text = d.Millimetres.ToString("0.##", CultureInfo.InvariantCulture) + " mm"
            }),
            cursor = model.SketchCursor is { } c ? At(c) : null
        };
    }

    /// <summary>
    /// What a tool draws over the parts, as stretches from one point to another: the studs that would
    /// go on a face, and where the connectors would land on a cut.
    /// </summary>
    public static List<float>? Lines(MainViewModel model)
    {
        var lines = new List<float>();
        void Line(Vector3 a, Vector3 b) => lines.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z]);

        if (model.IsEngraveMode && model.EngraveFace is { } face)
        {
            // Off the face by a hair, or it and the lines take turns to be seen.
            Vector3 On(float u, float v) => face.ToLocal(new Vector2(u, v)) + face.Normal * 0.08f;
            var pattern = model.EngravePreview;
            foreach (var r in pattern.Rectangles.Take(2000))
            {
                Line(On(r.MinU, r.MinV), On(r.MaxU, r.MinV));
                Line(On(r.MaxU, r.MinV), On(r.MaxU, r.MaxV));
                Line(On(r.MaxU, r.MaxV), On(r.MinU, r.MaxV));
                Line(On(r.MinU, r.MaxV), On(r.MinU, r.MinV));
            }
            foreach (var ribbon in pattern.Ribbons.Take(1000))
                for (int i = 0; i < ribbon.SegmentCount; i++)
                {
                    var (a, b) = (ribbon.Points[i], ribbon.Points[(i + 1) % ribbon.Points.Count]);
                    Line(On(a.X, a.Y), On(b.X, b.Y));
                }
        }
        else if (model.IsConnectMode || model.IsSplitMode && model.SplitWithConnectors)
        {
            var normal = Vector3.Normalize(model.ConnectorPlane?.Normal ?? model.SplitNormal);
            var across = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
            var up = Vector3.Cross(normal, across);
            foreach (var mark in model.ConnectorMarks())
                for (int i = 0; i < 24; i++)
                {
                    Vector3 Round(int step) => mark.At + (across * MathF.Cos(step * MathF.Tau / 24) + up * MathF.Sin(step * MathF.Tau / 24)) * mark.Radius;
                    Line(Round(i), Round(i + 1));
                }
        }
        // The web a Voronoi cut would leave, while its numbers are being set.
        foreach (var (from, to) in model.VoronoiOutline) Line(from, to);
        return lines.Count > 0 ? lines : null;
    }

    /// <summary>Lettering, a texture or cladding: one tool underneath, with the fields that go with which it is.</summary>
    private static WebTool Emboss(MainViewModel model)
    {
        var fields = new List<WebField>();
        if (model.UsesText)
        {
            fields.Add(new("text", "Text", "text", model.EmbossText) { Take = v => model.EmbossText = v });
            fields.Add(Choice("font", "Font", model.EmbossFont, model.EmbossFonts, f => f, f => model.EmbossFont = f));
            fields.Add(Check("bold", "Bold", model.EmbossBold, v => model.EmbossBold = v) with { Row = 1, Picture = "Bold Bold" });
            fields.Add(Check("italic", "Italic", model.EmbossItalic, v => model.EmbossItalic = v) with { Row = 1, Picture = "Italic Italic" });
            fields.Add(Length("spacing", "Spacing", model.EmbossSpacing, v => model.EmbossSpacing = v));
        }
        if (model.ShowsDrawing)
        {
            fields.Add(Press("drawing", "Drawing...", model.LoadDrawingCommand) with { Row = 3, Tip = "Stamp an SVG drawing, or the dark parts of a picture, instead of text" });
            if (model.HasDrawing)
            {
                fields.Add(Press("usetext", "Use text", model.ClearDrawingCommand) with { Row = 3 });
                fields.Add(new("file", model.SvgName, "note", null));
            }
        }
        if (model.IsPictureDrawing)
        {
            fields.Add(Number("threshold", "Threshold", model.EmbossThreshold, v => model.EmbossThreshold = v) with { Row = 4 });
            fields.Add(Check("ink", "Invert", model.EmbossInvert, v => model.EmbossInvert = v) with { Row = 4 });
            if (model.EmbossHasShape) fields.Add(Check("shape", "Shape only", model.EmbossShapeOnly, v => model.EmbossShapeOnly = v) with { Row = 4 });
        }
        if (model.ChoosesTexture)
            fields.Add(Choice("texture", "Texture", model.EmbossTexture, model.EmbossTextures, TextureOptions.NameOf, v => model.EmbossTexture = v));
        if (model.UsesTexture)
        {
            fields.Add(Length("pitch", "Pitch", model.EmbossTexturePitch, v => model.EmbossTexturePitch = v));
            fields.Add(Length("groove", "Groove", model.EmbossTextureLine, v => model.EmbossTextureLine = v));
            if (model.TextureLeans) fields.Add(Angle("lean", "Lean", model.EmbossTextureAngle, v => model.EmbossTextureAngle = (float)v));
            if (model.TextureHasCourses)
                fields.Add(Number("courses", "Courses", model.EmbossTextureAspect, v => model.EmbossTextureAspect = v) with { Unit = "to 1" });
            if (model.TextureTilts)
            {
                fields.Add(Angle("slope", "Slope", model.EmbossTextureSlope, v => model.EmbossTextureSlope = (float)v));
                fields.Add(Choice("tilt", "Tilt", model.EmbossTextureSlopeWay, model.EmbossTextureSlopeWays, w => w.ToString(), v => model.EmbossTextureSlopeWay = v));
            }
            if (model.TextureRuns) fields.Add(Check("across", "Run the other way", model.EmbossTextureAcross, v => model.EmbossTextureAcross = v));
        }
        if (model.UsesStamp) fields.Add(Length("size", "Height", model.EmbossHeight, v => model.EmbossHeight = v));
        fields.Add(Length("depth", "Depth", model.EmbossDepth, v => model.EmbossDepth = v));

        if (model.NotMasonry)
        {
            fields.Add(Length("bevel", "Bevel", model.EmbossBevel, v => model.EmbossBevel = v));
            fields.Add(Choice("wrap", "Wrap", model.EmbossProjection, model.EmbossProjections, p => p.ToString(), v => model.EmbossProjection = v));
            fields.Add(Length("shift", "Across", model.EmbossAcross, v => model.EmbossAcross = v));
            fields.Add(Length("up", "Up", model.EmbossUp, v => model.EmbossUp = v));
        }
        if (model.CanTakeEveryWall)
            fields.Add(new WebField("allwalls", "All the way round", "button", null,
                Tip: "Every wall round the part, rather than adding them one click at a time") { Take = _ => model.TakeEveryWall() });
        if (model.EmbossTurns) fields.Add(Angle("turn", "Turn", model.EmbossAngle, v => model.EmbossAngle = (float)v));
        if (model.UsesStamp)
        {
            fields.Add(Number("columns", "Repeat", model.EmbossColumns, v => model.EmbossColumns = (int)v) with { Row = 2 });
            fields.Add(Number("rows", "by", model.EmbossRows, v => model.EmbossRows = (int)v) with { Row = 2 });
            fields.Add(Length("gap", "Distance", model.EmbossGap, v => model.EmbossGap = v));
            fields.Add(Check("fill", "Fill the face", model.EmbossFill, v => model.EmbossFill = v));
        }
        if (model.NotMasonry)
        {
            fields.Add(Check("raised", "Raised instead of cut", model.EmbossRaised, v => model.EmbossRaised = v));
            fields.Add(Check("separate", "Keep as its own part", model.EmbossSeparate, v => model.EmbossSeparate = v));
        }

        return new(model.IsTextureTool ? "texture" : model.NotMasonry ? "emboss" : "cladding", model.EmbossTitle, "Apply",
            model.HasEmbossFace ? model.EmbossSummary : "Click the face it goes on.", "face", model.HasEmbossFace, true, fields);
    }

    private static WebTool AlignToFace(MainViewModel model)
    {
        var axes = new[] { Axis.X, Axis.Y, Axis.Z };
        IReadOnlyList<WebChoice> places = [new("Minimum", "Min"), new("Centre", "Center"), new("Maximum", "Max")];

        return new("alignface", "Align to face", "Apply",
            "Click a face on any object, or the wall of a hole, and choose what lines up with it." + Environment.NewLine + model.AlignFaceTargetLabel,
            "face", model.ApplyAlignFaceCommand.CanExecute(null), true,
            [
                new("on", "On the face", "note", "heading"),
                .. axes.Select(a => Place($"on{a}", a, false, [new("None", "Don't move"), .. places])),
                new("of", "Of the selection", "note", "heading"),
                .. axes.Select(a => Place($"of{a}", a, true, places))
            ]);

        WebField Place(string id, Axis axis, bool ofSelection, IReadOnlyList<WebChoice> choices) =>
            new(id, axis.ToString(), "choice", model.AlignFaceModeOf(axis, ofSelection)?.ToString() ?? "None", choices)
            {
                Take = v => model.SetAlignFaceMode(axis, v == "None" ? null : Enum.Parse<AlignMode>(v), ofSelection)
            };
    }

    private static WebTool CentreFaces(MainViewModel model) => new("centreface", "Center face to face", "Apply",
        model.CentreFaceStatusLabel, "face", model.ApplyCentreFaceCommand.CanExecute(null), true,
        model.CentreIsRound
            ?
            [
                Check("parallel", "Make axes parallel", model.CentreTurnParallel, v => model.CentreTurnParallel = v),
                Check("along", "Also center along the axis", model.CentreAlongAxis, v => model.CentreAlongAxis = v)
            ]
            :
            [
                Check("x", "X", model.CentreAxisX, v => model.CentreAxisX = v) with { Row = 1, Picture = "AlongX AlongXLines" },
                Check("y", "Y", model.CentreAxisY, v => model.CentreAxisY = v) with { Row = 1, Picture = "AlongY AlongYLines" },
                Check("z", "Z", model.CentreAxisZ, v => model.CentreAxisZ = v) with { Row = 1, Picture = "AlongZ AlongZLines" }
            ]);

    private static WebTool EditHole(MainViewModel model)
    {
        var fields = new List<WebField>();
        if (model.HasEditHole)
        {
            fields.Add(Length("shift", model.EditHoleAcrossLabel, model.EditHoleAcross, v => model.EditHoleAcross = v));
            fields.Add(Length("up", model.EditHoleUpLabel, model.EditHoleUp, v => model.EditHoleUp = v));
            if (model.EditHoleIsRound) fields.Add(Length("diameter", "Diameter", model.EditHoleDiameter, v => model.EditHoleDiameter = v));
            fields.Add(new("remove", "Remove hole", "button", null) { Take = _ => model.RemoveEditHoleCommand.Execute(null) });
        }

        return new("edithole", "Edit hole", "Apply", model.EditHoleSummary, "face", model.ApplyEditHoleCommand.CanExecute(null), true, fields);
    }

    private static WebTool Keyholes(MainViewModel model)
    {
        var fields = new List<WebField>
        {
            Number("count", "Keyholes", model.KeyholeCount, v => model.KeyholeCount = (int)v),
            new("layout", "Arranged", "choice", model.KeyholeVertical ? "v" : "h", [new("h", "Horizontal", "SideBySide SideBySide"), new("v", "Vertical", "OneAbove OneAbove")])
                { Take = v => model.KeyholeVertical = v == "v" },
            Length("apart", "Apart", model.KeyholeApart, v => model.KeyholeApart = v),
            Length("slot", "Slot", model.KeyholeSlot, v => model.KeyholeSlot = v),
            Length("lip", "Lip", model.KeyholeLip, v => model.KeyholeLip = v),
            Length("headroom", "Headroom", model.KeyholeHeadRoom, v => model.KeyholeHeadRoom = v),
            Length("shift", "Across", model.KeyholeAcross, v => model.KeyholeAcross = v),
            Length("up", "Up", model.KeyholeUp, v => model.KeyholeUp = v),
            Angle("turn", "Turn", model.KeyholeTurn, v => model.KeyholeTurn = (float)v),
            Check("studs", "Printed wall studs", model.KeyholeStuds, v => model.KeyholeStuds = v)
        };
        if (model.KeyholeStuds) fields.Add(Length("wallscrew", "Wall screw", model.KeyholeWallScrew, v => model.KeyholeWallScrew = v));
        else
        {
            fields.Add(Length("head", "Screw head", model.KeyholeHead, v => model.KeyholeHead = v));
            fields.Add(Length("shank", "Screw shank", model.KeyholeShank, v => model.KeyholeShank = v));
        }
        fields.Add(Check("template", "Drilling template", model.KeyholeTemplate, v => model.KeyholeTemplate = v));

        return new("keyhole", "Keyhole", "Apply", model.WallMountSummary, "face", model.ApplyWallMountCommand.CanExecute(null), true, fields);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static WebField Length(string id, string label, float value, Action<float> take) =>
        Number(id, label, value, take) with { Kind = "length", Unit = "mm" };

    private static WebField Angle(string id, string label, double value, Action<double> take) =>
        Number(id, label, (float)value, v => take(v)) with { Kind = "angle", Unit = "deg" };

    private static WebField Number(string id, string label, float value, Action<float> take) => new(id, label, "number", value)
    {
        Take = text =>
        {
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number)) take(number);
        }
    };

    private static WebField Press(string id, string label, ICommand command) =>
        new(id, label, "button", null, Enabled: command.CanExecute(null)) { Take = _ => command.Execute(null) };

    /// <summary>A picture for each of a field's choices, in their order.</summary>
    private static WebField With(this WebField field, params string[] pictures) =>
        field with { Choices = [.. field.Choices!.Zip(pictures, (choice, picture) => choice with { Picture = picture })] };

    /// <summary>Both halves, then the one in front of the plane and the one behind, as they lie now.</summary>
    private static string[] Halves(MainViewModel model)
    {
        string front = Capital(model.KeepFrontLabel), back = Capital(model.KeepBackLabel);
        string cut = front is "Left" or "Right" ? "CutX" : front is "Front" or "Back" ? "CutY" : "CutZ";
        return [$"Whole {cut}", $"Half{front} Half{front}Lines", $"Half{back} Half{back}Lines"];
    }

    private static WebField Check(string id, string label, bool value, Action<bool> take) =>
        new(id, label, "check", value) { Take = v => take(v == "true") };

    private static WebField Choice<T>(string id, string label, T value, IReadOnlyList<T> all, Func<T, string> name, Action<T> take) where T : notnull =>
        new(id, label, "choice", value.ToString(), all.Select(a => new WebChoice(a.ToString()!, name(a))).ToList())
        {
            Take = text =>
            {
                foreach (var one in all)
                    if (one.ToString() == text)
                    {
                        take(one);
                        return;
                    }
            }
        };
}

/// <summary>What the Blueprint window offers, as a browser asks for it: the app's own options, one for one.</summary>
internal sealed record WebBlueprint(bool Parts, string Title, int Paper, bool Landscape, bool ThirdAngle, bool Hidden, bool Dimensions, bool Every,
    bool Isometric, bool Fill, bool HideSmall, bool HideOverlaps, string ScaleFormat, int Page, double Dpi, string? Language = null,
    bool Eskd = false, IReadOnlyDictionary<SheetField, string>? Texts = null);
