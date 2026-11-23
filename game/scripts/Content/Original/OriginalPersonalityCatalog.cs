using System.Globalization;
using System.Text;

namespace AAReborn.Content.Original;

internal enum PersonalityResourceKind
{
    Audition,
    Conversation,
    GroupConversation,
    CoverBadge,
    RosterBadge,
    SoundRow,
}

internal sealed record PersonalityResource(string Pack, string Member);

internal sealed record PersonalityFace(int Brow, int Eyes, float EyeOpenness, int Mouth)
{
    internal float MouthOpenness
    {
        get; init;
    }
    internal float? MouthWidthMaximum
    {
        get; init;
    }
    internal float? MouthWidthMinimum
    {
        get; init;
    }
}

internal sealed record OriginalPersonality(int Id, int Gender, string VoiceCode, string DisplayName)
{
    internal string? PresentationPack
    {
        get; init;
    }
    internal int? SoundBitmapSlot
    {
        get; init;
    }
    internal int? EditingPose
    {
        get; init;
    }
    internal int? CardPose
    {
        get; init;
    }
    internal int? StandingClip
    {
        get; init;
    }
    internal int GaitGroup
    {
        get; init;
    }
    internal required PersonalityFace Face
    {
        get; init;
    }
}

internal readonly record struct OriginalCampusClips(int Standing, int Walking, int Running);

internal sealed class OriginalPersonalityCatalog
{
    internal const int BasePersonalityCount = 25;
    private const int ShiftJisCodePage = 932;
    private const int BaseColumnCount = 17;
    private const int RegisteredColumnCount = 21;
    private const int MaximumGaitGroup = 4;
    private const int DefaultStanding = 59;
    private const int DefaultGaitOffset = 0;
    private const int MaleRestrainedGaitOffset = 1;
    private const int MaleHeavyGaitOffset = 2;
    private const int MaleHeavyBodyVariant = 3;
    private const int WalkBase = 1;
    private const int RunBase = 6;
    private const int FirstMaleRunRow = RunBase - 1;
    private const int LastMaleRunRow = FirstMaleRunRow + MaleHeavyGaitOffset;
    private const int MaleRunRowShift = 2;
    private const float DefaultCampusMovementCoefficient = 1;
    private const int RegistrationFileColumn = 4;
    private const float DefaultOpenness = 9;
    private const string BaseMakerPack = "jg2e00_00_00";
    private const string BaseDialoguePack = "jg2p00_00_00";
    private const string BaseAuditionPack = "jg2e05_00_00";
    private const string BaseCardArtPack = "jg2e06_00_00";
    private const string BaseRosterArtPack = "jg2p06_00_00";
    private const string Registry = "jg2p_00_00_00_00.lst";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    internal static readonly OriginalPersonalityCatalog Empty = new();
    internal static readonly OriginalCampusClips DefaultCampusClips = new(DefaultStanding, WalkBase, RunBase);

    private readonly record struct MovementCoefficientKey(bool Female, int BodyVariant, int Row);

    private readonly Func<string, string, byte[]?>? _read;
    private readonly Dictionary<MovementCoefficientKey, float> _movementCoefficients = [];

    private readonly Dictionary<int, OriginalPersonality> _definitions = [];
    private readonly Dictionary<int, PersonalityResource> _stockRosterBadges = [];
    private readonly Dictionary<string, PersonalityResource> _dialogueOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PersonalityResource> _auditionOwners = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyList<OriginalPersonality> Entries { get; } = [];

    private OriginalPersonalityCatalog()
    {
    }

    internal OriginalPersonalityCatalog(Func<string, string, IEnumerable<string>> memberPacks, Func<string, string, byte[]?> read)
    {
        _read = read;
        AddDefinitions(read(BaseMakerPack, "jg2e_00_01_00_00.lst"), null);
        foreach (string pack in memberPacks("jg2p05_", Registry))
            AddDefinitions(read(pack, Registry), pack);

        foreach (string pack in memberPacks("jg2p00_", Registry))
            AddResourceOwners(_dialogueOwners, pack, read(pack, Registry));

        foreach (string pack in memberPacks("jg2e05_", Registry))
            AddResourceOwners(_auditionOwners, pack, read(pack, Registry));

        AddStockRosterBadges(read(BaseDialoguePack, "NameListUI.lst"));
        Entries = _definitions.Values.OrderBy(entry => entry.Id).ToArray();
    }

