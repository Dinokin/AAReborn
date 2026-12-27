using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusActorMotion(bool Walking, bool Running = false)
{
    internal int Action { get; init; } = (int)CampusAction.None;
    internal int Partner { get; init; } = -1;

    internal CampusGesture? Gesture { get; init; }

    internal float Rate { get; init; } = 1f;
    internal CampusEyeExpression EyeExpression { get; init; }
}

internal enum CampusEyeExpression
{
    Neutral = 0,
    Closed = 1
}

internal readonly record struct CampusAffectionGestures(CampusGesture Initiator, CampusGesture Recipient)
{
    internal CampusEyeExpression InitiatorEyes { get; init; }
    internal CampusEyeExpression RecipientEyes { get; init; }
}

internal enum CampusGesture
{
    StalkFallbackWalk = 1,
    KissReceiveEqual = 11,
    KissGiveEqual = 12,
    KissReceiveTaller = 13,
    KissGiveTaller = 14,
    KissReceiveTallest = 15,
    KissGiveTallest = 16,
    KissReceiveShorter = 17,
    KissGiveShorter = 18,
    KissReceiveShortest = 19,
    KissGiveShortest = 20,
    HugReceive = 21,
    HugGive = 22,
    HeadPatReceive = 23,
    HeadPatGive = 24,
    TouchFemaleReceive = 25,
    TouchFemaleGive = 26,
    TouchMaleGive = 29,
    TouchMaleReceive = 30,
    FightStance0 = 43,
    FightReceive0 = 44,
    FightStance1 = 45,
    FightReceive1 = 46,
    FightStance2 = 47,
    FightReceive2 = 48,
    FightFall = 49,
    SoloEncounter = 50,
    CallGroup = 51,
    MassageReceive = 52,
    MassageGive = 53,
    RefusalFirst = 54,
    RefusalSecond = 55,
    KaraokeSeated = 56,
    KaraokeSinging = 57,
    DeskSleep = 58,
    EncounterSecondarySelector19 = 27,
    EncounterPrimarySelector19 = 28,
    EncounterSecondarySelector20 = 31,
    EncounterPrimarySelector20 = 32,
    EncounterSecondarySelector21 = 33,
    EncounterPrimarySelector21 = 34,
    EncounterPrimarySelector22 = 35,
    EncounterSecondarySelector22 = 36,
    EncounterPrimarySelector23 = 37,
    EncounterSecondarySelector23 = 38,
    EncounterSecondarySelector24 = 39,
    EncounterPrimarySelector24 = 40,
    EncounterSecondarySelector25 = 41,
    EncounterPrimarySelector25 = 42
}