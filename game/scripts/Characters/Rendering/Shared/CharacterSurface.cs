using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterSurface : MeshInstance3D
{
    public override void _EnterTree()
    {
        if (Skin is not null && GetNodeOrNull<CharacterSkeleton>(Skeleton) is { } rig)
            rig.Attach(this);
    }

    internal static void Rebind(MeshInstance3D draw, Skin? skin)
    {
        draw.Skin = skin;

        if (skin is not null && draw.IsInsideTree())
            draw.GetNode<CharacterSkeleton>(draw.Skeleton).Attach(draw);
    }
}