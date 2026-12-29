namespace FastCraft3D.View;

/// <param name="Id">As the Custom tab names it: "Tools/Hole", "Library/box.lidded".</param>
/// <param name="Label">What it is listed as.</param>
/// <param name="Where">The tab it is on.</param>
/// <param name="Tip">What its tooltip says.</param>
/// <param name="Words">What people call it who do not know what it is called here, separated by commas.</param>
public sealed record FoundTool(string Id, string Label, string Where, string Tip, string Words);

/// <summary>
/// Finds a tool from what somebody would say they want to do: "make a hole", "round corners".
///
/// The buttons come from the ribbon itself, so a new one is found by its label and tooltip without
/// being listed anywhere. What is written down here is only what they do not say: the everyday
/// words for a thing, and the words other programs have for it.
/// </summary>
public static class ToolSearch
{
    /// <summary>Words that say nothing about which tool. Dropped, unless there is nothing else.</summary>
    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "to", "my", "of", "in", "on", "it", "its", "is", "this", "that", "with", "for", "from", "into", "and", "or",
        "i", "me", "how", "do", "does", "can", "want", "need", "please", "make", "making", "create", "add", "get", "put", "some",
        "object", "objects", "part", "parts", "model", "shape", "thing", "something", "tool", "up"
    };

    /// <summary>The everyday words for each button, and a clearer label where the ribbon's own needs its place on the tab to make sense.</summary>
    internal static readonly IReadOnlyDictionary<string, (string Words, string? Label)> Everyday = new Dictionary<string, (string, string?)>
    {
        ["Insert/Cube"] = ("box, block, square, rectangle, brick, cuboid, new shape", null),
        ["Insert/Cylinder"] = ("round bar, rod, tube, disc, disk, circle, peg, dowel, new shape", null),
        ["Insert/Cone"] = ("funnel, spike, point, new shape", null),
        ["Insert/Sphere"] = ("ball, round, globe, new shape", null),
        ["Insert/Pyramid"] = ("roof, spike, new shape", null),
        ["Insert/Wedge"] = ("ramp, slope, triangle, new shape", null),
        ["Insert/Torus"] = ("ring, donut, doughnut, hoop, new shape", null),
        ["Insert/Hexagon"] = ("six sides, hex, nut, prism, new shape", null),
        ["Insert/Tetrahedron"] = ("triangle pyramid, four sides, new shape", null),
        ["Insert/Shape..."] = ("ready made shapes, star, heart, arrow, egg, cove, molding, fillet strip, flared cone, curved cone, trumpet, hourglass, hyperboloid, handle, file handle, knife handle, spring, coil, helix, twisted column, brilliant, diamond, gem, crystal, octahedron, dodecahedron, icosahedron, dice, die, rounded cube, spinning top, toy, wave, wavy, ribbon, polyhedron, knot, moebius, mobius strip, new shape", "Shapes"),
        ["Insert/Custom"] = ("rounded box, rounded cube, smoother cylinder, segments, half sphere", "Custom shape"),
        ["Insert/Text"] = ("letters, words, writing, name tag, sign, label, font, keychain", null),
        ["Insert/Sketch"] = ("draw, drawing, outline, extrude, revolve, lathe, freehand, profile, polygon, picture under, background picture, reference image, trace, trace a photo, vectorize, vectorise, logo to outline, floor plan, house plan, home plan, walls, rooms", null),
        ["Insert/Import"] = ("open file, load, stl, obj, 3mf, glb, bring in, download", null),
        ["Insert/Library"] = ("ready made, catalogue, templates, presets, generators", null),

        ["Edit/Undo"] = ("go back, take back, mistake, reverse", null),
        ["Edit/Redo"] = ("forward, again", null),
        ["Edit/Copy"] = ("clipboard", null),
        ["Edit/Cut"] = ("clipboard, take away", null),
        ["Edit/Paste"] = ("clipboard", null),
        ["Edit/Duplicate"] = ("copy, clone, another, second, twice", null),
        ["Edit/In place"] = ("copy on top, clone in the same place", "Duplicate in place"),
        ["Edit/Repeat"] = ("pattern, array, many copies, copy several times, row, grid, circle of, ring of, stairs, steps, spiral stair, multiply", null),
        ["Edit/Delete"] = ("remove, erase, clear, get rid of", null),
        ["Edit/Set pivot"] = ("rotation point, turn about, origin, hinge point", null),
        ["Edit/Pivot to center"] = ("reset pivot, rotation point, middle, centre", null),
        ["Edit/Round"] = ("round corners, round edges, rounded, fillet, bevel, chamfer, soft edges, sharp edges", "Round edges"),
        ["Edit/Twist"] = ("spiral, screw shape, turn, swirl", null),
        ["Edit/Taper"] = ("narrow, thinner at the top, slope, flare, draft", null),
        ["Edit/Bend"] = ("curve, arch, hook, bow", null),
        ["Edit/Simplify"] = ("reduce triangles, fewer triangles, smaller file, decimate, low poly, too many triangles, slow", null),
        ["Edit/Grow / Shrink"] = ("offset, thicker, thinner, wall thickness, clearance, tolerance, inflate, expand", null),
        ["Edit/Stretch"] = ("longer, shorter, lengthen, shorten, extend, elongate, make bigger without scaling, too short, too small, resize a case", null),
        ["Edit/Trim"] = ("cut edge, shave, crop, outer edge", null),
        ["Edit/Hollow"] = ("empty inside, shell, walls, thin walls, save plastic, save filament, vase", null),
        ["Edit/Extrude down"] = ("flat bottom, flat base, base, fill under, ragged bottom, pull down", null),
        ["Edit/Color"] = ("colour, paint, repaint", null),

        ["Align/Drop to plate"] = ("on the bed, on the floor, floating, in the air, put down, ground, settle, below the plate", null),
        ["Align/Drop down"] = ("rest on, land on, stack, on top of, fall", null),
        ["Align/Place on face"] = ("lay flat, flat side down, stand on, tip over, turn over", null),
        ["Align/Best face down"] = ("orientation, best way up, auto orient, less support, fewer supports, how to print", null),
        ["Align/Align to face"] = ("snap to, attach, move against, touch, stick to", null),
        ["Align/Center face to face"] = ("centre, middle, concentric, lid on box, pin in hole, line up", null),
        ["Align/Fit"] = ("too big, scale down, shrink to plate, fit the bed, fit the printer", "Fit to the plate"),
        ["Align/Distribute"] = ("arrange, auto arrange, layout, spread out, nest, pack, tidy", "Distribute on the plate"),
        ["Align/Mirror X"] = ("flip, reflect, left and right hand, opposite", null),
        ["Align/Mirror Y"] = ("flip, reflect, front to back", null),
        ["Align/Mirror Z"] = ("flip, reflect, upside down", null),
        ["Align/Left"] = ("line up, align", "Align left"),
        ["Align/Center"] = ("line up, align, centre, middle", "Center along X"),
        ["Align/Right"] = ("line up, align", "Align right"),
        ["Align/Spread"] = ("even gaps, equal spacing, space out", "Spread evenly along X"),
        ["Align/Front"] = ("line up, align", "Align to the front"),
        ["Align/Center#2"] = ("line up, align, centre, middle", "Center along Y"),
        ["Align/Back"] = ("line up, align", "Align to the back"),
        ["Align/Spread#2"] = ("even gaps, equal spacing, space out", "Spread evenly along Y"),
        ["Align/Bottom"] = ("line up, align, same height", "Align bottoms"),
        ["Align/Center#3"] = ("line up, align, centre, middle, same height", "Center along Z"),
        ["Align/Top"] = ("line up, align, same height, flush", "Align tops"),
        ["Align/Spread#3"] = ("even gaps, equal spacing, space out", "Spread evenly along Z"),

        ["Tools/Subtract"] = ("cut out, take away, remove from, difference, boolean, carve, negative, hole in the shape of", null),
        ["Tools/Intersect"] = ("overlap, common, boolean, keep only", null),
        ["Tools/Merge"] = ("join, combine, union, unite, weld, glue together, boolean, one piece", null),
        ["Tools/Split"] = ("cut in half, cut in two, slice, divide, saw, separate, too tall", null),
        ["Tools/Split with connectors"] = ("too big to print, cut in two with pins, pegs, dowels, glue, big model", null),
        ["Tools/Connect objects"] = ("pins, pegs, dowels, plug together, attach, join without glue", null),
        ["Tools/Hole"] = ("make a hole, drill, screw hole, bolt, countersink, counterbore, nut, heat insert, threaded insert, bore", null),
        ["Tools/Edit hole"] = ("move hole, change hole, resize hole, bigger hole, smaller hole, remove hole, fill hole, close hole", null),
        ["Tools/Keyhole"] = ("hang on the wall, wall mount, picture hook, hanger", null),
        ["Tools/Repair"] = ("fix, broken, mend, not watertight, errors, holes in the mesh, not manifold, open edges", null),
        ["Tools/Rebuild"] = ("fuse, make printable, remesh, clean up, fix badly broken, merge failed, join torn, one solid, voxel, stubborn, ai model, scan, figure, ready to print, flat base, flatten faces, messy triangles", null),
        ["Print/Print check"] = ("will it print, can it print, ready to print, is it printable, check before printing, problems, validate, what is wrong", null),
        ["Tools/Emboss"] = ("engrave, raised letters, write on, text on, logo, picture on, svg, carve letters, stamp", null),
        ["Tools/Texture"] = ("pattern, knurl, grip, honeycomb, bricks, wood grain, tiles, rough surface, bumpy, ribs", null),
        ["Tools/Surface"] = ("face size, area, face information, copy a face", "Surface information"),
        ["Tools/Fit check"] = ("clearance, gap, collision, do they touch, overlap, interference, distance between", null),
        ["Tools/Measure"] = ("ruler, distance, length, how long, how big, dimension, tape", null),
        ["Tools/Fill up"] = ("fill inside, fill cavity, solid inside, pour, liquid, level, volume of a cup", null),
        ["Tools/Convex hull"] = ("wrap, shrink wrap, slot, rounded bar, skin", null),
        ["Tools/Voronoi"] = ("web, openwork, lattice, organic holes, cells, lamp", null),
        ["Tools/Cladding"] = ("brick wall, stone wall, logs, siding, house walls", null),
        ["Tools/Studs"] = ("bricks, planks, tiles, grain", null),
        ["Tools/Melt"] = ("smooth, soften, polish, facets, rough, lumpy, scan, round all edges, blend, smooth joint, smooth merge, soft merge, clay, organic, metaball, fillet between parts, knob, nose", null),
        ["Tools/Mold"] = ("mould, silicone, casting, cast, pour", null),
        ["Tools/Split to fit"] = ("too big to print, too large for the plate, cut into pieces, several plates, big model, slice up", null),
        ["Tools/Kit sprue"] = ("model kit, frame, runner, snap off", null),
        ["Tools/Corner tabs"] = ("warping, corners lift, brim, mouse ears, adhesion, stick to the bed", null),

        ["File/Feedback"] = ("report a bug, bug report, something is wrong, it crashed, suggest, idea, feature request, ask, contact, support, complain", null),
        ["File/New"] = ("empty, start again, clear everything", "New project"),
        ["File/Open"] = ("load, project", "Open a project"),
        ["File/Pin"] = ("favourite, favorite, star, keep", "Pin to the start page"),
        ["File/Start page"] = ("recent projects, home, welcome, favorites", null),
        ["File/Save"] = ("store, keep", null),
        ["File/Save as"] = ("save a copy, rename project", null),
        ["File/Save version"] = ("snapshot, backup, checkpoint", null),
        ["File/Versions"] = ("restore, older, backup, go back", null),
        ["File/History"] = ("steps, what was done, earlier, go back", null),
        ["File/Project"] = ("notes, summary, details", "Project notes and summary"),
        ["File/Export STL / OBJ"] = ("save stl, 3mf, obj, save a file for the slicer", "Export"),
        ["Print/Open in slicer"] = ("print, print it, 3d print, send to printer, slice for printing, slicer, bambu, orca, prusa, cura, creality, gcode", null),
        ["Print/Blueprint"] = ("drawing, dimensions, print on paper, pdf, plan, technical drawing", null),
        ["File/Export session"] = ("every step, steps as files", null),
        ["File/RecordButtonLabel"] = ("screenshots, pictures of each step, capture", "Record screenshots"),
        ["File/Web link"] = ("browser, share, phone, tablet, together", null),
        ["File/AI chat"] = ("ask, talk, lm studio, local model, assistant, help me, chatgpt, openai, gemini, claude, ollama, openrouter, llm, artificial intelligence", null),
        ["File/AI link"] = ("mcp, claude, chatgpt, assistant, artificial intelligence", null),
        ["Print/Plates"] = ("all plates, build plates, several plates, preview, overview, next plate, beds", null),
        ["Print/Printer profile"] = ("printer settings, filament, nozzle, layer height, tolerance, clearance", null),
        ["File/About"] = ("version, license, update, source", null),
        ["File/Shortcuts"] = ("keys, keyboard, hotkeys, help", "Keyboard shortcuts"),

        ["View/Zoom to fit"] = ("show all, see everything, lost, frame, camera", null),
        ["View/Top"] = ("look from above, camera", "Look from the top"),
        ["View/Front"] = ("camera", "Look from the front"),
        ["View/Right"] = ("side view, camera", "Look from the right"),
        ["View/Back"] = ("behind, camera", "Look from the back"),
        ["View/Left"] = ("side view, camera", "Look from the left"),
        ["View/Bottom"] = ("underneath, below, camera", "Look from below"),
        ["View/Isometric"] = ("corner view, camera, 3d view", null),
        ["View/Orthographic"] = ("no perspective, flat view, parallel", null),
        ["View/Wireframe"] = ("show triangles, mesh, edges", null),
        ["View/X-ray"] = ("see through, transparent, inside, hidden", null),
        ["View/Outline"] = ("white line, edges", null),
        ["View/Plate"] = ("bed, hide plate, show plate, platform", "Show the plate"),
        ["View/Profile"] = ("cross-section, section view, cutaway, see inside, look inside, cut view, picture of the section", null),
        ["View/Overhangs"] = ("supports, steep, support needed, red faces", null),
        ["View/Filament color"] = ("ams, multicolor, multicolour, colours of filament", null),
        ["View/Scene"] = ("plate size, bed size, printer size, printer model, which printer, grid, light, shadows, background", "Plate, grid and light"),
    };

    /// <summary>Buttons that only open a list beside themselves, which has nowhere to open from here. What is in them is found by itself.</summary>
    internal static readonly IReadOnlySet<string> LeftOut = new HashSet<string> { "File/Recent", "Print/SlicerMenu" };

    /// <summary>A button of the ribbon as it is searched for.</summary>
    public static FoundTool Of(string id, string label, string where, string tip) =>
        Everyday.TryGetValue(id, out var known)
            ? new(id, known.Label ?? label, where, tip, known.Words)
            : new(id, label, where, tip, "");

    /// <summary>The tool to be found by what it is called on the screen as well, when that is not English.</summary>
    public static FoundTool In(FastCraft3D.Io.Phrases? language, FoundTool tool) => language is null ? tool
        : tool with { Words = $"{tool.Words}, {language.Of(tool.Label)}", Tip = $"{tool.Tip} {language.Of(tool.Tip)}" };

    /// <summary>The tools that answer to what was typed, the likeliest first. All of them, in their own order, for nothing.</summary>
    public static IReadOnlyList<FoundTool> Find(string? typed, IReadOnlyList<FoundTool> tools)
    {
        var said = Words(typed);
        if (said.Count == 0) return tools;

        var terms = said.Where(w => !Empty.Contains(w)).ToList();
        if (terms.Count == 0) terms = said;
        string phrase = string.Join(' ', said), core = string.Join(' ', terms);

        var scored = tools.Select((tool, order) => (tool, order, score: Score(tool, terms, phrase, core))).Where(t => t.score.Met > 0).ToList();
        if (scored.Count == 0) return [];

        // All the words, where some tool has them all; otherwise whatever has the most of them, so a
        // word nobody thought of does not leave the list empty.
        int most = scored.Max(t => t.score.Met);
        return scored.Where(t => t.score.Met == most).OrderByDescending(t => t.score.Points).ThenBy(t => t.order).Select(t => t.tool).ToList();
    }

    private static (int Met, int Points) Score(FoundTool tool, List<string> terms, string phrase, string core)
    {
        var label = Words(tool.Label);
        var phrases = tool.Words.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var everyday = Words(tool.Words);
        var tip = Words(tool.Tip);
        var where = Words(tool.Where);

        int met = 0, points = 0;
        foreach (string term in terms)
        {
            int best = Math.Max(Best(term, label, 100), Math.Max(Best(term, everyday, 70), Math.Max(Best(term, where, 30), Best(term, tip, 20))));
            // A slip of the finger, only against the words that name it: a tooltip has enough words to be near anything.
            if (best == 0 && term.Length >= 4 && label.Concat(everyday).Any(w => IsSlip(term, w))) best = 15;
            if (best == 0) continue;
            met++;
            points += best;
        }
        if (met == 0) return (0, 0);

        // Said just so: "round corners" is Round edges, though Corner tabs has a corner in its name.
        string name = string.Join(' ', label);
        if (name == phrase || name == core) points += 200;
        else if (phrases.Any(p => p.Equals(phrase, StringComparison.OrdinalIgnoreCase) || p.Equals(core, StringComparison.OrdinalIgnoreCase))) points += 120;
        else if (name.StartsWith(core, StringComparison.OrdinalIgnoreCase)) points += 40;
        return (met, points);
    }

    private static int Best(string term, List<string> words, int whole)
    {
        int best = 0;
        foreach (string word in words)
        {
            if (word == term) return whole;
            // As far as it has been typed, or with an ending on it: "corn", "corners", "rounding".
            if (term.Length >= 2 && word.StartsWith(term, StringComparison.Ordinal)) best = Math.Max(best, whole * 3 / 4);
            else if (word.Length >= 4 && term.Length - word.Length is > 0 and <= 3 && term.StartsWith(word, StringComparison.Ordinal)) best = Math.Max(best, whole * 2 / 3);
        }
        return best;
    }

    private static List<string> Words(string? text) =>
        (text ?? "").ToLowerInvariant().Split([.. (text ?? "").ToLowerInvariant().Where(c => !char.IsLetterOrDigit(c)).Distinct(), ' '],
            StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>One letter wrong, missing, added or swapped with the next.</summary>
    internal static bool IsSlip(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1 || a == b) return false;
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        string restA = a[i..], restB = b[i..];
        if (a.Length == b.Length)
            return restA[1..] == restB[1..] || restA.Length > 1 && restA[0] == restB[1] && restA[1] == restB[0] && restA[2..] == restB[2..];
        return a.Length > b.Length ? restA[1..] == restB : restA == restB[1..];
    }
}
