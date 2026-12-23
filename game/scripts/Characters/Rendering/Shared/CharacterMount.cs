using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe partial class CharacterMount : Node3D
{
    internal required string BoneName { get; set; }
    internal bool SimulationOnly { get; init; }
    internal bool PlacedOnEntry { get; set; }

    public override void _EnterTree()
    {
        if (PlacedOnEntry)
        {
            PlacedOnEntry = false;

            return;
        }

        // A mount inserted into an already active rig missed the rig's entry batch.
        CharacterSkeleton rig = GetParent<CharacterSkeleton>();
        int bone = Bind(rig);

        if (bone >= 0)
            rig.Send(CharacterSkeleton.Command.Mount, bone, argument: (long)GetInstanceId());
    }

    internal int Bind(CharacterSkeleton rig) => rig.FindBone(BoneName);
}