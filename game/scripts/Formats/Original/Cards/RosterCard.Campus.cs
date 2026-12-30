using System.Buffers.Binary;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int NativeClubGrade = 0x696;
    private const int NativeClubValue = 0x697;
    private const int NativeEncounterExperience = 0x69f;
    private const int NativeAnalExperience = 0x6a0;
    private const int NativeTraitCount = 39;
    private const int NativePreferenceCount = 16;
    private const int EncounterTypePreference = 8;
    private const int NativeCycleRisk = 0x6d9;
    private const int NativeCompatibility = 0x6e7;
    private const int DefaultCampusHeightCategory = 1;
    internal const int CycleRiskDayCount = 14;

    internal static int ReadCampusBodyVariant(ReadOnlySpan<byte> card, bool female) => ReadCampusBodyVariantField(NativeFields(card), female);

    internal static int ReadCampusBodyVariantField(ReadOnlySpan<byte> fields, bool female) => fields[female ? OriginalCardFields.Height : OriginalCardFields.MaleHeight];

    internal static int ReadStoredCampusHeight(ReadOnlySpan<byte> card) => card[PreviewLength(card) + OriginalCardFields.Height];

    internal static int ReadCampusHeightCategory(byte[]? card) => card is null ? DefaultCampusHeightCategory : ReadOptionalCampusHeight(card) ?? DefaultCampusHeightCategory;

    internal static int? ReadOptionalCampusHeight(ReadOnlySpan<byte> card)
    {
        int heightFieldOffset = PreviewLength(card) + OriginalCardFields.Height;

        return (uint)heightFieldOffset < card.Length ? card[heightFieldOffset] : null;
    }

    internal static int ReadCampusChestSize(ReadOnlySpan<byte> card) => NativeFields(card)[OriginalCardFields.ChestSize];

    internal static int ReadCampusFigureField(ReadOnlySpan<byte> fields) => fields[OriginalCardFields.Figure];

    internal static byte ReadFightingStyle(byte[] card) => card[PreviewLength(card) + OriginalCardFields.FightingStyle];

    internal static CampusCardAbilities ReadCampusAbilities(ReadOnlySpan<byte> card)
    {
        ReadOnlySpan<byte> fields = NativeFields(card);

        return new CampusCardAbilities([
            fields[OriginalCardFields.Intelligence],
            fields[OriginalCardFields.Strength]
        ], [
            fields[OriginalCardFields.IntelligenceRank],
            fields[OriginalCardFields.StrengthRank],
            fields[NativeClubGrade]
        ], [
            ReadInt32(fields, OriginalCardFields.IntelligenceValue),
            ReadInt32(fields, OriginalCardFields.StrengthValue),
            ReadInt32(fields, NativeClubValue)
        ]);
    }

    internal static CampusCardTraits ReadCampusTraits(ReadOnlySpan<byte> card)
    {
        ReadOnlySpan<byte> fields = NativeFields(card);

        return new CampusCardTraits(fields[OriginalCardFields.Sociability], fields[OriginalCardFields.Virtue], fields[OriginalCardFields.Orientation], fields.Slice(OriginalCardFields.Traits, NativeTraitCount).ToArray());
    }

    internal static void WriteCampusAbilities(Span<byte> fields, int[] tiers, int[] grades, int[] values)
    {
        fields[OriginalCardFields.Intelligence] = (byte)tiers[(int)CampusAbility.Intelligence];
        fields[OriginalCardFields.Strength] = (byte)tiers[(int)CampusAbility.Strength];
        fields[OriginalCardFields.IntelligenceRank] = (byte)grades[(int)CampusAbility.Intelligence];
        fields[OriginalCardFields.StrengthRank] = (byte)grades[(int)CampusAbility.Strength];
        fields[NativeClubGrade] = (byte)grades[(int)CampusAbility.Club];
        BinaryPrimitives.WriteInt32LittleEndian(fields[OriginalCardFields.IntelligenceValue..], values[(int)CampusAbility.Intelligence]);
        BinaryPrimitives.WriteInt32LittleEndian(fields[OriginalCardFields.StrengthValue..], values[(int)CampusAbility.Strength]);
        BinaryPrimitives.WriteInt32LittleEndian(fields[NativeClubValue..], values[(int)CampusAbility.Club]);
    }

    internal static bool ReadEncounterExperience(byte[] card, bool anal) => NativeFields(card)[anal ? NativeAnalExperience : NativeEncounterExperience] != 0;

    internal static void WriteEncounterExperience(Span<byte> fields, bool anal, bool experienced)
    {
        fields[anal ? NativeAnalExperience : NativeEncounterExperience] = experienced ? (byte)1 : (byte)0;
    }

    internal static bool ReadEncounterPreference(byte[] card, int preference) => NativeFields(card)[OriginalCardFields.Preferences + preference] != 0;

    internal static bool ReadEncounterTypePreference(byte[] card) => ReadEncounterPreference(card, EncounterTypePreference);

    internal static int ReadEncounterPreferences(byte[] card)
    {
        var mask = 0;
        ReadOnlySpan<byte> preferences = NativeFields(card).Slice(OriginalCardFields.Preferences, NativePreferenceCount);

        for (var index = 0; index < preferences.Length; index++)
        {
            if (preferences[index] != 0)
                mask |= 1 << index;
        }

        return mask;
    }

    internal static bool HasEncounterPreferenceValue(byte[] card, byte preference) => NativeFields(card).Slice(OriginalCardFields.Preferences, NativePreferenceCount).Contains(preference);

    internal static int ReadCycleRisk(byte[] card, int dayIndex) => NativeFields(card)[NativeCycleRisk + dayIndex];

    internal static void WriteCycleRisk(byte[] card, int day, byte risk)
    {
        card[PreviewLength(card) + NativeCycleRisk + day] = risk;
    }

    internal static int ReadCompatibility(ReadOnlySpan<byte> card, int seat) => ReadInt32(NativeFields(card), NativeCompatibility + seat * sizeof(int));

    internal static int ReadRecordCompatibility(byte[]? card, int seat)
    {
        if (card is null)
            return 0;

        ReadOnlySpan<byte> fields = NativeFields(card);

        return fields.Length >= CreatorItemStart ? ReadInt32(fields, NativeCompatibility + seat * sizeof(int)) : 0;
    }

    internal static void WriteCompatibility(Span<byte> fields, int seat, int score)
    {
        BinaryPrimitives.WriteInt32LittleEndian(fields[(NativeCompatibility + seat * sizeof(int))..], score);
    }

    internal static string ReadRecordDescription(byte[]? card)
    {
        if (card is null)
            return "";

        ReadOnlySpan<byte> fields = NativeFields(card);

        return fields.Length >= NativeDescriptionOffset + CreatorDescriptionBytes ? ReadCreatorText(fields.Slice(NativeDescriptionOffset, CreatorDescriptionBytes)).Trim() : "";
    }

    private static int ReadInt32(ReadOnlySpan<byte> fields, int offset) => BinaryPrimitives.ReadInt32LittleEndian(fields[offset..]);

    internal sealed record CampusCardAbilities(int[] Tiers, int[] Grades, int[] Values);
    internal sealed record CampusCardTraits(int Sociability, int Virtue, int Orientation, byte[] Traits);
}