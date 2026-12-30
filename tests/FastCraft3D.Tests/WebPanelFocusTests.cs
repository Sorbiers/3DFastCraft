using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FastCraft3D.View;
using FastCraft3D.Web;
using Xunit;

namespace FastCraft3D.Tests;

public class WebPanelFocusTests
{
    /// <summary>
    /// A panel puts the caret in its first box as it opens. Opened for a model, on a window nobody sees,
    /// that took the keyboard from whatever the person was writing in.
    /// </summary>
    [Fact]
    public void APanelReadForAClientDoesNotTakeTheKeyboard() => InAWindow(stage =>
    {
        var box = new TextBox { Text = "12" };
        stage.Show(new ToolPanel { Title = "Part", Content = box });
        box.Focus();
        Assert.False(box.IsKeyboardFocused);
        Assert.Null(Keyboard.FocusedElement as TextBox);
    });

    /// <summary>
    /// In the app's window a switch is drawn with the word Off or On on it. That word was read as its
    /// name, so a model was told of settings called Off, and could not set "Working model" at all.
    /// </summary>
    [Fact]
    public void ASwitchDrawnInTheWindowIsNamedByItsLabelAndNotByOffOrOn() => InAWindow(stage =>
    {
        var look = (ResourceDictionary)Application.LoadComponent(new Uri("/3DFastCraft;component/View/Controls.xaml", UriKind.Relative));
        var tick = new CheckBox { Style = (Style)look["SwitchCheck"] };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Resources = look };
        line.Children.Add(new TextBlock { Text = "Working model" });
        line.Children.Add(tick);
        var panel = new ToolPanel { Title = "Part", Content = line };
        stage.Show(panel);
        Assert.True(VisualTreeHelper.GetChildrenCount(tick) > 0, "the switch was not drawn, so this proves nothing");

        var field = Assert.Single(WebPanel.Describe(panel).Fields);
        Assert.Equal(("Working model", "check", false), (field.Label, field.Kind, field.Value));

        field.Take!("true");
        Assert.True(tick.IsChecked);
        Assert.Equal("Working model", Assert.Single(WebPanel.Describe(panel).Fields).Label);
    });

    private static void InAWindow(Action<WebPanel.Stage> look)
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var stage = new WebPanel.Stage();
                look(stage);
            }
            catch (Exception ex) { fault = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }
}
