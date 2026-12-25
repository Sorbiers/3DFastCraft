using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FastCraft3D.View;

/// <summary>One line of the Settings window: what it is and a word about it on the left, the control for it on the right.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).NameTheControl()));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(SettingRow), new PropertyMetadata(null));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public string? Hint { get => (string?)GetValue(HintProperty); set => SetValue(HintProperty, value); }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameTheControl();
    }

    /// <summary>The words stand apart from the control, so a screen reader has to be told they belong to it.</summary>
    private void NameTheControl()
    {
        if (Content is Control control && string.IsNullOrEmpty(AutomationProperties.GetName(control)))
            AutomationProperties.SetName(control, Title);
    }
}
