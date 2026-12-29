using FastCraft3D.Generators;
using Window = System.Windows.Window;

namespace FastCraft3D.View;

/// <summary>
/// The Library's own settings of a part, in a window: what the doors or the windows of a house are to be like. The
/// same panel as in the Library, with its presets and those kept there, but nothing goes on the plate from it.
/// </summary>
public partial class PartStyleDialog : Window
{
    public PartStyleDialog(Generator generator, object start, GeneratorContext context, string notice)
    {
        InitializeComponent();
        Title = generator.Title;
        Settings = new GeneratorView(generator, start, context, (_, _) => { }, "Apply", notice, keepsSize: true);
        Settings.Finished += done =>
        {
            Result = done ? Settings.Result : null;
            if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) DialogResult = done;
            else Close();
        };
        Closed += (_, _) => Settings.Stop();
        Room.Child = Settings;
    }

    /// <summary>The settings Apply was pressed on; null when it was put away.</summary>
    public object? Result { get; private set; }

    internal GeneratorView Settings { get; }
}
