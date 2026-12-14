using System.Globalization;
using System.Text.Json.Serialization;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;

namespace FastCraft3D.Web;

/// <summary>
/// A tool's panel as the server describes it, for a client to draw however it likes.
///
/// A client that knows only these kinds of field needs no change when a tool gains a setting, or
/// when there is a new tool. A panel written by hand in every client would, in every client.
/// </summary>
/// <param name="Apply">What its button says. Nothing for a tool that has none of its own here.</param>
/// <param name="Picks">What a click in the view is for: "face", "point", or null when it means nothing to the tool.</param>
/// <param name="Wide">Whether it has too much in it for the bar, and goes at the side.</param>
internal sealed record WebTool(
    string Id, string Title, string Apply, string Summary, string? Picks, bool Ready, bool Wide, IReadOnlyList<WebField> Fields);

/// <param name="Kind">length, angle, number, text, choice, check, radio, slider, button, note or hidden.</param>
/// <param name="Row">Those with the same row, other than nought, belong on one line.</param>
internal sealed record WebField(string Id, string Label, string Kind, object? Value, IReadOnlyList<WebChoice>? Choices = null,
    string? Unit = null, int Row = 0, bool Enabled = true, string? Tip = null, double Min = 0, double Max = 0, double Step = 0)
{
    /// <summary>Takes what a client put in it. Null for one only to be read.</summary>
    [JsonIgnore] public Action<string>? Take { get; init; }
}

internal sealed record WebChoice(string Id, string Label);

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

    private static WebTool Split(MainViewModel model) => new("split", "Split", "Split",
        "Drag the arrows to slide the plane and the rings to tilt it, or click a face to cut along it.", "face", true, false,
        [
            Choice("axis", "Across", model.SplitAxis, [Axis.X, Axis.Y, Axis.Z], a => a.ToString(), v => model.SplitAxis = v),
            Length("offset", "At", model.SplitOffset, v => model.SplitOffset = v),
            Choice("keep", "Keep", model.SplitKeep, [SplitKeep.Both, SplitKeep.Front, SplitKeep.Back],
                k => k switch { SplitKeep.Front => Capital(model.KeepFrontLabel), SplitKeep.Back => Capital(model.KeepBackLabel), _ => "Both" },
                v => model.SplitKeep = v),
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
            }
        ]);

    /// <summary>Lettering, a texture or cladding: one tool underneath, with the fields that go with which it is.</summary>
    private static WebTool Emboss(MainViewModel model)
    {
        var fields = new List<WebField>();
        if (model.UsesText)
        {
            fields.Add(new("text", "Text", "text", model.EmbossText) { Take = v => model.EmbossText = v });
            fields.Add(Choice("font", "Font", model.EmbossFont, model.EmbossFonts, f => f, f => model.EmbossFont = f));
            fields.Add(Check("bold", "Bold", model.EmbossBold, v => model.EmbossBold = v) with { Row = 1 });
            fields.Add(Check("italic", "Italic", model.EmbossItalic, v => model.EmbossItalic = v) with { Row = 1 });
            fields.Add(Length("spacing", "Spacing", model.EmbossSpacing, v => model.EmbossSpacing = v));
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
                Check("x", "X", model.CentreAxisX, v => model.CentreAxisX = v) with { Row = 1 },
                Check("y", "Y", model.CentreAxisY, v => model.CentreAxisY = v) with { Row = 1 },
                Check("z", "Z", model.CentreAxisZ, v => model.CentreAxisZ = v) with { Row = 1 }
            ]);

    private static WebTool Keyholes(MainViewModel model)
    {
        var fields = new List<WebField>
        {
            Number("count", "Keyholes", model.KeyholeCount, v => model.KeyholeCount = (int)v),
            new("layout", "Arranged", "choice", model.KeyholeVertical ? "v" : "h", [new("h", "Horizontal"), new("v", "Vertical")])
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
