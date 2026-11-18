using System.Text.Json.Serialization;

public sealed record Club(string Name, int Category);
internal readonly record struct SelectedPlayerIdentity(int Seat, Guid CharacterId);

public sealed partial record ClassData(
    string University,
    int Year,
    int ClassNumber,
    IReadOnlyList<Club> Clubs)
{
    public Dictionary<int, RosterMember> Roster
    {
        get;
        init;
    } = new();
    [JsonInclude]
    internal ClassProgress? Progress { get; init; }
    [JsonInclude]
    internal Dictionary<int, RemovedClassMember> RemovedMembers { get; init; } = [];
    [JsonInclude]
    internal int CycleDay
    {
        get;
        init;
    } = 1;
    [JsonInclude]
    internal DayOfWeek Weekday
    {
        get; init;
    }
    [JsonInclude]
    internal SelectedPlayerIdentity? SelectedPlayer
    {
        get; init;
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
