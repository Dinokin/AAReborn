using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

internal static class ClassJsonSaveFormat
{
    private const int ReversedActionHistoryVersion = 1;
    private const int CurrentVersion = 2;
    private const int MaximumCycleDay = 42;
    private const int RelationshipAxes = 4;

    private sealed record SaveDocument(int Version, long PlaytimeMs, ClassData Class);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() }
    };

    internal static byte[] Encode(ClassData classDetails, long playtime)
    {
        var save = new SaveDocument(CurrentVersion, playtime, classDetails);

        return JsonSerializer.SerializeToUtf8Bytes(save, Options);
    }

    internal static ClassSave? Read(ReadOnlySpan<byte> bytes, string id, long savedAt)
    {
        var document = JsonSerializer.Deserialize<SaveDocument>(bytes, Options);
        if (document is not { Version: ReversedActionHistoryVersion or CurrentVersion, PlaytimeMs: >= 0, Class: { } classDetails } ||
            !ValidClass(classDetails) || ClassData.Normalize(classDetails) is not { } normalized)
            return null;

        if (document.Version == ReversedActionHistoryVersion && normalized.Progress is { } progress)
            RestoreActionDirections(progress);

        return new(id, savedAt, document.PlaytimeMs, normalized);
    }

    private static void RestoreActionDirections(ClassProgress progress)
    {
        foreach (Guid characterId in progress.Members.Keys.ToArray())
        {
            var member = progress.Members[characterId];
            progress.Members[characterId] = member with
            {
                Memory = member.Memory with
                {
                    SentActions = member.Memory.ReceivedActions,
                    ReceivedActions = member.Memory.SentActions
                }
            };
        }
    }

    private static bool ValidClass(ClassData classDetails)
    {
        if (classDetails is not { University.Length: > 0, Clubs.Count: 8, Roster: not null, RemovedMembers: not null } ||
            classDetails.Year is < 1 or > 9 || classDetails.ClassNumber is < 1 or > 9 ||
            classDetails.CycleDay is < 1 or > MaximumCycleDay || !Enum.IsDefined(classDetails.Weekday) ||
            classDetails.Clubs.Any(club => club is null || club.Name is null || club.Category is < 0 or > 7))
            return false;

        var characters = new HashSet<Guid>();
        foreach (var (seat, character) in classDetails.Roster)
        {
            if (!ValidSeat(seat) || !ValidCharacter(character) || !characters.Add(character.CharacterId))
                return false;
        }

        foreach (var (seat, removed) in classDetails.RemovedMembers)
        {
            if (!ValidSeat(seat) || removed is not { Identity: { Family: not null, Given: not null, VoiceCode: not null }, Reason: >= 0 and <= 2 })
                return false;
        }

        if (classDetails.Progress is not { } progress)
            return true;

        // Seat-indexed native memories can only be resumed with the roster they were recorded for.
        return progress.NewcomerSeats is not null && progress.NewcomerSeats.All(ValidSeat) &&
            progress.RosterSeats is not null && progress.RosterSeats.Count == classDetails.Roster.Count &&
            progress.RosterSeats.All(entry => classDetails.Roster.TryGetValue(entry.Key, out var member) && member.CharacterId == entry.Value) &&
            progress.Members is not null && progress.Members.Values.All(ValidProgress);
    }

    private static bool ValidCharacter(RosterMember? character)
    {
        if (character is not { NativeCard.Length: > 0, Family: not null, Given: not null, Portrait: not null, CardFilename: not null, EmbeddedAssets: not null } ||
            character.CharacterId == Guid.Empty || character.Gender is < 0 or > 1 || character.Club is < 0 or > 7 ||
            character.Wardrobe is { Length: not WardrobeFile.Size })
            return false;

        var native = RosterCard.ReadNative(character.NativeCard, character.CardFilename);
        if (native.Member.Gender != character.Gender)
            return false;

        if (character.ImportedCardData is { } imported)
            RosterCard.PreviewLength(imported);

        CharacterCardAssets.Validate(character.Appearance, character.EmbeddedAssets);
        CharacterMeshVisibility.Validate(character.Appearance);

        return true;
    }

    private static bool ValidProgress(MemberProgress? progress)
    {
        return progress is { Mood: { Current: not null, Baseline: not null }, Memory: not null, Relationships: not null, Opinions: not null, Lovers: not null } &&
            progress.Relationships.All(ValidRelationship) &&
            progress.Opinions.All(ValidOpinion) &&
            progress.Lovers.All(entry => entry.Key != Guid.Empty && entry.Value is not null) &&
            CampusSocialStatus.ValidSnapshot(progress.Memory);
    }

    private static bool ValidRelationship(KeyValuePair<Guid, RelationProgress> entry)
    {
        return entry.Key != Guid.Empty && entry.Value is
        { PendingPoints.Length: RelationshipAxes, Tokens: not null, Counts.Length: RelationshipAxes, Levels.Length: RelationshipAxes, TiedAxes: not null } &&
            entry.Value.TiedAxes.All(axis => axis is >= 0 and < RelationshipAxes);
    }

    private static bool ValidOpinion(KeyValuePair<Guid, int[]> entry)
    {
        return entry.Key != Guid.Empty && entry.Value is { Length: CampusSocialState.Actor.OpinionPayloadSize } &&
            entry.Value.All(flag => flag is >= byte.MinValue and <= byte.MaxValue);
    }

    private static bool ValidSeat(int seat)
    {
        return seat is >= 0 and < GameSession.SeatCount;
    }
}
