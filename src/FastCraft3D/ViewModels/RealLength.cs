using System.Globalization;
using System.Text.RegularExpressions;

namespace FastCraft3D.ViewModels;

/// <summary>
/// A length written as it is on a drawing: 7.2 m, 720 cm, 23' 6", 15' 4 1/2", 23 ft 6 in. A number with nothing
/// after it is in the unit the app is set to, or in inches when it comes after feet.
/// </summary>
public static partial class RealLength
{
    [GeneratedRegex("""\G\s*(?<whole>\d+(?:[.,]\d+)?)(?:\s+(?<top>\d+)/(?<bottom>\d+)|/(?<under>\d+))?\s*(?<unit>mm|cm|m|мм|см|м|feet|foot|ft|inches|inch|in|''|['’′]|["”″])?(?![\p{L}])""", RegexOptions.IgnoreCase)]
    private static partial Regex Part();

    /// <summary>Its length in millimetres, or null when it is not one.</summary>
    public static double? Read(string? text, double unit = 1)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();

        double total = 0;
        int at = 0;
        bool feet = false;
        for (int parts = 0; at < text.Length; parts++)
        {
            var part = Part().Match(text, at);
            if (!part.Success || part.Length == 0) return null;

            double value = Number(part, "whole");
            if (part.Groups["top"].Success) value += Number(part, "top") / Number(part, "bottom");
            else if (part.Groups["under"].Success) value /= Number(part, "under");

            string name = part.Groups["unit"].Value.ToLowerInvariant();
            double? each = name switch
            {
                "mm" or "мм" => 1,
                "cm" or "см" => 10,
                "m" or "м" => 1000,
                "feet" or "foot" or "ft" or "'" or "’" or "′" => 304.8,
                "" => null,
                _ => 25.4
            };
            // One bare number is in the app's unit; after others it says nothing, unless they were feet.
            if (each is null && parts > 0 && !feet) return null;

            total += value * (each ?? (feet ? 25.4 : unit));
            feet = each == 304.8;
            at = part.Index + part.Length;
        }
        return double.IsFinite(total) && total > 0 ? total : null;
    }

    private static double Number(Match part, string group) =>
        double.Parse(part.Groups[group].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
}
