using FastCraft3D.Io;

namespace FastCraft3D.ViewModels;

/// <summary>Which language the app is shown in. Kept here with the other settings; the window is what puts it on: see <see cref="View.Lang"/>.</summary>
public partial class MainViewModel
{
    private const string EnglishCode = "en";

    /// <summary>By code; null for whichever Windows is in.</summary>
    private string? language;

    private IReadOnlyList<(string Code, string Name)>? languages;

    private IReadOnlyList<(string Code, string Name)> Languages => languages ??= Phrases.All();

    public IReadOnlyList<string> LanguageNames => ["Same as Windows", "English", .. Languages.Select(l => l.Name)];

    public string LanguageName
    {
        get => language switch
        {
            null => LanguageNames[0],
            EnglishCode => LanguageNames[1],
            _ => Languages.FirstOrDefault(l => l.Code == language).Name ?? LanguageNames[1]
        };
        set
        {
            int at = LanguageNames.ToList().IndexOf(value);
            if (at < 0) return;
            string? wanted = at switch { 0 => null, 1 => EnglishCode, _ => Languages[at - 2].Code };
            if (wanted == language) return;
            language = wanted;
            Raise(nameof(LanguageName));
            SettingChanged();
        }
    }

    /// <summary>The phrases to show it in; null for English.</summary>
    internal Phrases? SpokenPhrases => language switch
    {
        null => Phrases.OfWindows(),
        EnglishCode => null,
        _ => Phrases.Load(language)
    };

    private void RestoreLanguage(string? code)
    {
        language = code;
        Raise(nameof(LanguageName));
    }
}
