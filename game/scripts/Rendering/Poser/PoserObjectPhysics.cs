using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static unsafe class PoserObjectPhysics
{
    // AA2 body groups occupy the low 16 bits in the Poser world.
    internal const uint ObjectLayer = 1u << 16;

    internal static StaticBody3D? Create(Node3D pivot, Node3D visual, Deformation? deformation)
    {
        var shape = new ConcavePolygonShape3D
        {
            BackfaceCollision = true
        };

        var request = new NativeSequence.Prop
        {
            Pivot = pivot.GetInstanceId(),
            Visual = visual.GetInstanceId(),
            Shape = shape.GetInstanceId(),
            Moving = deformation is null ? 0 : 1
        };

        int result = NativeSequence.Runtime->BindProp(ref request);

        if (result <= 0)
        {
            shape.Dispose();

            if (result < 0)
                throw new InvalidDataException("Invalid collision geometry.");

            return null;
        }

        if (deformation is not null)
            deformation.Binding = request.Binding;

        var body = new StaticBody3D
        {
            Name = "FixedProp",
            CollisionLayer = ObjectLayer,
            CollisionMask = ObjectLayer
        };

        body.AddChild(new CollisionShape3D
        {
            Shape = shape
        });

        pivot.AddChild(body);
        body.GlobalTransform = request.Placement;

        return body;
    }

    internal sealed class Deformation
    {
        internal ulong Binding { private get; set; }

        internal void Update()
        {
            NativeSequence.Runtime->UpdateProp(Binding);
        }
    }
}