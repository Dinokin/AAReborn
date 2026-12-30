using AAReborn.AssetLoading;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui;

internal static class EncounterPositionNames
{
    internal const int ClimaxTripletSize = 3;

    // Preserve the original desktop grouping threshold independently of the visible row count.
    private const int BaseClimaxRowLimit = 16;

    internal static readonly string[] PositionCategories =
    [
        "Caress",
        "Oral",
        "Mutual",
        "Vaginal",
        "Anal",
        "Caress climax",
        "Oral climax",
        "Vaginal climax",
        "Anal climax"
    ];

    internal static List<EncounterStyle>[] GroupPositions(IReadOnlyList<EncounterStyle> styles, int? pairMode)
    {
        var categoryStyles = new List<EncounterStyle>[PositionCategories.Length];

        for (var categoryIndex = 0; categoryIndex < categoryStyles.Length; categoryIndex++)
            categoryStyles[categoryIndex] = [];

        foreach (EncounterStyle style in styles)
        {
            if (pairMode == null || style.IsAvailableForPair(pairMode.Value))
                categoryStyles[style.Category].Add(style);
        }

        return categoryStyles;
    }

    internal static bool IsExtended(List<EncounterStyle>[] categoryStyles) => HasClimaxTriplets(EncounterStyleCategory.VaginalClimax, categoryStyles[(int)EncounterStyleCategory.VaginalClimax]) || HasClimaxTriplets(EncounterStyleCategory.AnalClimax, categoryStyles[(int)EncounterStyleCategory.AnalClimax]);

    internal static bool HasClimaxTriplets(EncounterStyleCategory category, IReadOnlyList<EncounterStyle> choices)
    {
        if (category is not (EncounterStyleCategory.VaginalClimax or EncounterStyleCategory.AnalClimax) || choices.Count <= BaseClimaxRowLimit || choices.Count % ClimaxTripletSize != 0)
            return false;

        // Check the full sequence so an expanded table with unrelated solo options can still use individual rows.
        for (var index = 0; index < choices.Count; index += ClimaxTripletSize)
        {
            string first = choices[index].ClimaxRoles;
            string second = choices[index + 1].ClimaxRoles;
            bool soloPair = (first.StartsWith('責') && second.StartsWith('受')) || (first.StartsWith('受') && second.StartsWith('責'));

            if (!soloPair || !choices[index + 2].ClimaxRoles.StartsWith('両'))
                return false;
        }

        return true;
    }

    // Extended tables reuse original button stems with different English captions.
    internal static string PositionName(EncounterStyle style, bool extended)
    {
        string name = extended ? ExtendedName(style) : OriginalName(style);

        return Assets.Instance.Strings.Get($"encounter.position.{style.Stem}", name);
    }

