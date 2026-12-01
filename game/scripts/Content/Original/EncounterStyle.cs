using System.Globalization;
using Godot;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Content.Original;

[Flags]
internal enum GluteAnimationSides
{
    None = 0,
    Left = 1,
    Right = 2,
    Both = Left | Right
}

internal enum EncounterEndingOption
{
    Default = 0,
    Outside = 2,
    InternalOrOutside = 3
}

internal sealed record EncounterStyle
{
    internal int NativeOrder
    {
        get;
    }
    internal int Category
    {
        get;
    }
    private string[] Fields
    {
        get;
    }

    internal EncounterStyle(int nativeOrder, int category, string[] fields)
    {
        NativeOrder = nativeOrder;
        Category = category;
        Fields = fields;
        _primaryParts = PartsMask(fields[PrimaryPartsColumn]);
        _secondaryParts = PartsMask(fields[SecondaryPartsColumn]);
        for (int bit = 0; bit < PreferenceCount; bit++)
            if (fields[FirstPreferenceColumn + bit] != "0")
                AuthoredPreferenceMask |= 1 << bit;
    }

    private const int NameColumn = 0;
    private const int ClimaxRolesColumn = 2;
    private const int PrimaryPartsColumn = 3;
    private const int SecondaryPartsColumn = 4;
    private const int PrimaryGenderColumn = 5;
    private const int GluteAnimationColumn = 7;
    private const int FirstPreferenceColumn = 12;
    private const int PreferenceCount = 10;
    private const int EndingColumn = 22;
    private const int PropColumn = 23;
    private const int SkirtLiftColumn = 24;
    private const int HalfDressColumn = 25;
    private const int AccessoryRolesColumn = 10;
    private const int FemalePairColumn = 27;
    private const int MalePairColumn = 28;
    private const int OutsideFinishVariantColumn = 29;
    private const int OutsideFinishHidePropColumn = 30;
    private const int StaminaCostColumn = 32;
    private const int CompatibilityColumn = 33;
    private const int SelectorColumn = 34;
    internal int MotionVoiceSelector => ReadInt(Fields[SelectorColumn]);
    internal const int StemColumn = 35;
    private const int PlacementXColumn = 36;
    private const int PlacementYColumn = 37;
    private const int PlacementZColumn = 38;
    private const int YawColumn = 39;
    private const int EffectColumn = 40;
    private const int SRoleFlag = 1;
    private const int URoleFlag = 2;
    internal EncounterPositionId Id => new(Stem, Name, (EncounterStyleCategory)Category);
    internal string ClimaxRoles => Fields[ClimaxRolesColumn];
    internal string Prop => Fields[PropColumn];
    internal bool AllowsKiss => Fields[FirstPreferenceColumn] != "0";
    internal bool HasEffect => Fields[EffectColumn] != "0";
    internal bool HidesPropDuringOutsideFinish => Fields[OutsideFinishHidePropColumn] != "0";
    internal int? OutsideFinishVariant => int.TryParse(Fields[OutsideFinishVariantColumn], out int variant) && variant >= 1 ? variant : null;
    internal EncounterEndingOption Ending => Fields[EndingColumn] switch
    {
        "2" => EncounterEndingOption.Outside,
        "3" => EncounterEndingOption.InternalOrOutside,
        _ => EncounterEndingOption.Default
    };

    internal int AuthoredPreferenceMask { get; }
    private readonly int _primaryParts;
    private readonly int _secondaryParts;

    internal int RolePartsMask(bool primary)
    {
        return primary ? _primaryParts : _secondaryParts;
    }

    internal static int PartsMask(string text)
    {
        const string order = "膣尻舐咥撫相喘チ";
        int partMask = 0;
        for (int bit = 0; bit < order.Length; bit++)
        {
            if (text.Contains(order[bit]))
                partMask |= 1 << bit;
        }

        return partMask;
    }

    internal string Parts(bool primary)
    {
        return Fields[primary ? PrimaryPartsColumn : SecondaryPartsColumn];
    }

    internal GluteAnimationSides ReadGluteAnimationSides(bool primary)
    {
        string field = Fields[GluteAnimationColumn];
        int roleIndex = field.IndexOf(primary ? 'S' : 'U');
        if (roleIndex < 0 || roleIndex + 1 >= field.Length)
            return GluteAnimationSides.None;

        // The position loader at 0x477340 maps the character following each role to the two sides.
        return field[roleIndex + 1] switch
        {
            'L' => GluteAnimationSides.Left,
            'R' => GluteAnimationSides.Right,
            'W' => GluteAnimationSides.Both,
            _ => GluteAnimationSides.None
        };
    }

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
