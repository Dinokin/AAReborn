using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe partial class CharacterMount : Node3D
{
    private int _bone = -1;
    internal required string BoneName { get; init; }

    public override void _EnterTree()
    {
        CharacterSkeleton rig = GetParent<CharacterSkeleton>();

        if (Bind(rig) >= 0)
            rig.Send(CharacterSkeleton.Command.Mount, _bone, argument: (long)GetInstanceId());
    }

    internal void OnSkeletonUpdate()
    {
        CharacterSkeleton rig = GetParent<CharacterSkeleton>();

        if (_bone >= 0 || Bind(rig) >= 0)
            rig.Send(CharacterSkeleton.Command.Mount, _bone, argument: (long)GetInstanceId());
    }

    internal int Bind(CharacterSkeleton rig)
    {
        _bone = rig.FindBone(BoneName);

        return _bone;
    }
}