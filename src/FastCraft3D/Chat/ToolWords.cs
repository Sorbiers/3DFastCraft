using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FastCraft3D.Chat;

/// <summary>What a tool call does, in words for somebody who has never seen one.</summary>
internal static class ToolWords
{
    public static string Of(string tool, string arguments)
    {
        var given = SceneTools.Parsed(arguments) ?? [];
        string Word(string name) => given[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? ((string)v!).Trim() : "";
        int Many(string name) => given[name] is JsonArray list ? list.Count : 0;

        return tool switch
        {
            "get_scene" => "Look at the scene",
            "view" => "Look at the model",
            "check" => "Check the part",
            "distance" => "Measure a distance",
            "faces" => "List the faces",
            "library" => "Search the Library",
            "part_settings" => $"Read the settings of {Named(Word("part"))}",
            "make" => $"Make {Named(Word("part"))}",
            "add_shapes" => Many("shapes") is var n and > 1 ? $"Add {n} shapes" : "Add a shape",
            "select" => Many("ids") == 0 ? "Select nothing" : "Select",
            "set_object" => Changes(given),
            "get_tool" => "Read the tool's panel",
            "set_field" => Word("field") is { Length: > 0 } field ? $"Set {field}" : "Set a setting",
            "click" => "Click a face",
            "batch" => $"{Many("steps")} steps together",
            "run" => Command(Word("command"), Word("argument")),
            "use_tool" => Command(Word("command"), ""),
            _ => tool.Replace('_', ' '),
        };
    }

    private static string Changes(JsonObject given)
    {
        var what = new[] { ("position", "move"), ("rotation", "turn"), ("size", "resize"), ("name", "rename"), ("colour", "color"), ("hidden", "hide or show"), ("locked", "lock or unlock"), ("plate", "set the plate"), ("filament", "set the filament") }
            .Where(w => given[w.Item1] is not null).Select(w => w.Item2).ToList();
        return what.Count == 0 ? "Change the part" : Capital(string.Join(", ", what));
    }

    private static string Command(string command, string argument) => command.ToLowerInvariant() switch
    {
        "" => "Run a command",
        "insert" => $"Insert {argument}",
        "boolean" => argument.Equals("Intersect", StringComparison.OrdinalIgnoreCase) ? "Intersect" : "Union",
        "settle" => "Drop to the plate",
        "colour" => "Set the color",
        "fillup" => "Fill up",
        "mould" => "Mold",
        "edithole" => "Edit hole",
        "splitfit" => "Split to fit",
        "fitcheck" => "Fit check",
        "selectall" => "Select all",
        "lay" => "Place on face",
        "alignface" => "Align to face",
        "centreface" => "Center face to face",
        "pivotcentre" => "Center the pivot",
        "kitsprue" or "sprue" => "Kit sprue",
        "cornertabs" => "Corner tabs",
        "printable" => "Make printable",
        "apply" => "Apply",
        "cancel" => "Cancel the tool",
        _ => Capital(command.ToLowerInvariant()),
    };

    /// <summary>A Library part by its title: "box.lidded" says little.</summary>
    private static string Named(string id) => Web.WebSession.Library.FirstOrDefault(g => g.Id == id)?.Title ?? (id.Length > 0 ? id : "a part");

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
}
