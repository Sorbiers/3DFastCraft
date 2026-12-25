using System.Collections.ObjectModel;
using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.Model.Commands;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>
/// Assemblies that stand in one another: a room with a chest in it, a chest with a drawer in it.
/// What is asked of the outer one is asked of every part inside, and each inner one stays what it is.
/// </summary>
public class NestedAssemblyTests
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

    private static SceneObject Part(string name, float x) => new(name, Primitives.Box(10, 20, 30)) { Position = new Vector3(x, 0, 15) };

    private sealed record Room(MainViewModel Model, Assembly Chest, Assembly Drawer, SceneObject Front, SceneObject Box, SceneObject Body, SceneObject Loose)
    {
        public Scene Scene => Model.Scene;

        public void Pick(params object[] items)
        {
            Scene.ClearSelection();
            Model.RefreshSelection();
            foreach (var item in items)
                if (item is Assembly a) Scene.SelectAssembly(a);
                else ((SceneObject)item).IsSelected = true;
            Model.RefreshSelection();
        }
    }

    /// <summary>A drawer of two parts, in a chest with a body of its own, and an object in neither.</summary>
    private static Room Furnished()
    {
        var model = new MainViewModel();
        SceneObject front = Part("Front", 0), box = Part("Box", 30), body = Part("Body", 60), loose = Part("Loose", 120);
        foreach (var o in new[] { front, box, body, loose }) model.Scene.Objects.Add(o);

        front.IsSelected = box.IsSelected = true;
        model.RefreshSelection();
        model.AssembleCommand.Execute(null);
        var drawer = model.SelectedAssembly!;
        drawer.Name = "Drawer";

        // Picked by its name with another object beside it, the drawer would take that in; picked as
        // its two parts it is one of the things put together.
        model.Scene.ClearSelection();
        model.RefreshSelection();
        front.IsSelected = box.IsSelected = body.IsSelected = true;
        model.RefreshSelection();
        model.AssembleCommand.Execute(null);
        var chest = model.SelectedAssembly!;
        chest.Name = "Chest";
        return new Room(model, chest, drawer, front, box, body, loose);
    }

    [Fact]
    public void AnAssemblyPutTogetherWithSomethingElseStaysWholeInsideTheNewOne() => RunSta(() =>
    {
        var room = Furnished();

        Assert.Same(room.Chest, room.Drawer.Parent);
        Assert.Same(room.Drawer, room.Front.Assembly);
        Assert.Same(room.Chest, room.Body.Assembly);
        Assert.Equal([room.Chest, room.Drawer], room.Scene.Assemblies);
        Assert.Equal([room.Front, room.Box, room.Body], room.Scene.MembersOf(room.Chest));
        Assert.Equal([room.Front, room.Box], room.Scene.MembersOf(room.Drawer));

        room.Model.UndoCommand.Execute(null);
        Assert.Null(room.Drawer.Parent);
        Assert.Equal([room.Drawer], room.Scene.Assemblies);
        Assert.Null(room.Body.Assembly);

        room.Model.RedoCommand.Execute(null);
        Assert.Same(room.Chest, room.Drawer.Parent);
    });

    [Fact]
    public void TwoAssembliesPickedByTheirNamesGoIntoANewOneTogether() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Loose);
        room.Model.AssembleCommand.Execute(null);
        var lamp = room.Model.SelectedAssembly!;

        room.Pick(room.Chest, lamp);
        room.Model.AssembleCommand.Execute(null);
        var whole = room.Model.SelectedAssembly!;

        Assert.Same(whole, room.Chest.Parent);
        Assert.Same(whole, lamp.Parent);
        Assert.Same(room.Chest, room.Drawer.Parent);
        Assert.Equal(4, room.Scene.MembersOf(whole).Count);
        // Lit are the parts, and the one that was made; not each one inside by its own name.
        Assert.Equal([whole], room.Scene.Assemblies.Where(a => a.IsSelected));
    });

    [Fact]
    public void WhatIsMadeInsideAnAssemblyStaysInIt() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Drawer);
        room.Body.IsSelected = false;
        room.Model.RefreshSelection();

        // One part of the drawer by itself: an assembly in the drawer.
        room.Pick(room.Front);
        room.Model.AssembleCommand.Execute(null);
        var knobs = room.Front.Assembly!;
        Assert.Same(room.Drawer, knobs.Parent);
        Assert.Equal([room.Front, room.Box, room.Body], room.Scene.MembersOf(room.Chest));
    });

    [Fact]
    public void AssemblingWhatIsOneAssemblyAlreadyDoesNotWrapItInAnother() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Front, room.Box);
        room.Model.AssembleCommand.Execute(null);
        Assert.Equal([room.Chest, room.Drawer], room.Scene.Assemblies);
        Assert.Contains("Drawer", room.Model.Status);
    });

    [Fact]
    public void ClickingAPartPicksTheOutermostAndAHeadingPicksItsOwn() => RunSta(() =>
    {
        var room = Furnished();
        room.Scene.ClearSelection();
        room.Scene.SelectWithMates(room.Front);
        room.Model.RefreshSelection();
        Assert.True(room.Chest.IsSelected && room.Body.IsSelected);
        Assert.Same(room.Chest, room.Model.SelectedAssembly);
        Assert.True(room.Scene.IsOnlyItsAssembly(room.Box));

        room.Scene.ReleaseWithMates(room.Box);
        Assert.Empty(room.Scene.Selection);

        room.Pick(room.Drawer);
        Assert.Same(room.Drawer, room.Model.SelectedAssembly);
        Assert.False(room.Body.IsSelected || room.Chest.IsSelected);
        Assert.False(room.Scene.IsOnlyItsAssembly(room.Front));
    });

    [Fact]
    public void TheListSetsEachInUnderTheOneItStandsIn() => RunSta(() =>
    {
        var room = Furnished();
        Assert.Equal([room.Chest, room.Drawer, room.Front, room.Box, room.Body, room.Loose], room.Model.ListRows);
        Assert.Equal([0, 1, 2, 2, 1, 0], room.Model.ListRows.Select(r => r is Assembly a ? a.Depth : ((SceneObject)r).Depth));
        Assert.Equal((3, 2), (room.Chest.MemberCount, room.Drawer.MemberCount));

        room.Model.FoldAssemblyCommand.Execute(room.Drawer);
        Assert.Equal([room.Chest, room.Drawer, room.Body, room.Loose], room.Model.ListRows);
        room.Model.FoldAssemblyCommand.Execute(room.Chest);
        Assert.Equal([room.Chest, room.Loose], room.Model.ListRows);
        // Folded by itself, it is still folded when the one round it opens.
        room.Model.FoldAssemblyCommand.Execute(room.Chest);
        Assert.Equal([room.Chest, room.Drawer, room.Body, room.Loose], room.Model.ListRows);
    });

    [Fact]
    public void UngroupTakesOneLevelApart() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Drawer);
        room.Model.UngroupCommand.Execute(null);
        Assert.Equal([room.Chest], room.Scene.Assemblies);
        Assert.Same(room.Chest, room.Front.Assembly);
        room.Model.UndoCommand.Execute(null);
        Assert.Same(room.Drawer, room.Front.Assembly);

        room.Pick(room.Chest);
        room.Model.UngroupCommand.Execute(null);
        Assert.Equal([room.Drawer], room.Scene.Assemblies);
        Assert.Null(room.Drawer.Parent);
        Assert.Null(room.Body.Assembly);
        room.Model.UndoCommand.Execute(null);

        room.Pick(room.Chest);
        room.Drawer.IsSelected = true;
        room.Model.Undo.Execute(AssemblyTools.Ungroup(room.Scene, [room.Chest, room.Drawer]));
        Assert.Empty(room.Scene.Assemblies);
        Assert.All(room.Scene.Objects, o => Assert.Null(o.Assembly));
    });

    [Fact]
    public void LeavingGoesOutByOneAndAPickedAssemblyLeavesWhole() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Front);
        room.Model.LeaveAssemblyCommand.Execute(null);
        Assert.Same(room.Chest, room.Front.Assembly);
        room.Model.UndoCommand.Execute(null);

        room.Pick(room.Drawer);
        room.Model.LeaveAssemblyCommand.Execute(null);
        Assert.Null(room.Drawer.Parent);
        Assert.Equal([room.Front, room.Box], room.Scene.MembersOf(room.Drawer));
        Assert.Equal([room.Body], room.Scene.MembersOf(room.Chest));
        room.Model.UndoCommand.Execute(null);
        Assert.Same(room.Chest, room.Drawer.Parent);
    });

    [Fact]
    public void AnAssemblyGoesIntoAnotherButNeverIntoItself() => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Loose);
        room.Model.AssembleCommand.Execute(null);
        var lamp = room.Model.SelectedAssembly!;

        room.Pick(room.Chest);
        Assert.Equal([lamp], room.Model.AssembliesToPutInto);
        room.Model.PutIntoAssemblyCommand.Execute(room.Drawer);
        Assert.Null(room.Chest.Parent);

        room.Pick(lamp);
        Assert.Equal([room.Chest, room.Drawer], room.Model.AssembliesToPutInto);
        room.Model.PutIntoAssemblyCommand.Execute(room.Drawer);
        Assert.Same(room.Drawer, lamp.Parent);
        Assert.True(room.Loose.IsIn(room.Chest));
        room.Model.UndoCommand.Execute(null);
        Assert.Null(lamp.Parent);
    });

    [Fact]
    public void AHiddenPartGoesAlongWithItsAssembly() => RunSta(() =>
    {
        var room = Furnished();
        room.Box.IsHidden = true;
        room.Pick(room.Chest, room.Loose);
        room.Model.AssembleCommand.Execute(null);
        // The chest is picked by its name, so the loose one joins it, and nothing in it is moved out.
        Assert.Same(room.Chest, room.Loose.Assembly);
        Assert.Same(room.Drawer, room.Box.Assembly);
        Assert.Same(room.Chest, room.Drawer.Parent);
    });

    [Fact]
    public void ReassemblePutsEveryPartBackHoweverDeep() => RunSta(() =>
    {
        var room = Furnished();
        room.Front.Position += new Vector3(7, 0, 0);
        room.Body.Position += new Vector3(0, 9, 0);
        room.Pick(room.Chest);
        room.Model.ReassembleCommand.Execute(null);
        Assert.Equal(0, room.Front.Position.X, 3);
        Assert.Equal(0, room.Body.Position.Y, 3);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyIsNestedAsTheOriginalIs(bool paste) => RunSta(() =>
    {
        var room = Furnished();
        room.Pick(room.Chest);
        if (paste)
        {
            room.Model.CopyCommand.Execute(null);
            room.Model.PasteCommand.Execute(null);
        }
        else room.Model.DuplicateCommand.Execute(null);

        var made = room.Scene.Assemblies.Except([room.Chest, room.Drawer]).ToList();
        Assert.Equal(2, made.Count);
        Assert.Null(made[0].Parent);
        Assert.Same(made[0], made[1].Parent);
        Assert.Equal((3, 2), (room.Scene.MembersOf(made[0]).Count, room.Scene.MembersOf(made[1]).Count));
        Assert.Equal([made[0]], room.Scene.Assemblies.Where(a => a.IsSelected));
        Assert.Equal(4 + 3, room.Scene.Objects.Count);

        // The inner one alone is copied as one that stands in none.
        room.Pick(room.Drawer);
        room.Model.DuplicateCommand.Execute(null);
        Assert.Null(room.Model.SelectedAssembly!.Parent);
    });

    [Fact]
    public void DropToPlateSetsTheOutermostDownAsOneBlock() => RunSta(() =>
    {
        var room = Furnished();
        room.Front.Position = room.Front.Position with { Z = 55 };
        room.Box.Position = room.Box.Position with { Z = 45 };
        room.Body.Position = room.Body.Position with { Z = 35 };
        room.Pick(room.Chest);
        room.Model.AlignToPlateCommand.Execute(null);
        Assert.Equal([35f, 25f, 15f], new[] { room.Front, room.Box, room.Body }.Select(o => MathF.Round(o.Position.Z, 3)));

        room.Pick(room.Drawer);
        room.Model.AlignToPlateCommand.Execute(null);
        Assert.Equal([25f, 15f, 15f], new[] { room.Front, room.Box, room.Body }.Select(o => MathF.Round(o.Position.Z, 3)));
    });

    [Fact]
    public void AProjectKeepsWhatStandsInWhatAndABrokenOneOpens() => RunSta(() =>
    {
        var room = Furnished();
        room.Drawer.IsExpanded = false;
        string path = Path.Combine(Path.GetTempPath(), $"nested-{Guid.NewGuid():N}.3mf");
        try
        {
            SceneSerializer.Save(path, room.Scene);
            var scene = new Scene();
            foreach (var o in SceneSerializer.Load(path)) scene.Objects.Add(o);
            Assert.Equal(["Chest", "Drawer"], scene.Assemblies.Select(a => a.Name));
            Assert.Same(scene.Assemblies[0], scene.Assemblies[1].Parent);
            Assert.Equal((true, false), (scene.Assemblies[0].IsExpanded, scene.Assemblies[1].IsExpanded));
        }
        finally { File.Delete(path); }

        // Of a part copied by itself, the drawer and the chest it stands in come along by name.
        var back = SceneSerializer.FromBytes(SceneSerializer.ToBytes([room.Front]));
        Assert.Equal("Chest", back[0].Assembly!.Parent!.Name);
    });

    [Fact]
    public void WhatIsMadeFromPartsOfTwoDrawersGoesInTheChestBothStandIn() => RunSta(() =>
    {
        var room = Furnished();
        var union = new SceneObject("Union", Mesh.Combine([room.Front.ToWorldMesh(), room.Body.ToWorldMesh()])).Centred();
        room.Model.Undo.Execute(new ReplaceObjectsCommand("Union", [room.Front, room.Body], [union]));
        Assert.Same(room.Chest, union.Assembly);

        var joined = new SceneObject("Drawer in one", room.Box.ToWorldMesh()).Centred();
        room.Model.Undo.Execute(new ReplaceObjectsCommand("Union", [room.Box], [joined]));
        Assert.Same(room.Drawer, joined.Assembly);
    });

    [Fact]
    public void APickedOuterAssemblyColoursAndHidesWhatIsDeepInIt() => RunSta(() =>
    {
        var room = Furnished();
        room.Chest.Colour = new Vector3(1, 0, 0);
        room.Pick(room.Chest);
        Assert.Equal(new Vector3(1, 0, 0), room.Front.Tint);
        Assert.True(room.Front.InPickedAssembly);

        room.Model.ToggleAssemblyHiddenCommand.Execute(room.Chest);
        Assert.True(room.Front.IsHidden && room.Body.IsHidden && room.Drawer.AllHidden && room.Chest.AllHidden);
    });

    [Fact]
    public void AClickOnAnInnerHeadingOfAPickedAssemblyPicksThatOne() => RunSta(() =>
    {
        var room = Furnished();
        room.Scene.ClearSelection();
        room.Model.RefreshSelection();
        var rows = new ObservableCollection<object>(room.Model.ListRows);
        var list = new ListBox { ItemsSource = rows, SelectionMode = SelectionMode.Extended };
        var window = new Window { Width = 300, Height = 300, Content = list, ShowInTaskbar = false };
        window.Show();
        window.UpdateLayout();
        var sync = new SelectionListSync(list, room.Scene);
        sync.ChangedFromList += room.Model.RefreshSelection;

        try
        {
            list.SelectedItem = room.Chest;
            Assert.Equal(5, list.SelectedItems.Count);

            // A plain click on a row that is lit already: it alone is left.
            list.SelectedItem = null;
            list.SelectedItem = room.Drawer;
            Assert.Same(room.Drawer, room.Model.SelectedAssembly);
            Assert.False(room.Body.IsSelected);
            Assert.Equal(3, list.SelectedItems.Count);

            // Only the click's own answer is told of here: the rest goes dark at once.
            list.SelectedItem = room.Chest;
            Assert.Same(room.Chest, room.Model.SelectedAssembly);
            list.SelectedItems.Remove(room.Drawer);
            Assert.Equal([room.Body], room.Scene.Selection);
            Assert.Null(room.Model.SelectedAssembly);
        }
        finally
        {
            sync.Dispose();
            window.Close();
        }
    });
}
