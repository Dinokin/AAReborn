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

    public int MaxCount { get; init; }
}

internal sealed record MemoryProgress
{
    public int[] OutgoingDates { get; init; } = [];
    public int[] IncomingDates { get; init; } = [];
    public ActionProgress[] SentActions { get; init; } = [];
    public ActionProgress[] ReceivedActions { get; init; } = [];

    public AgreementProgress[][] Agreements { get; init; } =
    [
        [],
        []
    ];

    public RoomRequestProgress[][] RoomRequests { get; init; } =
    [
        [],
        [],
        [],
        []
    ];

    public FixedStatusCounters? FixedCounters { get; init; }

    public int[] ActivityWords { get; init; } = [];
    public EncounterCounterProgress[] EncounterCounters { get; init; } = [];
    public string?[] EncounterPartners { get; init; } = [];
    public Dictionary<int, HistoryProgress[]> History { get; init; } = [];
}

internal sealed record ActionProgress(int CounterpartSeat, CampusAction Action, CampusActionRecord Counts);
internal sealed record AgreementProgress(int CounterpartSeat, int AssessmentKind, int EarnedFlag);

internal sealed record RoomRequestProgress(byte FulfillmentState, int CounterpartSeat, int AboutSeat)
{
    public int ActionGroupIndex { get; init; }

    public int MeetingRoom { get; init; }

    public CampusAction Action { get; init; }
}

internal sealed record HistoryProgress(int Payload, sbyte AgeClass, int[] Seats, byte? NativeKind = null);
internal readonly record struct LoverProgress(byte Flag, int DayWord);

internal sealed record OpinionProgress(Dictionary<int, byte> Flags)
{
    internal const int InitialConcernDays = 2;
    internal const int NoContactHistoryFlag = 0x0c;
    private const int UnfamiliarFlag = 0x0d;

    internal int ConcernDays { get; set; }

    internal byte Flag(int opinionId) => Flags.GetValueOrDefault(opinionId);

    internal void SetFlag(int opinionId, byte strength)
    {
        if (strength == 0)
            Flags.Remove(opinionId);
        else
            Flags[opinionId] = strength;
    }

    internal OpinionProgress Copy() => this with
    {
        Flags = new Dictionary<int, byte>(Flags)
    };

    internal static byte InitialFlag(int opinionId) => opinionId is NoContactHistoryFlag or UnfamiliarFlag ? (byte)1 : (byte)0;

    internal static OpinionProgress Initial() => new(new Dictionary<int, byte>
    {
        [NoContactHistoryFlag] = 1,
        [UnfamiliarFlag] = 1
    })
    {
        ConcernDays = InitialConcernDays
    };
}