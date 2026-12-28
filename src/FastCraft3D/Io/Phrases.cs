using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FastCraft3D.Io;

/// <summary>
/// One language: what each English phrase of the app is in it, from a file of plain JSON.
///
/// The English is the key, so there are no names to invent and look up, and a phrase nobody has
/// translated yet is shown as it was written. A phrase the app fills in has {0}, {1} for what it
/// puts there - "Deleted {0} objects" - and is found by its shape, so nothing in the code that puts
/// it together has to know of languages. In the translation {0} is the same words again, and {0:t}
/// those words translated in their turn.
///
/// Where one English word is two in another language, "Back" the side and "Back" the way, the key
/// has the meaning after a bar: "Back|side". See <c>Lang.As</c>.
/// </summary>
public sealed partial class Phrases
{
    private const int MostKept = 4000;

    private readonly Dictionary<string, string> whole = new(StringComparer.Ordinal);
    private readonly List<Shape> shapes = [];
    private readonly Dictionary<string, string> found = new(StringComparer.Ordinal);

    public string Code { get; }

    /// <summary>What the language calls itself.</summary>
    public string Name { get; }

    public Phrases(string code, string name, IEnumerable<KeyValuePair<string, string>> phrases)
    {
        (Code, Name) = (code, name);
        foreach (var (english, said) in phrases)
        {
            if (said.Length == 0) continue;
            string key = OneLine(english);
            if (Hole().IsMatch(key)) shapes.Add(new(key, said));
            else whole[key] = said;
        }

        // The one that says the most itself first: "{0} mm" would otherwise take whatever ends so.
        shapes.Sort((a, b) => b.Said.CompareTo(a.Said));
    }

    /// <summary>The phrase in this language, or as it came when there is nothing for it.</summary>
    /// <param name="meaning">Which of its meanings, for a word that has several.</param>
    public string Of(string english, string? meaning = null) => Find(english, meaning, 0) ?? english;

    private string? Find(string english, string? meaning, int depth)
    {
        if (depth > 3 || !english.Any(char.IsLetter)) return null;

        // The blanks round it are the layout's: "Offset " before a number.
        string text = english.Trim();
        int from = english.IndexOf(text, StringComparison.Ordinal);
        string key = OneLine(text);

        if (meaning is not null && whole.TryGetValue($"{key}|{meaning}", out string? meant)) return Back(meant);
        if (whole.TryGetValue(key, out string? said)) return Back(said);

        // "knurling" in the middle of a sentence, for what is "Knurling" in a list.
        if (char.IsLower(key[0]) && whole.TryGetValue(char.ToUpperInvariant(key[0]) + key[1..], out string? listed))
            return Back(char.ToLower(listed[0]) + listed[1..]);

        lock (found)
        {
            if (found.TryGetValue(text, out string? before)) return before.Length == 0 ? null : Back(before);
        }

        // The end first: what fills the last hole of a phrase would otherwise be taken to be all that follows.
        string? made = WithTail(text, depth, both: true) ?? Shaped(key, depth, oneSentence: true) ?? InPieces(text, depth) ?? Shaped(key, depth);
        lock (found)
        {
            if (found.Count >= MostKept) found.Clear();
            found[text] = made ?? "";
        }
        return made is null ? null : Back(made);

        string Back(string words) => english[..from] + words + english[(from + text.Length)..];
    }

    /// <param name="oneSentence">
    /// Not what reaches over the end of a sentence. "Moved {0}." has whatever was said after it end in a
    /// full stop as well, and took that for the name of what was moved.
    /// </param>
    /// <param name="begins">Only a phrase that begins with this, for one hung on the end of another.</param>
    private string? Shaped(string text, int depth, bool oneSentence = false, char? begins = null)
    {
        foreach (var shape in shapes)
        {
            if (begins is { } first && !shape.Begins(first)) continue;
            if (shape.Match(text) is not { } match) continue;
            var holes = match.Groups.Values.Skip(1);
            if (oneSentence && holes.Any(g => SentenceEnd().IsMatch(g.Value))) continue;

            // "{0} to {1}" is a pair of numbers, and any sentence with a "to" in it.
            if (shape.Said < 9 && holes.Any(g => g.Value.Count(c => c == ' ') > 2 || g.Value.Contains(", "))) continue;
            return Hole().Replace(shape.Translation, hole =>
            {
                string filled = match.Groups["h" + hole.Groups[1].Value].Value;
                return hole.Groups[2].Success ? Find(filled, null, depth + 1) ?? filled : filled;
            });
        }
        return null;
    }

    /// <summary>
    /// Several phrases put after one another: line by line, then sentence by sentence, the longest
    /// run of them that is known first.
    /// </summary>
    private string? InPieces(string text, int depth)
    {
        if (text.Contains('\n'))
        {
            var lines = text.Split('\n');
            var said = lines.Select(line => Find(line, null, depth + 1)).ToList();
            return said.All(s => s is null) ? null : string.Join('\n', lines.Select((line, i) => said[i] ?? line));
        }

        // The names of the buttons in a menu, as its tooltip has them.
        var items = text.Split(", ");
        if (items.Length > 1 && items.All(i => whole.ContainsKey(i))) return string.Join(", ", items.Select(i => whole[i]));

        if (WithTail(text, depth, both: false) is { } ended) return ended;

        var sentences = SentenceEnd().Split(text);
        if (sentences.Length is < 2 or > 12) return null;

        var made = new List<string>();
        bool any = false;
        for (int at = 0; at < sentences.Length;)
        {
            int take = sentences.Length - at;
            string? said = null;
            for (; take > 0; take--)
            {
                if (at == 0 && take == sentences.Length) continue; // that is the whole, not found already
                string run = OneLine(string.Join(' ', sentences[at..(at + take)]));
                if ((said = whole.GetValueOrDefault(run) ?? Shaped(run, depth + 1)) is not null) break;
            }

            any |= said is not null;
            take = Math.Max(take, 1);
            made.Add(said ?? string.Join(' ', sentences[at..(at + take)]));
            at += take;
        }
        return any ? string.Join(' ', made) : null;
    }

