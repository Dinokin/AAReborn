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

internal sealed record EncounterStyle(int Index, int Category, string[] Fields)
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

    internal int HalfDressRoles
    {
        get
        {
            return RoleMask(Fields[HalfDressColumn]);
        }
    }

    internal int SkirtLiftRoles
    {
        get
        {
            return RoleMask(Fields[SkirtLiftColumn]);
        }
    }

    internal bool ExposeMale
    {
        get
        {
            return ReadInt(Fields[ExposeMaleColumn]) != 0;
        }
    }

    internal int AccessoryRoles
    {
        get
        {
            return RoleMask(Fields[AccessoryRolesColumn]);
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
            float computedX = ReadFloat(Fields[PlacementXColumn]);
            float computedY = ReadFloat(Fields[PlacementYColumn]);
            float computedZ = ReadFloat(Fields[PlacementZColumn]);

            return new(computedX, computedY, computedZ);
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
        foreach (var row in ReadRows("H_Style.lst").Skip(1))
        {
            if (row.Length == 1 && row[0].Length == 0)
            {
                continue;
            }

            int category = row.Length >= MinimumStyleColumns ? Array.IndexOf(Categories, row[CategoryColumn]) : -1;
            if (category < 0 || row[StemColumn].Length == 0)
            {
                string computedMessage4 = $"The original encounter style row {styles.Count + 1} is invalid.";
                throw new InvalidDataException(computedMessage4);
            }

            var style = new EncounterStyle(styles.Count, category, row);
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
                out int count) || count is < 1 or > MaximumMotionSlots)
            {
                break;
            }

            var slots = new int[count];
            for (int index = 0; index < slots.Length; index++)
            {
                if (!rows.MoveNext() || rows.Current.Length <= MotionSlotColumn ||
                    !int.TryParse(
                        rows.Current[MotionSlotColumn],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out slots[index]) ||
                    !CharacterPose.IsClipIndex(slots[index]))
                {
                    string computedMessage5 = $"The original encounter motion section '{section}' has invalid slots.";
                    throw new InvalidDataException(computedMessage5);
                }
            }

            return slots;
        }
        string computedMessage6 = $"The original encounter motion section '{section}' is missing.";
        throw new InvalidDataException(computedMessage6);
    }

    private static IEnumerable<string[]> ReadRows(string member)
    {
        var bytes = Assets.Instance.ReadMember(Archive, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        string text = ShiftJis.GetString(bytes);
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

    private static int RoleMask(string text)
    {
        return (text.Contains('S') ? SRoleFlag : 0) | (text.Contains('U') ? URoleFlag : 0);
    }
}
