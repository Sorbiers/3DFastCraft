using System.Numerics;
using FastCraft3D.Geometry;

namespace FastCraft3D.View;

/// <summary>What each kind of thing in a survey is called, and the color it is shown in: a map's.</summary>
public static class TerrainWords
{
    public static (string Name, Vector3 Colour) Of(TerrainMatter matter) => matter switch
    {
        TerrainMatter.Water => ("Water", Rgb(0x4A, 0x90, 0xC8)),
        TerrainMatter.Road => ("Roads", Rgb(0x6B, 0x70, 0x78)),
        TerrainMatter.Rail => ("Rail", Rgb(0x8A, 0x5A, 0x44)),
        TerrainMatter.Plants => ("Plants", Rgb(0x4F, 0x8F, 0x4A)),
        TerrainMatter.Bridge => ("Bridges", Rgb(0xB9, 0xBD, 0xC4)),
        TerrainMatter.Building => ("Buildings", Rgb(0xD0, 0x7A, 0x56)),
        _ => ("Ground", Rgb(0xC9, 0xB8, 0x8C))
    };

    private static Vector3 Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);
}
