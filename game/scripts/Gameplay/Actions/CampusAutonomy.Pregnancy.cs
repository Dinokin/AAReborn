using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PregnancyRevealAction = (int)CampusAction.RevealPregnancy;

    internal Func<CampusPregnancyReveal, bool>? PlayerPregnancyRevealRequested
    {
        get;
        set;
    }

    private bool BeginPregnancyReveal(Routine routine, int recipientSeat)
    {
        if (_social.PregnancyReveal(routine.Seat, recipientSeat) is not { } reveal ||
            PlayerPregnancyRevealRequested?.Invoke(reveal) != true)
        {
            return false;
        }

        Finish(routine);

        return true;
    }
}
