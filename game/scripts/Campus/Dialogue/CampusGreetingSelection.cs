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
    ClothedIntrusion = 12,
    UnclothedIntrusion = 13,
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
    StrongAxisThree = 25,
    MoodZero = 26,
    MoodOne = 27,
    MoodTwo = 28,
    MoodThree = 29,
    MoodFour = 30,
    MoodFive = 31,
    MoodSix = 32,
    Neutral = 33,
    SundayOtherRoomDate = 519,
}

internal sealed record CampusGreetingContext(
    int Room,
    IReadOnlyList<int> OtherRoomSeats,
    IReadOnlyList<int> PerceivedSeats,
    bool WasFollowing = false,
    bool Startled = false,
    bool ObservationPose = false,
    int IdlePose = -1);

internal readonly record struct CampusGreetingSelection(CampusGreetingRow Row, bool ConsumeStartled = false)
{
    internal bool EndsConversation => Row == CampusGreetingRow.Ignore;
}
