using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Personalities;

internal enum PersonalityResourceKind
{
    Audition,
    Conversation,
    GroupConversation,
    CoverBadge,
    RosterBadge,
    SoundRow
}

internal sealed record PersonalityResource(string Pack, string Member);

internal sealed record PersonalityFace(int Brow, int Eyes, float EyeOpenness, int Mouth)
{
    internal float MouthOpenness { get; init; }

    internal float? MouthWidthMaximum { get; init; }

    internal float? MouthWidthMinimum { get; init; }
}

internal sealed record OriginalPersonality(int Id, int Gender, string VoiceCode, string DisplayName)
{
    private const int MaximumGaitGroup = 4;

    internal string? PresentationPack { get; init; }

    internal int? SoundBitmapSlot => PresentationPack is null ? Id : null;

    internal int? EditingPose { get; init; }

    internal int? CardPose { get; init; }

    internal int? StandingClip { get; init; }

    internal int GaitGroup => EditingPose is >= 0 and <= MaximumGaitGroup ? EditingPose.Value : 0;

    internal required PersonalityFace Face { get; init; }
}

internal sealed class OriginalPersonalityCatalog
{
    internal const int BasePersonalityCount = 25;
    private const int BaseColumnCount = 17;
    private const int RegisteredColumnCount = 21;
    private const int RegistrationFileColumn = 4;
    private const float DefaultOpenness = 9;
    private const string BaseAuditionPack = "jg2e05_00_00";
    private const string BaseCardArtPack = "jg2e06_00_00";
    private const string BaseRosterArtPack = "jg2p06_00_00";
    internal static readonly OriginalPersonalityCatalog Empty = new();

    internal readonly OriginalCampusMovement Movement;
    private readonly Dictionary<string, PersonalityResource> _auditionOwners = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<int, OriginalPersonality> _definitions = [];
    private readonly Dictionary<string, PersonalityResource> _dialogueOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, PersonalityResource> _stockRosterBadges = [];

    private OriginalPersonalityCatalog() => Movement = new OriginalCampusMovement(this, null);

    internal OriginalPersonalityCatalog(Func<string, string, IEnumerable<string>> memberPacks, Func<string, string, byte[]?> read)
    {
        Movement = new OriginalCampusMovement(this, read);
        AddDefinitions(read(OriginalTableFiles.Maker, "jg2e_00_01_00_00.lst"), null);

        foreach (string pack in memberPacks("jg2p05_", OriginalTableFiles.Registry))
            AddDefinitions(read(pack, OriginalTableFiles.Registry), pack);

        foreach (string pack in memberPacks("jg2p00_", OriginalTableFiles.Registry))
            AddResourceOwners(_dialogueOwners, pack, read(pack, OriginalTableFiles.Registry));

        foreach (string pack in memberPacks("jg2e05_", OriginalTableFiles.Registry))
            AddResourceOwners(_auditionOwners, pack, read(pack, OriginalTableFiles.Registry));

        AddStockRosterBadges(read(OriginalTableFiles.Play, "NameListUI.lst"));
        Entries = _definitions.Values.OrderBy(entry => entry.Id).ToArray();
    }

    internal IReadOnlyList<OriginalPersonality> Entries { get; } = [];

    internal OriginalPersonality? Find(int id) => _definitions.GetValueOrDefault(id);

    internal int MotionGroup(int personality) => Find(personality)?.GaitGroup ?? OriginalCampusMovement.DefaultGaitOffset;

    internal static string VoicePack(int personality, string voiceCode)
    {
        string version = personality < BasePersonalityCount ? "00" : "01";

        return $"jg2p05_{voiceCode}_{version}";
    }

    internal string DisplayName(int id) => Find(id)?.DisplayName ?? (id < 0 ? "Unavailable" : $"Unavailable ({id})");

