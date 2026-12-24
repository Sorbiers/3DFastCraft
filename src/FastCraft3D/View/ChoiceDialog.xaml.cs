using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FastCraft3D.View;

/// <summary>One of a few, picked from a list.</summary>
public partial class ChoiceDialog : Window
{
    private ChoiceDialog(string title, string question, IReadOnlyList<string> choices, int preset)
    {
        InitializeComponent();
        Title = title;
        Question.Text = question;
        Choices.ItemsSource = choices;
        Choices.SelectedIndex = Math.Clamp(preset, 0, choices.Count - 1);
        Loaded += (_, _) => (Choices.ItemContainerGenerator.ContainerFromIndex(Choices.SelectedIndex) as ListBoxItem)?.Focus();
    }

    /// <summary>Which one was picked, or null when the question was put away.</summary>
    public static int? Ask(string title, string question, IReadOnlyList<string> choices, int preset)
    {
        var dialog = new ChoiceDialog(title, question, choices, preset) { Owner = Application.Current?.MainWindow };
        return dialog.ShowDialog() == true ? dialog.Choices.SelectedIndex : null;
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedIndex >= 0) DialogResult = true;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // On an entry, and not on the empty part of the list below them.
        if (ItemsControl.ContainerFromElement(Choices, (DependencyObject)e.OriginalSource) is ListBoxItem) DialogResult = true;
    }
}
