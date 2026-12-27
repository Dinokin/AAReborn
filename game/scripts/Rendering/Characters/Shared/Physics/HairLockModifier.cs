using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal sealed partial class HairLockModifier : Node
{
    internal BpsModel Physics = null!;
    internal Transform3D[] Reference = null!;
    internal CharacterSkeleton Rig = null!;
    internal JoltHair Simulation = null!;
    internal ulong Version;

    public override void _Ready()
    {
        Rig.VisibilityChanged += Simulation.Reset;
        Simulation.Refit();
    }

    public override void _ExitTree()
    {
        Rig.VisibilityChanged -= Simulation.Reset;
        Simulation.Release();
        RequestReady();
    }
}