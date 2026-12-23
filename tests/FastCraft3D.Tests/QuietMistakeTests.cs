using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Mcp;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Places where the app gave a wrong number, or did nothing or the wrong thing without a word:
/// what a person would only find out from the print.
/// </summary>
public class QuietMistakeTests
{
    private static void OnWindowThread(Action body)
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

    private static string FitOf(SceneObject a, SceneObject b)
    {
        string said = "";
        OnWindowThread(() =>
        {
            var model = new MainViewModel();
            model.Scene.Objects.Add(a);
            model.Scene.Objects.Add(b);
            model.SelectAllCommand.Execute(null);
            model.FitCheckCommand.Execute(null);
            said = model.Status;
        });
        return said;
    }

    [Fact]
    public void RoundPartsWhoseBoxesOverlapAreToldTheGapBetweenThem()
    {
        // 13.5 mm between middles on the diagonal, 10 of it the two radii: the boxes overlap, the parts do not.
        float off = 13.5f / MathF.Sqrt(2f);
        string said = FitOf(
            new SceneObject("A", Primitives.Prism(5, 10, 128)),
            new SceneObject("B", Primitives.Prism(5, 10, 128)) { Position = new Vector3(off, off, 0) });

        Assert.Contains("do not meet", said);
        Assert.Contains($"{3.5f:0.##} mm apart", said);
    }

    [Fact]
    public void AnOverlapIsMeasuredOnWhatIsShared()
    {
        string said = FitOf(
            new SceneObject("A", Primitives.Box(10, 10, 10)),
            new SceneObject("B", Primitives.Box(10, 10, 10)) { Position = new Vector3(8, 0, 0) });

        Assert.Contains("overlap by 2 x 10 x 10 mm", said);
    }

    [Fact]
    public void PartsFaceToFaceTouch()
    {
        string said = FitOf(
            new SceneObject("A", Primitives.Box(10, 10, 10)),
            new SceneObject("B", Primitives.Box(10, 10, 10)) { Position = new Vector3(10, 0, 0) });

        Assert.Contains("touch but do not overlap", said);
    }

    private static (string Summary, string Warning) ExportOf(bool dropped, params SceneObject[] objects)
    {
        (string, string) read = default;
        OnWindowThread(() =>
        {
            var scene = new Scene();
            foreach (var o in objects) scene.Objects.Add(o);
            var dialog = new ExportDialog(scene);
            if (dropped) ((CheckBox)dialog.FindName("DropToPlate")).IsChecked = true;
            read = (((TextBlock)dialog.FindName("SummaryText")).Text, ((TextBlock)dialog.FindName("WarningText")).Text);
        });
        return read;
    }

    [Fact]
    public void ExportGivesTheVolumeOfTheObjectAtTheSizeItIs()
    {
        var cube = new SceneObject("Cube", Primitives.Box(10, 10, 10)) { SizeX = 20, SizeY = 20, SizeZ = 20, Position = new Vector3(0, 0, 10) };

        var (summary, warning) = ExportOf(false, cube);

        Assert.Contains(" 8 cm3", summary);
        Assert.Equal("", warning);
    }

    [Fact]
    public void ExportSaysWhatIsBelowThePlateUnlessItIsToBeDropped()
    {
        SceneObject Pin() => new("Pin", Primitives.Box(10, 10, 10)) { Position = new Vector3(0, 0, 2) };

        Assert.Contains($"Pin reaches {3} mm below the plate", ExportOf(false, Pin()).Warning);
        Assert.Equal("", ExportOf(true, Pin()).Warning);
    }

    [Fact]
    public void AFilePerPlateIsKeptOffTheOpenProject()
    {
        string folder = Path.GetTempPath();
        string project = Path.Combine(folder, "House - plate 1.3mf");
        SceneObject[] parts =
        [
            new("A", Primitives.Box(1, 1, 1)) { Plate = 1 },
            new("B", Primitives.Box(1, 1, 1)) { Plate = 2 },
        ];
        IEnumerable<string> Files(string chosen) => ExportComposer.ByPlate(parts, Path.Combine(folder, chosen)).Select(f => f.Path);

        Assert.True(ExportComposer.WouldReplace(project, Files("house.3mf")));
        Assert.False(ExportComposer.WouldReplace(project, Files("barn.3mf")));
        Assert.False(ExportComposer.WouldReplace(null, Files("house.3mf")));
    }

