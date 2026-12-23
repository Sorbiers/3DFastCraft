using System.IO;
using System.Runtime.ExceptionServices;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// The three levels of ribbon: Beginner with the tools 3D Builder had and the Library, Classic laid out as 3D
/// Builder's own ribbon was, and Advanced with every tool.
/// </summary>
public class UiModeTests
{
    private static void WithModel(Action<MainViewModel> body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(new MainViewModel()); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    [Fact]
    public void TheAppStartsInAdvancedMode() => WithModel(model =>
    {
        Assert.Equal(UiLevel.Advanced, model.UiLevel);
        Assert.True(model.IsAdvancedMode);
        Assert.False(model.Remembered.ClassicMode);
    });

    [Fact]
    public void TheSwitchOffersThreeAndPicksTheOneItIsOn() => WithModel(model =>
    {
        Assert.Equal(3, model.UiModes.Count);

        foreach (var choice in model.UiModes)
        {
            model.UiMode = choice;

            Assert.Equal(choice.Level, model.UiLevel);
            Assert.Equal(choice, model.UiMode);
        }
    });

    [Fact]
    public void BeginnerListsNoKeysForToolsItDoesNotShowButLeavesTheRest() => WithModel(model =>
    {
        int events = 0;
        model.SettingsChanged += () => events++;

        model.UiMode = model.UiModes.Single(m => m.Level == UiLevel.Beginner);

        Assert.False(model.IsAdvancedMode);
        Assert.Equal(1, events);
        Assert.True(model.Remembered.ClassicMode);

        var listed = model.ShortcutGroups.SelectMany(g => g.Items).ToList();
        Assert.DoesNotContain(listed, s => s.Group == "Sketching" || s.Command == "PrintDrawingCommand");
        Assert.Contains(listed, s => s.Command == "SubtractCommand" || s.Command == "UndoCommand");

        // Still bound: the key works in every mode.
        Assert.Contains(Shortcuts.Keyed, s => s.Command == "PrintDrawingCommand");
    });

    /// <summary>The Library is in Beginner as well, on the ribbon and in the list of keys; Classic stays 3D Builder's.</summary>
    [Fact]
    public void TheLibraryIsShownInEveryModeButClassic() => WithModel(model =>
    {
        foreach (var level in Enum.GetValues<UiLevel>())
        {
            model.UiLevel = level;
            Assert.Equal(level != UiLevel.Classic,
                model.ShortcutGroups.SelectMany(g => g.Items).Any(s => s.Command == "OpenLibraryCommand"));
        }

        using var markup = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml")!;
        var button = Assert.Single(System.Xml.Linq.XDocument.Load(markup).Descendants(),
            e => (string?)e.Attribute("Command") == "{Binding OpenLibraryCommand}");
        Assert.Null(button.Attribute("Visibility"));
    });

    /// <summary>Only Classic has a ribbon of its own; Beginner and Advanced share the app's.</summary>
    [Fact]
    public void OnlyClassicSwapsTheRibbon() => WithModel(model =>
    {
        foreach (var level in Enum.GetValues<UiLevel>())
        {
            model.UiLevel = level;

            Assert.Equal(level == UiLevel.Classic, model.IsClassicMode);
            Assert.Equal(level != UiLevel.Classic, model.IsRibbonLayout);
            Assert.Equal(level == UiLevel.Advanced, model.IsAdvancedMode);
        }
    });

    [Theory]
    [InlineData(UiLevel.Beginner)]
    [InlineData(UiLevel.Classic)]
    public void OverhangsAreTurnedOffWhenTheirButtonGoesAway(UiLevel level) => WithModel(model =>
    {
        model.ShowOverhangs = true;

        model.UiLevel = level;

        Assert.False(model.ShowOverhangs);
    });

    /// <summary>
    /// A settings file written before the mode existed has no field, the reader fills it with
    /// false, and false has to go on meaning Advanced - which is where everybody already was.
    /// </summary>
    [Fact]
    public void TheModeIsRememberedAndAFileFromBeforeItOpensAdvanced()
    {
        string store = Path.Combine(Path.GetTempPath(), $"modes-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(store, """{"PlateWidth":200,"PlateDepth":200,"PlateHeight":200,"Unit":"mm"}""");

            var old = LocalSettings.Load(store)!.Value;
            Assert.False(old.ClassicMode);

            WithModel(model =>
            {
                model.ApplySettings(old);
                Assert.Equal(UiLevel.Advanced, model.UiLevel);
            });

            foreach (var (settings, wanted) in new (RememberedSettings, UiLevel)[]
            {
                // Classic before 4.12 is what is called Beginner now.
                (new RememberedSettings(200f, 200f, 200f, "mm", ClassicMode: true), UiLevel.Beginner),
                (new RememberedSettings(200f, 200f, 200f, "mm"), UiLevel.Advanced)
            })
            {
                LocalSettings.Save(settings, store);
                var remembered = LocalSettings.Load(store)!.Value;

                WithModel(model =>
                {
                    model.ApplySettings(remembered);
                    Assert.Equal(wanted, model.UiLevel);
                });
            }
        }
        finally
        {
            File.Delete(store);
        }
    }

    /// <summary>
    /// Each level comes back as it was left. Beginner still writes the old flag, so a version from
    /// before 4.12 opens it as the Classic it was.
    /// </summary>
    [Fact]
    public void EveryLevelIsRememberedByName()
    {
        string store = Path.Combine(Path.GetTempPath(), $"modes-{Guid.NewGuid():N}.json");
        try
        {
            foreach (var level in Enum.GetValues<UiLevel>())
            {
                RememberedSettings written = default;
                WithModel(model =>
                {
                    model.UiLevel = level;
                    written = model.Remembered;
                });

                Assert.Equal(level == UiLevel.Beginner, written.ClassicMode);
                LocalSettings.Save(written, store);
                var read = LocalSettings.Load(store)!.Value;

                WithModel(model =>
                {
                    model.ApplySettings(read);
                    Assert.Equal(level, model.UiLevel);
                });
            }
        }
        finally
        {
            File.Delete(store);
        }
    }

    /// <summary>
    /// There was a third level, Extended, and a file written then has its flag. It is not read:
    /// whoever chose it is in Advanced, which now has every tool Extended had.
    /// </summary>
    [Fact]
    public void AFileWrittenWhenThereWasAnExtendedLevelOpensAdvanced()
    {
        string store = Path.Combine(Path.GetTempPath(), $"modes-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(store, """{"PlateWidth":200,"PlateDepth":200,"PlateHeight":200,"Unit":"mm","ClassicMode":false,"ExtendedMode":true}""");

            var old = LocalSettings.Load(store)!.Value;

            WithModel(model =>
            {
                model.ApplySettings(old);
                Assert.Equal(UiLevel.Advanced, model.UiLevel);
                Assert.True(model.IsAdvancedMode);
            });
        }
        finally
        {
            File.Delete(store);
        }
    }
}
