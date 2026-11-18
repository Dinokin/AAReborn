using System.Globalization;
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

internal readonly record struct EncounterPositionId(string Stem, string Name, EncounterStyleCategory Category);

internal sealed record EncounterStyle(int NativeOrder, int Category, string[] Fields)
{
    private const int NameColumn = 0;
    private const int PrimaryGenderColumn = 5;
    private const int SkirtLiftColumn = 24;
    private const int HalfDressColumn = 25;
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
    internal EncounterPositionId Id => new(Stem, Name, (EncounterStyleCategory)Category);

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
