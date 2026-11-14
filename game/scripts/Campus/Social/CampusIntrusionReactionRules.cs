// 590E10 categories3/7. Keep the native raw clothing-byte domain separate
// from wardrobe/outfit indices. 574B80 restores byte42=1 on ordinary room entry.
internal static class CampusIntrusionReactionRules
{
    private const int PrivateRoom45 = 45;
    private const int PrivateRoom46 = 46;
    private const int PrivateRoom47 = 47;
    private const int PrivateRoom48 = 48;

    // 595BC0 mode0=contact,1=interruption,2=both. AutoPC owner replaces the
    // NPC-owned settings branch; PC target settings are checked independently.
    internal static bool InteractionEnabled(
        int mode,
        bool targetIsPlayer,
        bool actorIsAutoPlayer,
        Func<string, bool> flag)
    {
        mode = Math.Clamp(mode, 0, 2);
        bool contact = mode != 1, interruption = mode != 0;
        if (targetIsPlayer && (contact && flag("disable_npc_to_pc_action") ||
            interruption && flag("disable_npc_to_pc_interruption")))
        {
            return false;
        }

        if (actorIsAutoPlayer)
        {
            return !(contact && flag("disable_auto_pc_action") || interruption && flag("disable_auto_pc_interruption"));
        }

        return targetIsPlayer || !(contact && flag("disable_npc_to_npc_action") ||
            interruption && flag("disable_npc_to_npc_interruption"));
    }

    internal static bool WrongGenderRoom(int room, int gender)
    {
        if (gender == 1)
        {
            return room == (int)CampusRoom.MaleLockerRoom || room == (int)CampusRoom.MaleShower ||
                room == (int)CampusRoom.MaleRestroom || room is PrivateRoom45 or PrivateRoom47;
        }

        return room == (int)CampusRoom.FemaleLockerRoom || room == (int)CampusRoom.FemaleShower ||
            room == (int)CampusRoom.FemaleRestroom || room is PrivateRoom46 or PrivateRoom48;
    }

    // 545740 and53E6F0 receive operation token in ECX and category in EDX.
    internal static int RelationshipRow(int category, int token)
    {
        return category switch
        {
            3 => token switch { 14 => 11, 15 => 12, 17 => 13, 10 => 14, 18 => 15, _ => 16 },
            7 => token == 18 ? 23 : 24,
            _ => -1,
        };
    }

    internal static int MoodRow(int category, int token)
    {
        return category switch
        {
            3 => token switch { 14 => 14, 15 => 15, 17 => 16, 10 => 17, 18 => 18, _ => 19 },
            7 => token == 18 ? 26 : 27,
            _ => -1,
        };
    }

    internal static int[] Evaluate(int category, float[][] table, ReadOnlySpan<bool> rows)
    {
        int columns = category == 3 ? 6 : category == 7 ? 2 :
            throw new ArgumentOutOfRangeException(nameof(category));
        if (table.Length != 136 || rows.Length != 136 || table.Any(
            row => row.Length != columns))
        {
            throw new ArgumentException("Intrusion reaction coefficients must contain 136 rows and the native column count.");
        }

        var weights = new int[columns];
        for (int column = 0; column < columns; column++)
        {
            float value = table[0][column];
            for (int row = 1; row <= 106; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            for (int row = 113; row <= 117; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            if (category == 7)
            {
                for (int row = 120; row <= 121; row++)
                {
                    if (rows[row])
                    {
                        value *= table[row][column];
                    }
                }
            }
            else
            {
                if (rows[122])
                {
                    value *= table[122][column];
                }

                if (rows[128])
                {
                    value *= table[128][column];
                }

                for (int row = 129; row <= 131; row++)
                {
                    if (rows[row])
                    {
                        value *= table[row][column];
                    }
                }
            }
            // The comparison literal at7363DC is float32 0x3C23D70A.
            weights[column] = CampusAiMath.RoundWeight(value);
        }

        return weights;
    }
}
