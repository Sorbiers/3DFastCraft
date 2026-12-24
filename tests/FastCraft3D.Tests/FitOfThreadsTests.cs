using System.Diagnostics;
using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Boxes;
using FastCraft3D.Geometry;
using FastCraft3D.Model;
using Xunit;

namespace FastCraft3D.Tests;

public class FitOfThreadsTests
{
    /// <summary>
    /// A jar and the lid screwed on it, a little out of turn, so that their threads run into each other.
    /// What they share is right however its edges come out, and the answer is there at once: turned down
    /// for its edges, it was worked out again the slow way, and the window stood still for two minutes.
    /// </summary>
    [Fact]
    public void TheFitOfTwoThreadsIsMeasuredWithoutAWait()
    {
        var made = new ScrewJar().Make(new ScrewJar.Settings(60f, 70f, Floor: 3f), Printer.Default);
        SceneObject Put(GeneratedPart part, float turnX, float turnZ, float z)
        {
            var middle = part.Mesh.ComputeBounds().Center;
            var mesh = MeshTransform.Transformed(part.Mesh, Matrix4x4.CreateTranslation(-middle) * Matrix4x4.CreateRotationX(turnX) * Matrix4x4.CreateRotationZ(turnZ));
            return new SceneObject(part.Name, mesh) { Position = new Vector3(0, 0, z) };
        }

        var lid = Put(made.Parts[1], MathF.PI, 0, 93.5f);
        var clock = Stopwatch.StartNew();
        var crossed = Fit.Between(Put(made.Parts[0], 0, 0, 61f), lid);
        var clear = Fit.Between(Put(made.Parts[0], 0, 230 * MathF.PI / 180f, 61f), lid);

        Assert.InRange(crossed.SharedMm3, 330, 345);
        Assert.True(clear.SharedMm3 < 1, $"{clear.SharedMm3:0.0} mm3 shared where the threads are clear");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed.TotalSeconds:0} s");
    }
}
