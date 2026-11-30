using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private float[][]? _encounterObserverFactors;
    private bool _loadedEncounterObserverFactors;

    internal int[] EncounterObserverWeights(
        int observer,
        int firstObservedSeat,
        int secondObservedSeat,
        IReadOnlyList<int> sameRoomOthers,
        IReadOnlySet<int> encounterSeats,
        IReadOnlySet<int>? pairedSeats = null,
        bool isGroupEncounterPair = false,
        bool firstForced = false)
    {
        const int observerWeightColumns = 12;
        const int orientationBoundary = 2;
        const int crowdSize = 3;
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        if (!_loadedEncounterObserverFactors)
        {
            _loadedEncounterObserverFactors = true;
            _encounterObserverFactors = ReadActivityTable("jg2_01_06_01.lst", ReactionCoefficientRows, observerWeightColumns);
        }
        if (_encounterObserverFactors is null || observer == firstObservedSeat || observer == secondObservedSeat || firstObservedSeat == secondObservedSeat ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(firstObservedSeat, out var firstObservedActor) ||
            !_actors.TryGetValue(secondObservedSeat, out var secondObservedActor))
        {
            return new int[CampusEncounterObserverRules.Tokens.Length];
        }

        var relationships = _relationships;
        var firstKey = (observer, firstObservedSeat);
        if (!relationships.TryGetValue(firstKey, out var toFirst))
        {
            return new int[CampusEncounterObserverRules.Tokens.Length];
        }

        relationships = _relationships;
        var secondKey = (observer, secondObservedSeat);
        if (!relationships.TryGetValue(secondKey, out var toSecond))
        {
            return new int[CampusEncounterObserverRules.Tokens.Length];
        }

        var rows = ObserverReactionRows(actor, (firstObservedSeat, toFirst), (secondObservedSeat, toSecond));
        rows[82] = !CanJoinEncounterGroup(observer, firstObservedSeat, secondObservedSeat);

        // 591Dxx iterates class seats strongly loved/liked by the observer. These tests
        // deliberately do not restrict the intermediary to sameRoomOthers.
        foreach (var affectionTargetActor in _actors.Values)
        {
            relationships = _relationships;
            var observerKey = (observer, affectionTargetActor.Seat);
            if (!relationships.TryGetValue(observerKey, out var relation) ||
                relation.Levels[0] != 0 && relation.Levels[1] != 0)
            {
                continue;
            }

            rows[83] |= affectionTargetActor.HasLover(firstObservedSeat) || affectionTargetActor.HasLover(secondObservedSeat);
            relationships = _relationships;
            var otherFirstKey = (affectionTargetActor.Seat, firstObservedSeat);
            if (relationships.TryGetValue(otherFirstKey, out var otherFirst))
            {
                relationships = _relationships;
                var otherSecondKey = (affectionTargetActor.Seat, secondObservedSeat);
                if (relationships.TryGetValue(otherSecondKey, out var otherSecond))
                {
                    rows[84] |= otherFirst.Levels[0] == 0 || otherFirst.Levels[1] == 0 ||
                        otherSecond.Levels[0] == 0 || otherSecond.Levels[1] == 0;
                }
            }
        }
        rows[91] = HasAgreement(firstObservedSeat) || HasAgreement(secondObservedSeat);
        rows[93] = firstObservedActor.Gender == secondObservedActor.Gender && actor.Orientation < orientationBoundary;
        rows[94] = firstObservedActor.Gender != secondObservedActor.Gender && actor.Orientation > orientationBoundary;
        rows[107] = sameRoomOthers.Count >= crowdSize;
        rows[118] = sameRoomOthers.Count(
            encounterSeats.Contains) >= crowdSize;
        rows[119] = pairedSeats is not null && sameRoomOthers.Any(
            pairedSeats.Contains);
        // 5852F0 reads status88: this-period received acceptances, reset by519FD0.
        rows[122] = _recent.Any(
            recentActionEntry => recentActionEntry.Key.Recipient == observer && recentActionEntry.Key.Action == (int)CampusAction.EncourageFriendliness &&
            recentActionEntry.Value.Acceptances != 0);
        rows[123] = actor.HasTrait(25) && !rows[ObserverLovesOneRow];
        int eligible = EncounterAlternativePartners(observer, sameRoomOthers).Count;
        rows[124] = eligible == 1;
        rows[125] = eligible == 0;
        rows[129] = actor.HasTrait(2) && (firstObservedActor.Gender == 0 || secondObservedActor.Gender == 0);
        rows[130] = actor.HasTrait(3) && (firstObservedActor.Gender == 1 || secondObservedActor.Gender == 1);
        rows[131] = HasRecentAcceptedIgnoreRequestAboutSeat(firstObservedSeat) || HasRecentAcceptedIgnoreRequestAboutSeat(secondObservedSeat);
        rows[132] = firstObservedActor.HasTrait(26) || firstObservedActor.HasTrait(34) || secondObservedActor.HasTrait(26) || secondObservedActor.HasTrait(34);
        rows[134] = isGroupEncounterPair;
        rows[135] = firstForced;

        return CampusEncounterObserverRules.Evaluate(_encounterObserverFactors, rows);

        bool HasAgreement(int counterpartSeat)
        {
            return actor.Status.EncounterAgreement(0, counterpartSeat) is not null ||
            actor.Status.EncounterAgreement(1, counterpartSeat) is not null;
        }

        bool HasRecentAcceptedIgnoreRequestAboutSeat(int ignoredSubjectSeat)
        {
            return actor.Events(ignoreRequestHistoryType).Any(
                ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 &&
                    ignoreRequestEvent.Matches(-1, observer, ignoredSubjectSeat));
        }
    }

    // 4E2260: the existing paired encounter can be joined only by the original
    // manual male player/two female relationship configuration. No generic proximity shortcut.
    internal bool CanJoinEncounterGroup(int observer, int firstParticipantSeat, int secondParticipantSeat)
    {
        const int requiredMen = 1;
        const int requiredWomen = 2;
        const int grievanceOpinionOffset = 6;
        if (GameSession.EffectiveAutoPlayer ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(firstParticipantSeat, out var firstParticipantActor) ||
            !_actors.TryGetValue(secondParticipantSeat, out var secondParticipantActor) || observer == firstParticipantSeat || observer == secondParticipantSeat || firstParticipantSeat == secondParticipantSeat)
        {
            return false;
        }

        Actor[] members = [actor, firstParticipantActor, secondParticipantActor];
        var men = members.Where(
            member => member.Gender == 0).ToArray();
        var women = members.Where(
            member => member.Gender != 0).ToArray();
        if (men.Length != requiredMen || women.Length != requiredWomen || !men[0].IsPlayer ||
            women.Any(
                woman => !woman.HasEncounterExperience) || women.Any(
                    woman => !men[0].HasLover(woman.Seat)))
        {
            return false;
        }

        foreach (var member in members)
        {
            foreach (var otherParticipant in members.Where(
                candidateParticipant => candidateParticipant != member))
            {
                if (!member.HasOpinion(otherParticipant.Seat) || member.Opinion(otherParticipant.Seat, grievanceOpinionOffset))
                {
                    return false;
                }

                if (member.Gender != 0)
                {
                    var relationships = _relationships;
                    var relationshipKey = (member.Seat, otherParticipant.Seat);
                    if (!relationships.TryGetValue(relationshipKey, out var relation) || relation.Levels[0] != 0)
                    {
                        return false;
                    }
                }

            }

            if (Enumerable.Range(0, GameSession.SeatCount).Any(
                seat =>
                member.Status.EncounterAgreement(0, seat) is not null || member.Status.EncounterAgreement(1, seat) is not null))
            {
                return false;
            }
        }

        return true;
    }
}
