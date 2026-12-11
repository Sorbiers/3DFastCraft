using System.Windows;
using FastCraft3D.ViewModels;

namespace FastCraft3D.View;

/// <summary>
/// Asked once, the first time the app is run: which mode to start in. Cancel, or closing it,
/// leaves Advanced, which is where everybody was before there was a choice.
/// </summary>
public partial class ModeDialog : Window
{
    public ModeDialog() => InitializeComponent();

    /// <summary>What was picked; Advanced when the dialog was cancelled.</summary>
    public UiLevel Chosen { get; private set; } = UiLevel.Advanced;

    private void OnStart(object sender, RoutedEventArgs e)
    {
        Chosen = BeginnerCard.IsChecked == true ? UiLevel.Beginner
            : ClassicCard.IsChecked == true ? UiLevel.Classic
            : UiLevel.Advanced;
        DialogResult = true;
    }
}
