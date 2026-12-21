using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialStatus
{
    internal CampusSocialStatus(MemoryProgress? saved, CampusSocialState.Actor? activityOpinionOwner = null)
    {
        _activityOpinionOwner = activityOpinionOwner;

        if (saved is null)
            return;

        _outgoingDates.AddRange(saved.OutgoingDates);
        _incomingDates.AddRange(saved.IncomingDates);
        RestoreActions(_actions[0], saved.ReceivedActions);
        RestoreActions(_actions[1], saved.SentActions);

        for (var direction = 0; direction < _agreements.Length; direction++)
        {
            foreach (AgreementProgress agreement in saved.Agreements[direction])
                _agreements[direction].Add(new Agreement(agreement.CounterpartSeat, agreement.AssessmentKind, agreement.EarnedFlag));
        }

        for (var vector = 0; vector < _roomRequests.Length; vector++)
        {
            foreach (RoomRequestProgress request in saved.RoomRequests[vector])
                _roomRequests[vector].Add(new RoomRequest(request.FulfillmentState, request.CounterpartSeat, request.AboutSeat, request.ActionGroupIndex, request.MeetingRoom, (int)request.Action));
        }

        if (saved.FixedCounters is { } fixedCounters)
        {
            _fixedCounters[(int)MemberStatusCounter.FightVictories] = fixedCounters.FightVictories;
            _fixedCounters[(int)MemberStatusCounter.ClassesSkipped] = fixedCounters.ClassesSkipped;
            _fixedCounters[(int)MemberStatusCounter.WinsOverOthers] = fixedCounters.WinsOverOthers;
            _fixedCounters[(int)MemberStatusCounter.PartnerCount] = fixedCounters.PartnerCount;
            _fixedCounters[(int)MemberStatusCounter.Rejections] = fixedCounters.Rejections;
        }

        saved.ActivityWords.CopyTo(_activityWords, 0);

        // Encounter results compare reloaded names using the original packed name field.
        for (var index = 0; index < saved.EncounterPartners.Length; index++)
            _encounterPartners[index] = NativeClassProgress.NormalizePartnerName(saved.EncounterPartners[index]);

        foreach (EncounterCounterProgress counter in saved.EncounterCounters)
            _encounterCounters.Add(new EncounterCounterKey(counter.Kind, counter.CounterpartSeat), counter.Count);

        foreach ((int historyType, HistoryProgress[] entries) in saved.History)
            _events.Add(historyType, entries.Select(entry => RestoreEvent(historyType, entry)).ToList());

        InvalidateChangedIntrusionOpinions();
    }

    internal MemoryProgress Snapshot()
    {
        return new MemoryProgress
        {
            OutgoingDates = _outgoingDates.ToArray(),
            IncomingDates = _incomingDates.ToArray(),
            SentActions = CaptureActions(_actions[1]),
            ReceivedActions = CaptureActions(_actions[0]),
            Agreements = _agreements.Select(CaptureAgreements).ToArray(),
            RoomRequests = _roomRequests.Select(CaptureRequests).ToArray(),
            FixedCounters = new FixedStatusCounters
            {
                FightVictories = Counter(MemberStatusCounter.FightVictories),
                ClassesSkipped = Counter(MemberStatusCounter.ClassesSkipped),
                WinsOverOthers = Counter(MemberStatusCounter.WinsOverOthers),
                PartnerCount = Counter(MemberStatusCounter.PartnerCount),
                Rejections = Counter(MemberStatusCounter.Rejections)
            },
            ActivityWords = (int[])_activityWords.Clone(),
            EncounterCounters = _encounterCounters.Select(entry => new EncounterCounterProgress(entry.Key.Kind, entry.Key.Seat, entry.Value)).ToArray(),
            EncounterPartners = (string?[])_encounterPartners.Clone(),
            History = _events.ToDictionary(entry => entry.Key, CaptureEvents)
        };
    }

    private static void RestoreActions(List<SeatActions> direction, ActionProgress[] saved)
    {
        foreach (IGrouping<int, ActionProgress> counterpart in saved.GroupBy(action => action.CounterpartSeat))
        {
            var actions = new List<StoredAction>();

            foreach (ActionProgress action in counterpart)
                actions.Add(new StoredAction((int)action.Action, action.Counts));

            direction.Add(new SeatActions(counterpart.Key, actions));
        }
    }

    private static ActionProgress[] CaptureActions(List<SeatActions> direction)
    {
        var actions = new List<ActionProgress>();

        foreach (SeatActions counterpart in direction)
        {
            foreach (StoredAction action in counterpart.Actions)
                actions.Add(new ActionProgress(counterpart.CounterpartSeat, (CampusAction)action.ActionId, action.Counts));
        }

        return actions.ToArray();
    }

    private static AgreementProgress[] CaptureAgreements(List<Agreement> agreements)
    {
        return agreements.Select(static agreement => new AgreementProgress(agreement.CounterpartSeat, agreement.AssessmentKind, agreement.EarnedFlag)).ToArray();
    }

    private static RoomRequestProgress[] CaptureRequests(List<RoomRequest> requests) => requests.Select(CaptureRequest).ToArray();

    private static RoomRequestProgress CaptureRequest(RoomRequest request) => new(request.FulfillmentState, request.CounterpartSeat, request.AboutSeat)
    {
        ActionGroupIndex = request.ActionGroupIndex,
        MeetingRoom = request.MeetingRoom,
        Action = (CampusAction)request.SavedAction
    };

    private static CampusSocialEvent RestoreEvent(int historyType, HistoryProgress entry)
    {
        return new CampusSocialEvent(entry.Payload, entry.AgeClass, Array.ConvertAll(entry.Seats, seat => (byte)seat), entry.NativeKind ?? (byte)historyType);
    }

    private static HistoryProgress[] CaptureEvents(KeyValuePair<int, List<CampusSocialEvent>> history) => history.Value.Select(CaptureEvent).ToArray();

    private static HistoryProgress CaptureEvent(CampusSocialEvent entry)
    {
        return new HistoryProgress(entry.Payload, entry.Class, Array.ConvertAll(entry.Seats, seat => (int)seat), entry.HistoryType);
    }
}