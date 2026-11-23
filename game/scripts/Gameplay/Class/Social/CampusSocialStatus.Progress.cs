using System.Buffers.Binary;
using System.Text;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialStatus
{
    private const int EncounterPartnerNameBytes = 31;
    private const int EncounterPartnerCodePage = 932;
    private static readonly Encoding EncounterPartnerEncoding = CodePagesEncodingProvider.Instance.GetEncoding(EncounterPartnerCodePage)!;

    internal CampusSocialStatus(MemoryProgress? saved)
    {
        if (saved is null)
            return;

        _outgoingDates.AddRange(saved.OutgoingDates);
        _incomingDates.AddRange(saved.IncomingDates);
        RestoreActions(_actions[0], saved.ReceivedActions);
        RestoreActions(_actions[1], saved.SentActions);

        for (int direction = 0; direction < _agreements.Length; direction++)
        {
            foreach (var agreement in saved.Agreements[direction])
                _agreements[direction].Add(new(agreement.CounterpartSeat, agreement.AssessmentKind, agreement.EarnedFlag));
        }

        for (int vector = 0; vector < _roomRequests.Length; vector++)
        {
            foreach (var request in saved.RoomRequests[vector])
            {
                _roomRequests[vector].Add(new RoomRequest(
                    request.FulfillmentState,
                    request.CounterpartSeat,
                    request.AboutSeat,
                    request.ActionGroupIndex,
                    request.MeetingRoom,
                    (int)request.Action));
            }
        }

        if (saved.FixedCounters is { } fixedCounters)
        {
            _fixedCounters[(int)MemberStatusCounter.FightVictories] = fixedCounters.FightVictories;
            _fixedCounters[(int)MemberStatusCounter.ClassesSkipped] = fixedCounters.ClassesSkipped;
            _fixedCounters[(int)MemberStatusCounter.WinsOverOthers] = fixedCounters.WinsOverOthers;
            _fixedCounters[(int)MemberStatusCounter.PartnerCount] = fixedCounters.PartnerCount;
            _fixedCounters[(int)MemberStatusCounter.Rejections] = fixedCounters.Rejections;
        }

        for (int index = 0; index < saved.ActivityWords.Length; index++)
            BinaryPrimitives.WriteInt32LittleEndian(_activityFlags.AsSpan(index * sizeof(int)), saved.ActivityWords[index]);

        // Encounter results compare reloaded names using the original packed name field.
        for (int index = 0; index < saved.EncounterPartners.Length; index++)
            _encounterPartners[index] = RestoreEncounterPartnerName(saved.EncounterPartners[index]);

        foreach (var counter in saved.EncounterCounters)
            _encounterWords.Add(OriginalEncounterCounterIds.ToOffset(counter), counter.Count);

        foreach (var (historyType, entries) in saved.History)
            _events.Add(historyType, entries.Select(entry => RestoreEvent(historyType, entry)).ToList());
    }

    private static string? RestoreEncounterPartnerName(string? name)
    {
        if (name is null)
            return null;

        Span<byte> field = stackalloc byte[EncounterPartnerNameBytes];
        EncounterPartnerEncoding.GetEncoder().Convert(name, field, flush: true, out _, out int byteCount, out _);
        var encoded = field[..byteCount];
        int terminator = encoded.IndexOf((byte)0);

        return EncounterPartnerEncoding.GetString(terminator < 0 ? encoded : encoded[..terminator]);
    }

    internal MemoryProgress Snapshot()
    {
        int[] activity = new int[_activityFlags.Length / sizeof(int)];
        for (int index = 0; index < activity.Length; index++)
            activity[index] = ReadFlag(index * sizeof(int));

        return new()
        {
            OutgoingDates = _outgoingDates.ToArray(),
            IncomingDates = _incomingDates.ToArray(),
            SentActions = CaptureActions(_actions[1]),
            ReceivedActions = CaptureActions(_actions[0]),
            Agreements = _agreements.Select(CaptureAgreements).ToArray(),
            RoomRequests = _roomRequests.Select(CaptureRequests).ToArray(),
            FixedCounters = new()
            {
                FightVictories = Counter(MemberStatusCounter.FightVictories),
                ClassesSkipped = Counter(MemberStatusCounter.ClassesSkipped),
                WinsOverOthers = Counter(MemberStatusCounter.WinsOverOthers),
                PartnerCount = Counter(MemberStatusCounter.PartnerCount),
                Rejections = Counter(MemberStatusCounter.Rejections)
            },
            ActivityWords = activity,
            EncounterCounters = _encounterWords.Select(entry => OriginalEncounterCounterIds.FromOffset(entry.Key, entry.Value)).ToArray(),
            EncounterPartners = (string?[])_encounterPartners.Clone(),
            History = _events.ToDictionary(entry => entry.Key, CaptureEvents)
        };
    }

    private static void RestoreActions(List<SeatActions> direction, ActionProgress[] saved)
    {
        foreach (var counterpart in saved.GroupBy(action => action.CounterpartSeat))
        {
            var actions = new List<StoredAction>();
            foreach (var action in counterpart)
                actions.Add(new((int)action.Action, action.Counts));

            direction.Add(new(counterpart.Key, actions));
        }
    }

    private static ActionProgress[] CaptureActions(List<SeatActions> direction)
    {
        var actions = new List<ActionProgress>();
        foreach (var counterpart in direction)
        {
            foreach (var action in counterpart.Actions)
                actions.Add(new(counterpart.CounterpartSeat, (CampusAction)action.ActionId, action.Counts));
        }

        return actions.ToArray();
    }

    private static AgreementProgress[] CaptureAgreements(List<Agreement> agreements)
    {
        return agreements.ConvertAll(agreement => new AgreementProgress(agreement.CounterpartSeat, agreement.AssessmentKind, agreement.EarnedFlag)).ToArray();
    }

    private static RoomRequestProgress[] CaptureRequests(List<RoomRequest> requests)
    {
        return requests.ConvertAll(CaptureRequest).ToArray();
    }

    private static RoomRequestProgress CaptureRequest(RoomRequest request)
    {
        return new(request.FulfillmentState, request.CounterpartSeat, request.AboutSeat)
        {
            ActionGroupIndex = request.ActionGroupIndex,
            MeetingRoom = request.MeetingRoom,
            Action = (CampusAction)request.SavedAction
        };
    }

    private static CampusSocialEvent RestoreEvent(int historyType, HistoryProgress entry)
    {
        return new(entry.Payload, entry.AgeClass, Array.ConvertAll(entry.Seats, seat => (byte)seat), entry.NativeKind ?? (byte)historyType);
    }

    private static HistoryProgress[] CaptureEvents(KeyValuePair<int, List<CampusSocialEvent>> history)
    {
        return history.Value.ConvertAll(CaptureEvent).ToArray();
    }

    private static HistoryProgress CaptureEvent(CampusSocialEvent entry)
    {
        return new(entry.Payload, entry.Class, Array.ConvertAll(entry.Seats, seat => (int)seat), entry.HistoryType);
    }
}
