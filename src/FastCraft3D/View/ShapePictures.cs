using System.Collections.Concurrent;
using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastCraft3D.Geometry;
using FastCraft3D.Io;

namespace FastCraft3D.View;

/// <summary>A picture of each ready-made shape, drawn from the shape itself the first time it is wanted and kept while the app runs.</summary>
public static class ShapePictures
{
    private static readonly Vector3[] Colours =
    [
        new(0.30f, 0.55f, 0.85f), new(0.93f, 0.55f, 0.24f), new(0.40f, 0.72f, 0.45f), new(0.80f, 0.36f, 0.42f), new(0.58f, 0.44f, 0.80f)
    ];

    private static readonly ConcurrentDictionary<ReadyShape, Lazy<byte[]?>> drawn = new();

    /// <summary>As a PNG; null when it could not be drawn, and the shape is then listed without one.</summary>
    public static byte[]? Png(ReadyShape shape) => drawn.GetOrAdd(shape, s => new Lazy<byte[]?>(() =>
    {
        try { return MeshThumbnail.Png([(ReadyShapes.Create(s), Colours[(int)s % Colours.Length])], 176); }
        catch (Exception) { return null; }
    })).Value;

    public static async Task<ImageSource?> Image(ReadyShape shape) => Of(await Task.Run(() => Png(shape)));

    /// <summary>A PNG as a picture to show; null for none, or for one that will not decode.</summary>
    public static ImageSource? Of(byte[]? png)
    {
        if (png is null) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(png);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
