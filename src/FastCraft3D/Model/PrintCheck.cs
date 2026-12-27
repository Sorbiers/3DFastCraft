using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Model;

/// <summary>Good, worth a look, or in the way of printing.</summary>
public enum PrintState { Good, Look, Bad }

/// <summary>What is asked of the plate before it is printed, in the order it is told.</summary>
public enum PrintConcern { Closed, OnPlate, Fits, Overhangs }

/// <param name="Said">In a sentence, whichever way it came out.</param>
/// <param name="Parts">Those it is about; none when it is good.</param>
public sealed record PrintAnswer(PrintConcern Concern, PrintState State, string Said, IReadOnlyList<SceneObject> Parts);

/// <summary>A part as it stood when the check was asked for, so that it can be looked over away from the window.</summary>
public sealed record PrintPart(
    SceneObject Object, string Name, Mesh Mesh, Matrix4x4 Transform, Bounds Bounds, MeshHealth Health, Assembly? Assembly, bool IsLocked)
{
    public static PrintPart Of(SceneObject o) => new(o, o.Name, o.Mesh, o.Transform, o.WorldBounds, o.Health, o.Assembly?.Top, o.IsLocked);
}

/// <summary>
/// Whether what is on the plate will print: closed, standing on the plate, inside the printer, and
/// how much of it wants support. Each was to be found somewhere already - in Export, in the
/// Overhangs panel, by eye - and nobody looked in all of them.
/// </summary>
public sealed class PrintCheck
{
    /// <summary>How far off the plate, or past an edge, is still where it should be: the last of a sum of floats.</summary>
    private const float Slack = 0.01f;

    /// <summary>Less overhang than this, in square millimetres, is a rounded edge or a letter, and no printer minds.</summary>
    private const double LeastOverhang = 1.0;

    public required IReadOnlyList<PrintAnswer> Answers { get; init; }

    /// <summary>How far each part has to go up, or down where that is below nought, for everything to stand on the plate.</summary>
    public required IReadOnlyDictionary<SceneObject, float> Lifts { get; init; }

    /// <summary>The worst of them.</summary>
    public PrintState State => Answers.Count == 0 ? PrintState.Good : Answers.Max(a => a.State);

    /// <param name="printer">The printable area: across, back and up.</param>
    /// <param name="angle">How far from upright a face may lean before it wants support.</param>
    /// <param name="length">A length in millimetres as it is to be written.</param>
    /// <param name="bridge">The longest bridge that prints without support, in millimetres.</param>
    /// <param name="line">How wide a line the printer lays, to leave out small overhangs; nought to count them.</param>
    public static PrintCheck Of(IReadOnlyList<PrintPart> parts, Vector3 printer, float angle, Func<float, string> length, CancellationToken token = default,
        float bridge = Bridges.DefaultSpan, float line = 0f)
    {
        parts = parts.Where(p => p.Mesh.TriangleCount > 0).ToList();
        if (parts.Count == 0) return new PrintCheck { Answers = [], Lifts = new Dictionary<SceneObject, float>() };

        var worlds = parts.Select(p => new Lazy<Mesh>(() => MeshTransform.Transformed(p.Mesh, p.Transform))).ToList();
        var (standing, lifts) = Standing(parts, worlds, length, token);
        return new PrintCheck
        {
            Answers = [Closed(parts), standing, Fits(parts, printer, length), Overhang(parts, worlds, angle, bridge, line, length, token)],
            Lifts = lifts,
        };
    }

    private static PrintAnswer Closed(IReadOnlyList<PrintPart> parts)
    {
        var broken = parts.Where(p => !p.Health.IsPrintable).ToList();
        return broken.Count switch
        {
            0 => new(PrintConcern.Closed, PrintState.Good, parts.Count == 1 ? "It is a closed solid." : "Every part is a closed solid.", []),
            1 => new(PrintConcern.Closed, PrintState.Bad, $"{broken[0].Name}: {broken[0].Health.Describe()}.", Objects(broken)),
            _ => new(PrintConcern.Closed, PrintState.Bad, $"{Names(broken)} are not closed solids.", Objects(broken)),
        };
    }