    private static string OriginalName(EncounterStyle style)
    {
        return style.Stem switch
        {
            "h_00_00" => "Breast groping",
            "h_00_01" => "Nipple licking",
            "h_00_02" => "Cunnilingus",
            "h_00_03" => "Facesitting",
            "h_00_04" => "Piledriver",
            "h_00_05" => "Anal teasing",
            "h_00_06" => "Spread pussy licking",
            "h_00_07" => "Anilingus",
            "h_00_08" => "Kissing and petting",
            "h_00_09" => "Finger insertion",
            "h_00_11" => "69",
            "h_00_12" => "Masturbation",
            "h_01_00" => "Licking while standing",
            "h_01_01" => "Lying down handjob",
            "h_01_02" => "Standing blowjob",
            "h_01_03" => "Paizuri",
            "h_01_04" => "Paikoki",
            "h_01_05" => "Anilingus",
            "h_01_06" => "Legs up",
            "h_01_08" => "Licking on surface",
            "h_01_09" => "Footjob",
            "h_01_10" => "Sack licking",
            "h_01_11" => "Blindfold handjob",
            "h_01_12" => "Sitting blowjob",
            "h_01_13" => "Deepthroat",
            "h_02_00" => "Sitting mutual masturbation",
            "h_02_01" => "Deepthroat/masturbation",
            "h_02_02" => "Blowjob/masturbation",
            "h_02_03" => "69",
            "h_02_04" => "Standing mutual masturbation",
            "h_02_05" => "Thigh job",
            "h_02_06" => "Kissing mutual masturbation",
            "h_02_07" => "Straddle handjob",
            "h_03_00" => "Missionary",
            "h_03_01" => "Doggy style",
            "h_03_02" => "Cowgirl, legs in front",
            "h_03_03" => "Kissing leg lock",
            "h_03_04" => "Doggy style on surface",
            "h_03_05" => "Missionary on surface",
            "h_03_06" => "Doggy style on surface, legs up",
            "h_03_07" => "Against wall",
            "h_03_08" => "Sitting in lap",
            "h_03_09" => "On side",
            "h_03_10" => "Sitting in lap, kissing",
            "h_03_11" => "Cowgirl handjob",
            "h_03_12" => "Missionary, raised hips",
            "h_03_13" => "Top-down bottom-up",
            "h_03_14" => "Hugging cowgirl",
            "h_03_15" => "Cowgirl",
            "h_04_00" => "Missionary",
            "h_04_01" => "Doggy style",
            "h_04_02" => "Reverse cowgirl",
            "h_04_03" => "Against wall",
            "h_04_04" => "Double V-sign",
            "h_04_05" => "Sitting in lap",
            "h_04_06" => "On side",
            "h_10_00" => "Fingering",
            "h_10_01" => "Cunnilingus",
            "h_10_02" => "Together",
            "h_11_00" => "Standing",
            "h_11_01" => "Deepthroat",
            "h_11_02" => "Handjob",
            "h_11_03" => "Licking",
            "h_11_04" => "Titjob",
            "h_13_00" => "Cowgirl",
            "h_13_01" => "Kissing",
            "h_13_02" => "Holding hands",
            "h_13_03" => "Legs spread",
            "h_13_04" => "Kissing",
            "h_13_05" => "Together",
            "h_14_00" => "Facing each other",
            "h_14_01" => "Holding from behind",
            "h_14_02" => "Together",
            _ => style.Name
        };
    }

