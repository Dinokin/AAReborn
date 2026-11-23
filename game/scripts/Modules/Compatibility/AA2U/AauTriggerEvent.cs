using AAReborn.Gameplay.AI;

namespace AAReborn.Modules.Compatibility.AA2U;

internal enum AauEventId
{
    ClothesChanged = 1,
    CardInitialized = 2,
    CardDestroyed = 3,
    HighDetailInitializing = 4,
    HighDetailLoaded = 5,
    CardAdded = 6,
    PeriodEnded = 7,
    NpcResponse = 8,
    NpcMovesToRoom = 9,
    NpcSoloIntent = 10,
    NpcTalkIntent = 11,
    NpcTalkAboutIntent = 12,
    PlayerConversationState = 13,
    PlayerResponse = 14,
    PlayerConversationLine = 15,
    CardChangedRoom = 16,
    KeyPressed = 17,
    EncounterPositionChanged = 18,
    PlayerAfterResponse = 19,
    NpcAfterResponse = 20,
    HighDetailDespawning = 21,
    EncounterEnded = 22,
    EncounterStarted = 23,
    CardExpelled = 24,
    ConversationEnded = 25,
    RelationshipPointsChanged = 26,
    DelayedExecution = 27
}

internal sealed partial record AauTriggerEvent(AauEventId Id, int Seat)
{
    internal AauNpcResponse? Reply
    {
        get; init;
    }
    internal AauRelationshipChange? Relationship
    {
        get; init;
    }
    internal Func<int> Draw { get; init; } = CampusRandom.Draw;
}

internal enum AauRelationshipAxis
{
    Love,
    Like,
    Dislike,
    Hate
}

internal sealed record AauRelationshipChange(int TargetSeat, int[] Points);

internal sealed class AauNpcResponse
{
    internal const int Unset = -1;

    internal AauNpcResponse(int initiator, int action, int response, int chance)
    {
        Initiator = initiator;
        Action = action;
        OriginalResponse = response;
        OriginalChance = chance;
        Response = response;
        Chance = chance;
    }

    internal int Initiator
    {
        get;
    }
    internal int Action
    {
        get;
    }
    internal int OriginalResponse
    {
        get;
    }
    internal int OriginalChance
    {
        get;
    }
    internal int Response
    {
        get; set;
    }
    internal int Chance
    {
        get; set;
    }
    internal int StrongResponse { get; set; } = Unset;
    internal int StrongChance { get; set; } = Unset;
    internal int AbsoluteResponse { get; set; } = Unset;
    internal int AbsoluteChance { get; set; } = Unset;
    internal int EffectiveResponse
    {
        get; private set;
    }
    internal int EffectiveChance
    {
        get; private set;
    }

    internal void Commit()
    {
        EffectiveResponse = Response;
        EffectiveChance = Chance;
        if (StrongResponse != Unset)
        {
            EffectiveResponse = StrongResponse;
            if (StrongChance != Unset)
                EffectiveChance = StrongChance;
        }

        if (AbsoluteResponse != Unset)
        {
            EffectiveResponse = AbsoluteResponse;
            if (AbsoluteChance != Unset)
                EffectiveChance = AbsoluteChance;
        }
    }
}
