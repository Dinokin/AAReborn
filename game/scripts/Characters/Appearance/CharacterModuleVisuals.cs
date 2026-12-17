using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Appearance;

internal enum ModuleFacePart
{
    MouthLiquid,
    Tears,
    Highlights,
    Glasses
}

internal sealed class CharacterModuleVisuals
{
    private readonly Dictionary<ModuleFacePart, bool> _overrides = [];
    private readonly Dictionary<ModuleFacePart, bool> _rendered = [];
    internal CharacterSkinLiquidState Decals { get; } = new();
    internal CharacterSkinLiquidState? ActiveDecals { get; set; }
    internal event Action? Changed;

    internal bool? Override(ModuleFacePart part) => _overrides.TryGetValue(part, out bool shown) ? shown : null;

    internal bool Shown(ModuleFacePart part) => Override(part) ?? _rendered.GetValueOrDefault(part);

    internal void Show(ModuleFacePart part, bool shown)
    {
        _overrides[part] = shown;
        Changed?.Invoke();
    }

    internal void Observe(ModuleFacePart part, bool shown)
    {
        _rendered[part] = shown;
    }

    internal void ResetOverrides()
    {
        _rendered.Clear();
        Decals.Clear();

        if (_overrides.Count == 0)
            return;

        _overrides.Clear();
        Changed?.Invoke();
    }

    internal void Bind(Node3D model, Action apply)
    {
        model.TreeEntered += Enter;
        model.TreeExiting += Exit;

        void Enter()
        {
            Changed += apply;
            apply();
        }

        void Exit()
        {
            Changed -= apply;
        }
    }
}