    /// <summary>
    /// Below the plate a slicer cuts a part off, and in the air it prints it on support or refuses.
    /// A roof is in the air too, but on its walls: so parts that touch are taken as one thing, and what
    /// matters is whether that stands on the plate.
    /// </summary>
    private static (PrintAnswer, IReadOnlyDictionary<SceneObject, float>) Standing(
        IReadOnlyList<PrintPart> parts, List<Lazy<Mesh>> worlds, Func<float, string> length, CancellationToken token)
    {
        var lifts = new Dictionary<SceneObject, float>();
        if (parts.All(p => MathF.Abs(p.Bounds.Min.Z) <= Slack))
            return (new(PrintConcern.OnPlate, PrintState.Good, parts.Count == 1 ? "It stands on the plate." : "Everything stands on the plate.", []), lifts);

        var together = Touching.Together(parts, worlds, token);
        int Root(int i) => Touching.Root(together, i);

        float Lowest(IEnumerable<int> which) => which.Min(i => parts[i].Bounds.Min.Z);
        var everyone = Enumerable.Range(0, parts.Count).ToList();

        var sunk = parts.Where(p => p.Bounds.Min.Z < -Slack).OrderBy(p => p.Bounds.Min.Z).ToList();
        var afloat = everyone.GroupBy(Root).Where(g => Lowest(g) > Slack).OrderByDescending(g => Lowest(g)).ToList();
        var hanging = afloat.SelectMany(g => g).Select(i => parts[i]).ToList();

        // An assembly that is off the plate as a whole goes to it as a whole, whether or not its parts touch:
        // one by one, the lid would end up on the plate beside the box.
        foreach (var assembly in everyone.Where(i => parts[i].Assembly is not null).GroupBy(i => parts[i].Assembly))
        {
            if (MathF.Abs(Lowest(assembly)) <= Slack) continue;
            int first = assembly.First();
            foreach (int i in assembly) together[Root(i)] = Root(first);
        }
        foreach (var group in everyone.GroupBy(Root))
        {
            float low = Lowest(group);
            if (MathF.Abs(low) <= Slack || group.Any(i => parts[i].IsLocked)) continue;
            foreach (int i in group) lifts[parts[i].Object] = -low;
        }

        var said = new List<string>();
        if (sunk.Count > 0)
            said.Add($"{Names(sunk)} {(sunk.Count == 1 ? "reaches" : "reach")} {(sunk.Count == 1 ? "" : "up to ")}{length(-sunk[0].Bounds.Min.Z)} below the plate, and a slicer cuts that off.");
        if (hanging.Count > 0)
            said.Add($"{Names(hanging)} {(hanging.Count == 1 ? "is" : "are")} {(afloat.Count == 1 ? "" : "up to ")}{length(Lowest(afloat[0]))} above the plate with nothing underneath.");
        return (said.Count == 0
            ? new(PrintConcern.OnPlate, PrintState.Good, "Everything stands on the plate, or on something that does.", [])
            : new(PrintConcern.OnPlate, sunk.Count > 0 ? PrintState.Bad : PrintState.Look, string.Join(" ", said), Objects(sunk.Union(hanging))), lifts);
    }

