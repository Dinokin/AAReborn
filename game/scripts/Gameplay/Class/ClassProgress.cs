using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Class;

internal sealed record ClassProgress(bool InitialDay, int[] NewcomerSeats, Dictionary<Guid, MemberProgress> Members, Dictionary<int, Guid> RosterSeats);

internal sealed record MemberProgress(MoodProgress Mood, MemoryProgress Memory)
{
    public Dictionary<Guid, RelationProgress> Relationships { get; init; } = [];
    public Dictionary<Guid, OpinionProgress> Opinions { get; init; } = [];
    public Dictionary<Guid, LoverProgress> Lovers { get; init; } = [];
}

internal sealed record MoodProgress(int[] Current, int[] Baseline);

internal sealed record RelationProgress(int[] PendingPoints, int[] Tokens, int[] Counts, int[] Levels)
{
    public int[] TiedAxes { get; init; } = [];
    public int MaxCount
    {
        get; init;
    }
}

internal sealed record MemoryProgress
{
    public int[] OutgoingDates { get; init; } = [];
    public int[] IncomingDates { get; init; } = [];
    public ActionProgress[] SentActions { get; init; } = [];
    public ActionProgress[] ReceivedActions { get; init; } = [];
    public AgreementProgress[][] Agreements { get; init; } = [[], []];
    public RoomRequestProgress[][] RoomRequests { get; init; } = [[], [], [], []];
    public FixedStatusCounters? FixedCounters
    {
        get; init;
    }
    public int[] ActivityWords { get; init; } = [];
    public EncounterCounterProgress[] EncounterCounters { get; init; } = [];
    public string?[] EncounterPartners { get; init; } = [];
    public Dictionary<int, HistoryProgress[]> History { get; init; } = [];
}

internal enum MemberStatusCounter
{
    FightVictories,
    ClassesSkipped,
    WinsOverOthers,
    PartnerCount,
    Rejections,
    AcademicGrade,
    SportsGrade,
    ClubGrade,
    EncounterPartnerCount
}

internal sealed record FixedStatusCounters
{
    public int FightVictories
    {
        get; init;
    }
    public int ClassesSkipped
    {
        get; init;
    }
    public int WinsOverOthers
    {
        get; init;
    }
    public int PartnerCount
    {
        get; init;
    }
    public int Rejections
    {
        get; init;
    }

    internal int Counter(MemberStatusCounter counter)
    {
        return counter switch
        {
            MemberStatusCounter.FightVictories => FightVictories,
            MemberStatusCounter.ClassesSkipped => ClassesSkipped,
            MemberStatusCounter.WinsOverOthers => WinsOverOthers,
            MemberStatusCounter.PartnerCount => PartnerCount,
            MemberStatusCounter.Rejections => Rejections,
            _ => throw new ArgumentOutOfRangeException(nameof(counter))
        };
    }
}

internal sealed record ActionProgress(int CounterpartSeat, CampusAction Action, CampusActionRecord Counts);
internal sealed record AgreementProgress(int CounterpartSeat, int AssessmentKind, int EarnedFlag);
internal sealed record RoomRequestProgress(byte FulfillmentState, int CounterpartSeat, int AboutSeat)
{
    public int ActionGroupIndex
    {
        get; init;
    }
    public int MeetingRoom
    {
        get; init;
    }
    public CampusAction Action
    {
        get; init;
    }
}

internal sealed record HistoryProgress(int Payload, sbyte AgeClass, int[] Seats, byte? NativeKind = null);
internal readonly record struct LoverProgress(byte Flag, int DayWord);

internal sealed record OpinionProgress(byte[] Fields)
{
    internal const int FirstFlag = 4;
    internal const int OmittedFlag = 0x4f;
    internal const int LastFlag = 0x55;
    internal const int InitialConcernDays = 2;

    internal int ConcernDays { get; set; }

    internal static OpinionProgress Initial()
    {
        var flags = new byte[LastFlag + 1];
        flags[0x0c] = 1;
        flags[0x0d] = 1;

        return new(flags) { ConcernDays = InitialConcernDays };
    }
}

internal sealed record RemovedMemberIdentity(Guid CharacterId, string Family, string Given)
{
    public int Personality
    {
        get; init;
    }
    public string VoiceCode { get; init; } = "";
}

internal sealed record RemovedClassMember(RemovedMemberIdentity Identity, int Reason, int Club, string Portrait);