    internal PersonalityResource? Resolve(int id, PersonalityResourceKind kind)
    {
        if (Find(id) is not { } personality)
            return null;

        return kind switch
        {
            PersonalityResourceKind.Audition => ResolveTable(personality, BaseAuditionPack, personality.VoiceCode + ".wav", _auditionOwners),
            PersonalityResourceKind.Conversation => ResolveTable(personality, OriginalTableFiles.Play, FormattableString.Invariant($"jg2_02_00_{id:D3}.lst"), _dialogueOwners),
            PersonalityResourceKind.GroupConversation => ResolveTable(personality, OriginalTableFiles.Play, FormattableString.Invariant($"jg2_03_00_{id:D3}.lst"), _dialogueOwners),
            PersonalityResourceKind.CoverBadge => new PersonalityResource(personality.PresentationPack ?? BaseCardArtPack, FormattableString.Invariant($"sp_04_00_{id:D2}.tga")),
            PersonalityResourceKind.RosterBadge => personality.PresentationPack is { } pack ? new PersonalityResource(pack, FormattableString.Invariant($"sp_09_03_{id:D2}.tga")) : _stockRosterBadges.GetValueOrDefault(id),
            // Play 4CDC60 uses a one-based index for the added personality's Sound graphic.
            PersonalityResourceKind.SoundRow => personality.PresentationPack is { } soundPack ? new PersonalityResource(soundPack, FormattableString.Invariant($"sp_16_02_{id - BasePersonalityCount + 1:D2}.tga")) : null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static PersonalityResource? ResolveTable(OriginalPersonality personality, string stockPack, string member, Dictionary<string, PersonalityResource> owners) =>
        // Play and Maker supply wildcard numeric keys for these filename lookups.
        personality.PresentationPack is null ? new PersonalityResource(stockPack, member) : owners.GetValueOrDefault(member);

    private void AddDefinitions(byte[]? bytes, string? pack)
    {
        bool registered = pack is not null;
        int idColumn = registered ? 1 : 0;
        int genderColumn = registered ? 5 : 4;
        int voiceColumn = registered ? 6 : 1;
        int nameColumn = registered ? 7 : 2;
        int editingColumn = registered ? 8 : 3;
        int cardPoseColumn = registered ? 9 : 5;
        int faceColumn = registered ? 10 : 6;
        int standingColumn = registered ? 14 : 15;
        int mouthOpennessColumn = registered ? 16 : 10;
        int minimumColumns = registered ? RegisteredColumnCount : BaseColumnCount;

        foreach (string[] columns in Rows(bytes))
        {
            if (columns.Length < minimumColumns || ReadId(columns[idColumn]) is not { } id || id > byte.MaxValue || registered != id >= BasePersonalityCount || ReadId(columns[genderColumn]) is not { } gender || gender is not (0 or 1) || (registered && (ReadId(columns[2]) != 0 || ReadId(columns[3]) != 0)) || !IsFileName(columns[voiceColumn]))
                continue;

            int? editingPose = ReadIntegerPrefix(columns[editingColumn]);

            var face = new PersonalityFace(ReadIntegerPrefix(columns[faceColumn]) ?? 0, ReadIntegerPrefix(columns[faceColumn + 1]) ?? 0, OriginalTableFormat.ReadFiniteFloat(columns[faceColumn + 2]) ?? DefaultOpenness, ReadIntegerPrefix(columns[faceColumn + 3]) ?? 0)
            {
                MouthOpenness = OriginalTableFormat.ReadFiniteFloat(columns[mouthOpennessColumn]) ?? DefaultOpenness,
                MouthWidthMaximum = OriginalTableFormat.ReadFiniteFloat(columns[mouthOpennessColumn + 1]),
                MouthWidthMinimum = OriginalTableFormat.ReadFiniteFloat(columns[mouthOpennessColumn + 2])
            };

            _definitions.TryAdd(id, new OriginalPersonality(id, gender, columns[voiceColumn], columns[nameColumn])
            {
                PresentationPack = pack,
                EditingPose = editingPose,
                CardPose = ReadIntegerPrefix(columns[cardPoseColumn]),
                StandingClip = ReadIntegerPrefix(columns[standingColumn]),
                Face = face
            });
        }
    }

    private static void AddResourceOwners(Dictionary<string, PersonalityResource> owners, string pack, byte[]? bytes)
    {
        foreach (string[] columns in Rows(bytes))
        {
            if (columns.Length <= RegistrationFileColumn || !IsFileName(columns[RegistrationFileColumn]))
                continue;

            string member = columns[RegistrationFileColumn];
            owners.TryAdd(member, new PersonalityResource(pack, member));
        }
    }

    private void AddStockRosterBadges(byte[]? bytes)
    {
        const string characterPrefix = "CHARACTER_";
        const int memberColumn = 2;

        foreach (string[] columns in Rows(bytes))
        {
            if (columns.Length <= memberColumn || !columns[0].StartsWith(characterPrefix, StringComparison.OrdinalIgnoreCase) || ReadId(columns[0].AsSpan(characterPrefix.Length)) is not { } id || id >= BasePersonalityCount || !IsFileName(columns[memberColumn]))
                continue;

            _stockRosterBadges.TryAdd(id, new PersonalityResource(BaseRosterArtPack, columns[memberColumn]));
        }
    }

    private static IEnumerable<string[]> Rows(byte[]? bytes)
    {
        foreach (string line in OriginalTableFormat.ReadLines(bytes))
            yield return line.TrimEnd('\0').Split('\t', StringSplitOptions.RemoveEmptyEntries);
    }

    private static int? ReadId(ReadOnlySpan<char> text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id >= 0 ? id : null;

    private static int? ReadIntegerPrefix(string text)
    {
        ReadOnlySpan<char> number = text.AsSpan().TrimStart();
        int start = number.Length > 0 && number[0] is '+' or '-' ? 1 : 0;
        int end = start;

        while (end < number.Length && char.IsAsciiDigit(number[end]))
            end++;

        return end > start && int.TryParse(number[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
    }

    private static bool IsFileName(string name) => name.Length > 0 && name is not ("." or "..") && name.AsSpan().IndexOfAny("/\\:\0") < 0;
}