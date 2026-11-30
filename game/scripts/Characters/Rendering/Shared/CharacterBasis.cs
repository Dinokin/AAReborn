using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterBasis
{
    internal static Vector3 AxisLengths(this Basis basis)
    {
        return new(basis.X.Length(), basis.Y.Length(), basis.Z.Length());
    }
}
