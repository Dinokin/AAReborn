using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NoEncounterAlternativeSeat = -1;

    private int SelectEncounterAlternativePartner(int observer, int room)
    {
        var candidates = _class.Roster.Keys.Where(
            seat => seat != observer && TryTargetLocation(seat, out var location) && location.Room == room).ToArray();
        var eligible = _social.EncounterAlternativePartners(observer, candidates).ToArray();
        CampusRandom.Shuffle(eligible, _draw);

        return eligible.Length == 0 ? NoEncounterAlternativeSeat : eligible[0];
    }
}
