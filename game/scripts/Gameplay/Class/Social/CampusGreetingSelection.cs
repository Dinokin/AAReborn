using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusGreetingRow
{
    Grievance = 0,
    Ignore = 1,
    Clothing = 2,
    SundayStationDate = 3,
    Meeting = 4,
    Pose = 5,
    MissedDate = 6,
    FirstMorningContact = 7,
    LoverEncounter = 8,
    AloneAfterEncounter = 9,
    ClassTogether = 10,
    PerceivedEncounter = 11,
    NonDressedObserverIntrusion = 12,
    DressedObserverIntrusion = 13,
    ListenerWitness = 14,
    SpeakerWitness = 15,
    Startled = 16,
    EncounterAgreement = 17,
    DatePromise = 18,
    LoverLoveFirst = 19,
    LoverLoveSecond = 20,
    LoverLoveThird = 21,
    LoverLoveFourth = 22,
    StrongLove = 23,
    StrongLike = 24,
    StrongHate = 25,
    EnergeticMood = 26,
    EmbarrassedMood = 27,
    JealousMood = 28,
    AngryMood = 29,
    SadMood = 30,
    RelaxedMood = 31,
    ArousedMood = 32,
    Neutral = 33,
    Newcomer = 442,
    SundayOtherRoomDate = 519
}

internal sealed record CampusGreetingContext(int Room, IReadOnlyList<int> OtherRoomSeats, IReadOnlyList<int> PerceivedSeats, bool WasFollowing = false, bool Startled = false, bool ObservationPose = false, IdleGreetingPhase IdlePose = IdleGreetingPhase.None);

internal readonly record struct CampusGreetingSelection(CampusGreetingRow Row, bool ConsumeStartled = false)
{
    internal bool EndsConversation => Row is CampusGreetingRow.Ignore or CampusGreetingRow.Newcomer;
}