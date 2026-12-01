using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int DailyConversationHistory = 1;
    private const int DailyMissedDateHistory = 22;
    private const int DailyNeglectRelationshipRow = 6;
    private const int DailyMissedDateRelationshipRow = 31;
    private const int NeglectedLoverMoodRow = 16;
    private bool _initialDay = true;
    private readonly List<int> _newcomerSeats = [];

    internal bool InitialDay => _initialDay;
    internal IReadOnlyList<int> NewcomerSeats => _newcomerSeats;

    private void LoadDayState(ClassData? classData)
    {
        _initialDay = classData?.Progress?.InitialDay ?? true;
        _newcomerSeats.Clear();
        if (classData?.Progress is { } saved)
        {
            _newcomerSeats.AddRange(saved.NewcomerSeats);
        }
    }

    private void ApplyDayEffects(Actor owner, DayOfWeek weekday, Func<int> draw)
    {
        if (GetRules() is not { } rules)
        {
            return;
        }

        LoadGroupTables();
        for (int seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (seat == owner.Seat)
            {
                continue;
            }
            if (!_actors.TryGetValue(seat, out var other))
            {
                owner.AgeRomanticConcern(seat);
                continue;
            }

            bool spoke = owner.Status.Events(DailyConversationHistory).Any(
                entry => entry.Seats.Contains((byte)seat));
            if (!spoke && owner.HasLover(seat))
            {
                ApplyPeriodSpecialMood(
                    owner,
                    other,
                    NeglectedLoverMoodRow,
                    draw);
            }

            if (_groupRelationships is null)
            {
                owner.AgeRomanticConcern(seat);
                continue;
            }

            if (!spoke && !_initialDay && !_newcomerSeats.Contains(owner.Seat) && !_newcomerSeats.Contains(seat))
            {
                ApplyGroupRelationship(
                    DailyNeglectRelationshipRow,
                    owner,
                    other,
                    rules,
                    draw);
            }

            // 519D30's ordinary tuple starts with owner; imported tuples retain their saved order.
            bool missedDate = weekday == DayOfWeek.Tuesday && owner.Status.Events(DailyMissedDateHistory).Any(
                entry => entry.Payload == 0 && entry.Seats.Length != 0 && entry.Seats[0] == seat);
            if (missedDate)
            {
                ApplyGroupRelationship(
                    DailyMissedDateRelationshipRow,
                    owner,
                    other,
                    rules,
                    draw);
            }

            owner.AgeRomanticConcern(seat);
        }
    }

    internal int SelectNewcomer(Func<int> draw)
    {
        if (_newcomerSeats.Count == 0)
        {
            return NoticeNoSeat;
        }

        CampusRandom.Shuffle(
            _newcomerSeats,
            draw);

        return _newcomerSeats[0];
    }

    internal void CompleteScheduledPresentation()
    {
        _newcomerSeats.Clear();
    }
}
