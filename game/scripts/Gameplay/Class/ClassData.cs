using AAReborn.Characters;

namespace AAReborn.Gameplay.Class;

public sealed record Club(string Name, int Category);
internal readonly record struct SelectedPlayerIdentity(int Seat, Guid CharacterId);

public sealed partial record ClassData(
    string University,
    int Year,
    int ClassNumber,
    IReadOnlyList<Club> Clubs)
{
    public const int SeatCount = 25;
    public const int TeacherSeat = SeatCount - 1;

    public Dictionary<int, RosterMember> Roster
    {
        get;
        init;
    } = new();
    internal ClassProgress? Progress
    {
        get; init;
    }
    internal Dictionary<int, RemovedClassMember> RemovedMembers { get; init; } = [];
    internal int CycleDay
    {
        get;
        init;
    } = 1;
    internal DayOfWeek Weekday
    {
        get; init;
    }
    internal SelectedPlayerIdentity? SelectedPlayer
    {
        get; set;
    }

    internal int PlayerSeat
    {
        get
        {
            if (SelectedPlayer is { } selected && Roster.TryGetValue(selected.Seat, out var member) &&
                selected.CharacterId == member.CharacterId)
            {
                return selected.Seat;
            }

            return Roster.Keys.FirstOrDefault();
        }
    }

    internal MemberProgress? ProgressForSeat(int seat)
    {
        return Roster.TryGetValue(seat, out var member) ? Progress?.Members.GetValueOrDefault(member.CharacterId) : null;
    }
}
