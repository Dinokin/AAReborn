using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    internal sealed class HighDetailPreview(int seat, Guid character)
    {
        private AauModuleSession? _modules;

        internal CharacterAppearanceState Initialize(CharacterAppearanceState appearance)
        {
            GameSession? game = Instance;

            if (game?.Modules is not { } modules || game.ModuleMemberAt(seat)?.CharacterId != character)
                return appearance;

            _modules = modules;
            modules.BeginHighDetailAppearance(seat);

            var context = new AauHighDetailContext(seat)
            {
                Clothing = (int)appearance.Clothing
            };

            modules.Dispatch(new AauTriggerEvent(AauEventId.HighDetailInitializing, seat, context));

            if (game.Modules != modules || game.ModuleMemberAt(seat) is not { } member || member.CharacterId != character)
                return appearance;

            return appearance with
            {
                Clothing = (ClothingPreviewState)context.Clothing,
                Style = member.ActiveAauAppearance,
                UseStoredStyle = false
            };
        }

        internal void Loaded()
        {
            Loaded(null);
        }

        internal void Loaded(AauConversationActors? actors)
        {
            if (_modules is { } modules && Instance?.Modules == modules && Instance.ModuleMemberAt(seat)?.CharacterId == character)
                modules.Dispatch(new AauTriggerEvent(AauEventId.HighDetailLoaded, seat, actors));
        }

        internal WardrobeChange? TakeWardrobe() => _modules is { } modules && Instance?.Modules == modules ? modules.TakeHighDetailWardrobe(seat, character) : null;

        internal void End()
        {
            // DEVIATION: a replaced session could receive the old preview's teardown. Pair events with the original session and character.
            AauModuleSession? modules = _modules;
            _modules = null;

            if (modules is null || Instance?.Modules != modules)
                return;

            if (Instance.ModuleMemberAt(seat)?.CharacterId == character)
                modules.Dispatch(new AauTriggerEvent(AauEventId.HighDetailDespawning, seat));

            modules.EndHighDetailAppearance(seat, character);
        }
    }
}