using System.Globalization;
using FastCraft3D.Geometry.Engraving;
using FastCraft3D.ViewModels;

namespace FastCraft3D.Web;

/// <summary>
/// A tool's panel as the server describes it, for a client to draw however it likes.
///
/// A client that knows only these kinds of field needs no change when a tool gains a setting, or
/// when there is a new tool. A panel written by hand in every client would, in every client.
/// </summary>
internal sealed record WebTool(
    string Id, string Title, string Apply, string Summary, bool PicksFace, bool Ready, IReadOnlyList<WebField> Fields);

/// <param name="Kind">length, angle, number, choice or check.</param>
internal sealed record WebField(string Id, string Label, string Kind, object Value, IReadOnlyList<WebChoice>? Choices = null);

internal sealed record WebChoice(string Id, string Label);

internal static class WebTools
{
    /// <summary>Null when nothing is in hand, or when what is has no panel here yet.</summary>
    public static WebTool? InHand(MainViewModel model)
    {
        if (model.IsSubtractMode)
            return new WebTool("subtract", "Subtract", "Subtract", model.SubtractSummary, false, model.Scene.Selection.Count >= 2,
            [
                new("tolerance", "Clearance", "length", model.SubtractTolerance),
                new("keep", "Keep the cutter", "check", model.SubtractKeepsCutter)
            ]);

        return model.IsEmbossMode && model.IsTextureTool ? Texture(model) : null;
    }

    private static WebTool Texture(MainViewModel model)
    {
        var fields = new List<WebField>
        {
            new("texture", "Texture", "choice", model.EmbossTexture.ToString(),
                model.EmbossTextures.Select(t => new WebChoice(t.ToString(), TextureOptions.NameOf(t))).ToList()),
            new("pitch", "Pitch", "length", model.EmbossTexturePitch),
            new("groove", "Groove", "length", model.EmbossTextureLine)
        };
        if (model.TextureLeans) fields.Add(new("lean", "Lean", "angle", model.EmbossTextureAngle));
        if (model.TextureHasCourses) fields.Add(new("courses", "Courses", "number", model.EmbossTextureAspect));
        if (model.TextureTilts) fields.Add(new("slope", "Slope", "angle", model.EmbossTextureSlope));
        fields.Add(new("depth", "Depth", "length", model.EmbossDepth));
        fields.Add(new("raised", "Raised", "check", model.EmbossRaised));

        return new WebTool("texture", "Texture", "Apply",
            model.HasEmbossFace ? model.EmbossSummary : "Click the face you want to texture.",
            true, model.HasEmbossFace, fields);
    }

    /// <summary>False when the tool in hand has no such field, or the value is not one it takes.</summary>
    public static bool Set(MainViewModel model, string field, string text)
    {
        bool isNumber = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                        && float.IsFinite(number);
        bool on = text == "true";

        if (model.IsSubtractMode)
        {
            switch (field)
            {
                case "tolerance" when isNumber: model.SubtractTolerance = number; return true;
                case "keep": model.SubtractKeepsCutter = on; return true;
                default: return false;
            }
        }

        if (!model.IsEmbossMode || !model.IsTextureTool) return false;
        switch (field)
        {
            case "texture" when Enum.TryParse(text, out TextureKind kind) && model.EmbossTextures.Contains(kind):
                model.EmbossTexture = kind;
                return true;
            case "pitch" when isNumber: model.EmbossTexturePitch = number; return true;
            case "groove" when isNumber: model.EmbossTextureLine = number; return true;
            case "lean" when isNumber: model.EmbossTextureAngle = number; return true;
            case "courses" when isNumber: model.EmbossTextureAspect = number; return true;
            case "slope" when isNumber: model.EmbossTextureSlope = number; return true;
            case "depth" when isNumber: model.EmbossDepth = number; return true;
            case "raised": model.EmbossRaised = on; return true;
            default: return false;
        }
    }
}
