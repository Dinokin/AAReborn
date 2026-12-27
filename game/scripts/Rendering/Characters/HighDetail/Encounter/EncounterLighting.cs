using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared.Materials;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed class EncounterLighting
{
    private const int EveningLightingProfile = 2;
    private const int DayLightingProfile = 1;

    internal EncounterLighting(CampusPeriod period, bool initiatorIsOriginalSlotZero)
    {
        Selector = SelectProfile(period);
        Initiator = CharacterLightingState.Load(Selector);
        Recipient = new CharacterLightingState(Initiator.Profile);
        Prop = new CharacterLightingState(Initiator.Profile);
        Source = initiatorIsOriginalSlotZero ? Initiator : Recipient;
        OtherCharacter = initiatorIsOriginalSlotZero ? Recipient : Initiator;
    }

    internal int Selector { get; }

    internal CharacterLightingState Initiator { get; }

    internal CharacterLightingState Recipient { get; }

    internal CharacterLightingState Source { get; }

    private CharacterLightingState OtherCharacter { get; }

    internal CharacterLightingState Prop { get; }

    internal CharacterLightingBinding InitiatorBinding => new(Initiator, Source);

    internal CharacterLightingBinding RecipientBinding => new(Recipient, Source);

    internal CharacterLightingBinding PropBinding => new(Prop, Source);

    // 47A4B6..47A4C8: room IDs do not participate in this choice.
    internal static int SelectProfile(CampusPeriod period) => period == CampusPeriod.Evening ? EveningLightingProfile : DayLightingProfile;

    internal void Rotate(bool propPresent, Func<int>? draw = null)
    {
        int rotation = (draw ?? CampusRandom.Draw)();
        Source.Rotate(rotation, OtherCharacter, propPresent ? Prop : null);
        OtherCharacter.CopyOrientationFrom(Source);

        if (propPresent)
            Prop.CopyOrientationFrom(Source);
    }
}