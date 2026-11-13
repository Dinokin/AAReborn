internal sealed class EncounterLighting
{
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
    private CharacterLightingState Other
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
        Other = initiatorIsOriginalSlotZero ? Recipient : Initiator;
    }

    // 47A4B6..47A4C8: room IDs do not participate in this choice.
    internal static int SelectProfile(CampusPeriod period)
    {
        return (int)period == 8 ? 2 : 1;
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
        Source.Rotate(
            (draw ?? (() => Random.Shared.Next(32768)))());
        Other.CopyOrientationFrom(Source);
        if (propPresent)
        {
            Prop.CopyOrientationFrom(Source);
        }
    }
}
