using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal static class CampusFightReactionEffects
{
    internal static int RelationshipRow(int reactionToken)
    {
        return reactionToken switch
        {
            (int)NpcReactionToken.Fight => 17,
            (int)NpcReactionToken.Observe => 18,
            (int)NpcReactionToken.Gather => 19,
            (int)NpcReactionToken.SummonTeacher => 20,
            (int)NpcReactionToken.Remember => 21,
            _ => 22
        };
    }

    internal static int MoodRow(int reactionToken)
    {
        return reactionToken switch
        {
            (int)NpcReactionToken.Fight => 20,
            (int)NpcReactionToken.Observe => 21,
            (int)NpcReactionToken.Gather => 22,
            (int)NpcReactionToken.SummonTeacher => 23,
            (int)NpcReactionToken.Remember => 24,
            _ => 25
        };
    }
}