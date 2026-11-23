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

internal sealed record AauModelControls(Action<ClothingPreviewState>? ReloadClothing, Action<int>? SelectSkirt,
    Action<CharacterModuleEffect, bool> SetEffect, Func<CharacterModuleEffect, bool> ReadEffect)
{
    internal required Func<int> ReadSkirt { get; init; }
}

internal sealed record AauRenderedModel(ulong Identity, int Outfit, AauModelControls Controls);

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
        private AauRenderedModel? _renderedModel;
        private ClothingPreviewState? _moduleClothing;

        internal bool RequiresModelDecalLayers => runtime._requiresModelDecalLayers;
        internal bool RequiresModelSkirtBranches => runtime._requiresModelSkirtBranches;

        internal void AttachModel(AauRenderedModel model)
        {
            if (!_attached)
                return;

            _renderedModel = model;
        }

        internal void ReleaseModel(ulong identity)
        {
            if (_renderedModel?.Identity == identity)
                _renderedModel = null;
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

            _renderedModel?.Controls.ReloadClothing?.Invoke(clothing);
        }

        internal int CurrentOutfit()
        {
            return _renderedModel?.Outfit ?? runtime.Social?.SchoolDay?.Outfit(seat) ?? (int)WardrobeSlot.Uniform;
        }

        internal void SetModelEffect(CharacterModuleEffect effect, bool visible)
        {
            _renderedModel?.Controls.SetEffect(effect, visible);
        }

        internal bool ModelEffect(CharacterModuleEffect effect)
        {
            return _renderedModel?.Controls.ReadEffect(effect) ?? false;
        }

        internal void SetModelSkirt(int branch)
        {
            _renderedModel?.Controls.SelectSkirt?.Invoke(branch);
        }

        internal int ModelSkirt()
        {
            return _renderedModel?.Controls.ReadSkirt() ?? -1;
        }

        internal void SetModelDecals(int region, int strength)
        {
            byte tier = unchecked((byte)strength);
            if (_renderedModel is not null && (uint)region <= (int)CharacterLiquidRegion.Head && tier <= 3)
                registeredMember.Liquid.Skin.SetTier((CharacterLiquidRegion)region, tier);
        }

        internal int ModelDecals(int region)
        {
            return registeredMember.Liquid.Skin[(uint)region <= (int)CharacterLiquidRegion.Head ? (CharacterLiquidRegion)region : CharacterLiquidRegion.Head];
        }
    }
}