    private static readonly SceneObject[] Cube = [new("Cube", Primitives.Box(10, 10, 10)) { Position = new Vector3(20, 0, 5) }];

    [Fact]
    public void ALineOfCopiesNeedsAStepOrSomethingElseToTellThemApart()
    {
        Assert.True(RepeatArray.Coincide(new RepeatSettings(5, Vector3.Zero, Vector3.Zero, false)));
        Assert.False(RepeatArray.Coincide(new RepeatSettings(5, new Vector3(0, 0, 1), Vector3.Zero, false)));
        Assert.False(RepeatArray.Coincide(new RepeatSettings(5, Vector3.Zero, Vector3.One, false)));
    }

    [Fact]
    public void AGridNeedsASpacingOnlyAlongTheAxesItRepeats()
    {
        Assert.True(RepeatArray.Coincide(Cube, new GridSettings(2, 1, 1, Vector3.Zero, Gaps: false)));
        Assert.True(RepeatArray.Coincide(Cube, new GridSettings(2, 1, 1, new Vector3(-10, 0, 0), Gaps: true)));
        Assert.False(RepeatArray.Coincide(Cube, new GridSettings(2, 1, 1, Vector3.Zero, Gaps: true)));
        Assert.False(RepeatArray.Coincide(Cube, new GridSettings(2, 1, 1, new Vector3(12, 0, 0), Gaps: false)));
    }

    [Theory]
    [InlineData(5, 20f, 60f, 0f, true, false)]  // six at sixty: a full turn
    [InlineData(6, 20f, 60f, 0f, true, true)]   // a seventh lands on the first
    [InlineData(6, 20f, 60f, 2f, true, false)]  // unless it climbs, as a spiral stair does
    [InlineData(3, 20f, 0f, 0f, true, true)]
    [InlineData(5, 0f, 60f, 0f, false, true)]   // on the axis and not turned
    [InlineData(5, 0f, 25f, 0f, true, false)]   // on the axis, turning
    public void ARingIsRefusedOnlyWhereCopiesLandOnOneAnother(int copies, float radius, float step, float rise, bool facing, bool same) =>
        Assert.Equal(same, RepeatArray.Coincide(Cube, new RingSettings(copies, Vector2.Zero, radius, step, rise, facing, Vector3.Zero)));

    [Fact]
    public void RepeatCannotBePressedUntilThereIsAStep() => OnWindowThread(() =>
    {
        var dialog = new RepeatDialog(Cube);
        var press = (Button)dialog.FindName("RepeatButton");
        var step = (TextBox)dialog.FindName("StepXBox");

        step.Text = "12";
        Assert.True(press.IsEnabled);
        step.Text = "0";
        Assert.False(press.IsEnabled);
    });

    [Fact]
    public async Task ABooleanAskedForByAnyNameEitherRunsOrSaysWhyNot()
    {
        string folder = Directory.CreateTempSubdirectory("fc3d-quiet-").FullName;
        try
        {
            await using var tools = new McpTools(folder);
            string a = (string)(await tools.Run("insert", "Cube"))!["selected"]![0]!;
            string b = (string)(await tools.Run("insert", "Cube"))!["selected"]![0]!;
            await tools.SetObject(a, position: [0, 0, 10]);
            await tools.SetObject(b, position: [5, 0, 10]);
            await tools.Select([a, b]);

            foreach (string unknown in new[] { "weld", "", "7" })
            {
                var refused = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => tools.Run("boolean", unknown));
                Assert.Contains("Union, Subtract, Intersect", refused.Message);
                Assert.Equal(2, (await tools.GetScene())!["objects"]!.AsArray().Count);
            }

            await tools.Run("boolean", "union");
            Assert.Single((await tools.GetScene())!["objects"]!.AsArray());
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
