namespace AAReborn.Formats.Original.Cards;

internal enum CampusCardText
{
    Family,
    Given,
    Description
}

public static partial class RosterCard
{
    internal static string ReadModuleText(byte[] card, CampusCardText field)
    {
        return ReadStorageName(card.AsSpan(PreviewLength(card) + TextOffset(field), NativeNameBytes));
    }

    internal static string WriteModuleText(byte[] card, CampusCardText field, string text)
    {
        var target = card.AsSpan(PreviewLength(card) + TextOffset(field), NativeNameBytes);
        // The Play structure exposes 260 bytes even for the longer packed Creator description.
        // DEVIATION: original wcstombs_s uses the process locale; now use the card's Shift JIS encoding. Reason: preserve names across Windows and Linux.
        WriteCreatorText(target, text.Split('\0', 2)[0]);
        return ReadCreatorText(target);
    }

    internal static void WriteCycleRisk(byte[] card, int day, byte risk)
    {
        card[PreviewLength(card) + NativeCycleRisk + day] = risk;
    }

    private static int TextOffset(CampusCardText field)
    {
        return field switch
        {
            CampusCardText.Family => NativeFamilyNameOffset,
            CampusCardText.Given => NativeGivenNameOffset,
            CampusCardText.Description => NativeDescriptionOffset,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }
}
