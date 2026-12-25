using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>Light or dark. Kept here with the other settings; the window is what puts it on: see <see cref="Theme"/>.</summary>
public partial class MainViewModel
{
    private ThemeChoice theme;

    public IReadOnlyList<string> ThemeNames { get; } = ["Light", "Dark", "Same as Windows"];

    public string ThemeName
    {
        get => ThemeNames[(int)theme];
        set
        {
            int wanted = ThemeNames.ToList().IndexOf(value);
            if (wanted < 0 || wanted == (int)theme) return;
            theme = (ThemeChoice)wanted;
            Raise(nameof(ThemeName));
            Raise(nameof(ThemeChoice));
            SettingChanged();
        }
    }

    public ThemeChoice ThemeChoice => theme;

    private void RestoreTheme(string? name)
    {
        theme = Enum.TryParse<ThemeChoice>(name, out var kept) && Enum.IsDefined(kept) ? kept : ThemeChoice.Light;
        Raise(nameof(ThemeName));
        Raise(nameof(ThemeChoice));
    }

    /// <summary>The colours of Print check's marks are its own and not the theme's, so it has to be told.</summary>
    internal void RetonePrintCheck()
    {
        PrintVerdictColour = PrintRow.ColourOf(printVerdictState);
        PrintRows = [.. PrintRows.Select(r => r with { })];
    }
}
