using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace FastCraft3D.View;

/// <summary>
/// The little of Markdown that models write whatever they are asked - bold, code, headings and
/// bullets - shown as such in a text block. Anything else stays as it was written.
/// </summary>
public static partial class ChatText
{
    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(string), typeof(ChatText), new PropertyMetadata(null, OnChanged));

    public static string? GetOf(TextBlock block) => (string?)block.GetValue(OfProperty);
    public static void SetOf(TextBlock block, string? value) => block.SetValue(OfProperty, value);

    private static readonly FontFamily Fixed = new("Consolas");

    [GeneratedRegex(@"\*\*(?<bold>\S(?:.*?\S)?)\*\*|`(?<code>[^`]+)`")]
    private static partial Regex Marks();

    [GeneratedRegex(@"^(?<in>\s*)[-*+]\s+(?=\S)")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^#{1,6}\s+(?<text>.+?)\s*#*$")]
    private static partial Regex Heading();

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        block.Inlines.Clear();
        bool code = false, first = true;
        foreach (string line in ((string?)e.NewValue ?? "").ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                code = !code;
                continue;
            }
            if (!first) block.Inlines.Add(new LineBreak());
            first = false;

            if (code) block.Inlines.Add(new Run(line) { FontFamily = Fixed });
            else if (Heading().Match(line) is { Success: true } heading)
            {
                var bold = new Bold();
                Add(bold.Inlines, heading.Groups["text"].Value.Replace("**", ""));
                block.Inlines.Add(bold);
            }
            else Add(block.Inlines, Bullet().Replace(line, "${in}\u2022 "));
        }
    }

    private static void Add(InlineCollection to, string line)
    {
        int at = 0;
        foreach (Match mark in Marks().Matches(line))
        {
            if (mark.Index > at) to.Add(new Run(line[at..mark.Index]));
            to.Add(mark.Groups["code"].Success
                ? new Run(mark.Groups["code"].Value) { FontFamily = Fixed }
                : new Bold(new Run(mark.Groups["bold"].Value.Replace("`", ""))));
            at = mark.Index + mark.Length;
        }
        if (at < line.Length) to.Add(new Run(line[at..]));
    }
}
