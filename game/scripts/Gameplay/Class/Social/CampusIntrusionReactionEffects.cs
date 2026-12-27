using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal static class CampusIntrusionReactionEffects
{
    // 545740 and53E6F0 receive operation token in ECX and category in EDX.
    internal static int RelationshipRow(int reactionCategory, int reactionToken)
    {
        return reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => reactionToken switch
            {
                (int)NpcReactionToken.GoAway => 11,
                (int)NpcReactionToken.Insult => 12,
                (int)NpcReactionToken.PublicSlap => 13,
                (int)NpcReactionToken.Gather => 14,
                (int)NpcReactionToken.Remember => 15,
                _ => 16
            },
            (int)NpcReactionCategory.WrongRoom => (NpcReactionToken)reactionToken == NpcReactionToken.Remember ? 23 : 24,
            _ => -1
        };
    }

    internal static int MoodRow(int reactionCategory, int reactionToken)
    {
        return reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => reactionToken switch
            {
                (int)NpcReactionToken.GoAway => 14,
                (int)NpcReactionToken.Insult => 15,
                (int)NpcReactionToken.PublicSlap => 16,
                (int)NpcReactionToken.Gather => 17,
                (int)NpcReactionToken.Remember => 18,
                _ => 19
            },
            (int)NpcReactionCategory.WrongRoom => (NpcReactionToken)reactionToken == NpcReactionToken.Remember ? 26 : 27,
            _ => -1
        };
    }
}