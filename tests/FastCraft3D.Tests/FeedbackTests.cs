using System.IO;
using FastCraft3D.Io;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>What the app adds to feedback: enough to be of use, and nothing of who it is from.</summary>
public sealed class FeedbackTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("fc3d-feedback-").FullName;
    private string Log => Path.Combine(folder, "crash.log");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void ThePageIsOpenedWithTheVersionAndNothingOfTheCrash()
    {
        Assert.Equal("https://3dfastcraft.com/feedback/?kind=idea&version=4.16.0&windows=11%20%2826300%29&mode=Beginner",
            Feedback.Address(FeedbackKind.Idea, "4.16.0", "11 (26300)", "Beginner", crash: false));
        string odd = Feedback.Address(FeedbackKind.Problem, "4&text=x#y", "11", "Classic", crash: true);
        Assert.Contains("version=4%26text%3Dx%23y", odd);
        Assert.EndsWith("&crash=1", odd);

        Assert.Equal("11 (22000)", Feedback.WindowsName(new Version(10, 0, 22000)));
        Assert.Equal("10 (19045)", Feedback.WindowsName(new Version(10, 0, 19045)));
    }

    [Fact]
    public void ACrashSaysNothingOfWhoseComputerItWas()
    {
        const string text = """
            2026-12-23 10:00:00
            System.IO.IOException: Cannot open 'C:\Users\Pat Example\Documents\house.3mf' or c:/users/pat example/x.stl
               at Foo() in D:\a\src\Foo.cs:line 5, D:\Users\Someone\y
            """;

        string shown = Feedback.WithoutTheUser(text, @"C:\Users\Pat Example");

        Assert.DoesNotContain("Pat", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Someone", shown);
        Assert.Contains(@"'%USERPROFILE%\Documents\house.3mf'", shown);
        Assert.Contains(@"D:\a\src\Foo.cs:line 5", shown);
        Assert.Equal(20000, Feedback.WithoutTheUser(new string('x', 50000), "").Length);
    }

    [Fact]
    public void ACrashIsAskedAboutOnceAndAnOldOneNotAtAll()
    {
        var now = DateTime.UtcNow;
        Assert.False(Feedback.AskAboutCrash(Log, now));
        Assert.Null(Feedback.LastCrash(Log, now, ""));

        File.WriteAllText(Log, "It fell over");
        Assert.True(Feedback.AskAboutCrash(Log, now));
        Assert.False(Feedback.AskAboutCrash(Log, now));
        Assert.Equal("It fell over", Feedback.LastCrash(Log, now, ""));

        File.SetLastWriteTimeUtc(Log, now.AddMinutes(5));
        Assert.True(Feedback.AskAboutCrash(Log, now.AddMinutes(6)));

        File.SetLastWriteTimeUtc(Log, now.AddDays(-40));
        Assert.False(Feedback.AskAboutCrash(Log, now));
        Assert.Null(Feedback.LastCrash(Log, now, ""));
    }
}
