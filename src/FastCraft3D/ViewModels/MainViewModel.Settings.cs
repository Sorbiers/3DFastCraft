using System.Windows;
using System.Windows.Input;
using FastCraft3D.Generators;
using FastCraft3D.View;

namespace FastCraft3D.ViewModels;

/// <summary>The printer profiles, and the one in use reaching the tools outside the Library.</summary>
public sealed partial class MainViewModel
{
    private ICommand? printerProfiles;

    // The profiles' own file, so that a test can stand in for this machine's.
    internal Func<PrinterProfiles> LoadPrinterProfiles { get; set; } = () => PrinterProfile.LoadAll();
    internal Action<PrinterProfiles> SavePrinterProfiles { get; set; } = profiles => PrinterProfile.SaveAll(profiles);

    public ICommand PrinterProfilesCommand => printerProfiles ??= Track(RelayCommand.Simple(() =>
    {
        if (EditPrinterProfiles(Application.Current?.MainWindow)) TestPrinterProfile();
    }, () => NothingInHand));

    /// <summary>The printer in use, as the Printer profiles window or the Library's panel last left it.</summary>
    public Printer Printer => CurrentPrinter;

    /// <summary>The Printer profiles window. True when its test print was asked for, which is opened once there is no window over the plate.</summary>
    internal bool EditPrinterProfiles(Window? over)
    {
        var dialog = new PrinterProfilesDialog(LoadPrinterProfiles()) { Owner = over };
        if (dialog.ShowDialog() != true || dialog.Result is not { } profiles) return false;

        TakeUp(profiles);
        return dialog.PrintTest;
    }

    internal void TestPrinterProfile()
    {
        if (GeneratorRegistry.Find("calibration.profile") is { } test) InsertGeneratedCommand.Execute(test);
    }

    /// <summary>Another of the profiles kept, by its name.</summary>
    internal void UsePrinterProfile(string name) => TakeUp(LoadPrinterProfiles() with { Current = name });

    private void TakeUp(PrinterProfiles profiles)
    {
        SavePrinterProfiles(profiles);
        UsePrinter(profiles.InUse);
        Status = $"Printing with {profiles.InUse.Name}: {PrinterProfile.Describe(profiles.InUse)}";
    }

    /// <summary>
    /// Takes up the profile kept on this machine. Called by the window as it opens, rather than
    /// by the view model as it is made: a view model made for a test starts from the defaults, not
    /// from whatever printer the machine running the tests was last set to.
    /// </summary>
    public void UseSavedPrinter() => UsePrinter(PrinterProfile.Load());

    /// <summary>
    /// A printer taken up: the tools that keep a fit of their own start from its numbers - Hole
    /// from its hole clearance, which lets a screw go in; the connectors of Split and Connect from
    /// the press fit, which holds a pin, and the brick fit; brick studs from the brick fit. Mold's keys and Keyhole read it as they
    /// open. A number typed into a tool since is replaced: the profile is what was asked for.
    /// </summary>
    public void UsePrinter(Printer chosen)
    {
        printer = chosen;

        lastHole = lastHole with { ExtraClearance = chosen.HoleClearance };
        connectors = connectors with { Clearance = chosen.PressFit, BrickFit = chosen.BrickFit };
        Raise(nameof(ConnectorClearance));
        Raise(nameof(ConnectorBrickFit));
        EngraveStudFit = chosen.BrickFit;
        Raise(nameof(Printer));
    }
}
