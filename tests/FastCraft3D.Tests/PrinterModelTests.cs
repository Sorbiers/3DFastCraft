using System.Runtime.ExceptionServices;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Picking a printer sets the printable area to its size, and the list says which one it is for as long as it is true.</summary>
public class PrinterModelTests
{
    private static void RunSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    [Fact]
    public void EveryPrinterIsListedOnceInOrderWithASizeTheAreaCanTake()
    {
        var names = PrinterModel.All.Select(m => m.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        // By maker, so that one's printers are found together.
        var makers = names.Select(n => n.Split(' ')[0]).ToList();
        Assert.Equal(makers.OrderBy(m => m, StringComparer.Ordinal), makers);
        Assert.All(PrinterModel.All, m => Assert.All(new[] { m.Width, m.Depth, m.Height }, size => Assert.InRange(size, 100f, 600f)));
    }

    [Fact]
    public void PickingAPrinterSetsTheAreaAndTypingAnotherSizeLetsGoOfIt() => RunSta(() =>
    {
        var model = new MainViewModel();
        Assert.Equal(MainViewModel.OtherPrinter, model.PrinterModelName);

        foreach (var printer in PrinterModel.All)
        {
            model.PrinterModelName = printer.Name;
            Assert.Equal((printer.Width, printer.Depth, printer.Height), (model.PlateWidth, model.PlateDepth, model.PlateHeight));
            Assert.Equal(printer.Name, model.PrinterModelName);
        }

        var told = new List<string?>();
        model.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        model.PlateHeight = 123;
        Assert.Equal(MainViewModel.OtherPrinter, model.PrinterModelName);
        Assert.Contains(nameof(model.PrinterModelName), told);

        // Another printer altogether changes no number: it is for typing them.
        model.PrinterModelName = "Prusa MK4S";
        model.PrinterModelName = MainViewModel.OtherPrinter;
        Assert.Equal((250f, 210f, 220f), (model.PlateWidth, model.PlateDepth, model.PlateHeight));
        Assert.Equal(MainViewModel.OtherPrinter, model.PrinterModelName);
    });

    [Fact]
    public void ThePrinterIsRememberedAndAProjectForAnotherOneDoesNotForgetIt() => RunSta(() =>
    {
        var model = new MainViewModel { PrinterModelName = "Bambu Lab P2S" };

        // The A1 is of the same size, and is not what was picked.
        var next = new MainViewModel();
        next.ApplySettings(model.Remembered);
        Assert.Equal("Bambu Lab P2S", next.PrinterModelName);

        next.ApplySettings(new ProjectSettings(180, 180, 180, "mm", 1));
        Assert.Equal(MainViewModel.OtherPrinter, next.PrinterModelName);
        next.ApplySettings(new ProjectSettings(256, 256, 256, "mm", 1));
        Assert.Equal("Bambu Lab P2S", next.PrinterModelName);

        // From before there was a list, or of a printer no longer in it.
        next.ApplySettings(new RememberedSettings(256, 256, 256, "mm"));
        Assert.Equal(MainViewModel.OtherPrinter, next.PrinterModelName);
        next.ApplySettings(new RememberedSettings(256, 256, 256, "mm", PrinterModel: "Gone 1"));
        Assert.Equal(MainViewModel.OtherPrinter, next.PrinterModelName);
    });
}
