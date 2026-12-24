using System.Numerics;
using FastCraft3D.Generators;
using FastCraft3D.Generators.Clips;
using FastCraft3D.Generators.Organisers;
using FastCraft3D.Geometry;
using Xunit;

namespace FastCraft3D.Tests;

/// <summary>Small parts that have to go on something: whether they do.</summary>
public class PegboardHookTests
{
    /// <summary>
    /// The hook as it hangs is got out of the board by sliding and tilting it, any way there is - and what
    /// comes out goes in. The one before looked right, was closed and printed, and went into no pegboard:
    /// its end wanted a hole of 9 mm.
    /// </summary>
    [Theory]
    [InlineData(3.2f, 6f)]
    [InlineData(5f, 5f)]
    [InlineData(6.4f, 6f)]
    [InlineData(6.4f, 10f)]
    [InlineData(8f, 6f)]
    public void TheHookGoesIntoTheBoardAndHoldsThere(float board, float thickness)
    {
        var made = new PegboardHook().Make(new PegboardHook.Settings(Board: board, Thickness: thickness), Printer.Default);
        Assert.True(made.Refusal is null, made.Refusal);
        var hook = Assert.Single(made.Parts).Mesh;

        // Lying on the plate all along, the pegs too.
        Assert.Contains(hook.Positions, p => p.X < -board - 3f && p.Z < 1e-3f);

        // Seen along the board, cut through the middle of the pegs, where they are thickest.
        float middle = (board <= 6.5f ? 4.4f : 4f) / 2f - 0.5f;
        var outline = Outline(hook, middle).Where(p => p.X < 1f).ToList();
        float upperY = outline.Where(p => p.X is < -0.3f and > -1f).Max(p => p.Y) - (board <= 6.5f ? 2.2f : 2f), lowerY = upperY - 25.4f;

        // Its end stands well past the hole's edge, or a pull on the arm would have it out.
        Assert.True(outline.Where(p => p.X < -board - 0.3f).Max(p => p.Y) - upperY > PegboardHook.Hole / 2f + 3f);

        bool Free(float x, float y, float turn)
        {
            var (sin, cos) = MathF.SinCos(turn);
            foreach (var p in outline)
            {
                float across = p.X, up = p.Y - upperY;
                float px = x + across * cos - up * sin, py = y + across * sin + up * cos;
                if (px is > -0.02f || px < -board + 0.02f) continue;
                float half = PegboardHook.Hole / 2f + 0.02f;
                if (MathF.Abs(py) > half && MathF.Abs(py - (lowerY - upperY)) > half) return false;
            }
            return true;
        }

        const float step = 0.2f, angle = MathF.PI / 90f;
        var seen = new HashSet<(int, int, int)> { (0, 0, 0) };
        var open = new Stack<(int X, int Y, int T)>([(0, 0, 0)]);
        bool isOut = false;
        Assert.True(Free(0, 0, 0), "it does not even fit where it is to hang");
        while (open.Count > 0 && !isOut)
        {
            var (i, j, k) = open.Pop();
            var (sin, cos) = MathF.SinCos(k * angle);
            isOut = outline.All(p => i * step + p.X * cos - (p.Y - upperY) * sin > 0f);

            // Turned first and then drawn out, the last pushed being the first tried: quicker than all ways alike.
            foreach (var (di, dj, dk) in new[] { (-1, 0, 0), (0, 0, -1), (0, -1, 0), (0, 1, 0), (1, 0, 0), (0, 0, 1), (0, 1, 1), (0, -1, 1), (1, -1, 1), (1, 1, 1), (1, 0, 1) })
            {
                var next = (X: i + di, Y: j + dj, T: k + dk);
                if (next.X is < -10 or > 130 || Math.Abs(next.Y) > 70 || next.T is < -5 or > 55 || !seen.Add(next)) continue;
                if (Free(next.X * step, next.Y * step, next.T * angle)) open.Push(next);
            }
        }
        Assert.True(isOut, "there is no way to get it out, and so none to get it in");
    }

    /// <summary>Points a third of a millimetre apart along where a mesh is cut at a height.</summary>
    private static List<Vector2> Outline(Mesh mesh, float z)
    {
        var points = new List<Vector2>();
        for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
        {
            var ends = new List<Vector2>();
            for (int e = 0; e < 3; e++)
            {
                var a = mesh.Positions[mesh.Indices[t + e]];
                var b = mesh.Positions[mesh.Indices[t + (e + 1) % 3]];
                if (a.Z < z == b.Z < z) continue;
                var at = Vector3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z));
                ends.Add(new Vector2(at.X, at.Y));
            }
            if (ends.Count < 2) continue;
            int n = (int)MathF.Ceiling(Vector2.Distance(ends[0], ends[1]) / 0.33f) + 1;
            for (int k = 0; k <= n; k++) points.Add(Vector2.Lerp(ends[0], ends[1], k / (float)n));
        }
        return points;
    }

    /// <summary>With an M4 hole in a strip 4 mm wide the clip came out in three pieces, each of them closed.</summary>
    [Fact]
    public void ACableClipIsOnePieceOrIsRefusedWithTheWidthItWants()
    {
        var clip = new CableClip();
        foreach (var screw in Enum.GetValues<ScrewHole>())
            foreach (float width in new[] { 4f, 5.8f, 6.9f, 8f })
            {
                var made = clip.Make(new CableClip.Settings(Width: width, Screw: screw, Count: 2), Printer.Default);
                bool fits = screw == ScrewHole.None || width >= (screw == ScrewHole.M3 ? 5.8f : 6.9f);
                Assert.Equal(fits, !made.IsRefused);
                if (fits) Assert.Single(MeshComponents.Split(Assert.Single(made.Parts).Mesh));
                else Assert.Contains(screw == ScrewHole.M3 ? "5.8 mm" : "6.9 mm", made.Refusal);
            }

        var narrow = new CableClip.Settings(Width: 4f, Screw: ScrewHole.None);
        Assert.Equal(6.9f, ((CableClip.Settings)clip.Adjusted(narrow, narrow with { Screw = ScrewHole.M4 }, "Screw")).Width, 3);
    }

    [Fact]
    public void AHookTooShallowForItsFitIsRefusedWithTheDepthItWants()
    {
        var snap = new SnapFit();
        Assert.Contains("0.7 mm or more", snap.Make(new SnapFit.Settings(Hook: 0.3f, Fit: 0.4f), Printer.Default).Refusal);
        Assert.Null(snap.Make(new SnapFit.Settings(Hook: 0.7f, Fit: 0.4f), Printer.Default).Refusal);
    }
}
