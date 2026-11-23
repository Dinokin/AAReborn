using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

// 590E10 categories3/7. Keep the native raw clothing-byte domain separate
// from wardrobe/outfit indices. 574B80 restores byte42=1 on ordinary room entry.
internal static class CampusIntrusionReactionRules
{
    private enum InteractionMode
    {
        Contact = 0,
        Interruption = 1,
        Both = 2
    }

    private const int TableRows = 136;
    private const int IntrusionColumns = 6;
    private const int WrongRoomColumns = 2;
    private const int MaleShowerStallRoom = 45;
    private const int FemaleShowerStallRoom = 46;
    private const int MaleToiletStallRoom = 47;
    private const int FemaleToiletStallRoom = 48;
    private const string PlayerInterruptionPreference = "disable_npc_to_pc_interruption";

    private static bool ScriptedInterruptionSuppressed => GameSession.Instance?.SuppressScriptedEncounterInterruption == true;
    internal static bool PlayerInterruptionDisabled => ScriptedInterruptionSuppressed || CampusSocialRules.AdditionalFlag(PlayerInterruptionPreference);

    // 595BC0 mode0=contact,1=interruption,2=both. AutoPC owner replaces the
    // NPC-owned settings branch; PC target settings are checked independently.
    internal static bool InteractionEnabled(
        int interactionMode,
        bool targetIsPlayer,
        bool actorIsAutoPlayer,
        Func<string, bool> readSettingFlag)
    {
        interactionMode = Math.Clamp(interactionMode, (int)InteractionMode.Contact, (int)InteractionMode.Both);
        bool contact = (InteractionMode)interactionMode != InteractionMode.Interruption;
        bool interruption = (InteractionMode)interactionMode != InteractionMode.Contact;
        if (targetIsPlayer && (contact && readSettingFlag("disable_npc_to_pc_action") ||
            interruption && (ScriptedInterruptionSuppressed || readSettingFlag(PlayerInterruptionPreference))))
        {
            return false;
        }

        if (actorIsAutoPlayer)
        {
            return !(contact && readSettingFlag("disable_auto_pc_action") || interruption && readSettingFlag("disable_auto_pc_interruption"));
        }

        return targetIsPlayer || !(contact && readSettingFlag("disable_npc_to_npc_action") ||
            interruption && readSettingFlag("disable_npc_to_npc_interruption"));
    }

    internal static bool WrongGenderRoom(int roomId, int gender)
    {
        if (gender == 1)
        {
            return roomId is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or
                (int)CampusRoom.MaleRestroom or MaleShowerStallRoom or MaleToiletStallRoom;
        }

        return roomId is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or
            (int)CampusRoom.FemaleRestroom or FemaleShowerStallRoom or FemaleToiletStallRoom;
    }

    // 545740 and53E6F0 receive operation token in ECX and category in EDX.
    internal static int RelationshipRow(int reactionCategory, int reactionToken)
    {
        return reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => reactionToken switch { (int)NpcReactionToken.GoAway => 11, (int)NpcReactionToken.Insult => 12, (int)NpcReactionToken.PublicSlap => 13, (int)NpcReactionToken.Gather => 14, (int)NpcReactionToken.Remember => 15, _ => 16 },
            (int)NpcReactionCategory.WrongRoom => (NpcReactionToken)reactionToken == NpcReactionToken.Remember ? 23 : 24,
            _ => -1,
        };
    }

    internal static int MoodRow(int reactionCategory, int reactionToken)
    {
        return reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => reactionToken switch { (int)NpcReactionToken.GoAway => 14, (int)NpcReactionToken.Insult => 15, (int)NpcReactionToken.PublicSlap => 16, (int)NpcReactionToken.Gather => 17, (int)NpcReactionToken.Remember => 18, _ => 19 },
            (int)NpcReactionCategory.WrongRoom => (NpcReactionToken)reactionToken == NpcReactionToken.Remember ? 26 : 27,
            _ => -1,
        };
    }

    internal static int[] Evaluate(int reactionCategory, float[][] table, ReadOnlySpan<bool> rows)
    {
        int reactionColumnCount = reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => IntrusionColumns,
            (int)NpcReactionCategory.WrongRoom => WrongRoomColumns,
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory))
        };
        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            coefficientRow => coefficientRow.Length != reactionColumnCount))
        {
            throw new ArgumentException("Intrusion reaction coefficients must contain 136 rows and the native column count.");
        }

        var weights = new int[reactionColumnCount];
        for (int reactionColumn = 0; reactionColumn < reactionColumnCount; reactionColumn++)
        {
            float reactionWeight = table[0][reactionColumn];
            for (int ordinaryFactorRow = 1; ordinaryFactorRow <= 106; ordinaryFactorRow++)
            {
                if (rows[ordinaryFactorRow])
                {
                    reactionWeight *= table[ordinaryFactorRow][reactionColumn];
                }
            }

            for (int intermediateFactorRow = 113; intermediateFactorRow <= 117; intermediateFactorRow++)
            {
                if (rows[intermediateFactorRow])
                {
                    reactionWeight *= table[intermediateFactorRow][reactionColumn];
                }
            }

            if ((NpcReactionCategory)reactionCategory == NpcReactionCategory.WrongRoom)
            {
                for (int wrongRoomFactorRow = 120; wrongRoomFactorRow <= 121; wrongRoomFactorRow++)
                {
                    if (rows[wrongRoomFactorRow])
                    {
                        reactionWeight *= table[wrongRoomFactorRow][reactionColumn];
                    }
                }
            }
            else
            {
                if (rows[122])
                {
                    reactionWeight *= table[122][reactionColumn];
                }

                if (rows[128])
                {
                    reactionWeight *= table[128][reactionColumn];
                }

                for (int intrusionLateFactorRow = 129; intrusionLateFactorRow <= 131; intrusionLateFactorRow++)
                {
                    if (rows[intrusionLateFactorRow])
                    {
                        reactionWeight *= table[intrusionLateFactorRow][reactionColumn];
                    }
                }
            }
            // The comparison literal at7363DC is float32 0x3C23D70A.
            weights[reactionColumn] = CampusAiMath.RoundWeight(reactionWeight);
        }

        return weights;
    }
}
