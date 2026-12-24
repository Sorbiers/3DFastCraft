using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Organisers;

/// <summary>
/// A hook for pegboard on the 25.4 mm (one inch) grid with quarter-inch holes: a peg whose end
/// slants up behind the board, a straight one below it to stop it turning, and an arm out front with
/// its tip turned up. Printed lying on its side, so the arm's layers run along it.
///
/// It is put in tilted, arm up, the slanted end first, and let down until the lower peg is in. The
/// first one's end was a block that turned down behind the board: it wanted a hole of 9 mm, and the
/// hook's own back would have been in its way. What goes through was found by trying every way of
/// sliding and tilting it, and the test for it still does.
/// </summary>
public sealed class PegboardHook : Generator<PegboardHook.Settings>
{
    public const float Pitch = 25.4f;
    public const float Hole = 6.35f;

    /// <summary>
    /// The upper peg, thin enough to be tilted through its hole: 4.6 mm still goes through a board of
    /// 6.4, and this leaves a print room to come out fat. A thicker board wants a thinner one.
    /// </summary>
    private static float Upper(float board) => board <= 6.5f ? 4.4f : 4f;

    /// <summary>The lower peg goes straight in, and is as thick as its hole lets it be.</summary>
    private const float Lower = 5.4f;

    /// <summary>The upper peg's slanted end, from the bend to the middle of its tip.</summary>
    private const float Tail = 8f;

    public override string Id => "organiser.pegboard-hook";
    public override int Version => 2; // 2: pegs that go into the board
    public override string Category => "Organizers";
    public override string Title => "Pegboard hook";
    public override string Summary => "A hook for one-inch pegboard with quarter-inch holes.";

    public sealed record Settings(
        [Length("Reach", 10, 150, Hint = "How far the arm comes out from the board")] float Reach = 50f,
        [Length("Tip", 0, 40, Hint = "How far the arm's end turns up")] float Tip = 10f,
        [Length("Thickness", 5, 10, Hint = "How wide the hook is, as it lies printed; the pegs are as thick as a hole takes")] float Thickness = 6f,
        [Length("Board", 2, 8, Hint = "The pegboard's thickness: 3.2 or 6.4 for the usual kinds")] float Board = 5f);

    protected override IEnumerable<(string Name, Settings Settings)> Shipped =>
    [
        ("Short hook", Default with { Reach = 30, Tip = 8 }),
        ("Long hook", Default with { Reach = 120, Tip = 15 }),
        ("Shelf bracket", Default with { Reach = 80, Tip = 0, Thickness = 10 })
    ];

    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        // In the plane: X out from the board, Y up it; stood up along Z by the thickness.
        const float back = 4f, arm = 5f, flat = 0.5f;
        float low = Lower / 2f + 1.4f, high = low + Pitch;
        float t = s.Thickness, upper = Upper(s.Board) / 2f;

        // Both pegs lie on the plate with the hook, cut a little flat there so that they print
        // without supports; the lower is cut more, to have the one middle with the upper.
        float middle = upper - flat;

        // Far enough through for the bend to be clear of the board's back.
        var bend = new Vector3(-(s.Board + 0.6f + upper * MathF.Tan(MathF.PI / 8f)), high, middle);
        var slant = Matrix4x4.CreateRotationZ(-MathF.PI / 4f) * Matrix4x4.CreateTranslation(bend);
        float reach = MathF.Min(s.Board, 4f);

        var pegs = Shapes.Union(
            Shapes.RodAlongX(upper, bend.X, 0.5f, high, middle),
            MeshTransform.Transformed(Shapes.RodAlongX(upper, -Tail, 0, 0, 0), slant),
            Ball(upper, bend),
            Ball(upper, Vector3.Transform(new Vector3(-Tail, 0, 0), slant)),
            Shapes.RodAlongX(Lower / 2f, -reach + Lower / 2f, 0.5f, low, middle),
            Ball(Lower / 2f, new Vector3(-reach + Lower / 2f, low, middle)));

        token.ThrowIfCancellationRequested();
        var hook = Shapes.Union(
            Shapes.Box(0, 0, 0, back, high + upper + 1.5f, t),
            Shapes.Box(0, 0, 0, s.Reach, arm, t),
            Shapes.Box(s.Reach - arm, 0, 0, s.Reach, arm + s.Tip, t),
            Shapes.Intersect(pegs, Shapes.Box(-60, -60, 0, 60, 60, MathF.Min(t, 20f))));

        return new Generated([new GeneratedPart("Pegboard hook", hook, Role: "hook")],
            ["To put it in, hold it with the arm pointing up, push the slanted end through the upper hole, and let the arm down until the lower peg is in."]);

        static Mesh Ball(float radius, Vector3 at) => MeshTransform.Transformed(Primitives.Sphere(radius, 24, 16), Matrix4x4.CreateTranslation(at));
    }
}
