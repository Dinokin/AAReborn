using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterFirstContactHistoryType = 0;
    private const int EncounterSecondContactHistoryType = 1;
    private const int IgnoreRequestHistoryType = 65;

    internal void RecordConversationContact(int initiator, int recipient)
    {
        Actor sender = _actors[initiator];
        Actor receiver = _actors[recipient];
        RecordPublicPairContact(sender, receiver);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
    }

    private static void RecordPublicPairContact(Actor initiator, Actor recipient)
    {
        initiator.Status.RecordEvent(EncounterFirstContactHistoryType, 1, recipient.Seat);
        recipient.Status.RecordEvent(EncounterFirstContactHistoryType, 1, initiator.Seat);
        initiator.Status.RecordEvent(EncounterSecondContactHistoryType, 1, recipient.Seat);
        recipient.Status.RecordEvent(EncounterSecondContactHistoryType, 1, initiator.Seat);
    }

    private void RecordPairAction(Actor initiator, Actor recipient, int action, int response)
    {
        initiator.Status.RecordAction(recipient.Seat, action, response, true);
        recipient.Status.RecordAction(initiator.Seat, action, response, false);
        (int, int, int action) pair = (initiator.Seat, recipient.Seat, action);
        _recent[pair] = _recent.GetValueOrDefault(pair).Add(response);
        _daily[pair] = _daily.GetValueOrDefault(pair).Add(response);
    }

    internal CampusActionRecord DailyConversation(int initiator, int recipient, int action)
    {
        (int initiator, int recipient, int action) conversationKey = (initiator, recipient, action);

        return _daily.GetValueOrDefault(conversationKey);
    }

    internal bool HadAcceptedAction(int initiator, int recipient, int action) => _actors.TryGetValue(recipient, out Actor? actor) && actor.Status.ActionHistory(initiator, action, false).Acceptances > 0;

    internal bool HasRecentAction(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return _recent.ContainsKey(actionHistoryKey);
    }

    internal int RecentRefusals(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Refusals;
    }

    internal int RecentAcceptances(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Acceptances;
    }

    internal int RecentAttempts(int initiatorSeat, int recipientSeat, int action)
    {
        (int initiatorSeat, int recipientSeat, int action) actionHistoryKey = (initiatorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Total;
    }

    internal bool HasDailyAcceptedSent(int ownerSeat, int action)
    {
        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _daily)
        {
            if (entry.Key.Initiator == ownerSeat && entry.Key.Action == action && entry.Value.Acceptances != 0)
                return true;
        }

        return false;
    }

    internal bool HasDailyReceived(int ownerSeat, int action, int? sender = null, bool acceptedOnly = false)
    {
        if (sender.HasValue)
            return _daily.TryGetValue((sender.Value, ownerSeat, action), out CampusActionRecord record) && (!acceptedOnly || record.Acceptances != 0);

        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _daily)
        {
            if (entry.Key.Recipient == ownerSeat && entry.Key.Action == action && (!acceptedOnly || entry.Value.Acceptances != 0))
                return true;
        }

        return false;
    }

    internal IEnumerable<CampusSocialEvent> History(int ownerSeat, int historyType) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.Status.Events(historyType) : [];

    internal bool HasHistoryEvent(int ownerSeat, int historyType, int? historyValue, int? maxClass, params ReadOnlySpan<int> seats)
    {
        foreach (CampusSocialEvent historyEvent in History(ownerSeat, historyType))
        {
            if ((historyValue is null || historyEvent.Payload == historyValue) && (maxClass is null || historyEvent.Class <= maxClass) && MatchesSeats(historyEvent, seats))
                return true;
        }

        return false;

        static bool MatchesSeats(CampusSocialEvent historyEvent, ReadOnlySpan<int> seats)
        {
            for (var index = 0; index < seats.Length; index++)
            {
                if (!historyEvent.MatchesSeat(index, seats[index]))
                    return false;
            }

            return true;
        }
    }

    internal bool HasHistorySeat(int ownerSeat, int historyType, int maxClass, int participantSeat)
    {
        return History(ownerSeat, historyType).Any(historyEvent =>
        {
            if (historyEvent.Class > maxClass)

                return false;

            var historySeat = (byte)participantSeat;

            return historyEvent.Seats.Contains(historySeat);
        });
    }

    internal void AgeSelectionHistory(int seat)
    {
        if (_actors.TryGetValue(seat, out Actor? actor))
        {
            if (_planningPreferences is not null)
                _agedPlanningEvents ??= new HashSet<CampusSocialEvent>(ReferenceEqualityComparer.Instance);

            actor.AgeSelectionHistory(_agedPlanningEvents);
        }
    }

    internal void RecordFollowTimeout(int follower, int leader)
    {
        if (_actors.TryGetValue(leader, out Actor? actor))
            actor.Status.RecordEvent(67, 0, follower); // 0x570170 records the departing follower on the leader.
    }

    internal bool HasAcceptedIgnoreRequest(int observer, int ignoredSubjectSeat) => _actors.TryGetValue(observer, out Actor? actor) && actor.HasAcceptedIgnoreRequest(ignoredSubjectSeat);

    private bool AcceptedFriendlinessAdviceThisPeriod(int recipient)
    {
        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _recent)
        {
            if (entry.Key.Recipient == recipient && entry.Key.Action == (int)CampusAction.EncourageFriendliness && entry.Value.Acceptances != 0)
                return true;
        }

        return false;
    }

    internal sealed partial class Actor
    {
        internal bool HasAcceptedIgnoreRequest(int subjectSeat, int? otherSubjectSeat = null)
        {
            foreach (CampusSocialEvent request in Status.Events(IgnoreRequestHistoryType))
            {
                if (request.Class >= DayHistoryClass || request.Payload != (int)CampusResponse.Accepted)
                    continue;

                if (request.Matches(-1, Seat, subjectSeat) || (otherSubjectSeat is { } other && request.Matches(-1, Seat, other)))
                    return true;
            }

            return false;
        }
    }
}