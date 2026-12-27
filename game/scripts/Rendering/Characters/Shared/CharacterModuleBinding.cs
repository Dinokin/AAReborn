using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Rendering.Characters.Shared;

internal static class CharacterModuleBinding
{
    internal static void Bind(this CharacterModuleVisuals visuals, Node3D model, Action apply)
    {
        model.TreeEntered += Enter;
        model.TreeExiting += Exit;

        void Enter()
        {
            visuals.Changed += apply;
            apply();
        }

        void Exit()
        {
            visuals.Changed -= apply;
        }
    }
}