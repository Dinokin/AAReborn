using System.Globalization;
using System.Text;
using Godot;

internal sealed record EncounterStyle(int Index, int Category, string[] Fields)
{
    private const string Archive = "jg2p09_00_00";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
    // These names and their order are the native category table at 0x477340.
    private static readonly string[] Categories =
        ["愛撫", "フェラ", "相互", "性器挿入", "アナル挿入", "愛撫絶頂", "フェラ絶頂", "性器挿入絶頂", "アナル挿入絶頂"];

    internal string Name
    {
        get
        {
            return Fields[0];
        }
    }

    internal string Stem
    {
        get
        {
            return Fields[35];
        }
    }

    internal int StaminaCost
    {
        get
        {
            return ReadInt(Fields[32]);
        }
    }

    internal int CompatibilityRequired
    {
        get
        {
            return ReadInt(Fields[33]);
        }
    }

    internal bool SupportsFemalePair
    {
        get
        {
            return ReadInt(Fields[27]) != 0;
        }
    }

    internal bool SupportsMalePair
    {
        get
        {
            return ReadInt(Fields[28]) != 0;
        }
    }

    internal int HalfDressRoles
    {
        get
        {
            return RoleMask(Fields[25]);
        }
    }

    internal int SkirtLiftRoles
    {
        get
        {
            return RoleMask(Fields[24]);
        }
    }

    internal bool ExposeMale
    {
        get
        {
            return ReadInt(Fields[26]) != 0;
        }
    }

    internal int? ForcedPrimaryGender
    {
        get
        {
            return Fields[5] switch
            {
                "M" => 0,
                "F" => 1,
                _ => null
            };
        }
    }

    internal Vector3 Placement
    {
        get
        {
            return new(ReadFloat(Fields[36]), ReadFloat(Fields[37]), ReadFloat(Fields[38]));
        }
    }

    internal float YawDegrees
    {
        get
        {
            return ReadFloat(Fields[39]);
        }
    }

    // 0x47E5F0 accepts a negative flag for that pairing only, and a positive flag for either pairing.
    internal bool IsAvailableForPair(int pairMode)
    {
        return (pairMode == 1 ? SupportsFemalePair : Fields[27] != "-1") &&
        (pairMode == 2 ? SupportsMalePair : Fields[28] != "-1");
    }

    internal static IReadOnlyList<EncounterStyle> Load()
    {
        var styles = new List<EncounterStyle>();
        foreach (var row in ReadRows("H_Style.lst").Skip(1))
        {
            if (row.Length == 1 && row[0].Length == 0)
            {
                continue;
            }

            int category = row.Length >= 41 ? Array.IndexOf(Categories, row[1]) : -1;
            if (category < 0 || row[35].Length == 0)
            {
                throw new InvalidDataException($"The original encounter style row {styles.Count + 1} is invalid.");
            }

            styles.Add(new EncounterStyle(styles.Count, category, row));
        }

        return styles;
    }

    internal static int[] LoadMotionSlots(string section)
    {
        using var rows = ReadRows("H_Motion.lst").GetEnumerator();
        while (rows.MoveNext())
        {
            if (rows.Current is not [var name, var countText, ..] || name != section)
            {
                continue;
            }

            if (!int.TryParse(
                countText,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int count) || count is < 1 or > 64)
            {
                break;
            }

            var slots = new int[count];
            for (int index = 0; index < slots.Length; index++)
            {
                if (!rows.MoveNext() || rows.Current.Length < 2 ||
                    !int.TryParse(
                        rows.Current[1],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out slots[index]) ||
                    !CharacterPose.IsClipIndex(slots[index]))
                {
                    throw new InvalidDataException($"The original encounter motion section '{section}' has invalid slots.");
                }
            }

            return slots;
        }
        throw new InvalidDataException($"The original encounter motion section '{section}' is missing.");
    }

    private static IEnumerable<string[]> ReadRows(string member)
    {
        var bytes = Assets.Instance.ReadMember(Archive, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        using var reader = new StringReader(ShiftJis.GetString(bytes));
        while (reader.ReadLine() is { } line)
        {
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
        }
    }

    private static int ReadInt(string text)
    {
        return int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    private static float ReadFloat(string text)
    {
        return float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static int RoleMask(string text)
    {
        return (text.Contains('S') ? 1 : 0) | (text.Contains('U') ? 2 : 0);
    }
}
