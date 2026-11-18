internal readonly record struct CampusApologyPredicates(bool LacksSharedOrEarlyApologyCause, bool LacksSharedOrLateApologyCause);

internal readonly record struct CampusSavedLoveRelationship(int Seat, int Level, int Count);

internal sealed partial class CampusSocialState
{
    private const int OrdinaryAbilityCount = 3;
    private const int OrdinaryRelationshipAxisCount = 4;
    private const int OrdinaryNeutralLevel = 2;
    private const int OrdinaryLoverThreshold = 2;
    private const int OrdinaryLoverRecordBytes = 5;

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

    internal bool HasOrdinaryDailyAction(
        int owner,
        int other,
        int action,
        bool sent)
    {
        global::System.Collections.Generic.Dictionary<(int Initiator, int Recipient, int Action), global::CampusActionRecord> dailyConversations = _daily;
        (int, int, int action) conversationKey = sent ? (owner, other, action) : (other, owner, action);

        return dailyConversations.ContainsKey(conversationKey);
    }

    internal bool HasOrdinaryStoredAction(
        int owner,
        int other,
        int action,
        bool sent)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.Status.HasOrdinaryStoredAction(other, action, sent);
    }

    // 57A2E0 builds all 25x25 slots, including self and absent recipients.
    // It copies existing relation levels and writes 2 only when that entry is absent.
    internal int OrdinaryMatrixLevel(int owner, int other, int axis)
    {
        var relationshipKey = (owner, other);

        return (uint)other < ClassSaves.SeatCount && (uint)axis < OrdinaryRelationshipAxisCount && _actors.TryGetValue(owner, out var actor)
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
        if (!candidate.IsEncounterActive || candidate.PartnerSeat is not { } partner || owner == recipient || owner == partner || recipient == partner || !_actors.ContainsKey(partner))
        {
            return false;
        }

        return OrdinaryTriadEligible(owner, recipient, partner, cycleDay);
    }

    internal bool OrdinaryHasEligibleTriad(int owner, int cycleDay)
    {
        int[] others = _actors.Keys.Where(seat => seat != owner).ToArray();
        for (int firstCandidateIndex = 0; firstCandidateIndex < others.Length; firstCandidateIndex++)
        {
            for (int secondCandidateIndex = firstCandidateIndex + 1; secondCandidateIndex < others.Length; secondCandidateIndex++)
            {
                if (OrdinaryTriadEligible(owner, others[firstCandidateIndex], others[secondCandidateIndex], cycleDay))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool OrdinaryTriadEligible(int owner, int recipient, int partner, int cycleDay)
    {
        Actor[] members = [_actors[owner], _actors[recipient], _actors[partner]];
        if (members.Count(member => member.Gender == 0) != 1 || members.Count(member => member.Gender == 1) != 2)
        {
            return false;
        }

        int? actorRoom = AiActivity(owner).RoomId;
        foreach (var member in members)
        {
            if (AiActivity(member.Seat).RoomId != actorRoom || member.Gender == 1 && (!member.HasEncounterExperience || member.CycleRisk(cycleDay) == 2))
            {
                return false;
            }

            foreach (var other in members)
            {
                if (member == other)
                {
                    continue;
                }

                int? loveCount = OrdinaryLoveCount(member.Seat, other.Seat);
                if (loveCount is not null && OrdinaryMatrixLevel(member.Seat, other.Seat, 0) != 0 || member.OrdinaryLoverFlag(other.Seat) == 0 || member.Opinion(other.Seat, 6) || member.Status.EncounterAgreement(1, other.Seat) is not null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal bool ChivalrousActorHasMaleRecipientLoverOrdinalMatch(int owner, int recipient)
    {
        if (!_actors.TryGetValue(recipient, out var actor) || actor.Gender != 0 || !HasTrait(owner, 6))
        {
            return false;
        }

        var lovers = Enumerable.Range(0, ClassSaves.SeatCount)
            .Where(
                seat => actor.OrdinaryLoverFlag(seat) != 0)
            .ToArray();
        if (Enumerable.Range(0, ClassSaves.SeatCount).Count(
            seat => actor.OrdinaryLoverFlag(seat) == 1) <= OrdinaryLoverThreshold)
        {
            return false;
        }

        // 57E960 advances the matrix by vector ordinal, not the stored lover seat.
        return lovers.Where(
            (lover, ordinal) => lover != owner &&
            (OrdinaryMatrixLevel(owner, ordinal, 0) < 2 || OrdinaryMatrixLevel(owner, ordinal, 1) < 2)).Any();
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

        private void InitializeOrdinaryRelationshipSlots(NativeMemberState? saved)
        {
            if (saved is null)
            {
                return;
            }

            foreach (var (targetSeat, relationshipBytes) in saved.Relationships)
            {
                if ((uint)targetSeat < ClassSaves.SeatCount)
                {
                    var relation = new CampusSocialRelation(relationshipBytes);
                    _ordinarySavedRelationshipSlots[targetSeat] = relation;
                }
            }
        }

        internal int? OrdinarySavedLoveCount(int other)
        {
            return !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Counts[0] : null;
        }

        internal int OrdinarySavedLikeCount(int other)
        {
            return !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Counts[1] : 0;
        }

        internal int OrdinarySavedRelationshipCount(int other, int axis)
        {
            return !_clearedContacts.Contains(other) && _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Counts[axis] : 0;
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
            return _romanceLovers.TryGetValue(other, out var entry)
            ? (byte)(entry.Lover ? 1 : 0) : _lovers is not null && !_clearedContacts.Contains(other) ? _lovers[other * OrdinaryLoverRecordBytes] : (byte)0;
        }
    }

    // 57B1E0/57E960 read these fixed status words, not card ability grades.
    internal int OrdinaryAssessmentGrade(int seat, int week)
    {
        return _actors.TryGetValue(seat, out var actor)
        ? week switch
        {
            0 => actor.Status.EncounterWord(0x1f8),
            2 => actor.Status.EncounterWord(0x1f0),
            4 => actor.Status.EncounterWord(0x1f4),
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
        var firstDisagreements = History(owner, 24);
        var secondDisagreements = History(owner, 26);
        var disagreements = firstDisagreements.Concat(secondDisagreements).ToArray();
        bool early = disagreements.Any(
            entry => entry.Class < 2 &&
            (entry.Payload == 0 && entry.Matches(-1, recipient) || entry.Payload == 1 && entry.Matches(recipient)));
        bool late = disagreements.Any(
            entry => entry.Class < 3 && entry.Payload != recipient && entry.Payload != -1 &&
            (entry.Matches(recipient) || entry.Matches(-1, recipient)));

        bool lacksSharedOrEarlyApologyCause = !(shared || early);
        bool lacksSharedOrLateApologyCause = !(shared || late);

        return new(lacksSharedOrEarlyApologyCause, lacksSharedOrLateApologyCause);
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

    internal bool HasOrdinaryStoredAction(int other, int action, bool sent)
    {
        return _actions[sent ? 1 : 0]
        .Any(
            entry => entry.CounterpartSeat == other && entry.Actions.Any(
                record => record.ActionId == action));
    }
}
