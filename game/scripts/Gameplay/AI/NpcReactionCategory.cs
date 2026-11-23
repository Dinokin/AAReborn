namespace AAReborn.Gameplay.AI;

// Perception categories are distinct from reaction tokens and conversation action IDs.
internal enum NpcReactionCategory
{
    Encounter = 1,
    Intrusion = 3,
    Fight = 4,
    Conversation = 5,
    Affection = 6,
    WrongRoom = 7,
    IdleObservation = 8,
    EncounterContinuation = 2,
}

internal enum NpcReactionToken
{
    None = 0,
    Escape = 2,
    FightIntervention = 5,
    ContestConversation = 6,
    ConversationIntervention = 7,
    Observe = 8,
    ObserveAlternate = 9,
    Gather = 10,
    OutgoingSummons = 11,
    IncomingSummons = 12,
    SummonTeacher = 13,
    GoAway = 14,
    Insult = 15,
    Fight = 16,
    PublicSlap = 17,
    Remember = 18,
    NoneAlternate = 1,
    ContestEncounter = 3,
    StopEncounter = 4,
    JoinThreeCharacter = 19,
    AlternatePartner = 20,
    EncounterGroup = 21,
    ExtendIdleObservation = 22,
}
