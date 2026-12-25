using System.Numerics;
using FastCraft3D.Geometry;
using FastCraft3D.Model;

namespace FastCraft3D.ViewModels;

/// <summary>One shape of a batch: what it is, and where, how big and how turned, each left out to take the default.</summary>
public sealed record ShapeOrder(PrimitiveKind Kind, Vector3? Size, Vector3? Centre, Vector3? Rotation, Vector3? Colour, string? Name);

/// <summary>
/// Many shapes put on the plate at once, sized, placed and turned, in one step to undo - for an AI
/// model over MCP. Built a battlement at a time, with an insert and a move for each, forty of them
/// took four minutes and left forty steps, and the copies queued along the plate on their way.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The most one batch takes: a castle's worth of battlements is a few dozen.</summary>
    public const int MostShapes = 500;

    /// <summary>Adds the shapes and selects them, in order. Nothing is added when there are none.</summary>
    public IReadOnlyList<SceneObject> AddShapes(IReadOnlyList<ShapeOrder> orders)
    {
        var made = new List<SceneObject>();
        var names = new List<string>();
        foreach (var order in orders.Take(MostShapes))
        {
            int segments = order.Kind is PrimitiveKind.Cylinder or PrimitiveKind.Cone or PrimitiveKind.Sphere
                ? 100 : Primitives.DefaultSegments;
            var mesh = Primitives.Create(order.Kind, segments: segments);
            string name = Scene.UniqueName(string.IsNullOrWhiteSpace(order.Name) ? order.Kind.ToString() : order.Name.Trim(), names);
            names.Add(name);

            var own = mesh.ComputeBounds().Size;
            static float To(float mesh, float want) => mesh > 1e-6f && want > 1e-4f ? want / mesh : 1f;
            var scale = order.Size is { } size ? new Vector3(To(own.X, size.X), To(own.Y, size.Y), To(own.Z, size.Z)) : Vector3.One;

            var o = new SceneObject(name, mesh)
            {
                Colour = order.Colour ?? NextAutomaticColour(),
                Origin = order.Kind,
                // As Insert has it: without this, Round refused a cube for having come in a list.
                IsPristine = true,
                Scale = scale,
                Rotation = order.Rotation ?? Vector3.Zero,
            };

            // The middle of its box where it was asked for; by default standing on the plate at the
            // middle, as Insert puts one. Placed by the box rather than the origin, so a cone or a
            // turned wedge lands where it was meant.
            o.Position = Vector3.Zero;
            var box = o.ToWorldMesh().ComputeBounds();
            var wanted = order.Centre ?? new Vector3(0, 0, box.Size.Z / 2f);
            o.Position = wanted - box.Center;
            made.Add(o);
        }

        if (made.Count == 0) return made;
        Undo.Execute(Added(made.Count == 1 ? $"Insert {made[0].Origin}" : $"Add {made.Count} shapes", made));
        Scene.ClearSelection();
        foreach (var o in made) o.IsSelected = true;
        RefreshSelection();
        Status = made.Count == 1 ? $"Inserted {made[0].Name}" : $"Added {made.Count} shapes";
        return made;
    }
}