    private static string ExtendedName(EncounterStyle style)
    {
        return style.Stem switch
        {
            "h_00_00" or "h_10_03" => "Breast Groping",
            "h_00_01" or "h_10_04" => "Nipple Licking",
            "h_00_02" or "h_10_05" => "Standing Cunnilingus",
            "h_00_03" or "h_10_06" => "Facesitting",
            "h_00_04" or "h_10_07" => "Piledriver",
            "h_00_05" or "h_10_08" => "Anal fingering",
            "h_00_06" or "h_10_09" => "Spread pussy licking",
            "h_00_07" or "h_01_05" or "h_11_10" or "h_10_10" => "Anilingus",
            "h_00_08" or "h_10_11" => "Kissing and petting",
            "h_00_09" or "h_10_12" => "Finger insertion",
            "h_00_10" or "h_10_00" => "Fingering",
            "h_00_11" or "h_10_13" => "69 on side",
            "h_00_12" or "h_10_14" => "Kissing and grinding",
            "h_00_13" or "h_10_01" => "Sitting cunnilingus",
            "h_01_00" or "h_11_05" => "Licking the tip",
            "h_01_01" or "h_11_06" => "Handjob lying on legs",
            "h_01_02" or "h_11_07" => "Standing blowjob",
            "h_01_03" or "h_11_08" => "Lying down titfuck",
            "h_01_04" or "h_11_09" => "Titfuck anilingus",
            "h_01_06" or "h_11_11" => "Legs up",
            "h_01_08" or "h_11_13" => "Licking on surface",
            "h_01_09" or "h_11_14" => "Footjob",
            "h_01_10" or "h_11_15" => "Sack licking",
            "h_01_11" or "h_11_16" => "Blindfold handjob",
            "h_01_12" or "h_11_17" => "Sitting blowjob",
            "h_01_13" or "h_11_18" => "Elevated deepthroat",
            "h_01_14" or "h_11_04" => "Sitting titfuck",
            "h_01_15" or "h_11_00" => "Blowjob against table",
            "h_01_16" or "h_11_01" => "Sitting deepthroat",
            "h_01_17" or "h_11_02" => "Handjob lying on side",
            "h_01_18" or "h_11_03" => "Licking the side",
            "h_01_19" or "h_11_12" => "69",
            "h_01_20" or "h_11_19" => "Teasing handjob",
            "h_01_21" or "h_11_20" => "Two-hand handjob",
            "h_01_22" or "h_11_21" => "One-hand head-play",
            "h_01_23" or "h_11_22" => "Kneeling titfuck",
            "h_01_24" or "h_11_23" or "h_10_23" => "Licking/shlicking",
            "h_01_25" or "h_11_24" => "Standing deepthroat",
            "h_01_26" or "h_11_25" => "Licking/head-play",
            "h_01_27" or "h_11_26" => "Licking/fapping",
            "h_01_28" or "h_11_27" => "Licking handjob",
            "h_01_29" or "h_11_28" => "Two-hand licking",
            "h_01_30" or "h_11_29" => "Head-play/ball-play",
            "h_01_31" or "h_11_30" => "Two-hand head-play",
            "h_01_32" or "h_11_31" => "Full service",
            "h_01_33" or "h_11_32" => "Suckling",
            "h_01_34" or "h_11_33" => "Blowjob holding arms",
            "h_01_35" or "h_11_34" => "Kneeling blowjob",
            "h_02_00" or "h_10_15" => "Sitting masturbation",
            "h_02_01" or "h_10_16" => "Deepthroat/shlicking",
            "h_02_02" or "h_10_17" => "Blowjob/shlicking",
            "h_02_03" or "h_10_02" => "Scissoring",
            "h_02_04" or "h_10_18" => "Standing masturbation",
            "h_02_05" or "h_10_19" => "Thigh job",
            "h_02_06" or "h_10_20" => "Kissing masturbation",
            "h_02_07" or "h_10_21" => "Straddle handjob",
            "h_03_00" or "h_04_00" or "h_13_07" or "h_14_04" => "Missionary",
            "h_03_01" or "h_13_08" => "Doggy style, tight legs",
            "h_03_02" or "h_13_09" => "Cowgirl, legs in front",
            "h_03_03" or "h_13_01" => "Kissing leglock",
            "h_03_04" or "h_13_10" => "Doggy on surface",
            "h_03_05" or "h_13_11" => "Missionary on surface",
            "h_03_06" or "h_13_12" => "Doggy style, legs up",
            "h_03_07" or "h_13_13" => "Against wall arms up",
            "h_03_08" or "h_04_05" or "h_13_14" or "h_14_09" => "Sitting on lap",
            "h_03_09" or "h_04_12" or "h_13_15" or "h_14_12" => "Pinned on side",
            "h_03_10" or "h_13_21" => "Sitting on lap kissing",
            "h_03_11" or "h_13_16" => "Cowgirl handjob",
            "h_03_12" or "h_13_17" => "Missionary, raise hips",
            "h_03_13" or "h_04_08" or "h_13_18" or "h_14_02" => "Top-down bottom-up",
            "h_03_14" or "h_13_19" => "Hugging cowgirl",
            "h_03_15" or "h_13_20" => "Cowgirl",
            "h_03_16" or "h_13_03" => "Legs spread",
            "h_03_17" or "h_13_02" => "Holding hands, gentle",
            "h_03_18" or "h_13_04" => "Cowgirl kissing",
            "h_03_19" or "h_13_05" => "Hugging leg lock",
            "h_03_20" or "h_13_00" => "Squatting cowgirl",
            "h_03_21" or "h_13_06" => "Holding hands, rough",
            "h_03_22" or "h_13_23" or "h_14_07" => "Against wall",
            "h_03_23" or "h_13_24" => "Leg up holding neck",
            "h_03_24" or "h_13_25" => "Bent over standing",
            "h_03_25" or "h_13_26" => "Bent over against wall",
            "h_03_26" or "h_13_27" => "Traditional doggy",
            "h_03_27" or "h_13_28" => "Doggy looking back",
            "h_03_28" or "h_04_13" or "h_13_29" or "h_14_13" => "On side leg up",
            "h_03_29" or "h_13_30" => "On side kissing",
            "h_03_30" or "h_13_31" => "High-end doggy style",
            "h_03_31" or "h_13_32" => "Doggy holding arms 1",
            "h_03_32" or "h_13_33" => "Hugging doggy style",
            "h_03_33" or "h_13_34" => "Standing doggy style",
            "h_03_34" or "h_13_35" => "Groping against wall",
            "h_03_35" or "h_13_36" => "Wiggle against wall",
            "h_03_36" or "h_13_37" => "Hugging from behind",
            "h_03_37" or "h_13_38" => "Lifted and spread",
            "h_03_38" or "h_13_55" => "Missionary spread out",
            "h_03_39" or "h_13_56" => "Missionary hand hold",
            "h_03_40" or "h_13_57" => "Missionary holding leg",
            "h_03_41" or "h_13_58" => "Kissing missionary",
            "h_03_42" or "h_13_59" => "On lap leaning back",
            "h_03_43" or "h_13_60" => "On lap hands on knees",
            "h_03_44" or "h_13_61" => "Leglock breast grope",
            "h_03_45" or "h_13_62" => "On lap hugging",
            "h_03_46" or "h_13_63" => "Holding legs together",
            "h_03_47" or "h_13_64" => "Holding legs spread",
            "h_03_48" or "h_13_65" => "Holding one leg up",
            "h_03_49" or "h_13_66" => "Raise hips nipple play",
            "h_03_50" or "h_13_67" => "Legs spread arms up",
            "h_03_51" or "h_13_68" => "Legs spread kissing",
            "h_03_52" or "h_13_69" => "Legs spread pinned",
            "h_03_53" or "h_13_70" => "La pasión",
            "h_03_54" or "h_13_71" => "Enthusiastic cowgirl",
            "h_03_55" or "h_13_72" => "Cowgirl handholding 1",
            "h_03_56" or "h_13_73" => "Cowgirl clit play",
            "h_03_57" or "h_13_74" => "Breast smother",
            "h_03_58" or "h_04_02" or "h_13_75" or "h_14_06" => "Reverse cowgirl",
            "h_03_59" or "h_13_76" => "R cowgirl ass grab",
            "h_03_60" or "h_13_77" => "Squatting R cowgirl",
            "h_03_61" or "h_13_78" => "Jerk n’ twerk",
            "h_03_62" or "h_13_79" => "R cowgirl hold knees",
            "h_03_63" or "h_13_80" => "R cowgirl grinding",
            "h_03_64" or "h_13_81" => "Sidesaddle",
            "h_03_65" or "h_13_82" => "R cowgirl hold arms",
            "h_03_66" or "h_13_83" => "Cowgirl CPR",
            "h_03_67" or "h_13_84" => "Cowgirl breast grope",
            "h_03_68" or "h_13_85" => "Raised cowgirl",
            "h_03_69" or "h_13_86" => "Lifted kissing cowgirl",
            "h_03_71" or "h_13_119" => "Vertical press",
            "h_03_72" or "h_13_120" => "The bridge",
            "h_03_73" or "h_13_121" => "Mating press",
            "h_03_74" or "h_13_122" => "Reverse Amazon",
            "h_03_75" or "h_13_127" => "Assertive doggy",
            "h_03_76" or "h_13_128" => "Prone bone",
            "h_03_77" or "h_13_129" => "Doggy holding arms 2",
            "h_03_78" or "h_13_130" => "Lifted while kneeling",
            "h_03_79" or "h_13_135" => "Cowgirl handholding 2",
            "h_03_80" or "h_13_136" => "Breast smother 2",
            "h_03_81" or "h_13_137" => "R cowgirl hugging",
            "h_03_82" or "h_13_138" => "R sitting on lap",
            "h_03_85" or "h_13_143" => "Scissoring with toy",
            "h_03_86" or "h_13_144" => "Scissoring on side",
            "h_03_87" or "h_13_145" => "Ass to ass",
            "h_03_88" or "h_13_146" => "Ass to ass hand hold",
            "h_03_89" or "h_13_151" => "Sitting on lap2",
            "h_04_01" or "h_04_16" or "h_14_05" or "h_14_16" => "Doggy breast grope",
            "h_04_03" => "Against wall thrusts",
            "h_04_04" or "h_14_08" => "Double V-sign",
            "h_04_06" or "h_14_10" => "On side leg down",
            "h_04_07" or "h_14_01" => "Holding from behind",
            "h_04_09" or "h_14_00" => "Lifted against wall",
            "h_04_10" or "h_14_03" => "Pegging on lap",
            "h_04_11" or "h_14_11" => "Missionary legs up",
            "h_04_15" => "Against wall gyrating",
            "h_14_15" => "Against wall 2",
            _ => style.Name
        };
    }
}