using FastCraft3D.Generators.Lithophanes;
using FastCraft3D.Geometry;

namespace FastCraft3D.Generators.Terrain;

/// <summary>
/// Ground from a LiDAR survey, listed in the Library. The survey has to be chosen from a file,
/// gigabytes of it, which a panel of numbers cannot do, so the entry opens the app's import of
/// it; what it makes here is only the hills on its tile.
/// </summary>
public sealed class LidarTerrain : Generator<LidarTerrain.Settings>, IOpensTool
{
    public override string Id => "terrain.lidar";
    public override int Version => 1;
    public override string Category => "Maps and terrain";
    public override string Title => "Terrain from LiDAR";
    public override string Summary => "A LiDAR point cloud (.las, .laz) as a solid tile of ground to print: bare ground, or with its buildings and trees.";
    public override bool IsBeta => false;

    public string Tool => "terrain";

    public sealed record Settings();

    /// <summary>Two hills and a valley, for the tile: ground with some shape to it, made without a file.</summary>
    protected override Generated Build(Settings s, Printer printer, CancellationToken token)
    {
        const int w = 60, h = 45;
        var heights = new float[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float a = (i - 18f) / 12f, b = (j - 20f) / 10f, c = (i - 44f) / 9f, d = (j - 28f) / 8f;
                heights[j * w + i] = 30f * MathF.Exp(-(a * a + b * b)) + 18f * MathF.Exp(-(c * c + d * d));
            }

        var tile = Geometry.Terrain.Build(new HeightGrid(w, h, 1.0, heights),
            new TerrainOptions { Width = 60, Base = 2, Exaggeration = 0.5f });
        return new Generated([new GeneratedPart("Terrain", tile, Role: "terrain")],
            ["Opens a .las or .laz point cloud to make into ground."]);
    }
}
