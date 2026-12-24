using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using FastCraft3D.Geometry;
using FastCraft3D.Io;
using FastCraft3D.Model;
using FastCraft3D.View;
using FastCraft3D.ViewModels;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Finding the slicers, and handing one a copy of the right things. None is ever started from here.</summary>
public sealed class SlicerTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("fc3d-slicer-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Program(params string[] path)
    {
        string file = Path.Combine([root, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    [Fact]
    public void SlicersAreFoundWhereverTheyWereInstalled()
    {
        string bambu = Program("Programs", "Bambu Studio", "bambu-studio.exe");
        Program("Programs", "Bambu Studio", "unins000.exe");
        string prusa = Program("Programs", "Prusa3D", "PrusaSlicer", "prusa-slicer.exe");
        Program("Programs", "Prusa3D", "PrusaSlicer", "prusa-slicer-console.exe");
        Program("Programs", "Accurate Accounts", "accounts.exe");
        string creality = Program("Programs", "Creality", "Creality Print 6.0", "CrealityPrint.exe");
        // On another drive: known only from Windows' list, by its icon or by its folder.
        string orca = Program("Elsewhere", "Tools", "orca-slicer.exe");
        string elegoo = Program("Elsewhere", "More", "elegoo-slicer.exe");
        string stranger = Program("Elsewhere", "Notes", "cura.exe");

        var found = Slicers.Find(
        [
            new("OrcaSlicer", $"\"{orca}\",0", null), new("ElegooSlicer version 1.1", null, Path.GetDirectoryName(elegoo) + "\\"),
            new("Bambu Studio", bambu, Path.GetDirectoryName(bambu)), new("Notes", stranger, null), new("Prusa something", "??|<>", "")
        ], [Path.Combine(root, "Programs"), Path.Combine(root, "Missing"), ""]);

        Assert.Equal([new("Bambu Studio", bambu), new("OrcaSlicer", orca), new("PrusaSlicer", prusa), new("Creality Print", creality), new Slicer("ElegooSlicer", elegoo)], found);
        Assert.Empty(Slicers.Find([], []));
    }

    [Fact]
    public void TwoVersionsAreToldApartTheLaterFirst()
    {
        Program("UltiMaker Cura 5.9.0", "UltiMaker-Cura.exe");
        Program("UltiMaker Cura 5.10.1", "UltiMaker-Cura.exe");

        Assert.Equal(["Cura (UltiMaker Cura 5.10.1)", "Cura (UltiMaker Cura 5.9.0)"], Slicers.Find([], [root]).Select(s => s.Name));
    }

    [Fact]
    public void OnlyOldCopiesNobodyHasSavedOverAreDeleted()
    {
        var now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        string Copy(double daysAgo) => SlicerCopies.Write(root, "house.3mf", now.AddDays(-daysAgo), p => File.WriteAllText(p, "x"));
        string old = Copy(8), saved = Copy(9), beside = Copy(10), recent = Copy(6);
        File.SetLastWriteTimeUtc(saved, now.AddDays(-8.9));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(beside)!, "settings.txt"), "the slicer's own");
        string mine = Program("My models", "keep.3mf");

        SlicerCopies.CleanUp(root, now);

        Assert.False(File.Exists(old) || Directory.Exists(Path.GetDirectoryName(old)));
        Assert.All([saved, beside, recent, mine], f => Assert.True(File.Exists(f), f));
        SlicerCopies.CleanUp(Path.Combine(root, "missing"), now);
    }

    // --- Handing it over -----------------------------------------------------------------------

    private sealed record Handed(string Program, string File);

    /// <summary>A model on a computer of its own: what it finds, starts and asks is the test's.</summary>
    private void WithModel(Func<MainViewModel, List<Handed>, List<string>, Task> body, MessageBoxResult answer = MessageBoxResult.No)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                var handed = new List<Handed>();
                var asked = new List<string>();
                Prompt.Elsewhere = (text, _) => { asked.Add(text); return answer; };
                try
                {
                    var model = new MainViewModel
                    {
                        LeavesTheComputerAlone = true, SlicerFolder = Path.Combine(root, "copies"),
                        StartSlicer = (program, file) => handed.Add(new(program, file)),
                        FindSlicers = () => [new("Bambu Studio", Program("bambu-studio.exe")), new("Cura", Program("cura.exe"))],
                        Choose = (_, question, _, _) => { asked.Add(question); return 0; }
                    };
                    await body(model, handed, asked);
                }
                catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static SceneObject Add(MainViewModel model, string name, float x, int plate = 1, float bottom = 0)
    {
        var o = new SceneObject(name, Primitives.Box(10, 10, 10)) { Position = new Vector3(x, 0, bottom + 5), Plate = plate };
        model.Scene.Objects.Add(o);
        return o;
    }

    private static List<string> Names(string file) => ThreeMf.Read(file).Select(p => p.Name).ToList();

    [Fact]
    public void ItAsksWhichOnceAndSendsWhatIsShownEachTimeAsANewFile() => WithModel(async (model, handed, asked) =>
    {
        Add(model, "Box", 0);
        Add(model, "Lid", 30).IsSelected = true;
        Add(model, "Spare", 60).IsHidden = true;
        int saved = 0;
        model.SettingsChanged += () => saved++;

        await model.OpenInSlicer(selectedOnly: false);
        await model.OpenInSlicer(selectedOnly: true);

        Assert.Single(asked);
        Assert.All(handed, h => Assert.EndsWith("bambu-studio.exe", h.Program));
        Assert.Equal(["Box", "Lid"], Names(handed[0].File));
        Assert.Equal(["Lid"], Names(handed[1].File));
        Assert.NotEqual(handed[0].File, handed[1].File);
        Assert.False(model.IsBusy);

        Assert.Equal(1, saved);
        Assert.EndsWith("bambu-studio.exe", model.Remembered.Slicer);
        var next = new MainViewModel();
        next.ApplySettings(model.Remembered);
        Assert.Equal(model.SlicerPath, next.SlicerPath);

        // Another from the menu is used from then on; one that has gone is asked about again.
        await model.OpenInSlicer(false, new Slicer("Cura", Program("cura.exe")));
        await model.OpenInSlicer(false);
        Assert.EndsWith("cura.exe", handed[^1].Program);
        File.Delete(model.SlicerPath!);
        model.FindSlicers = () => [new("Bambu Studio", Program("bambu-studio.exe"))];
        await model.OpenInSlicer(false);
        Assert.EndsWith("bambu-studio.exe", handed[^1].Program);
        Assert.Single(asked);
    });

    /// <summary>
    /// Bambu Studio puts each object down on the bed by itself, so a roof sent as one would lie beside
    /// its walls. What is loose stays an object of its own, to be moved about there.
    /// </summary>
    [Fact]
    public void PartsThatTouchGoAsOneObjectWithTheirNamesAndFilaments() => WithModel(async (model, handed, _) =>
    {
        Add(model, "Walls", 0);
        var roof = Add(model, "Roof", 0, bottom: 10);
        roof.Filament = 2;
        Add(model, "Loose", 40);
        var set = new Assembly("Pair");
        Add(model, "Left", 60).Assembly = set;
        Add(model, "Right", 85).Assembly = set;

        await model.OpenInSlicer(false, new Slicer("Bambu Studio", "bambu.exe"));

        using var zip = System.IO.Compression.ZipFile.OpenRead(handed[0].File);
        System.Xml.Linq.XDocument Part(string name)
        {
            using var stream = zip.GetEntry(name)!.Open();
            return System.Xml.Linq.XDocument.Load(stream);
        }
        var file = Part("3D/3dmodel.model");
        var ns = file.Root!.Name.Namespace;
        var byId = file.Descendants(ns + "object").ToDictionary(o => (string)o.Attribute("id")!);
        var plate = file.Descendants(ns + "item").Select(i => byId[(string)i.Attribute("objectid")!]).ToList();
        List<string> Made(System.Xml.Linq.XElement o) => o.Descendants(ns + "component").Select(c => (string)byId[(string)c.Attribute("objectid")!].Attribute("name")!).ToList();

        Assert.Equal(["Loose", "Walls", "Pair"], plate.Select(o => (string)o.Attribute("name")!));
        Assert.Equal([[], ["Walls", "Roof"], ["Left", "Right"]], plate.Select(Made));

        var settings = Part("Metadata/model_settings.config");
        string Value(System.Xml.Linq.XElement of, string key) => (string)of.Elements("metadata").Single(m => (string)m.Attribute("key")! == key).Attribute("value")!;
        Assert.Equal(plate.Select(o => (string)o.Attribute("id")!).Order(), settings.Root!.Elements("object").Select(o => (string)o.Attribute("id")!).Order());
        Assert.Equal([("Left", "1"), ("Loose", "1"), ("Right", "1"), ("Roof", "2"), ("Walls", "1")],
            settings.Descendants("part").Select(p => (Value(p, "name"), Value(p, "extruder"))).Order());

        // Read back, each stands where it stood.
        var back = ThreeMf.Read(handed[0].File);
        Assert.Equal(20f, back.Single(b => b.Name == "Walls").Mesh.ComputeBounds().Size.Z, 3);
        Assert.Equal(55f, back.Single(b => b.Name == "Pair").Mesh.ComputeBounds().Min.X, 3);
    });

    [Fact]
    public void OfSeveralPlatesItSendsTheOneChosen() => WithModel(async (model, handed, _) =>
    {
        Add(model, "One", 0);
        Add(model, "Two", 30, plate: 2);
        Add(model, "Three", 60, plate: 2);
        var slicer = new Slicer("Bambu Studio", "bambu.exe");
        IReadOnlyList<string> offered = [];
        int? pick = 1;
        model.Choose = (_, _, choices, _) => { offered = choices; return pick; };

        await model.OpenInSlicer(false, slicer);
        Assert.Equal(["Plate 1 - 1 object", "Plate 2 - 2 objects", "All of them together - 3 objects"], offered);
        Assert.Equal(["Two", "Three"], Names(handed[^1].File));
        Assert.EndsWith(" - plate 2.3mf", handed[^1].File);

        pick = 2;
        await model.OpenInSlicer(false, slicer);
        Assert.Equal(3, Names(handed[^1].File).Count);

        pick = null;
        await model.OpenInSlicer(false, slicer);
        Assert.Equal(2, handed.Count);
    });

    [Fact]
    public void WhatWouldNotPrintIsSaidFirstAndNotSentOnANo() => WithModel(async (model, handed, asked) =>
    {
        Add(model, "Sunk", 0, bottom: -3);

        await model.OpenInSlicer(false, new Slicer("Cura", "cura.exe"));

        Assert.Contains("3 mm below the plate", Assert.Single(asked));
        Assert.Empty(handed);
        Assert.Null(model.SlicerPath);
        Assert.False(model.IsBusy);
    });

    [Fact]
    public void WithAYesItGoesAnywayAndASlicerThatWillNotStartIsSaid() => WithModel(async (model, handed, asked) =>
    {
        Add(model, "Sunk", 0, bottom: -3);
        await model.OpenInSlicer(false, new Slicer("Cura", "cura.exe"));
        Assert.Single(handed);

        model.StartSlicer = (_, _) => throw new InvalidOperationException("no such program");
        await model.OpenInSlicer(false, new Slicer("Broken", "broken.exe"));
        Assert.Contains("no such program", asked[^1]);
        Assert.Equal("cura.exe", model.SlicerPath);
        Assert.False(model.IsBusy);

        // And for a scene worked on from a browser nothing is ever started here.
        model.StartSlicer = null;
        Assert.False(model.OpenInSlicerCommand.CanExecute(null));
        await model.OpenInSlicer(false, new Slicer("Cura", "cura.exe"));
        Assert.Contains("Nothing is started", asked[^1]);
    }, MessageBoxResult.Yes);
}
