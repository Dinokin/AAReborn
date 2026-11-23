using System.Buffers.Binary;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    internal static byte ReadBodyByte(byte[] card, OriginalCardFields.BodyField field)
    {
        return card[PreviewLength(card) + (int)field];
    }

    internal static byte ReadFightingStyle(byte[] card)
    {
        return card[PreviewLength(card) + OriginalCardFields.FightingStyle];
    }

    internal static void WriteFightingStyle(byte[] card, byte style)
    {
        card[PreviewLength(card) + OriginalCardFields.FightingStyle] = style;
    }

    private const int NativeIntelligenceTier = 0x68a;
    private const int NativeIntelligenceGrade = 0x68b;
    private const int NativeIntelligenceValue = 0x68c;
    private const int NativeStrengthTier = 0x690;
    private const int NativeStrengthValue = 0x692;
    private const int NativeClubGrade = 0x696;
    private const int NativeClubValue = 0x697;
    private const int NativeSociability = 0x69b;
    private const int NativeVirtue = 0x69d;
    private const int NativeOrientation = 0x69e;
    private const int NativeEncounterExperience = 0x69f;
    private const int NativeAnalExperience = 0x6a0;
    private const int NativeTraits = 0x6a2;
    private const int NativeTraitCount = 39;
    private const int NativePreferences = 0x6c9;
    private const int NativePreferenceCount = 16;
    private const int EncounterTypePreference = 8;
    private const int FirstProtectionExclusion = 9;
    private const int SecondProtectionExclusion = 11;
    private const int NativeCycleRisk = 0x6d9;
    private const int NativeCompatibility = 0x6e7;
    private const int CompleteCompatibilityEnd = 0x74b;
    private const int CompleteCreatorItemsEnd = 0xa57;
    internal const int CycleRiskDayCount = 14;

    internal sealed record CampusCardAbilities(int[] Tiers, int[] Grades, int[] Values);
    internal sealed record CampusCardTraits(int Sociability, int Virtue, int Orientation, byte[] Traits);

    internal static CampusCardAbilities ReadCampusAbilities(ReadOnlySpan<byte> card)
    {
        var fields = NativeFields(card);

        return new([fields[NativeIntelligenceTier], fields[NativeStrengthTier]],
            [fields[NativeIntelligenceGrade], fields[NativeStrengthGradeOffset], fields[NativeClubGrade]],
            [ReadInt32(fields, NativeIntelligenceValue), ReadInt32(fields, NativeStrengthValue), ReadInt32(fields, NativeClubValue)]);
    }

    internal static CampusCardTraits ReadCampusTraits(ReadOnlySpan<byte> card)
    {
        var fields = NativeFields(card);

        return new(fields[NativeSociability], fields[NativeVirtue], fields[NativeOrientation], fields.Slice(NativeTraits, NativeTraitCount).ToArray());
    }

    internal static void WriteCampusAbilities(Span<byte> fields, int[] tiers, int[] grades, int[] values)
    {
        fields[NativeIntelligenceTier] = (byte)tiers[(int)AauAbility.Intelligence];
        fields[NativeStrengthTier] = (byte)tiers[(int)AauAbility.Strength];
        fields[NativeIntelligenceGrade] = (byte)grades[(int)AauAbility.Intelligence];
        fields[NativeStrengthGradeOffset] = (byte)grades[(int)AauAbility.Strength];
        fields[NativeClubGrade] = (byte)grades[(int)AauAbility.Club];
        BinaryPrimitives.WriteInt32LittleEndian(fields[NativeIntelligenceValue..], values[(int)AauAbility.Intelligence]);
        BinaryPrimitives.WriteInt32LittleEndian(fields[NativeStrengthValue..], values[(int)AauAbility.Strength]);
        BinaryPrimitives.WriteInt32LittleEndian(fields[NativeClubValue..], values[(int)AauAbility.Club]);
    }

    internal static void WriteCampusAbility(byte[] card, AauAbility ability, AauAbilityField field, int scalar)
    {
        int offset = (ability, field) switch
        {
            (AauAbility.Intelligence, AauAbilityField.Tier) => NativeIntelligenceTier,
            (AauAbility.Strength, AauAbilityField.Tier) => NativeStrengthTier,
            (AauAbility.Intelligence, AauAbilityField.Rank) => NativeIntelligenceGrade,
            (AauAbility.Strength, AauAbilityField.Rank) => NativeStrengthGradeOffset,
            (AauAbility.Club, AauAbilityField.Rank) => NativeClubGrade,
            (AauAbility.Intelligence, AauAbilityField.Value) => NativeIntelligenceValue,
            (AauAbility.Strength, AauAbilityField.Value) => NativeStrengthValue,
            (AauAbility.Club, AauAbilityField.Value) => NativeClubValue,
            _ => throw new ArgumentOutOfRangeException(nameof(ability))
        };
        var target = card.AsSpan(PreviewLength(card) + offset);
        if (field == AauAbilityField.Value)
            BinaryPrimitives.WriteInt32LittleEndian(target, scalar);
        else
            target[0] = unchecked((byte)scalar);
    }

    internal static byte ReadCampusCharacterField(byte[] card, AauCharacterField field)
    {
        return NativeFields(card)[CampusCharacterOffset(field)];
    }

    internal static void WriteCampusCharacterField(byte[] card, AauCharacterField field, byte scalar)
    {
        WriteCardByte(card, CampusCharacterOffset(field), scalar);
    }

    private static int CampusCharacterOffset(AauCharacterField field)
    {
        return field switch
        {
            AauCharacterField.Virtue => NativeVirtue,
            AauCharacterField.Sociability => NativeSociability,
            AauCharacterField.Personality => NativePersonalityOffset,
            AauCharacterField.Pitch => NativeVoicePitchOffset,
            AauCharacterField.Orientation => NativeOrientation,
            AauCharacterField.Club => NativeClubOffset,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }

    internal static void WriteCampusTrait(byte[] card, int trait, byte flag)
    {
        WriteCardByte(card, NativeTraits + trait, flag);
    }

    internal static bool ReadEncounterExperience(byte[] card, bool anal)
    {
        return NativeFields(card)[anal ? NativeAnalExperience : NativeEncounterExperience] != 0;
    }

    internal static void WriteEncounterExperience(Span<byte> fields, bool anal, bool experienced)
    {
        fields[anal ? NativeAnalExperience : NativeEncounterExperience] = experienced ? (byte)1 : (byte)0;
    }

    internal static bool ReadEncounterPreference(byte[] card, int preference)
    {
        return NativeFields(card)[NativePreferences + preference] != 0;
    }

    internal static bool ReadEncounterTypePreference(byte[] card)
    {
        return ReadEncounterPreference(card, EncounterTypePreference);
    }

    internal static bool ReadProtectionExclusion(byte[] card)
    {
        var fields = NativeFields(card);

        return fields[NativePreferences + FirstProtectionExclusion] != 0 || fields[NativePreferences + SecondProtectionExclusion] != 0;
    }

    internal static int ReadEncounterPreferences(byte[] card)
    {
        int mask = 0;
        var preferences = NativeFields(card).Slice(NativePreferences, NativePreferenceCount);
        for (int index = 0; index < preferences.Length; index++)
            if (preferences[index] != 0)
                mask |= 1 << index;

        return mask;
    }

    internal static bool HasEncounterPreferenceValue(byte[] card, byte preference)
    {
        return NativeFields(card).Slice(NativePreferences, NativePreferenceCount).Contains(preference);
    }

    internal static void WriteEncounterPreference(byte[] card, int preference, bool enabled)
    {
        WriteCardByte(card, NativePreferences + preference, enabled ? (byte)1 : (byte)0);
    }

    internal static int ReadCycleRisk(byte[] card, int dayIndex)
    {
        return NativeFields(card)[NativeCycleRisk + dayIndex];
    }

    internal static void WriteCycleRisk(byte[] card, int dayIndex, byte risk)
    {
        WriteCardByte(card, NativeCycleRisk + dayIndex, risk);
    }

    internal static int ReadCompatibility(ReadOnlySpan<byte> card, int seat)
    {
        return ReadInt32(NativeFields(card), NativeCompatibility + seat * sizeof(int));
    }

    internal static int ReadRecordCompatibility(byte[]? card, int seat)
    {
        if (card is null)
            return 0;

        var fields = NativeFields(card);

        return fields.Length >= CompleteCompatibilityEnd ? ReadInt32(fields, NativeCompatibility + seat * sizeof(int)) : 0;
    }

    internal static void WriteCompatibility(Span<byte> fields, int seat, int score)
    {
        BinaryPrimitives.WriteInt32LittleEndian(fields[(NativeCompatibility + seat * sizeof(int))..], score);
    }

    internal static string ReadRecordDescription(byte[]? card)
    {
        if (card is null)
            return "";

        var fields = NativeFields(card);

        return fields.Length >= NativeDescriptionOffset + CreatorDescriptionBytes
            ? ReadCreatorText(fields.Slice(NativeDescriptionOffset, CreatorDescriptionBytes)).Trim() : "";
    }

    internal static string ReadRecordItem(byte[]? card, CreatorItem item)
    {
        if (card is null)
            return "";

        var fields = NativeFields(card);

        return fields.Length >= CompleteCreatorItemsEnd ? ReadCreatorText(fields.Slice(CreatorItemOffset(item), NativeNameBytes)).Trim() : "";
    }

    private static int ReadInt32(ReadOnlySpan<byte> fields, int offset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(fields[offset..]);
    }

    private static void WriteCardByte(byte[] card, int offset, byte scalar)
    {
        card[PreviewLength(card) + offset] = scalar;
    }
}
