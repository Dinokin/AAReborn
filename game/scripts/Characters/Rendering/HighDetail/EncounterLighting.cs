using AAReborn.Characters.Rendering.Shared;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class EncounterLighting
{
    private const int LightingRandomRange = 32768;
    private const int EveningLightingProfile = 2;
    private const int DayLightingProfile = 1;

    internal int Selector
    {
        get;
    }
    internal CharacterLightingState Initiator
    {
        get;
    }
    internal CharacterLightingState Recipient
    {
        get;
    }
    internal CharacterLightingState Source
    {
        get;
    }
    private CharacterLightingState OtherCharacter
    {
        get;
    }
    internal CharacterLightingState Prop
    {
        get;
    }

    internal EncounterLighting(CampusPeriod period, bool initiatorIsOriginalSlotZero)
    {
        Selector = SelectProfile(period);
        Initiator = CharacterLightingState.Load(Selector);
        Recipient = new CharacterLightingState(Initiator.Profile);
        Prop = new CharacterLightingState(Initiator.Profile);
        Source = initiatorIsOriginalSlotZero ? Initiator : Recipient;
        OtherCharacter = initiatorIsOriginalSlotZero ? Recipient : Initiator;
    }

    // 47A4B6..47A4C8: room IDs do not participate in this choice.
    internal static int SelectProfile(CampusPeriod period)
    {
        return period == CampusPeriod.Evening ? EveningLightingProfile : DayLightingProfile;
    }

    internal CharacterLightingBinding InitiatorBinding
    {
        get
        {
            return new(Initiator, Source);
        }
    }

    internal CharacterLightingBinding RecipientBinding
    {
        get
        {
            return new(Recipient, Source);
        }
    }

    internal CharacterLightingBinding PropBinding
    {
        get
        {
            return new(Prop, Source);
        }
    }

    internal void Rotate(bool propPresent, Func<int>? draw = null)
    {
        int rotation = draw is null ? Random.Shared.Next(LightingRandomRange) : draw();
        Source.Rotate(rotation);
        OtherCharacter.CopyOrientationFrom(Source);
        if (propPresent)
        {
            Prop.CopyOrientationFrom(Source);
        }
    }
}
