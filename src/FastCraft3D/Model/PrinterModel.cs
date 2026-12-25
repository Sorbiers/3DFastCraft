namespace FastCraft3D.Model;

/// <summary>
/// A printer that is sold, and how much it prints: across X, across Y and up, in millimetres.
///
/// The sizes are the ones OrcaSlicer's own profiles give, as of December 2026, and not the makers'
/// adverts: a P1S is sold as 256 mm tall and its slicer stops at 250, which is what a part has to fit.
/// Read as facts and typed in here; nothing of the profiles themselves is used.
///
/// Not every printer there is. One that is missing has its three numbers typed, as always.
/// </summary>
public sealed record PrinterModel(string Name, float Width, float Depth, float Height)
{
    public static IReadOnlyList<PrinterModel> All { get; } =
    [
        new("Anycubic Kobra", 220, 220, 250),
        new("Anycubic Kobra 2", 220, 220, 250),
        new("Anycubic Kobra 2 Max", 420, 420, 500),
        new("Anycubic Kobra 2 Neo", 220, 220, 250),
        new("Anycubic Kobra 2 Plus", 320, 320, 400),
        new("Anycubic Kobra 2 Pro", 220, 220, 250),
        new("Anycubic Kobra 3", 255, 255, 260),
        new("Anycubic Kobra 3 Max", 426, 420, 501),
        new("Anycubic Kobra S1", 250, 250, 250),
        new("Anycubic Kobra S1 Max", 350, 350, 350),
        new("Anycubic Kobra X", 260, 260, 260),
        new("Artillery Sidewinder X2", 300, 300, 400),
        new("Artillery Sidewinder X4 Plus", 300, 310, 400),
        new("Artillery Sidewinder X4 Pro", 240, 250, 260),
        new("Bambu Lab A1", 256, 256, 256),
        new("Bambu Lab A1 mini", 180, 180, 180),
        new("Bambu Lab A2L", 330, 320, 325),
        new("Bambu Lab H2C", 330, 320, 325),
        new("Bambu Lab H2D", 350, 320, 325),
        new("Bambu Lab H2S", 340, 320, 340),
        new("Bambu Lab P1P", 256, 256, 250),
        new("Bambu Lab P1S", 256, 256, 250),
        new("Bambu Lab P2S", 256, 256, 256),
        new("Bambu Lab X1 Carbon", 256, 256, 250),
        new("Bambu Lab X1E", 256, 256, 250),
        new("Bambu Lab X2D", 256, 256, 261),
        new("Creality CR-10", 300, 300, 400),
        new("Creality Ender-3", 220, 220, 250),
        new("Creality Ender-3 Pro", 220, 220, 250),
        new("Creality Ender-3 S1", 220, 220, 270),
        new("Creality Ender-3 V2", 220, 220, 250),
        new("Creality Ender-3 V3", 220, 220, 250),
        new("Creality Ender-3 V3 KE", 220, 220, 245),
        new("Creality Ender-3 V3 Plus", 300, 300, 330),
        new("Creality Ender-3 V3 SE", 220, 220, 250),
        new("Creality Ender-5", 220, 220, 300),
        new("Creality Ender-5 Plus", 350, 350, 400),
        new("Creality Hi", 260, 260, 300),
        new("Creality K1", 220, 220, 250),
        new("Creality K1 Max", 300, 300, 300),
        new("Creality K1 SE", 220, 220, 250),
        new("Creality K1C", 220, 220, 250),
        new("Creality K2", 260, 260, 260),
        new("Creality K2 Plus", 350, 350, 350),
        new("Creality K2 Pro", 300, 300, 300),
        new("Elegoo Centauri", 256, 256, 256),
        new("Elegoo Centauri Carbon", 256, 256, 256),
        new("Elegoo Centauri Carbon 2", 256, 256, 256),
        new("Elegoo Neptune 3 Pro", 230, 230, 280),
        new("Elegoo Neptune 4", 230, 230, 265),
        new("Elegoo Neptune 4 Max", 426, 426, 480),
        new("Elegoo Neptune 4 Plus", 325, 325, 385),
        new("Elegoo Neptune 4 Pro", 230, 230, 265),
        new("Flashforge AD5X", 220, 220, 220),
        new("Flashforge Adventurer 5M", 220, 220, 220),
        new("Flashforge Adventurer 5M Pro", 220, 220, 220),
        new("Prusa CORE One", 250, 220, 270),
        new("Prusa CORE One L", 300, 300, 331),
        new("Prusa MINI+", 180, 180, 180),
        new("Prusa MK3S+", 250, 210, 210),
        new("Prusa MK3.5", 250, 210, 210),
        new("Prusa MK4", 250, 210, 220),
        new("Prusa MK4S", 250, 210, 220),
        new("Prusa XL", 360, 360, 360),
        new("Qidi Q1 Pro", 245, 245, 240),
        new("Qidi Q2", 270, 270, 256),
        new("Qidi X-Max 3", 325, 325, 315),
        new("Qidi X-Max 4", 390, 390, 340),
        new("Qidi X-Plus 3", 280, 280, 270),
        new("Qidi X-Plus 4", 305, 305, 280),
        new("Snapmaker A350", 320, 350, 325),
        new("Snapmaker J1", 324, 200, 200),
        new("Snapmaker U1", 270, 270, 270),
        new("Sovol SV06", 220, 220, 250),
        new("Sovol SV06 Plus", 300, 300, 340),
        new("Sovol SV07", 220, 220, 250),
        new("Sovol SV08", 350, 350, 345),
        new("Sovol Zero", 152.4f, 152.4f, 152.4f),
        new("Voron 0.1", 120, 120, 120),
        new("Voron 2.4 250", 250, 250, 225),
        new("Voron 2.4 300", 300, 300, 275),
        new("Voron 2.4 350", 350, 350, 325),
        new("Voron Trident 250", 250, 250, 250),
        new("Voron Trident 300", 300, 300, 250),
        new("Voron Trident 350", 350, 350, 250),
    ];

    public static PrinterModel? Find(string? name) => All.FirstOrDefault(m => m.Name == name);

    /// <summary>Whether a printable area is this printer's.</summary>
    public bool Has(float width, float depth, float height) =>
        MathF.Abs(Width - width) < 0.05f && MathF.Abs(Depth - depth) < 0.05f && MathF.Abs(Height - height) < 0.05f;
}
