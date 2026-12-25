using System.IO;
using System.Xml.Linq;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The edition for the Microsoft Store: how the app knows it is that one, and what its manifest says.</summary>
public class PackagedTests
{
    private const string Package = @"C:\Program Files\WindowsApps\Somebody.3DFastCraft_5.0.0.0_x64__abc";

    [Theory]
    [InlineData(Package + @"\3DFastCraft.exe", Package, true)]
    [InlineData(Package + @"\3DFastCraft.exe", Package + @"\", true)]
    [InlineData(@"C:\Tools\3DFastCraft.exe", null, false)]
    [InlineData(@"C:\Tools\3DFastCraft.exe", Package, false)]
    [InlineData(Package + @"_other\3DFastCraft.exe", Package, false)]
    [InlineData(null, Package, false)]
    public void ItIsTheStoreEditionOnlyWhenTheExeIsInThePackageItRunsUnder(string? exe, string? package, bool expected) =>
        Assert.Equal(expected, Packaged.IsInside(exe, package));

    [Fact]
    public void ASlicerIsHandedFilesFromAFolderItCanSee()
    {
        Assert.Equal(@"C:\shared\slicer", SlicerCopies.FolderFor(@"C:\shared"));
        Assert.EndsWith(@"3DFastCraft\slicer", SlicerCopies.FolderFor(null));
        Assert.Null(Packaged.SharedFolder);
    }

    [Fact]
    public void TheManifestNamesTheAppItsFileAndTheNameAnAiClientStartsItBy()
    {
        var manifest = XDocument.Load(Path.Combine(Root(), "tools", "store", "AppxManifest.xml"));
        XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        XNamespace uap5 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/5";

        Assert.Equal("3DFastCraft.exe", manifest.Descendants().Single(e => e.Name.LocalName == "Application").Attribute("Executable")!.Value);
        Assert.Equal(ProjectFile.Extension, manifest.Descendants(uap + "FileType").Single().Value);
        Assert.Equal("3DFastCraft.exe", manifest.Descendants(uap5 + "ExecutionAlias").Single().Attribute("Alias")!.Value);
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "global.json"))) folder = folder.Parent;
        return folder.FullName;
    }
}
