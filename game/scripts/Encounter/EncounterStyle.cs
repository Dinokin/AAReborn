using System.Globalization;
using System.Text;
using Godot;

internal enum EncounterStyleCategory
{
    Caress = 0,
    Oral = 1,
    Mutual = 2,
    Vaginal = 3,
    Anal = 4,
    CaressClimax = 5,
    OralClimax = 6,
    VaginalClimax = 7,
    AnalClimax = 8
}

internal enum EncounterPairMode
{
    Mixed = 0,
    Female = 1,
    Male = 2,
}

internal sealed record EncounterStyle(int StyleIndex, int Category, string[] Fields)
{
    private const string Archive = "jg2p09_00_00";
    private const int TableCodePage = 932;
    private const int MinimumStyleColumns = 41;
    private const int MaximumMotionSlots = 64;
    private const int MotionSlotColumn = 1;
    private const int NameColumn = 0;
    private const int CategoryColumn = 1;
    private const int PrimaryGenderColumn = 5;
    private const int SkirtLiftColumn = 24;
    private const int HalfDressColumn = 25;
    private const int ExposeMaleColumn = 26;
    private const int AccessoryRolesColumn = 10;
    private const int FemalePairColumn = 27;
    private const int MalePairColumn = 28;
    private const int StaminaCostColumn = 32;
    private const int CompatibilityColumn = 33;
    private const int StemColumn = 35;
    private const int PlacementXColumn = 36;
    private const int PlacementYColumn = 37;
    private const int PlacementZColumn = 38;
    private const int YawColumn = 39;
    private const int SRoleFlag = 1;
    private const int URoleFlag = 2;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;
    // These names and their order are the native category table at 0x477340.
    private static readonly string[] Categories =
        ["愛撫", "フェラ", "相互", "性器挿入", "アナル挿入", "愛撫絶頂", "フェラ絶頂", "性器挿入絶頂", "アナル挿入絶頂"];

    internal string Name
    {
        get
        {
            return Fields[NameColumn];
        }
    }

    internal string Stem
    {
        get
        {
            return Fields[StemColumn];
        }
    }

    internal int StaminaCost
    {
        get
        {
            return ReadInt(Fields[StaminaCostColumn]);
        }
    }

    internal int CompatibilityRequired
    {
        get
        {
            return ReadInt(Fields[CompatibilityColumn]);
        }
    }

    internal bool SupportsFemalePair
    {
        get
        {
            return ReadInt(Fields[FemalePairColumn]) != 0;
        }
    }

    internal bool SupportsMalePair
    {
        get
        {
            return ReadInt(Fields[MalePairColumn]) != 0;
        }
    }

    internal int HalfDressRoleMask
    {
        get
        {
            return ParseRoleMask(Fields[HalfDressColumn]);
        }
    }

    internal int SkirtLiftRoleMask
    {
        get
        {
            return ParseRoleMask(Fields[SkirtLiftColumn]);
        }
    }

    internal bool ExposeMale
    {
        get
        {
            return ReadInt(Fields[ExposeMaleColumn]) != 0;
        }
    }

    internal int AccessoryRoleMask
    {
        get
        {
            return ParseRoleMask(Fields[AccessoryRolesColumn]);
        }
    }

    internal int? ForcedPrimaryGender
    {
        get
        {
            return Fields[PrimaryGenderColumn] switch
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
            float placementX = ReadFloat(Fields[PlacementXColumn]);
            float placementY = ReadFloat(Fields[PlacementYColumn]);
            float placementZ = ReadFloat(Fields[PlacementZColumn]);

            return new(placementX, placementY, placementZ);
        }
    }

    internal float YawDegrees
    {
        get
        {
            return ReadFloat(Fields[YawColumn]);
        }
    }

    // 0x47E5F0 accepts a negative flag for that pairing only, and a positive flag for either pairing.
    internal bool IsAvailableForPair(int pairMode)
    {
        return (pairMode == (int)EncounterPairMode.Female ? SupportsFemalePair : Fields[FemalePairColumn] != "-1") &&
        (pairMode == (int)EncounterPairMode.Male ? SupportsMalePair : Fields[MalePairColumn] != "-1");
    }

    internal static IReadOnlyList<EncounterStyle> Load()
    {
        var styles = new List<EncounterStyle>();
        foreach (var styleRow in ReadRows("H_Style.lst").Skip(1))
        {
            if (styleRow.Length == 1 && styleRow[0].Length == 0)
            {
                continue;
            }

            int categoryIndex = styleRow.Length >= MinimumStyleColumns ? Array.IndexOf(Categories, styleRow[CategoryColumn]) : -1;
            if (categoryIndex < 0 || styleRow[StemColumn].Length == 0)
            {
                string invalidStyleMessage = $"The original encounter style row {styles.Count + 1} is invalid.";
                throw new InvalidDataException(invalidStyleMessage);
            }

            var style = new EncounterStyle(styles.Count, categoryIndex, styleRow);
            styles.Add(style);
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
                out int clipSlotCount) || clipSlotCount is < 1 or > MaximumMotionSlots)
            {
                break;
            }

            var slots = new int[clipSlotCount];
            for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
            {
                if (!rows.MoveNext() || rows.Current.Length <= MotionSlotColumn ||
                    !int.TryParse(
                        rows.Current[MotionSlotColumn],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out slots[slotIndex]) ||
                    !CharacterPose.IsClipIndex(slots[slotIndex]))
                {
                    string invalidSlotsMessage = $"The original encounter motion section '{section}' has invalid slots.";
                    throw new InvalidDataException(invalidSlotsMessage);
                }
            }

            return slots;
        }
        string missingSectionMessage = $"The original encounter motion section '{section}' is missing.";
        throw new InvalidDataException(missingSectionMessage);
    }

    private static IEnumerable<string[]> ReadRows(string member)
    {
        var tableBytes = Assets.Instance.ReadMember(Archive, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        string text = ShiftJis.GetString(tableBytes);
        using var reader = new StringReader(text);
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

    private static int ParseRoleMask(string text)
    {
        return (text.Contains('S') ? SRoleFlag : 0) | (text.Contains('U') ? URoleFlag : 0);
    }
}
