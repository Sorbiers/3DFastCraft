using FastCraft3D.Geometry;

namespace FastCraft3D.Model;

/// <summary>
/// Which parts touch, one way or another, and so are one thing: a roof, the walls it is on and the
/// chimney on it. Print check asks it to tell what is in the air, and Open in slicer to keep a model
/// in one piece.
/// </summary>
public static class Touching
{
    /// <summary>How near two parts are when one rests on the other. Well under a layer.</summary>
    private const float Resting = 0.05f;

    /// <summary>
    /// The parts, by number, in blocks that belong together: those that touch, and those of one
    /// assembly whether they touch or not. In the order the parts come in.
    /// </summary>
    public static List<List<int>> Blocks(IReadOnlyList<PrintPart> parts, CancellationToken token = default)
    {
        var together = Together(parts, parts.Select(p => new Lazy<Mesh>(() => MeshTransform.Transformed(p.Mesh, p.Transform))).ToList(), token);
        foreach (var assembly in Enumerable.Range(0, parts.Count).Where(i => parts[i].Assembly is not null).GroupBy(i => parts[i].Assembly))
            foreach (int i in assembly) together[Root(together, i)] = Root(together, assembly.First());

        return Enumerable.Range(0, parts.Count).GroupBy(i => Root(together, i)).Select(g => g.ToList()).ToList();
    }

    /// <summary>For each part another it touches, on to one that is its own: see <see cref="Root"/>.</summary>
    internal static int[] Together(IReadOnlyList<PrintPart> parts, IReadOnlyList<Lazy<Mesh>> worlds, CancellationToken token)
    {
        var together = Enumerable.Range(0, parts.Count).ToArray();
        var surfaces = worlds.Select(w => new Lazy<MeshDistance.Surface>(() => new MeshDistance.Surface(w.Value))).ToList();
        for (int i = 0; i < parts.Count; i++)
            for (int j = i + 1; j < parts.Count; j++)
            {
                if (parts[i].Bounds.IsEmpty || parts[j].Bounds.IsEmpty) continue;
                if (Root(together, i) == Root(together, j) || !Near(parts[i].Bounds, parts[j].Bounds)) continue;
                token.ThrowIfCancellationRequested();
                if (MeshDistance.Between(surfaces[i].Value, surfaces[j].Value) is { } gap && gap.Distance <= Resting
                    || Holds(parts[i], worlds[i], parts[j], worlds[j]) || Holds(parts[j], worlds[j], parts[i], worlds[i]))
                    together[Root(together, i)] = Root(together, j);
            }

        return together;
    }

    /// <summary>The one part that stands for all those a part is together with.</summary>
    internal static int Root(int[] together, int i)
    {
        while (together[i] != i) i = together[i] = together[together[i]];
        return i;
    }

    private static bool Near(Bounds a, Bounds b) =>
        a.Min.X <= b.Max.X + Resting && b.Min.X <= a.Max.X + Resting
        && a.Min.Y <= b.Max.Y + Resting && b.Min.Y <= a.Max.Y + Resting
        && a.Min.Z <= b.Max.Z + Resting && b.Min.Z <= a.Max.Z + Resting;

    /// <summary>Whether one is wholly in the solid of another, where their surfaces come nowhere near each other.</summary>
    private static bool Holds(PrintPart outer, Lazy<Mesh> outerWorld, PrintPart inner, Lazy<Mesh> innerWorld)
    {
        if (!outer.Health.IsWatertight || inner.Bounds.Min.X < outer.Bounds.Min.X || inner.Bounds.Min.Y < outer.Bounds.Min.Y || inner.Bounds.Min.Z < outer.Bounds.Min.Z
            || inner.Bounds.Max.X > outer.Bounds.Max.X || inner.Bounds.Max.Y > outer.Bounds.Max.Y || inner.Bounds.Max.Z > outer.Bounds.Max.Z) return false;
        return new SolidLookup(outerWorld.Value).Contains(innerWorld.Value.Positions[0]);
    }
}
