namespace AAReborn.Gameplay.Class;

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
    public int FightVictories { get; init; }

    public int ClassesSkipped { get; init; }

    public int WinsOverOthers { get; init; }

    public int PartnerCount { get; init; }

    public int Rejections { get; init; }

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