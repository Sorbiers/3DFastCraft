using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.View;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>The picture for people: in perspective, with everything in it, on a floor with shadows.</summary>
public class StudioShotTests
{
    private const int W = 200, H = 150;
    private static readonly Vector3 Red = new(0.8f, 0.15f, 0.1f), Green = new(0.1f, 0.7f, 0.15f);

    private static Mesh At(Mesh mesh, float x, float y, float z) => MeshTransform.Transformed(mesh, Matrix4x4.CreateTranslation(x, y, z));

    private static byte[] Shot(float azimuth, float elevation, params (Mesh, Vector3)[] parts) => StudioShot.Render(parts, W, H, azimuth, elevation)!;

    private static (int R, int G, int B) Pixel(byte[] of, int x, int y) => (of[(y * W + x) * 3], of[(y * W + x) * 3 + 1], of[(y * W + x) * 3 + 2]);

    private static List<(int X, int Y)> Where(byte[] of, Func<(int R, int G, int B), bool> it) =>
        Enumerable.Range(0, W * H).Select(k => (X: k % W, Y: k / W)).Where(p => it(Pixel(of, p.X, p.Y))).ToList();

    private static bool IsRed((int R, int G, int B) p) => p.R > p.G + 40 && p.R > p.B + 40;
    private static bool IsGreen((int R, int G, int B) p) => p.G > p.R + 30 && p.G > p.B + 30;

    [Fact]
    public void NothingIsLeftOutWhateverTheShapeAndTheWayItIsSeen()
    {
        Mesh[] shapes = [At(Primitives.Box(300, 10, 5), 90, 0, 2.5f), At(Primitives.Prism(6, 250, 24), -40, 10, 125), At(Primitives.Sphere(0.4f, 24, 12), 5, 5, 0.4f), At(Primitives.Box(400, 400, 2), 0, 0, 1)];
        foreach (var shape in shapes)
            foreach (var (azimuth, elevation) in new[] { (32f, 20f), (-140f, 60f), (0f, 5f), (80f, 85f), (20f, -40f) })
            {
                var red = Where(Shot(azimuth, elevation, (shape, Red)), IsRed);
                Assert.NotEmpty(red);
                int left = red.Min(p => p.X), right = W - 1 - red.Max(p => p.X), top = red.Min(p => p.Y), bottom = H - 1 - red.Max(p => p.Y);
                Assert.True(Math.Min(Math.Min(left, right), Math.Min(top, bottom)) >= 3, $"{azimuth} {elevation}: {left} {right} {top} {bottom}");
                // And it fills the picture one way or the other, in the middle of it.
                Assert.True(left + right < W * 0.32 || top + bottom < H * 0.36, $"{azimuth} {elevation}: {left} {right} {top} {bottom}");
                Assert.InRange(left - right, -W * 0.1, W * 0.1);
            }
    }

    [Fact]
    public void WhatIsNearLooksLarger()
    {
        var shot = Shot(0, 20, (At(Primitives.Box(20, 20, 20), -30, -60, 10), Red), (At(Primitives.Box(20, 20, 20), 30, 60, 10), Green));
        Assert.True(Where(shot, IsRed).Count > 1.3 * Where(shot, IsGreen).Count);
    }

    [Fact]
    public void ItStandsOnAFloorWithAShadowAndNoneFromBelow()
    {
        int Darkest(byte[] shot) => Enumerable.Range(0, W * H).Select(k => Pixel(shot, k % W, k / W)).Where(p => Math.Abs(p.R - p.B) < 25 && Math.Abs(p.R - p.G) < 25).Min(p => p.G);
        var above = Shot(20, 30, (At(Primitives.Box(20, 20, 40), 0, 0, 20), Red));
        Assert.InRange(Darkest(above), 60, 190);
        Assert.True(Pixel(above, 3, 3).G > 195, $"{Pixel(above, 3, 3)}");

        var below = Shot(20, -30, (At(Primitives.Box(20, 20, 40), 0, 0, 20), Red));
        var red = Where(below, IsRed);
        int low = red.Min(p => p.X) - 2, high = red.Max(p => p.X) + 2;
        Assert.All(Enumerable.Range(0, W * H).Where(k => k % W < low || k % W > high), k => Assert.True(Pixel(below, k % W, k / W).G > 195));
    }

    /// <summary>A mesh out of an STL has corners of its own in every triangle, and a barrel of it was all staves.</summary>
    [Fact]
    public void ARoundPartIsSmoothThoughItsTrianglesShareNoCorners()
    {
        var barrel = At(Primitives.Prism(30, 60, 24), 0, 0, 30);
        var loose = new Mesh(barrel.Indices.Select(i => barrel.Positions[i]), Enumerable.Range(0, barrel.Indices.Count));
        var shot = Shot(0, 5, (loose, Red));
        var row = Where(shot, IsRed).Where(p => p.Y == H / 2 + 10).OrderBy(p => p.X).Select(p => Pixel(shot, p.X, p.Y).R).ToList();
        var steps = row.Zip(row.Skip(1), (a, b) => Math.Abs(a - b)).Skip(4).SkipLast(4).ToList();
        Assert.True(row.Count > 30 && steps.Max() < 14, $"{row.Count} across, a step of {steps.Max()}");
    }

    [Fact]
    public void NothingToDrawIsNoPicture()
    {
        Assert.Null(StudioShot.Render([], W, H, 30, 20));
        Assert.Null(StudioShot.Render([(new Mesh(), Red)], W, H, 30, 20));
        byte[] png = StudioShot.Png([(Primitives.Box(10, 10, 10), Red)], W, H, 30, 20)!;
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
    }
}
