using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Geometry.Csg;

namespace FastCraft3D.Model;

/// <summary>
/// How two parts stand to each other: how much of them is in the same place, or how wide the gap
/// is. One measurement for the Fit check button and for a model asking over MCP, so the two can
/// never say different things of the same parts.
/// </summary>
/// <param name="Overlap">The size of what they share, or nothing when they share none.</param>
/// <param name="SharedMm3">The volume of it.</param>
/// <param name="Nearest">Where they come closest; null when they overlap, or one of them is empty.</param>
public sealed record Fit(Vector3 Overlap, double SharedMm3, MeshDistance.Nearest? Nearest)
{
    /// <summary>Closer than this, in millimetres, is touching.</summary>
    private const float Touching = 0.005f;

    public bool Overlaps => SharedMm3 > 0;

    public static Fit Between(SceneObject a, SceneObject b)
    {
        var one = a.ToWorldMesh();
        var other = b.ToWorldMesh();

        var low = Vector3.Max(a.WorldBounds.Min, b.WorldBounds.Min);
        var high = Vector3.Min(a.WorldBounds.Max, b.WorldBounds.Max);

        // The boxes only say whether an overlap is possible. Everything reported is measured on the
        // parts themselves: from the boxes, round parts 2.6 mm apart were said to touch.
        if (high.X > low.X && high.Y > low.Y && high.Z > low.Z)
        {
            // Manifold's own answer, whatever its edges are like: it is only measured here. Two threads in
            // each other share a hundred slivers that touch at their corners, which is no solid to keep but
            // has the right volume; held to being one, it was turned down, and the old engine was at the
            // same question for two minutes with the window frozen. That one is for what Manifold cannot read.
            var shared = ManifoldCsg.Intersect(one, other) ?? LocalCsg.Apply(one, other, BooleanOp.Intersect);
            double volume = Math.Abs(shared.ComputeSignedVolume());
            if (volume >= 1e-6) return new Fit(shared.ComputeBounds().Size, volume, null);
        }

        return new Fit(Vector3.Zero, 0, MeshDistance.Between(one, other));
    }

    /// <summary>It in words, or nothing when there was nothing to measure.</summary>
    public string Describe(string a, string b) =>
        Overlaps ? $"{a} and {b} overlap by {Overlap.X:0.##} x {Overlap.Y:0.##} x {Overlap.Z:0.##} mm, "
                   + $"{SharedMm3 / 1000.0:0.###} cm3 of shared material."
        : Nearest is not { } near ? ""
        : near.Distance < Touching ? $"{a} and {b} touch but do not overlap - there is no gap between them."
        : $"{a} and {b} do not meet - {near.Distance:0.##} mm apart at the nearest.";
}
