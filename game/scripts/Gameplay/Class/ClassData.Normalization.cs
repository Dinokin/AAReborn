using System.Text;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Gameplay.Class;

public sealed partial record ClassData
{
    private const int MaximumUniversityCharacters = 63;

    // DEVIATION: allow five digits for both fields instead of one. The original save slots have room for both.
    internal const int MaximumClassNumber = 99_999;
    private const int ClubCount = 8;
    private const int MaximumClubCharacters = 23;
    private const int MaximumClubCategory = ClubCount - 1;
    private const int MaximumCardFilenameCharacters = 255;

    internal static ClassData? Normalize(ClassData classToNormalize)
    {
        if (!IsText(classToNormalize.University, MaximumUniversityCharacters) || !classToNormalize.University.Any(character => character > ' ') || classToNormalize.Year is < 1 or > MaximumClassNumber || classToNormalize.ClassNumber is < 1 or > MaximumClassNumber || classToNormalize.Clubs.Count != ClubCount || classToNormalize.Roster.Count > SeatCount)
            return null;

        foreach (Club club in classToNormalize.Clubs)
        {
            if (!IsText(club.Name, MaximumClubCharacters) || club.Category is < 0 or > MaximumClubCategory)
                return null;
        }

        var roster = new Dictionary<int, RosterMember>();
        var identities = new HashSet<Guid>();

        foreach ((int seat, RosterMember member) in classToNormalize.Roster)
        {
            if (seat is < 0 or >= SeatCount || NormalizeMember(member) is not { } normalized)
                return null;

            if (!identities.Add(normalized.CharacterId))
                normalized = normalized with
                {
                    CharacterId = Guid.NewGuid()
                };

            roster.Add(seat, normalized);
        }

        return classToNormalize with
        {
            Roster = roster
        };
    }

    internal static RosterMember? NormalizeMember(RosterMember member)
    {
        if (!IsText(member.Family, RosterCard.NativeNameBytes) || !IsText(member.Given, RosterCard.NativeNameBytes) || (member.Family.Length == 0 && member.Given.Length == 0) || member.NativeCard is null || member.Gender is < 0 or > 1 || member.Club is < 0 or > MaximumClubCategory)
            return null;

        if (member.Personality < 0)
            member = member with
            {
                Personality = RosterCard.CardPersonality(member.NativeCard)
            };

        string filename = member.CardFilename;

        return IsText(filename, MaximumCardFilenameCharacters) && filename.GetFile() == filename && filename.GetExtension().Equals("png", StringComparison.OrdinalIgnoreCase)
            ? member
            : member with
            {
                CardFilename = ""
            };
    }

    private static bool ExceedsRuneLimit(string text, int limit)
    {
        if (text.Length <= limit)
            return false;

        foreach (Rune _ in text.EnumerateRunes())
        {
            if (--limit < 0)
                return true;
        }

        return false;
    }

    private static bool IsText(string? candidateText, int limit) => candidateText is not null && !candidateText.AsSpan().ContainsAny('\n', '\r') && !ExceedsRuneLimit(candidateText, limit);
}