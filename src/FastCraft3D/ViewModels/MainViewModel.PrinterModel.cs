using FastCraft3D.Model;

namespace FastCraft3D.ViewModels;

/// <summary>The printer picked from the list, which sets the printable area to its size.</summary>
public partial class MainViewModel
{
    /// <summary>What the list says while the area is of no printer picked: typed by hand, or a project's own.</summary>
    public const string OtherPrinter = "Other printer";

    private string? printerModel;

    public IReadOnlyList<string> PrinterModels { get; } = [OtherPrinter, .. PrinterModel.All.Select(m => m.Name)];

    /// <summary>
    /// The printer picked, while the printable area is still its. Several are of one size, so which one it
    /// is has to be kept: it cannot be told from the numbers.
    /// </summary>
    public string PrinterModelName
    {
        get => PrinterModel.Find(printerModel) is { } model && model.Has(plateWidth, plateDepth, plateHeight) ? model.Name : OtherPrinter;
        set
        {
            // A list being filled says null, which is nobody's choice.
            if (value is null || value == PrinterModelName) return;

            var model = PrinterModel.Find(value);
            printerModel = model?.Name;
            if (model is not null)
            {
                PlateWidth = model.Width;
                PlateDepth = model.Depth;
                PlateHeight = model.Height;
                Status = $"{model.Name}: prints {model.Width:0.#} x {model.Depth:0.#} x {model.Height:0.#} mm";
            }

            // Of the same size as the last, it changed none of those.
            Raise(nameof(PrinterModelName));
            SettingChanged();
        }
    }

    /// <summary>The name last used, taken up without setting any size: the area is remembered by itself.</summary>
    internal void RememberPrinterModel(string? name)
    {
        printerModel = name;
        Raise(nameof(PrinterModelName));
    }
}
