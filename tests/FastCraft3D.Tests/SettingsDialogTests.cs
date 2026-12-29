using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastCraft3D.Generators;
using FastCraft3D.Io;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The Settings window: it opens on what is remembered, and what is changed in it is taken at once.</summary>
[Collection("Tool panels")]
public class SettingsDialogTests
{
    [Fact]
    public void EveryPageOpensAndEachControlSaysWhatItIsFor() => WithDialog((dialog, model) =>
    {
        var pages = (TabControl)dialog.FindName("Pages");
        Assert.Equal(["General", "View", "Mouse and selection", "Printing", "AI"], pages.Items.Cast<TabItem>().Select(p => (string)p.Header));

        for (int i = 0; i < pages.Items.Count; i++)
        {
            pages.SelectedIndex = i;
            Settle();
            foreach (var row in All<SettingRow>(pages))
                if (row.Content is Control control) Assert.Equal(row.Title, AutomationProperties.GetName(control));

            if (Environment.GetEnvironmentVariable("FC_RIBBON") is { Length: > 0 } folder) Save((FrameworkElement)dialog.Content, Path.Combine(folder, $"settings-{i}.png"));
        }
    });

    /// <summary>Classic has 3D Builder's table whatever these say, and switches that do nothing look broken.</summary>
    [Fact]
    public void ClassicIsNotOfferedTheAxesItNeverDraws() => WithDialog((dialog, model) =>
    {
        var pages = (TabControl)dialog.FindName("Pages");
        pages.SelectedIndex = 1;
        Settle();
        string[] Shown() => [.. All<SettingRow>(pages).Where(r => r.IsVisible).Select(r => r.Title)];
        Assert.Contains("Axes", Shown());
        Assert.DoesNotContain("Axes and grid labels", Shown());

        model.UiMode = model.UiModes.Single(m => m.Level == UiLevel.Classic);
        Settle();
        Assert.DoesNotContain("Axes", Shown());
        Assert.Contains("Axes and grid labels", Shown());
        Assert.Contains("Shadows", Shown());

        // What its menu had a page of its own for, beside this window.
        pages.SelectedIndex = 2;
        Settle();
        Assert.Contains("Snapping", Shown());
        var snapping = All<CheckBox>(pages).Single(c => AutomationProperties.GetAutomationId(c) == "SettingsSnapping");
        snapping.IsChecked = true;
        Assert.Equal(1, model.SnapStep);
        All<CheckBox>(pages).Single(c => AutomationProperties.GetAutomationId(c) == "SettingsCollision").IsChecked = true;
        Assert.True(model.StopOnContact);
        model.UiMode = model.UiModes.Single(m => m.Level == UiLevel.Advanced);
        Settle();
        Assert.DoesNotContain("Snapping", Shown());
    });

    [Fact]
    public void WhatIsChangedIsTakenAtOnceAndRemembered() => WithDialog((dialog, model) =>
    {
        int saved = 0;
        model.SettingsChanged += () => saved++;
        var pages = (TabControl)dialog.FindName("Pages");

        var projects = (ComboBox)dialog.FindName("NewProjects");
        Assert.Equal(0, projects.SelectedIndex);
        projects.SelectedIndex = 1;
        Assert.True(model.Remembered.ProjectFileDefault);

        pages.SelectedIndex = 2;
        Settle();
        var sticky = All<CheckBox>(pages).Single(c => AutomationProperties.GetAutomationId(c) == "SettingsSticky");
        Assert.True(sticky.IsChecked);
        sticky.IsChecked = false;
        Assert.True(model.Remembered.SingleSelection);

        pages.SelectedIndex = 3;
        Settle();
        var slicers = (ComboBox)dialog.FindName("SlicerList");
        Assert.Null(slicers.SelectedItem);
        slicers.SelectedIndex = 1;
        Assert.Equal(@"C:\Orca\orca.exe", model.Remembered.Slicer);
        Assert.Equal(3, saved);
    });

    /// <summary>Off for somebody new, and in a file that has no word on them or the word they had while they were on.</summary>
    [Fact]
    public void SizeLabelsAreOffUntilTurnedOnAndStayOn() => WithDialog((dialog, model) =>
    {
        Assert.False(model.ShowSizeLabels);
        ((TabControl)dialog.FindName("Pages")).SelectedIndex = 1;
        Settle();
        var labels = All<CheckBox>(dialog).Single(c => AutomationProperties.GetAutomationId(c) == "SettingsSizeLabels");
        Assert.False(labels.IsChecked);
        labels.IsChecked = true;

        var next = new MainViewModel();
        next.ApplySettings(model.Remembered);
        Assert.True(next.ShowSizeLabels);
        next.ApplySettings(System.Text.Json.JsonSerializer.Deserialize<RememberedSettings>("{\"HideSizeLabels\":false}"));
        Assert.False(next.ShowSizeLabels);
    });

    [Fact]
    public void AnotherPrinterProfileIsTakenUpAndKept() => WithDialog((dialog, model) =>
    {
        var list = (ComboBox)dialog.FindName("Profiles");
        Assert.Equal("PLA", list.SelectedItem);

        list.SelectedItem = "PETG";
        Assert.Equal("PETG", model.Printer.Name);
        Assert.Equal("PETG", model.LoadPrinterProfiles().Current);
    });

    /// <summary>Esc closes the window with the box still in hand, which it is not left first.</summary>
    [Fact]
    public void APlateSizeStillBeingTypedIsNotLostWithTheWindow() => WithDialog((dialog, model) =>
    {
        ((TabControl)dialog.FindName("Pages")).SelectedIndex = 3;
        Settle();
        var width = (TextBox)dialog.FindName("PlateWidthBox");
        dialog.Activate();
        // A test machine need not give the window the keyboard.
        if (!width.Focus() || !width.IsKeyboardFocused) return;

        width.Text = "256";
        dialog.Close();
        Assert.Equal(256f, model.PlateWidth);
    });

    private static void WithDialog(Action<SettingsDialog, MainViewModel> test)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var profiles = new PrinterProfiles([Printer.Default with { Name = "PLA" }, Printer.Default with { Name = "PETG" }], "PLA");
                var model = new MainViewModel
                {
                    FindSlicers = () => [new Slicer("Bambu Studio", @"C:\Bambu\bambu.exe"), new Slicer("OrcaSlicer", @"C:\Orca\orca.exe")],
                };
                model.LoadPrinterProfiles = () => profiles;
                model.SavePrinterProfiles = p => profiles = p;

                var dialog = new SettingsDialog(model, () => false, _ => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = -6000 };
                dialog.Show();
                Settle();
                try { test(dialog, model); }
                finally { dialog.Close(); }
            }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private static IEnumerable<T> All<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var inner in All<T>(child)) yield return inner;
        }
    }

    private static void Save(FrameworkElement what, string file)
    {
        var drawn = new DrawingVisual();
        using (var context = drawn.RenderOpen())
        {
            context.DrawRectangle((Brush)new ThemeTones()["Window"], null, new Rect(what.RenderSize));
            context.DrawRectangle(new VisualBrush(what), null, new Rect(what.RenderSize));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(what.ActualWidth), (int)Math.Ceiling(what.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var to = File.Create(file);
        png.Save(to);
    }
}
