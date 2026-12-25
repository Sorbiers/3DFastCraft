using System.Numerics;
using System.Runtime.ExceptionServices;
using FastCraft3D.Geometry;
using FastCraft3D.Render;
using HelixToolkit.Wpf.SharpDX;
using Xunit;

namespace FastCraft3D.Tests;

public class ShadowCoverTests
{
    private static Bounds Part(float x, float y, float height) => new(new Vector3(x - 10, y - 10, 0), new Vector3(x + 10, y + 10, height));

    /// <summary>The toolkit's own cover was 100 mm across, so a part near the plate's edge cast no shadow and a tall one's was cut off.</summary>
    [Fact]
    public void EveryPartIsInTheLightsPictureWhereverItStands()
    {
        var parts = new[] { Part(0, 0, 160), Part(90, -90, 20), Part(-300, 40, 60) };
        var cover = ShadowCover.For(parts);

        foreach (var part in parts)
        {
            float reach = Vector3.Max(Vector3.Abs(part.Min), Vector3.Abs(part.Max)).Length();
            Assert.True(cover.Width / 2 >= reach, $"{cover.Width} wide for a part {reach} out");
            Assert.True(cover.Distance > reach, "the light stands inside the scene");
            Assert.True(cover.Far > cover.Distance + reach);
        }
    }

    [Fact]
    public void ANudgeDoesNotChangeItAndAnEmptyPlateHasOne()
    {
        Assert.Equal(ShadowCover.For([Part(60, 0, 40)]), ShadowCover.For([Part(61, 1, 40)]));
        Assert.True(ShadowCover.For([]).Width > 0);
        Assert.True(ShadowCover.For([]).Bias is > 0 and < 0.01);
    }

    /// <summary>Reflections are drawn under the board. Classic's is solid, and hid them.</summary>
    [Fact]
    public void ClassicsPlateIsSeenThroughOnlyWhileItReflects()
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                static int SeenThrough(bool reflects) => BuildPlateVisual.Create(new PlateLook(200, 200, 200, false, false, false, "mm", 1, Endless: true, Reflects: reflects))
                    .OfType<MeshGeometryModel3D>().Count(m => m.IsTransparent);
                Assert.Equal(0, SeenThrough(false));
                Assert.Equal(2, SeenThrough(true));
            }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