    internal OriginalPersonality? Find(int id)
    {
        return _definitions.GetValueOrDefault(id);
    }

    internal int MotionGroup(int personality)
    {
        return Find(personality)?.GaitGroup ?? DefaultGaitOffset;
    }

    internal OriginalCampusClips CampusClips(int personality, bool female, int bodyVariant)
    {
        var definition = Find(personality);
        int gait = CampusGaitOffset(definition?.GaitGroup ?? DefaultGaitOffset, female, bodyVariant);

        return new(definition?.StandingClip ?? DefaultStanding, WalkBase + gait, RunBase + gait);
    }

    internal float CampusMovementCoefficient(int personality, bool female, int bodyVariant, bool running)
    {
        int gait = CampusGaitOffset(MotionGroup(personality), female, bodyVariant);
        int movementRow = (running ? RunBase : WalkBase) + gait - 1;
        if (!female && movementRow is >= FirstMaleRunRow and <= LastMaleRunRow)
            movementRow -= MaleRunRowShift;

        var key = new MovementCoefficientKey(female, bodyVariant, movementRow);
        if (_movementCoefficients.TryGetValue(key, out float cached))
            return cached;

        // 56C460 loads female then male tables; 56CAA0 selects the height column after the ID.
        string name = female ? "jg2_00_00_00.lst" : "jg2_00_00_01.lst";
        var movementTableBytes = _read?.Invoke(BaseDialoguePack, name);
        if (movementTableBytes is null)
            throw new InvalidDataException($"Missing campus movement table '{name}'.");

        var rows = Encoding.ASCII.GetString(movementTableBytes).Split('\n');
        float coefficient = DefaultCampusMovementCoefficient;
        if ((uint)movementRow < rows.Length)
        {
            var columns = rows[movementRow].TrimEnd('\r', '\0').Split('\t');
            if (bodyVariant + 1 < columns.Length && float.TryParse(columns[bodyVariant + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                coefficient = parsed;
        }

        _movementCoefficients[key] = coefficient;

        return coefficient;
    }

    private static int CampusGaitOffset(int group, bool female, int bodyVariant)
    {
        // Native selectors 0x56CBF0 and 0x56CC50 give the explicit male gait priority over height.
        if (female || group is MaleRestrainedGaitOffset or MaleHeavyGaitOffset)
            return group;

        return bodyVariant == MaleHeavyBodyVariant ? MaleHeavyGaitOffset : DefaultGaitOffset;
    }

    internal static string VoicePack(int personality, string voiceCode)
    {
        string version = personality < BasePersonalityCount ? "00" : "01";

        return $"jg2p05_{voiceCode}_{version}";
    }

    internal string DisplayName(int id)
    {
        return Find(id)?.DisplayName ?? (id < 0 ? "Unavailable" : $"Unavailable ({id})");
    }

    internal PersonalityResource? Resolve(int id, PersonalityResourceKind kind)
    {
        if (Find(id) is not { } personality)
            return null;

        return kind switch
        {
            PersonalityResourceKind.Audition => ResolveTable(personality, BaseAuditionPack, personality.VoiceCode + ".wav", _auditionOwners),
            PersonalityResourceKind.Conversation => ResolveTable(personality, BaseDialoguePack, FormattableString.Invariant($"jg2_02_00_{id:D3}.lst"), _dialogueOwners),
            PersonalityResourceKind.GroupConversation => ResolveTable(personality, BaseDialoguePack, FormattableString.Invariant($"jg2_03_00_{id:D3}.lst"), _dialogueOwners),
            PersonalityResourceKind.CoverBadge => new(personality.PresentationPack ?? BaseCardArtPack, FormattableString.Invariant($"sp_04_00_{id:D2}.tga")),
            PersonalityResourceKind.RosterBadge => personality.PresentationPack is { } pack
                ? new(pack, FormattableString.Invariant($"sp_09_03_{id:D2}.tga"))
                : _stockRosterBadges.GetValueOrDefault(id),
            // Play 4CDC60 uses a one-based index for the added personality's Sound graphic.
            PersonalityResourceKind.SoundRow => personality.PresentationPack is { } soundPack
                ? new(soundPack, FormattableString.Invariant($"sp_16_02_{id - BasePersonalityCount + 1:D2}.tga"))
                : null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static PersonalityResource? ResolveTable(OriginalPersonality personality, string stockPack, string member, Dictionary<string, PersonalityResource> owners)
    {
        // Play and Maker supply wildcard numeric keys for these filename lookups.
        return personality.PresentationPack is null ? new(stockPack, member) : owners.GetValueOrDefault(member);
    }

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
            if (columns.Length < minimumColumns || ReadId(columns[idColumn]) is not { } id ||
                registered != (id >= BasePersonalityCount) || ReadId(columns[genderColumn]) is not { } gender || gender is not (0 or 1) ||
                registered && (ReadId(columns[2]) != 0 || ReadId(columns[3]) != 0) ||
                !IsFileName(columns[voiceColumn]))
            {
                continue;
            }

            int? editingPose = ReadIntegerPrefix(columns[editingColumn]);
            var face = new PersonalityFace(
                ReadIntegerPrefix(columns[faceColumn]) ?? 0,
                ReadIntegerPrefix(columns[faceColumn + 1]) ?? 0,
                ReadDecimal(columns[faceColumn + 2]) ?? DefaultOpenness,
                ReadIntegerPrefix(columns[faceColumn + 3]) ?? 0)
            {
                MouthOpenness = ReadDecimal(columns[mouthOpennessColumn]) ?? DefaultOpenness,
                MouthWidthMaximum = ReadDecimal(columns[mouthOpennessColumn + 1]),
                MouthWidthMinimum = ReadDecimal(columns[mouthOpennessColumn + 2]),
            };
            _definitions.TryAdd(id, new(id, gender, columns[voiceColumn], columns[nameColumn])
            {
                PresentationPack = pack,
                SoundBitmapSlot = registered ? null : id,
                EditingPose = editingPose,
                CardPose = ReadIntegerPrefix(columns[cardPoseColumn]),
                StandingClip = ReadIntegerPrefix(columns[standingColumn]),
                GaitGroup = editingPose is >= 0 and <= MaximumGaitGroup ? editingPose.Value : 0,
                Face = face,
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
            owners.TryAdd(member, new(pack, member));
        }
    }

    private void AddStockRosterBadges(byte[]? bytes)
    {
        const string characterPrefix = "CHARACTER_";
        const int memberColumn = 2;
        foreach (string[] columns in Rows(bytes))
        {
            if (columns.Length <= memberColumn || !columns[0].StartsWith(characterPrefix, StringComparison.OrdinalIgnoreCase) ||
                ReadId(columns[0].AsSpan(characterPrefix.Length)) is not { } id || id >= BasePersonalityCount ||
                !IsFileName(columns[memberColumn]))
            {
                continue;
            }

            _stockRosterBadges.TryAdd(id, new(BaseRosterArtPack, columns[memberColumn]));
        }
    }

    private static IEnumerable<string[]> Rows(byte[]? bytes)
    {
        if (bytes is null)
            yield break;

        using var reader = new StringReader(ShiftJis.GetString(bytes));
        while (reader.ReadLine() is { } line)
            yield return line.TrimEnd('\0').Split('\t', StringSplitOptions.RemoveEmptyEntries);
    }

    private static int? ReadId(ReadOnlySpan<char> text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id >= 0 ? id : null;
    }

    private static int? ReadIntegerPrefix(string text)
    {
        ReadOnlySpan<char> number = text.AsSpan().TrimStart();
        int start = number.Length > 0 && number[0] is '+' or '-' ? 1 : 0;
        int end = start;
        while (end < number.Length && char.IsAsciiDigit(number[end]))
            end++;

        return end > start && int.TryParse(number[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
    }

    private static float? ReadDecimal(string text)
    {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number) ? number : null;
    }

    private static bool IsFileName(string name)
    {
        return name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':', '\0']) < 0;
    }
}
