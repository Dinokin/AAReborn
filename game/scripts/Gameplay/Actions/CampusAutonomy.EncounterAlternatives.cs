using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NoEncounterAlternativeSeat = -1;

    private int SelectEncounterAlternativePartner(int observer, int room)
    {
        int[] candidates = _class.Roster.Keys.Where(seat => seat != observer && TryTargetLocation(seat, out CampusActorLocation location) && location.Room == room).ToArray();
        IReadOnlyList<int> eligible = _social.EncounterAlternativePartners(observer, candidates);

        return eligible.Count == 0 ? NoEncounterAlternativeSeat : eligible[CampusRandom.FirstShuffledIndex(eligible.Count, _draw)];
    }
}