    /// <summary>
    /// A phrase with another hung on its end: "Split 1 object into 2 pieces" and "- fewer than asked".
    /// What is hung on begins with its own dash or comma, and is listed with it.
    /// </summary>
    /// <param name="both">Only when what comes before it is known as well.</param>
    private string? WithTail(string text, int depth, bool both)
    {
        string? half = null;
        foreach (Match at in Joint().Matches(text))
        {
            string tail = text[at.Index..].Trim();
            if ((whole.GetValueOrDefault(tail) ?? Shaped(tail, depth + 1, oneSentence: true, begins: tail[0])) is not { } said) continue;
            string head = text[..at.Index], space = text[at.Index] == ' ' ? " " : "";
            if (Find(head, null, depth + 1) is { } known) return known + space + said;
            half ??= head + space + said;
        }
        return both ? null : half;
    }

    /// <summary>A tooltip wrapped in the markup has the indents of its lines in it.</summary>
    internal static string OneLine(string text) => Blanks().Replace(text, " ").Trim();

    private sealed class Shape
    {
        private readonly string start, end;
        private readonly string pattern;
        private Regex? regex;

        public string Translation { get; }

        /// <summary>How many letters are its own.</summary>
        public int Said { get; }

        public Shape(string key, string translation)
        {
            Translation = translation;
            var holes = Hole().Matches(key);
            start = key[..holes[0].Index];
            end = key[(holes[^1].Index + holes[^1].Length)..];
            Said = Hole().Replace(key, "").Length;

            var made = new System.Text.StringBuilder("^");
            var named = new HashSet<string>();
            int at = 0;
            foreach (Match hole in holes)
            {
                made.Append(Regex.Escape(key[at..hole.Index]));
                string name = "h" + hole.Groups[1].Value;
                made.Append(named.Add(name) ? $"(?<{name}>.*?)" : $"\\k<{name}>");
                at = hole.Index + hole.Length;
            }
            pattern = made.Append(Regex.Escape(key[at..])).Append('$').ToString();
        }

        public bool Begins(char with) => start.StartsWith(with);

        public Match? Match(string text)
        {
            if (!text.StartsWith(start, StringComparison.Ordinal) || !text.EndsWith(end, StringComparison.Ordinal)) return null;
            regex ??= new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
            var match = regex.Match(text);
            return match.Success ? match : null;
        }
    }

    // Beside the app, where somebody can open one, correct it or put another; and inside it, for the
    // download is the one exe and nothing beside it.
    internal static string Folder => Path.Combine(AppContext.BaseDirectory, "Languages");

    private const string Inside = "lang/";

    /// <summary>The languages there are files for, by code, with what each calls itself.</summary>
    public static IReadOnlyList<(string Code, string Name)> All()
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string code in InsideCodes().Concat(BesideCodes()))
        {
            if (all.ContainsKey(code)) continue;
            if (Load(code) is { } language) all[code] = language.Name;
        }
        return [.. all.Select(l => (l.Key, l.Value))];
    }

    /// <summary>The file for that code, or null when there is none. What is beside the app goes over what is inside it.</summary>
    public static Phrases? Load(string code) => Read(code) is var (name, phrases) ? new(code, name, phrases) : null;

    /// <summary>What <see cref="Load"/> reads, as it stands in the files: for the web page, which finds its phrases itself.</summary>
    public static (string Name, Dictionary<string, string> Phrases)? Read(string code)
    {
        string? name = null;
        var phrases = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var inside = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{Inside}{code.ToLowerInvariant()}.json"))
            if (inside is not null) Take(inside);

        string beside = Path.Combine(Folder, code + ".json");
        try
        {
            if (code.All(c => char.IsLetterOrDigit(c) || c == '-') && File.Exists(beside))
            {
                using var file = File.OpenRead(beside);
                Take(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // A comma too many in a file somebody is correcting: what is inside the app will do.
        }
        return name is null ? null : (name, phrases);

        void Take(Stream stream)
        {
            using var file = JsonDocument.Parse(stream, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (var phrase in file.RootElement.GetProperty("phrases").EnumerateObject())
                phrases[phrase.Name] = phrase.Value.GetString() ?? "";
            name = file.RootElement.GetProperty("language").GetString() ?? code;
        }
    }

    /// <summary>The one Windows is in, when there is a file for it; null for English.</summary>
    public static Phrases? OfWindows() => Load(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);


    private static IEnumerable<string> InsideCodes() => Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(n => n.StartsWith(Inside, StringComparison.Ordinal)).Select(n => Path.GetFileNameWithoutExtension(n[Inside.Length..]));

    private static IEnumerable<string> BesideCodes()
    {
        try { return Directory.Exists(Folder) ? [.. Directory.EnumerateFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    [GeneratedRegex(@"\{(\d+)(:t)?\}")] private static partial Regex Hole();
    [GeneratedRegex(@" (?=- )|(?=[,;.] )")] private static partial Regex Joint();
    [GeneratedRegex(@"\s+")] private static partial Regex Blanks();
    [GeneratedRegex(@"(?<=[.!?:])\s+(?=\S)")] private static partial Regex SentenceEnd();
}