    private static PrintAnswer Fits(IReadOnlyList<PrintPart> parts, Vector3 printer, Func<float, string> length)
    {
        string area = $"{length(printer.X)} x {length(printer.Y)} x {length(printer.Z)}";

        // Turned a quarter it may do yet, and then it is only in the wrong place.
        bool TooBig(PrintPart p) => p.Bounds.Size.Z > printer.Z + Slack
            || MathF.Max(p.Bounds.Size.X, p.Bounds.Size.Y) > MathF.Max(printer.X, printer.Y) + Slack
            || MathF.Min(p.Bounds.Size.X, p.Bounds.Size.Y) > MathF.Min(printer.X, printer.Y) + Slack;
        float Past(PrintPart p) => MathF.Max(
            MathF.Max(-p.Bounds.Min.X, p.Bounds.Max.X) - printer.X / 2f, MathF.Max(-p.Bounds.Min.Y, p.Bounds.Max.Y) - printer.Y / 2f);

        var big = parts.Where(TooBig).ToList();
        // Each plate is printed by itself and put in the middle as it is exported, so with several what
        // matters is how much room each one's parts take together, and not where they stand on the screen.
        var plates = parts.GroupBy(p => p.Object.Plate).OrderBy(g => g.Key).ToList();
        var off = plates.Count > 1 ? [] : parts.Except(big).Where(p => Past(p) > Slack).OrderByDescending(Past).ToList();
        var crowded = plates.Count == 1 ? [] : plates.Where(g => !g.Any(TooBig)
            && g.Select(p => p.Bounds).Aggregate((a, b) => a.Union(b)).Size is var all && (all.X > printer.X + Slack || all.Y > printer.Y + Slack)).ToList();
        var high = parts.Except(big).Where(p => p.Bounds.Max.Z > printer.Z + Slack).OrderByDescending(p => p.Bounds.Max.Z).ToList();

        var said = new List<string>();
        if (big.Count > 0) said.Add($"{Names(big)} {(big.Count == 1 ? "is" : "are")} too big for the printable area, {area}.");
        if (off.Count > 0) said.Add($"{Names(off)} {(off.Count == 1 ? "runs" : "run")} {(off.Count == 1 ? "" : "up to ")}{length(Past(off[0]))} off the edge.");
        if (crowded.Count > 0) said.Add($"What is on plate {string.Join(", ", crowded.Select(g => g.Key))} takes more room than {area}.");
        if (high.Count > 0) said.Add($"{Names(high)} {(high.Count == 1 ? "ends" : "end")} {length(high[0].Bounds.Max.Z)} up, and the printer reaches {length(printer.Z)}.");
        return said.Count == 0
            ? new(PrintConcern.Fits, PrintState.Good, plates.Count > 1 ? $"Each of the {plates.Count} plates fits the printable area, {area}." : $"Inside the printable area, {area}.", [])
            : new(PrintConcern.Fits, PrintState.Bad, string.Join(" ", said), Objects(big.Concat(off).Concat(crowded.SelectMany(g => g)).Union(high)));
    }

    private static PrintAnswer Overhang(IReadOnlyList<PrintPart> parts, List<Lazy<Mesh>> worlds, float angle, float bridge, float line, Func<float, string> length, CancellationToken token)
    {
        int small = 0;
        var leaning = new List<(PrintPart Part, double Area)>();
        List<float> crossed = [], tooLong = [];
        var sorted = Overhangs.Sorted(parts.Select((p, i) => (worlds[i].Value, p.Health.IsWatertight)).ToList(), angle, bridge, line, token);
        for (int i = 0; i < parts.Count; i++)
        {
            var found = sorted[i];
            small += found.Small;
            if (found.Area >= LeastOverhang) leaning.Add((parts[i], found.Area));
            crossed.AddRange(found.Short);
            tooLong.AddRange(found.Long);
        }

        string bridges = crossed.Count switch
        {
            0 => "",
            1 => $"A bridge of {length(crossed[0])} is short enough to print.",
            _ => $"{crossed.Count} bridges, the longest {length(crossed.Max())}, are short enough to print."
        };
        if (leaning.Count == 0 && small > 0)
            bridges = $"{(small == 1 ? "A small overhang prints as it is." : $"{small} small overhangs print as they are.")} {bridges}".TrimEnd();
        if (leaning.Count == 0)
            return new(PrintConcern.Overhangs, PrintState.Good,
                bridges.Length > 0 ? "Nothing wants support. " + bridges : $"Nothing leans out past {angle:0}°, so nothing wants support.", []);
        if (tooLong.Count > 0) bridges = $"The longest bridge is {length(tooLong.Max())}, over the {length(bridge)} allowed. " + bridges;

        var most = leaning.OrderByDescending(l => l.Area).Select(l => l.Part).ToList();
        double total = leaning.Sum(l => l.Area) / 100.0;
        return new(PrintConcern.Overhangs, PrintState.Look,
            $"{(total < 0.1 ? "Under 0.1" : $"{total:0.#}")} cm² leans out past {angle:0}° and may want support: {Names(most)}. {bridges}".TrimEnd(), Objects(most));
    }

    private static List<SceneObject> Objects(IEnumerable<PrintPart> parts) => parts.Select(p => p.Object).ToList();

    private static string Names(IReadOnlyList<PrintPart> parts) => parts.Count switch
    {
        1 => parts[0].Name,
        2 => $"{parts[0].Name} and {parts[1].Name}",
        3 => $"{parts[0].Name}, {parts[1].Name} and {parts[2].Name}",
        _ => $"{parts[0].Name}, {parts[1].Name} and {parts.Count - 2} more",
    };
}
