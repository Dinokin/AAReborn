using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int MissedMeetingMoodRow = 8;
    private const int MissedMeetingRelationshipRow = 1;
    private const int PeriodHistoryClass = 2;
    internal const int DayHistoryClass = 3;
    private int[]? _missedMeetingRelationshipPoints;

    internal void SettlePeriod(
        CampusPeriod incoming,
        DayOfWeek weekday,
        IEnumerable<int> loadedSeats,
        Func<int>? draw = null)
    {
        draw ??= CampusRandom.Draw;
        //55F450/55CD30 append activities in loaded character order, including
        //offscreen/home characters. Physical population is a different list.
        var present = new HashSet<int>();
        var orderedSeats = new List<int>();
        foreach (int seat in loadedSeats)
            if (present.Add(seat))
                orderedSeats.Add(seat);

        bool sundayDates = weekday == DayOfWeek.Sunday && incoming == CampusPeriod.Evening;
        bool promoteMeetings = incoming is CampusPeriod.BeforeClass or CampusPeriod.Lunch or
            CampusPeriod.BeforeClubs or CampusPeriod.Evening;

        foreach (int seat in orderedSeats)
        {
            if (!_actors.TryGetValue(seat, out var owner))
            {
                continue;
            }

            SettleMissedMeetings(
                owner,
                present,
                draw);
            if (sundayDates)
            {
                SettleSundayDateEffects(
                    owner,
                    present,
                    draw);
            }

            //519D30 runs for this owner before55EF10 advances its iterator.
            if (promoteMeetings)
            {
                owner.Status.PromoteMeetings();
            }

            if (sundayDates)
            {
                FinishSundayDateHistory(owner);
            }

            owner.Status.Age(PeriodHistoryClass);
        }

        BeginPeriod();
    }

    private void SettleMissedMeetings(Actor owner, IReadOnlySet<int> present, Func<int> draw)
    {
        int[] pendingSeats = owner.Status.PendingOutgoingMeetingSeats().ToArray();

        foreach (int otherSeat in pendingSeats)
        {
            Actor? counterpart = null;
            if (present.Contains(otherSeat))
            {
                _actors.TryGetValue(otherSeat, out counterpart);
            }

            //Valid producers reject self pairs. Imported self requests still
            //receive mood, but the remake has no native self-relationship slot.
            ApplyPeriodSpecialMood(
                owner,
                counterpart,
                MissedMeetingMoodRow,
                draw);
            if (counterpart is null || counterpart == owner || GetRules() is not { } rules)
            {
                continue;
            }

            if (_missedMeetingRelationshipPoints is null)
            {
                var table = ReadActivityTable(MeetingRelationshipTable, MeetingRelationshipTableRows, MeetingRelationshipTableColumns);
                if (table is null)
                {
                    continue;
                }

                _missedMeetingRelationshipPoints = table[MissedMeetingRelationshipRow]
                    .Select(
                        ConvertMeetingRelationshipPoint)
                    .ToArray();
                if (_missedMeetingRelationshipPoints.Sum() == 0)
                    _missedMeetingRelationshipPoints = [];
            }

            if (_missedMeetingRelationshipPoints.Length == 0)
            {
                continue;
            }

            var relation = _relationships[(owner.Seat, counterpart.Seat)];
            rules.ApplyRelationshipValues(
                _missedMeetingRelationshipPoints,
                owner,
                counterpart,
                relation,
                draw,
                requireTransformedSum: false);
            owner.RefreshContactHistory(counterpart.Seat);
            owner.RefreshGrievance(counterpart.Seat);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    internal IEnumerable<int> PendingOutgoingMeetingSeats()
    {
        const int activeOutgoingVector = 1;
        const byte pendingFulfillmentState = 0;
        var seen = new HashSet<int>();

        //51A7D0(out,0) deduplicates only pending outgoing1, without a Room gate.
        foreach (var request in _roomRequests[activeOutgoingVector])
        {
            if (request.FulfillmentState == pendingFulfillmentState && seen.Add(request.CounterpartSeat))
            {
                yield return request.CounterpartSeat;
            }
        }
    }
}
