using AAReborn.Characters;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusApologyPredicates(bool LacksSharedOrEarlyApologyCause, bool LacksSharedOrLateApologyCause);

internal readonly record struct CampusSavedLoveRelationship(int Seat, int Level, int Count);

internal sealed partial class CampusSocialState
{
    private const int OrdinaryAbilityCount = 3;
    private const int OrdinaryRelationshipAxisCount = 4;
    private const int OrdinaryNeutralLevel = 2;
    private const int OrdinaryLoverThreshold = 2;
    private const int TriadMaleGender = 0;
    private const int TriadFemaleGender = 1;
    private const int TriadRequiredWomanCount = 2;
    private const int TriadDisallowedCycleRisk = 2;

    private readonly record struct TriadOwnerFacts(int? Room, bool IsEligible);

    internal byte OrdinaryLoverFlag(int owner, int other)
    {
        return _actors[owner].OrdinaryLoverFlag(other);
    }

    internal int OrdinaryAbilityValue(int seat, int abilityIndex)
    {
        return _actors.TryGetValue(seat, out var actor) && (uint)abilityIndex < OrdinaryAbilityCount
        ? actor.AbilityValues[abilityIndex] : 0;
    }

    internal bool HasOrdinaryReservationTo(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) &&
        actor.Status.HasOrdinaryReservationTo(other);
    }

    internal IEnumerable<int> OrdinaryReservedSeats(int owner)
    {
        return _actors.TryGetValue(owner, out var actor)
            ? actor.Status.OrdinaryReservedSeats : [];
    }

    internal bool HasOrdinaryDailyAction(int owner, int other, int action)
    {
        return _daily.ContainsKey((owner, other, action));
    }

    internal bool HasReceivedForceEncounter(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.Status.HasReceivedForceEncounter(other);
    }

    // 57A2E0 builds all 25x25 slots, including self and absent recipients.
    // It copies existing relation levels and writes 2 only when that entry is absent.
    internal int OrdinaryMatrixLevel(int owner, int other, int axis)
    {
        var relationshipKey = (owner, other);

        return (uint)other < GameSession.SeatCount && (uint)axis < OrdinaryRelationshipAxisCount && _actors.TryGetValue(owner, out var actor)
            ? _relationships.TryGetValue(relationshipKey, out var relation)
                ? relation.Levels[axis] : actor.OrdinarySavedRelationshipLevel(other, axis)
            : OrdinaryNeutralLevel;
    }

    internal int? OrdinaryLoveCount(int owner, int other)
    {
        var relationshipKey = (owner, other);

        return _relationships.TryGetValue(relationshipKey, out var relation)
            ? relation.Counts[0] : _actors[owner].OrdinarySavedLoveCount(other);
    }

    internal bool IsTriadWithActiveRecipientEligible(int owner, int recipient, int cycleDay)
    {
        var candidate = AiActivity(recipient);
        if (!candidate.IsEncounterActive || candidate.PartnerSeat is not { } partner || owner == recipient || owner == partner || recipient == partner || !_actors.TryGetValue(partner, out var partnerActor))
            return false;

        TriadOwnerFacts? ownerFacts = null;

        return OrdinaryTriadEligible([_actors[owner], _actors[recipient], partnerActor], ref ownerFacts, cycleDay);
    }

    internal bool OrdinaryHasEligibleTriad(int owner, int cycleDay)
    {
        Span<int> others = stackalloc int[GameSession.SeatCount];
        int candidateCount = 0;
        foreach (int seat in _actors.Keys)
            if (seat != owner)
                others[candidateCount++] = seat;

        if (candidateCount < 2)
            return false;

        var ownerActor = _actors[owner];
        TriadOwnerFacts? ownerFacts = null;
        for (int firstCandidateIndex = 0; firstCandidateIndex < candidateCount - 1; firstCandidateIndex++)
        {
            var recipient = _actors[others[firstCandidateIndex]];
            for (int secondCandidateIndex = firstCandidateIndex + 1; secondCandidateIndex < candidateCount; secondCandidateIndex++)
                if (OrdinaryTriadEligible([ownerActor, recipient, _actors[others[secondCandidateIndex]]], ref ownerFacts, cycleDay))
                    return true;
        }

        return false;
    }

    private bool OrdinaryTriadEligible(scoped ReadOnlySpan<Actor> members, ref TriadOwnerFacts? ownerFacts, int cycleDay)
    {
        var owner = members[0];
        int recipientGender = members[1].Gender;
        int partnerGender = members[2].Gender;
        if ((uint)owner.Gender > TriadFemaleGender || (uint)recipientGender > TriadFemaleGender || (uint)partnerGender > TriadFemaleGender || owner.Gender + recipientGender + partnerGender != TriadRequiredWomanCount)
            return false;

        var facts = ownerFacts ??= new(AiActivity(owner.Seat).RoomId, HasEligibleTriadCycle(owner, cycleDay));
        if (!facts.IsEligible)
            return false;

        foreach (var member in members)
        {
            if (member != owner && (AiActivity(member.Seat).RoomId != facts.Room || !HasEligibleTriadCycle(member, cycleDay)))
                return false;

            foreach (var other in members)
            {
                if (member == other)
                    continue;

                int? loveCount = OrdinaryLoveCount(member.Seat, other.Seat);
                if (loveCount is not null && OrdinaryMatrixLevel(member.Seat, other.Seat, 0) != 0 || member.OrdinaryLoverFlag(other.Seat) == 0 || member.Opinion(other.Seat, 6) || member.Status.EncounterAgreement(1, other.Seat) is not null)
                    return false;
            }
        }

        return true;
    }

    private static bool HasEligibleTriadCycle(Actor actor, int cycleDay)
    {
        return actor.Gender == TriadMaleGender || actor.HasEncounterExperience && actor.CycleRisk(cycleDay) != TriadDisallowedCycleRisk;
    }

    internal bool ChivalrousActorHasMaleRecipientLoverOrdinalMatch(int owner, int recipient)
    {
        if (!_actors.TryGetValue(recipient, out var actor) || actor.Gender != 0 || !HasTrait(owner, 6))
        {
            return false;
        }

        int activeLovers = 0;
        int ordinal = 0;
        bool match = false;
        for (int seat = 0; seat < GameSession.SeatCount; seat++)
        {
            int flag = actor.OrdinaryLoverFlag(seat);
            if (flag == 0)
                continue;

            if (flag == 1)
                activeLovers++;
            // 57E960 advances the matrix by vector ordinal, not the stored lover seat.
            if (!match && seat != owner)
                match = OrdinaryMatrixLevel(owner, ordinal, 0) < 2 || OrdinaryMatrixLevel(owner, ordinal, 1) < 2;
            if (match && activeLovers > OrdinaryLoverThreshold)
                return true;

            ordinal++;
        }

        return false;
    }

    internal bool HasStrongSelfAffectionAndRecipientHate(int owner, int recipient)
    {
        return owner != recipient &&
        (OrdinaryMatrixLevel(owner, owner, 0) == 0 || OrdinaryMatrixLevel(owner, owner, 1) == 0) &&
        OrdinaryMatrixLevel(recipient, owner, 3) < 2;
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, CampusSocialRelation> _ordinarySavedRelationshipSlots = new();

        internal int OrdinaryRosterLoverCount(Dictionary<int, RosterMember>.KeyCollection roster)
        {
            int count = 0;
            foreach (var (seat, lover) in _lovers)
                if (lover.Flag != 0 && roster.Contains(seat))
                    count++;

            return count;
        }

        private void InitializeOrdinaryRelationshipSlots(MemberProgress? saved, Dictionary<Guid, int> seatsByCharacter)
        {
            if (saved is null)
            {
                return;
            }

            foreach (var (identity, relationshipProgress) in saved.Relationships)
            {
                if (seatsByCharacter.TryGetValue(identity, out int targetSeat))
                {
                    var relation = new CampusSocialRelation(relationshipProgress);
                    _ordinarySavedRelationshipSlots[targetSeat] = relation;
                }
            }
        }

        internal int? OrdinarySavedLoveCount(int other)
        {
            return !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Counts[0] : null;
        }

        internal CampusSocialRelation? OrdinarySavedRelationship(int other)
        {
            return _clearedContacts.Contains(other) ? null : _ordinarySavedRelationshipSlots.GetValueOrDefault(other);
        }

        internal int OrdinarySavedRelationshipLevel(int other, int axis)
        {
            return !_clearedContacts.Contains(other) &&
            _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Levels[axis] : 2;
        }

        internal IEnumerable<CampusSavedLoveRelationship> SavedLoveRelationships
        {
            get
            {
                return _ordinarySavedRelationshipSlots.Where(
                    entry => !_clearedContacts.Contains(entry.Key))
                .Select(
                    entry => new CampusSavedLoveRelationship(entry.Key, entry.Value.Levels[0], entry.Value.Counts[0]));
            }
        }

        internal byte OrdinaryLoverFlag(int other)
        {
            return ReadLoverProgress(other).Flag;
        }

        internal void SetModuleLoverFlag(int other, bool lover)
        {
            var previous = ReadLoverProgress(other);
            _lovers[other] = previous with { Flag = (byte)(lover ? 1 : 0) };
            if ((previous.Flag != 0) != lover)
                InvalidateActivityOpinion(other);
        }
    }

    // 57B1E0/57E960 read these fixed status words, not card ability grades.
    internal int OrdinaryAssessmentGrade(int seat, int week)
    {
        return _actors.TryGetValue(seat, out var actor)
        ? week switch
        {
            0 => actor.Status.Counter(MemberStatusCounter.ClubGrade),
            2 => actor.Status.Counter(MemberStatusCounter.AcademicGrade),
            4 => actor.Status.Counter(MemberStatusCounter.SportsGrade),
            _ => -1
        } : -1;
    }

    // Distinct negative predicates 12 and 360 in 57E960. Native PPX decides
    // which action columns exclude either condition; neither is an executor gate.
    internal CampusApologyPredicates OrdinaryApologyPredicates(int owner, int recipient)
    {
        bool shared = HasOpinionFlag(recipient, owner, 6) ||
            HasHistoryEvent(
                owner,
                22,
                0,
                null,
                owner,
                recipient) ||
            HasHistoryEvent(
                owner,
                29,
                null,
                2,
                owner,
                recipient) ||
            HasLover(owner, recipient) && HasHistorySeat(
                recipient,
                7,
                2,
                owner);
        if (shared)
            return new(false, false);

        bool early = false;
        bool late = false;
        foreach (var entry in History(owner, 24).Concat(History(owner, 26)))
        {
            early |= entry.Class < 2 && (entry.Payload == 0 && entry.Matches(-1, recipient) || entry.Payload == 1 && entry.Matches(recipient));
            late |= entry.Class < 3 && entry.Payload != recipient && entry.Payload != -1 && (entry.Matches(recipient) || entry.Matches(-1, recipient));
            if (early && late)
                break;
        }

        return new(!early, !late);
    }
}

internal sealed partial class CampusSocialStatus
{
    // 51A480 uses only the outgoing NPC request vector1AC, independently of room.
    internal bool HasOrdinaryReservationTo(int other)
    {
        return _roomRequests[1].Any(
            request => request.FulfillmentState == 0 && request.CounterpartSeat == other);
    }

    internal IEnumerable<int> OrdinaryReservedSeats
    {
        get
        {
            return _roomRequests[1].Concat(_roomRequests[3])
        .Where(
            request => request.FulfillmentState == 0)
                .Select(
                    request => request.CounterpartSeat)
                .Distinct();
        }
    }

    internal bool HasReceivedForceEncounter(int initiator)
    {
        foreach (var entry in _actions[0])
            if (entry.CounterpartSeat == initiator && entry.Actions.Any(record => record.ActionId == (int)CampusAction.ForceEncounter))
                return true;

        return false;
    }
}
