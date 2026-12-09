using System.Numerics;

namespace FastCraft3D.Model;

/// <summary>
/// One of the printer's filaments as the project knows it: the colour it prints in and what it is
/// called. A part names the one that prints it by number - see <see cref="SceneObject.Filament"/>.
/// </summary>
public readonly record struct FilamentSlot(Vector3 Colour, string Name)
{
    /// <summary>White and unnamed, until somebody says what is loaded.</summary>
    public static FilamentSlot Blank => new(Vector3.One, "");

    public bool IsBlank => Colour == Vector3.One && string.IsNullOrEmpty(Name);
}
