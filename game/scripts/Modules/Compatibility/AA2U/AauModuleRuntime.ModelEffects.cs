using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed class AauClothingLoad
{
    internal ClothingPreviewState? Clothing
    {
        get; set;
    }
}

internal readonly record struct AauModelControls(Action<ClothingPreviewState>? ReloadClothing, Action<int>? SelectSkirt);

internal sealed partial record AauTriggerEvent
{
    internal AauClothingLoad? ClothingLoad
    {
        get; init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private bool _requiresModelDecalLayers;
    private bool _requiresModelSkirtBranches;

    private void RegisterModelEffects(IReadOnlyList<AauAction> actions)
    {
        if (_requiresModelDecalLayers && _requiresModelSkirtBranches)
            return;

        foreach (var action in actions)
        {
            switch ((AppearanceAction)action.Id)
            {
                case AppearanceAction.SetDecals:
                case AppearanceAction.SetMouthDecal:
                    _requiresModelDecalLayers = true;
                    break;
                case AppearanceAction.SetSkirt:
                    _requiresModelSkirtBranches = true;
                    break;
                default:
                    break;
            }
            RegisterModelEffects(action.Children);
        }
    }

    internal sealed partial class AppearanceActor
    {
        private Node3D? _moduleModel;
        private int _moduleOutfit;
        private ClothingPreviewState? _moduleClothing;
        private Action<ClothingPreviewState>? _reloadClothing;
        private Action<int>? _selectSkirt;

        internal bool RequiresModelDecalLayers => runtime._requiresModelDecalLayers;
        internal bool RequiresModelSkirtBranches => runtime._requiresModelSkirtBranches;

        internal void AttachModel(Node3D model, int outfit, AauModelControls controls)
        {
            if (!_attached)
                return;

            _moduleModel = model;
            _moduleOutfit = outfit;
            _reloadClothing = controls.ReloadClothing;
            _selectSkirt = controls.SelectSkirt;
        }

        internal void ReleaseModel(Node3D model)
        {
            if (_moduleModel == model)
            {
                _moduleModel = null;
                _reloadClothing = null;
                _selectSkirt = null;
            }
        }

        internal ClothingPreviewState? CurrentModuleClothing()
        {
            return _moduleClothing is { } prior ? runtime.Social?.SchoolDay?.ReadModuleClothing(seat) ?? prior : null;
        }

        internal void SetModelClothing(ClothingPreviewState clothing)
        {
            _moduleClothing = clothing;
            if (runtime.Social?.SchoolDay?.SetModuleClothing(seat, clothing) == true)
                runtime.LowDetailAppearanceChanged?.Invoke(seat);

            _reloadClothing?.Invoke(clothing);
        }

        internal int CurrentOutfit()
        {
            return _moduleModel is not null ? _moduleOutfit : runtime.Social?.SchoolDay?.Outfit(seat) ?? (int)WardrobeSlot.Uniform;
        }

        internal void SetModelEffect(CharacterModuleEffect effect, bool visible)
        {
            if (_moduleModel is { } model)
                CharacterModel.SetModuleEffect(model, effect, visible);
        }

        internal bool ModelEffect(CharacterModuleEffect effect)
        {
            return _moduleModel is { } model && CharacterModel.ReadModuleEffect(model, effect);
        }

        internal void SetModelSkirt(int branch)
        {
            _selectSkirt?.Invoke(branch);
        }

        internal int ModelSkirt()
        {
            return _moduleModel is { } model ? CharacterModel.ModuleSkirtState(model) : -1;
        }

        internal void SetModelDecals(int region, int strength)
        {
            byte tier = unchecked((byte)strength);
            if (_moduleModel is not null && (uint)region <= (int)CharacterLiquidRegion.Head && tier <= 3)
                registeredMember.Liquid.Skin.SetTier((CharacterLiquidRegion)region, tier);
        }

        internal int ModelDecals(int region)
        {
            return registeredMember.Liquid.Skin[(uint)region <= (int)CharacterLiquidRegion.Head ? (CharacterLiquidRegion)region : CharacterLiquidRegion.Head];
        }
    }
}
