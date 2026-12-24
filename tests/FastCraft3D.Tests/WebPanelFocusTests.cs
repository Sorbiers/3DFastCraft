using System.Windows.Controls;
using System.Windows.Input;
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
    public void APanelReadForAClientDoesNotTakeTheKeyboard()
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var stage = new WebPanel.Stage();
                var box = new TextBox { Text = "12" };
                stage.Show(new ToolPanel { Title = "Part", Content = box });
                box.Focus();
                Assert.False(box.IsKeyboardFocused);
                Assert.Null(Keyboard.FocusedElement as TextBox);
            }
            catch (Exception ex) { fault = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (fault is not null) throw new Xunit.Sdk.XunitException(fault.ToString());
    }
}
