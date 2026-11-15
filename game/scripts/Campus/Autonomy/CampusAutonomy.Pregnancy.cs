internal sealed partial class CampusAutonomy
{
    private const int NativePregnancyReveal88 = (int)CampusAction.RevealPregnancy;

    internal Func<CampusPregnancyReveal, bool>? PlayerPregnancyRevealRequested
    {
        get;
        set;
    }

    private bool BeginPregnancyReveal(Routine routine, int target)
    {
        if (_social.PregnancyReveal(routine.Seat, target) is not { } reveal ||
            PlayerPregnancyRevealRequested?.Invoke(reveal) != true)
        {
            return false;
        }

        Finish(routine);

        return true;
    }
}
