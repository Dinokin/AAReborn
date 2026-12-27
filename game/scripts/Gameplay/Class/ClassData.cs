using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;

namespace AAReborn.Gameplay.Class;

public sealed record Club(string Name, int Category);
internal readonly record struct SelectedPlayerIdentity(int Seat, Guid CharacterId);

public sealed partial record ClassData(string University, int Year, int ClassNumber, IReadOnlyList<Club> Clubs)
{
    internal const int CycleDays = 42;
    internal const int ClubCount = 8;
    public const int SeatCount = 25;
    public const int TeacherSeat = SeatCount - 1;

    public Dictionary<int, RosterMember> Roster { get; init; } = new();

    internal ClassProgress? Progress { get; init; }

    internal Dictionary<int, RemovedClassMember> RemovedMembers { get; init; } = [];

    internal int CycleDay { get; init; } = 1;

    internal DayOfWeek Weekday { get; init; }

    internal SelectedPlayerIdentity? SelectedPlayer { get; set; }

    internal NativeClassState? NativeState { get; init; }

    internal int PlayerSeat
    {
        get
        {
            if (SelectedPlayer is { } selected && Roster.TryGetValue(selected.Seat, out RosterMember? member) && selected.CharacterId == member.CharacterId)
                return selected.Seat;

            return Roster.Keys.FirstOrDefault();
        }
    }

    internal MemberProgress? ProgressForSeat(int seat) => Roster.TryGetValue(seat, out RosterMember? member) ? Progress?.Members.GetValueOrDefault(member.CharacterId) : null;

    internal RosterMember ChangeClub(int seat, int club)
    {
        RosterMember member = Roster[seat] with
        {
            Club = club
        };

        Roster[seat] = member;

        return member;
    }
}

internal sealed record RemovedMemberIdentity(Guid CharacterId, string Family, string Given)
{
    public int Personality { get; init; }

    public string VoiceCode { get; init; } = "";
}

internal sealed record RemovedClassMember(RemovedMemberIdentity Identity, int Reason, int Club, string Portrait);