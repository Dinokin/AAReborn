internal sealed partial class CampusAutonomy
{
    private const int NoEncounterAlternativeSeat = -1;

    private int SelectEncounterAlternativePartner(int observer, int room)
    {
        var candidates = _class.Roster.Keys.Where(
            seat => seat != observer && TryTargetLocation(seat, out var location) && location.Room == room).ToArray();
        var eligible = _social.EncounterAlternativePartners(observer, candidates).ToArray();
        for (int index = 1; index < eligible.Length; index++)
        {
            int swap = Draw() % (index + 1);
            (eligible[index], eligible[swap]) = (eligible[swap], eligible[index]);
        }

        return eligible.Length == 0 ? NoEncounterAlternativeSeat : eligible[0];
    }
}
