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

    internal byte OrdinaryLoverFlag(int owner, int other) => _actors[owner].OrdinaryLoverFlag(other);

    internal int OrdinaryAbilityValue(int seat, int abilityIndex) => _actors.TryGetValue(seat, out Actor? actor) && (uint)abilityIndex < OrdinaryAbilityCount ? actor.AbilityValues[abilityIndex] : 0;

    internal bool HasOrdinaryReservationTo(int owner, int other) => _actors.TryGetValue(owner, out Actor? actor) && actor.Status.HasOrdinaryReservationTo(other);

    internal IEnumerable<int> OrdinaryReservedSeats(int owner) => _actors.TryGetValue(owner, out Actor? actor) ? actor.Status.OrdinaryReservedSeats : [];

    internal bool HasOrdinaryDailyAction(int owner, int other, int action) => _daily.ContainsKey((owner, other, action));

    internal bool HasReceivedForceEncounter(int owner, int other) => _actors.TryGetValue(owner, out Actor? actor) && actor.Status.HasReceivedForceEncounter(other);

    // 57A2E0 builds all 25x25 slots, including self and absent recipients.
    // It copies existing relation levels and writes 2 only when that entry is absent.
    internal int OrdinaryMatrixLevel(int owner, int other, int axis)
    {
        (int owner, int other) relationshipKey = (owner, other);

        return (uint)other < GameSession.SeatCount && (uint)axis < OrdinaryRelationshipAxisCount && _actors.TryGetValue(owner, out Actor? actor) ? _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation) ? relation.Levels[axis] : actor.OrdinarySavedRelationshipLevel(other, axis) : OrdinaryNeutralLevel;
    }

    internal int? OrdinaryLoveCount(int owner, int other)
    {
        (int owner, int other) relationshipKey = (owner, other);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation) ? relation.Counts[0] : _actors[owner].OrdinarySavedLoveCount(other);
    }

    internal bool IsTriadWithActiveRecipientEligible(int owner, int recipient, int cycleDay)
    {
        CampusAiActivity candidate = AiActivity(recipient);

        if (!candidate.IsEncounterActive || candidate.PartnerSeat is not { } partner || owner == recipient || owner == partner || recipient == partner || !_actors.TryGetValue(partner, out Actor? partnerActor))
            return false;

        TriadOwnerFacts? ownerFacts = null;

        return OrdinaryTriadEligible([_actors[owner], _actors[recipient], partnerActor], ref ownerFacts, cycleDay);
    }

    internal bool OrdinaryHasEligibleTriad(int owner, int cycleDay)
    {
        Span<int> others = stackalloc int[GameSession.SeatCount];
        var candidateCount = 0;

        foreach (int seat in _actors.Keys)
        {
            if (seat != owner)
                others[candidateCount++] = seat;
        }

        if (candidateCount < 2)
            return false;

        Actor ownerActor = _actors[owner];
        TriadOwnerFacts? ownerFacts = null;

        for (var firstCandidateIndex = 0; firstCandidateIndex < candidateCount - 1; firstCandidateIndex++)
        {
            Actor recipient = _actors[others[firstCandidateIndex]];

            for (int secondCandidateIndex = firstCandidateIndex + 1; secondCandidateIndex < candidateCount; secondCandidateIndex++)
            {
                if (OrdinaryTriadEligible([ownerActor, recipient, _actors[others[secondCandidateIndex]]], ref ownerFacts, cycleDay))
                    return true;
            }
        }

        return false;
    }

    private bool OrdinaryTriadEligible(scoped ReadOnlySpan<Actor> members, ref TriadOwnerFacts? ownerFacts, int cycleDay)
    {
        Actor owner = members[0];
        int recipientGender = members[1].Gender;
        int partnerGender = members[2].Gender;

        if ((uint)owner.Gender > TriadFemaleGender || (uint)recipientGender > TriadFemaleGender || (uint)partnerGender > TriadFemaleGender || owner.Gender + recipientGender + partnerGender != TriadRequiredWomanCount)
            return false;

        TriadOwnerFacts facts = ownerFacts ??= new TriadOwnerFacts(AiActivity(owner.Seat).RoomId, HasEligibleTriadCycle(owner, cycleDay));

        if (!facts.IsEligible)
            return false;

        foreach (Actor member in members)
        {
            if (member != owner && (AiActivity(member.Seat).RoomId != facts.Room || !HasEligibleTriadCycle(member, cycleDay)))
                return false;

            foreach (Actor other in members)
            {
                if (member == other)
                    continue;

                int? loveCount = OrdinaryLoveCount(member.Seat, other.Seat);

                if ((loveCount is not null && OrdinaryMatrixLevel(member.Seat, other.Seat, 0) != 0) || member.OrdinaryLoverFlag(other.Seat) == 0 || member.Opinion(other.Seat, 6) || member.Status.EncounterAgreement(1, other.Seat) is not null)
                    return false;
            }
        }

        return true;
    }

    private static bool HasEligibleTriadCycle(Actor actor, int cycleDay) => actor.Gender == TriadMaleGender || (actor.HasEncounterExperience && actor.CycleRisk(cycleDay) != TriadDisallowedCycleRisk);

    internal bool ChivalrousActorHasMaleRecipientLoverOrdinalMatch(int owner, int recipient)
    {
        if (!_actors.TryGetValue(recipient, out Actor? actor) || actor.Gender != 0 || !HasTrait(owner, 6))
            return false;

        var activeLovers = 0;
        var ordinal = 0;
        var match = false;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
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

    internal bool HasStrongSelfAffectionAndRecipientHate(int owner, int recipient) => owner != recipient && (OrdinaryMatrixLevel(owner, owner, 0) == 0 || OrdinaryMatrixLevel(owner, owner, 1) == 0) && OrdinaryMatrixLevel(recipient, owner, 3) < 2;

    // 57B1E0/57E960 read these fixed status words, not card ability grades.
    internal int OrdinaryAssessmentGrade(int seat, int week)
    {
        return _actors.TryGetValue(seat, out Actor? actor)
            ? week switch
            {
                0 => actor.Status.Counter(MemberStatusCounter.ClubGrade),
                2 => actor.Status.Counter(MemberStatusCounter.AcademicGrade),
                4 => actor.Status.Counter(MemberStatusCounter.SportsGrade),
                _ => -1
            }
            : -1;
    }

    // Distinct negative predicates 12 and 360 in 57E960. Native PPX decides
    // which action columns exclude either condition; neither is an executor gate.
    internal CampusApologyPredicates OrdinaryApologyPredicates(int owner, int recipient)
    {
        bool shared = HasOpinionFlag(recipient, owner, 6) || HasHistoryEvent(owner, 22, 0, null, owner, recipient) || HasHistoryEvent(owner, 29, null, 2, owner, recipient) || (HasLover(owner, recipient) && HasHistorySeat(recipient, 7, 2, owner));

        if (shared)
            return new CampusApologyPredicates(false, false);

        var early = false;
        var late = false;

        foreach (CampusSocialEvent entry in History(owner, 24).Concat(History(owner, 26)))
        {
            early |= entry.Class < 2 && ((entry.Payload == 0 && entry.Matches(-1, recipient)) || (entry.Payload == 1 && entry.Matches(recipient)));
            late |= entry.Class < 3 && entry.Payload != recipient && entry.Payload != -1 && (entry.Matches(recipient) || entry.Matches(-1, recipient));

            if (early && late)
                break;
        }

        return new CampusApologyPredicates(!early, !late);
    }

    private readonly record struct TriadOwnerFacts(int? Room, bool IsEligible);

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, CampusSocialRelation> _ordinarySavedRelationshipSlots = new();

        internal IEnumerable<CampusSavedLoveRelationship> SavedLoveRelationships
        {
            get { return _ordinarySavedRelationshipSlots.Where(entry => !_clearedContacts.Contains(entry.Key)).Select(entry => new CampusSavedLoveRelationship(entry.Key, entry.Value.Levels[0], entry.Value.Counts[0])); }
        }

        internal int OrdinaryRosterLoverCount(Dictionary<int, RosterMember>.KeyCollection roster)
        {
            var count = 0;

            foreach ((int seat, LoverProgress lover) in _lovers)
            {
                if (lover.Flag != 0 && roster.Contains(seat))
                    count++;
            }

            return count;
        }

        private void InitializeOrdinaryRelationshipSlots(MemberProgress? saved, Dictionary<Guid, int> seatsByCharacter)
        {
            if (saved is null)
                return;

            foreach ((Guid identity, RelationProgress relationshipProgress) in saved.Relationships)
            {
                if (seatsByCharacter.TryGetValue(identity, out int targetSeat))
                {
                    var relation = new CampusSocialRelation(relationshipProgress);
                    _ordinarySavedRelationshipSlots[targetSeat] = relation;
                }
            }
        }

        internal int? OrdinarySavedLoveCount(int other) => !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out CampusSocialRelation? relation) ? relation.Counts[0] : null;

        internal CampusSocialRelation? OrdinarySavedRelationship(int other) => _clearedContacts.Contains(other) ? null : _ordinarySavedRelationshipSlots.GetValueOrDefault(other);

        internal int OrdinarySavedRelationshipLevel(int other, int axis) => !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out CampusSocialRelation? relation) ? relation.Levels[axis] : 2;

        internal byte OrdinaryLoverFlag(int other) => ReadLoverProgress(other).Flag;

        internal void SetModuleLoverFlag(int other, bool lover)
        {
            LoverProgress previous = ReadLoverProgress(other);

            _lovers[other] = previous with
            {
                Flag = (byte)(lover ? 1 : 0)
            };

            if (previous.Flag != 0 != lover)
                InvalidateActivityOpinion(other);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    internal IEnumerable<int> OrdinaryReservedSeats
    {
        get { return _roomRequests[1].Concat(_roomRequests[3]).Where(request => request.FulfillmentState == 0).Select(request => request.CounterpartSeat).Distinct(); }
    }

    // 51A480 uses only the outgoing NPC request vector1AC, independently of room.
    internal bool HasOrdinaryReservationTo(int other)
    {
        return _roomRequests[1].Any(request => request.FulfillmentState == 0 && request.CounterpartSeat == other);
    }

    internal bool HasReceivedForceEncounter(int initiator)
    {
        foreach (SeatActions entry in _actions[0])
        {
            if (entry.CounterpartSeat == initiator && entry.Actions.Any(record => record.ActionId == (int)CampusAction.ForceEncounter))
                return true;
        }

        return false;
    }
}