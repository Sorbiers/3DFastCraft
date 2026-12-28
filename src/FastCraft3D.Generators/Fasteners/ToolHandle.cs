using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Fasteners;

public enum TangShape
{
    [ShownAs("Round hole")] Round,
    [ShownAs("Flat, tapered")] Flat,
    [ShownAs("None")] None
}

/// <summary>A handle for a file, a chisel or a screwdriver, with the hole for its tang.</summary>
public sealed class ToolHandle : Generator<ToolHandle.Settings>
{
    /// <summary>The least left standing round the hole.</summary>
    private const float LeastWall = 1.6f;

    public override string Id => "fastener.tool-handle";
    public override int Version => 1;
    public override string Category => "Fasteners";
    public override string Title => "Tool handle";
    public override string Summary => "A handle for a file, a chisel or a screwdriver, with the hole for its tang.";

    public sealed record Settings(
        [Length("Length", 50, 200, Size = SizeAxis.Z)] float Length = 106f,
        [Length("Thickness", 14, 60, Size = SizeAxis.XY, Hint = "At its fullest")] float Thickness = 28f,
        [Number("Flattened", 0, 35, UnitText = "%", Hint = "Thinner one way than the other, so that it does not turn in the hand")] float Flattened = 14f,
        [Length("Collar", 8, 50, Hint = "The diameter of the round end the tool goes in. For a metal ferrule, the ferrule's inside.")] float Collar = 16f,
        [Length("Collar length", 2, 50)] float CollarLength = 14.6f,
        [Choice("Tang", Group = "Tang", Hint = "The part of the tool that goes into the handle")] TangShape Tang = TangShape.Round,
        [Length("Tang diameter", 1, 30, Group = "Tang"), ShowWhen(nameof(Tang), TangShape.Round)] float TangDiameter = 5f,
        [Length("Tang width", 2, 40, Group = "Tang", Hint = "Where it goes in"), ShowWhen(nameof(Tang), TangShape.Flat)] float TangWidth = 8f,
        [Length("Width at the tip", 1, 40, Group = "Tang", Hint = "The same as the width for a tang that does not narrow"), ShowWhen(nameof(Tang), TangShape.Flat)] float TangTip = 3f,
        [Length("Tang thickness", 0.5, 20, Group = "Tang"), ShowWhen(nameof(Tang), TangShape.Flat)] float TangThickness = 3f,
        [Length("Depth", 5, 180, Group = "Tang", Hint = "How far it goes in"), ShowWhen(nameof(Tang), TangShape.Round, TangShape.Flat)] float Depth = 45f,
        [Clearance("Tang fit", 0, 1, Group = "Tang", Fit = PrinterFit.Press, Hint = "Added all round the tang. Printed holes come out small."), ShowWhen(nameof(Tang), TangShape.Round, TangShape.Flat)] float Fit = 0.1f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("File, flat tang", Default with { Tang = TangShape.Flat, TangWidth = 8, TangTip = 3, TangThickness = 3, Depth = 45 }),
        ("Needle file", Default with { Length = 75, Thickness = 18, Collar = 11, CollarLength = 9, TangDiameter = 3, Depth = 35 }),
        ("Screwdriver, 6 mm shaft", Default with { Thickness = 32, Collar = 18, TangDiameter = 6, Depth = 60 })
    ];

    private static HandleForm Form(Settings s) => new(s.Length, s.Thickness, s.Collar, s.CollarLength, s.Flattened / 100f);

    /// <summary>Half the hole's width and thickness at a height: a tapered tang's narrows on the way in.</summary>
    private static (float Along, float Over) Hole(Settings s, float z)
    {
        if (s.Tang == TangShape.Round) return (s.TangDiameter / 2f + s.Fit, s.TangDiameter / 2f + s.Fit);
        float width = s.TangWidth + (MathF.Min(s.TangTip, s.TangWidth) - s.TangWidth) * Math.Clamp(z / s.Depth, 0f, 1f);
        return (width / 2f + s.Fit, s.TangThickness / 2f + s.Fit);
    }

    /// <summary>
    /// What is left round the hole at its thinnest. The grip is an ellipse, so the hole's corner is measured in the
    /// circle it is squashed from, which reads the wall a little thin and never thick.
    /// </summary>
    private static float Wall(Settings s)
    {
        var form = Form(s);
        float least = float.MaxValue;
        for (int i = 0; i <= 60; i++)
        {
            float z = s.Depth * i / 60f, squash = form.SquashAt(z);
            var (along, over) = Hole(s, z);
            float corner = s.Tang == TangShape.Round ? along / squash : MathF.Sqrt(along * along + over * over / (squash * squash));
            least = MathF.Min(least, squash * (form.RadiusAt(z) - corner));
        }
        return least;
    }

    protected override IEnumerable<string> Check(Settings s, Printer printer)
    {
        var form = Form(s);
        if (s.Thickness < form.Shoulder * 2f) yield return $"The grip has to be thicker than the collar: at least {form.Shoulder * 2f:0.#} mm.";
        else if (form.GripTo - form.GripFrom < 0.5f * s.Thickness) yield return "Too short for its thickness and collar: make it longer, or either of them smaller.";
        else if (s.Tang != TangShape.None && s.Depth > s.Length - 5f) yield return $"The hole would come out at the end: at most {s.Length - 5f:0.#} mm deep.";
        else if (s.Tang != TangShape.None && Wall(s) < LeastWall) yield return $"Under {LeastWall:0.#} mm would be left round the hole. Make the collar thicker, or the hole smaller or less deep.";
    }

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        var handle = ReadyShapes.ToolHandle(Form(s));
        var notes = new List<string>();
        if (s.Tang != TangShape.None)
        {
            Mesh hole;
            if (s.Tang == TangShape.Round) hole = Shapes.Cylinder(s.TangDiameter / 2f + s.Fit, -1f, s.Depth);
            else
            {
                List<Vector2> At(float z)
                {
                    var (along, over) = Hole(s, z);
                    return Shapes.Rect(-along, -over, along, over);
                }
                hole = Shapes.Loft([(-1f, At(0)), (0f, At(0)), (s.Depth, At(s.Depth))]);
            }
            handle = Shapes.Subtract(handle, hole);
            notes.Add("Glue the tang in with epoxy. Do not drive it in: a printed handle splits along its layers.");
        }
        notes.Add("Print it standing on the collar, with a brim, and with four walls or more.");
        return new Generated([new GeneratedPart("Tool handle", handle, Role: "handle")], notes);
    }
}
