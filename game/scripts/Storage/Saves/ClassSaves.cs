using System.Text;
using System.Text.Json;
using Godot;
using GodotFile = Godot.FileAccess;

public sealed record Club(string Name, int Category);
internal readonly record struct SelectedPlayerIdentity(int Seat, byte[] Card);

public sealed record ClassData(
    string University,
    int Year,
    int ClassNumber,
    IReadOnlyList<Club> Clubs)
{
    public Dictionary<int, RosterMember> Roster
    {
        get;
        init;
    } = new();
    internal NativeClassState? NativeState
    {
        get; init;
    }
    internal int CycleDay
    {
        get;
        init;
    } = 1;
    internal DayOfWeek Weekday
    {
        get; init;
    }
    internal SelectedPlayerIdentity? SelectedPlayer
    {
        get; init;
    }

    internal int PlayerSeat
    {
        get
        {
            if (SelectedPlayer is { } selected && Roster.TryGetValue(selected.Seat, out var member) &&
                ReferenceEquals(selected.Card, member.NativeCard))
            {
                return selected.Seat;
            }

            if (NativeState is { } native &&
                (native.Members.TryGetValue(native.PlayerSeat, out var player) && RetainsMember(native.PlayerSeat, player) ||
                 native.Members.Count == Roster.Count && native.Members.All(
                     entry => RetainsMember(entry.Key, entry.Value))))
            {
                return native.PlayerSeat;
            }

            return Roster.Keys.FirstOrDefault();
        }
    }

    internal bool RetainsMember(int seat, NativeMemberState original)
    {
        return Roster.TryGetValue(seat, out var current) && ReferenceEquals(original.Member.NativeCard, current.NativeCard);
    }
}

public sealed record RosterMember(
    string Family,
    string Given,
    int Gender,
    int Club,
    string Portrait,
    string CardFilename = "")
{
    private const int UnassignedPersonality = -1;
    internal byte[]? NativeCard
    {
        get; init;
    }
    internal CharacterLiquidState Liquid { get; } = new();
    internal int AauStyleIndex
    {
        get; init;
    }
    internal byte[]? ImportedCardData
    {
        get; init;
    }
    internal CharacterEmbeddedAsset[] EmbeddedAssets
    {
        get; init;
    } = [];
    internal CharacterAppearanceSettings? Appearance
    {
        get; init;
    }
    internal bool EyeTextureEdited
    {
        get; init;
    }
    internal bool EyeHighlightEdited
    {
        get; init;
    }
    internal byte[]? Wardrobe
    {
        get; init;
    }
    internal int Personality
    {
        get;
        init;
    } = UnassignedPersonality;
}

public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData SavedClass);
public sealed record ClassCatalog(IReadOnlyList<ClassSave> Records, int Unreadable);

public partial class ClassSaves : Node
{
    private enum ClassPhase
    {
        Night = 0, Morning = 1, Campus
= 2
    }

    public const int SeatCount = 25;
    public const int TeacherSeat = SeatCount - 1;

    private static string Directory
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save", "class");
        }
    }

    private const int MaxSaveBytes = 128 * 1024 * 1024;
    private const int MaxPortraitLength = 64 * 1024;
    private const int CycleDays = 42;
    private const int DaysPerWeek = 7;
    private const int MaximumRemovalReason = 2;
    private const int MaximumUniversityCharacters = 63;
    private const int MaximumClassNumber = 9;
    private const int ClubCount = 8;
    private const int MaximumClubCharacters = 23;
    private const int MaximumClubCategory = ClubCount - 1;
    private const int MaximumMemberNameCharacters = 64;
    private const int MaximumCardFilenameCharacters = 255;
    private const int PlaytimeMillisecondsPerSecond = 1000;

    private ClassData? _active;
    private string _savedId = "";
    private double _elapsedMs;
    private ClassPhase _phase;

    public static ClassSaves Instance
    {
        get;
        private set;
    } = null!;
    internal CampusSocialState Social
    {
        get;
    } = new();
    public event Action? CatalogChanged;
    internal bool IsMorning
    {
        get
        {
            return _phase == ClassPhase.Morning;
        }
    }

    internal bool CanSleep
    {
        get
        {
            return _phase == ClassPhase.Night && _active is { Roster.Count: > 0 };
        }
    }

    internal bool CanLeaveBedroom
    {
        get
        {
            return IsMorning && _active is { } active && active.Roster.ContainsKey(active.PlayerSeat);
        }
    }

    internal DayOfWeek Weekday
    {
        get
        {
            return _active?.Weekday ?? DayOfWeek.Sunday;
        }
    }

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _ExitTree()
    {
        if (Instance == this)
        {
            Instance = null!;
        }
    }

    public void BeginClass(ClassData details)
    {
        _active = details with
        {
            Clubs = details.Clubs.ToArray(),
            Roster = new(),
            NativeState = null,
            SelectedPlayer = null
        };
        Social.Load(_active);
        _phase = ClassPhase.Night;
        _savedId = "";
        _elapsedMs = 0;
    }

    public void ResumeClass(ClassSave record)
    {
        _active = CharacterCardAssets.InstallClass(record.SavedClass, Assets.DataDirectory);
        Social.Load(_active);
        _phase = ClassPhase.Night;
        _savedId = record.Id;
        _elapsedMs = record.PlaytimeMs;
    }

    internal void RecordPlaytime(double delta)
    {
        _elapsedMs += delta * PlaytimeMillisecondsPerSecond;
    }

    public void EndClass()
    {
        _active = null;
        Social.Load(null);
        _phase = ClassPhase.Night;
        _savedId = "";
    }

    internal bool TrySleep()
    {
        if (_phase != ClassPhase.Night || _active is not { Roster.Count: > 0 } active)
        {
            return false;
        }

        _active = active with
        {
            CycleDay = active.CycleDay % CycleDays + 1,
            Weekday = (DayOfWeek)(((int)active.Weekday + 1) % DaysPerWeek),
        };
        Social.AdvanceDay(_active.Weekday);
        _phase = ClassPhase.Morning;

        return true;
    }

    internal bool TryLeaveBedroom(bool terminal = false)
    {
        if (!CanLeaveBedroom)
        {
            return false;
        }

        _phase = ClassPhase.Campus;
        if (terminal)
        {
            return true;
        }

        int[] loadedSeats = _active!.Roster.Keys.ToArray();
        Social.SettlePeriod(CampusPeriod.BeforeClass, _active.Weekday, loadedSeats);

        return true;
    }

    internal void ReturnFromCampus()
    {
        if (_phase == ClassPhase.Campus)
        {
            _phase = ClassPhase.Night;
        }
    }

    internal bool TrySelectPlayer(int seat)
    {
        if (!IsMorning || _active is not { } active || !active.Roster.TryGetValue(seat, out var member) ||
            member.NativeCard is not { } card)
        {
            return false;
        }

        _active = active with
        {
            SelectedPlayer = new(seat, card)
        };
        Social.SyncRoster(_active);

        return true;
    }

    public ClassData? ActiveDetails()
    {
        return _active is null ? null : CopyClass(_active);
    }

    public string ActiveId()
    {
        return _active is null ? "" : _savedId.Length == 0 ? ClassSaveFile.Name(_active) : _savedId;
    }

    public bool SetMember(int seat, RosterMember member)
    {
        if (_active is null || seat is < 0 or >= SeatCount || NormalizeMember(member) is not { } normalized)
        {
            return false;
        }

        _active.Roster[seat] = CharacterCardAssets.Install(normalized, Assets.DataDirectory);
        bool newcomers = _phase == ClassPhase.Night;
        Social.SyncRoster(_active, newcomers);

        return true;
    }

    public void RemoveMember(int seat)
    {
        if (_active?.Roster.Remove(seat) == true)
        {
            Social.SyncRoster(_active);
        }
    }

    internal bool CompleteSpecialRemoval(CampusSpecialRemoval removal)
    {
        if (_active is null || removal.Reason is < 0 or > MaximumRemovalReason ||
            removal.Seat == _active.PlayerSeat && !CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_active.Roster.ContainsKey(removal.Seat))
        {
            return false;
        }

        bool removedPlayer = removal.Seat == _active.PlayerSeat;
        var native = ClassSaveFile.RememberRemovedMember(
            _active,
            removal.Seat,
            removal.Reason,
            (pack, member) => Assets.Instance.ReadMember(pack, member));
        _active = _active with
        {
            NativeState = native
        };
        _active.Roster.Remove(removal.Seat);
        if (removedPlayer)
        {
            SelectedPlayerIdentity? selected = null;
            if (_active.Roster.Count > 0)
            {
                var replacementPlayerEntry = _active.Roster.First();
                selected = new(replacementPlayerEntry.Key, replacementPlayerEntry.Value.NativeCard!);
            }
            _active = _active with
            {
                SelectedPlayer = selected
            };
        }
        Social.SyncRoster(_active);

        return true;
    }

    internal string? RemovedMemberName(int seat)
    {
        return ClassSaveFile.RemovedMemberName(_active?.NativeState, seat);
    }

    internal void ApplyWardrobe(int seat, byte[] wardrobe, bool all)
    {
        if (_active is null || !_active.Roster.TryGetValue(seat, out var source) || wardrobe.Length != WardrobeFile.Size)
        {
            return;
        }

        var saved = (byte[])wardrobe.Clone();
        if (!all)
        {
            _active.Roster[seat] = source with
            {
                Wardrobe = saved
            };

            return;
        }

        foreach (var (memberSeat, member) in _active.Roster.ToArray())
        {
            if (member.Gender == source.Gender)
            {
                _active.Roster[memberSeat] = member with
                {
                    Wardrobe = saved
                };
            }
        }
    }

    public bool ReplaceRoster(Dictionary<int, RosterMember> roster)
    {
        if (_active is null)
        {
            return false;
        }
        var candidate = _active with
        {
            Roster = roster
        };
        if (NormalizeClass(candidate) is not { } normalized)
        {
            return false;
        }

        _active = CharacterCardAssets.InstallClass(normalized, Assets.DataDirectory);
        bool newcomers = _phase == ClassPhase.Night;
        Social.SyncRoster(_active, newcomers);

        return true;
    }

    public bool HasSaves()
    {
        if (!DirAccess.DirExistsAbsolute(Directory))
        {
            return GodotFile.FileExists(Directory);
        }

        using var folder = DirAccess.Open(Directory);
        if (folder is null)
        {
            return true;
        }

        return folder.GetFiles().Any(
            file => file.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) && !folder.IsLink(file));
    }

    public ClassCatalog Catalog()
    {
        if (!DirAccess.DirExistsAbsolute(Directory))
        {
            global::System.Collections.Generic.IReadOnlyList<global::ClassSave> emptySaveRecords = [];
            int saveDirectoryErrorCount = GodotFile.FileExists(Directory) ? 1 : 0;

            return new(emptySaveRecords, saveDirectoryErrorCount);
        }

        using var folder = DirAccess.Open(Directory);
        if (folder is null)
        {
            return new([], 1);
        }

        var records = new List<ClassSave>();
        var unreadable = 0;
        foreach (var file in folder.GetFiles())
        {
            if (!file.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) || folder.IsLink(file))
            {
                continue;
            }

            string path = Path.Combine(Directory, file);
            string id = file.GetBaseName();
            if (ReadPath(path, id) is { } record)
            {
                records.Add(record);
            }
            else
            {
                unreadable++;
            }
        }

        return new(records, unreadable);
    }

    public ClassSave? ReadSave(string id)
    {
        if (!IsSaveName(id))
        {
            return null;
        }

        string path = SavePath(id);

        return ReadPath(path, id);
    }

    private static ClassSave? ReadPath(string path, string id)
    {
        using var file = GodotFile.Open(path, GodotFile.ModeFlags.Read);
        if (file is null || file.GetLength() > MaxSaveBytes)
        {
            return null;
        }

        try
        {
            long length = (long)file.GetLength();
            byte[] bytes = file.GetBuffer(length);
            long savedAt = (long)GodotFile.GetModifiedTime(path);

            var record = ClassSaveFile.Read(bytes, id, savedAt);

            return ReadAauStyles(record, path);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static ClassSave ReadAauStyles(ClassSave save, string path)
    {
        string storagePath = Path.ChangeExtension(path, ".json");
        try
        {
            var storage = new FileInfo(storagePath);
            if (!storage.Exists || storage.Length > MaxSaveBytes)
                return save;

            // AAUnlimited writes character keys using the original name bytes.
            string contents = File.ReadAllText(storagePath, Encoding.Latin1);
            using var json = JsonDocument.Parse(contents);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return save;

            var roster = new Dictionary<int, RosterMember>(save.SavedClass.Roster);
            foreach (var entry in save.SavedClass.Roster)
            {
                string key = RosterCard.AauStorageKey(entry.Value, entry.Key);
                if (root.TryGetProperty(key, out var stored) && stored.ValueKind == JsonValueKind.Object &&
                    stored.TryGetProperty("m_currCardStyle", out var style) && style.ValueKind == JsonValueKind.Number &&
                    style.TryGetInt32(out int index) && index > 0)
                {
                    roster[entry.Key] = entry.Value with
                    {
                        AauStyleIndex = index
                    };
                }
            }

            return save with
            {
                SavedClass = save.SavedClass with
                {
                    Roster = roster
                }
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return save;
        }
    }

    public Error SaveActive(bool replace = false)
    {
        if (_active is null || NormalizeClass(_active) is not { } classToSave)
        {
            return Error.InvalidData;
        }
        string activeId = ActiveId();
        if (!IsSaveName(activeId))
        {
            return Error.InvalidData;
        }

        var id = ActiveId();
        var path = SavePath(id);
        if (GodotFile.FileExists(path))
        {
            if (ReadSave(id) is null)
            {
                return Error.FileCorrupt;
            }

            if (_savedId != id && !replace)
            {
                return Error.AlreadyExists;
            }
        }

        var saveResult = DirAccess.MakeDirRecursiveAbsolute(Directory);
        if (saveResult != Error.Ok)
        {
            return saveResult;
        }

        long elapsed = (long)_elapsedMs;
        byte[] snapshot;
        ClassSave saved;
        try
        {
            classToSave = CharacterCardAssets.InstallClass(classToSave, Assets.DataDirectory);
            snapshot = ClassSaveFile.Write(classToSave, elapsed, Social);
            if (snapshot.Length > MaxSaveBytes)
            {
                return Error.InvalidData;
            }

            saved = ClassSaveFile.Read(snapshot, id, 0);
        }
        catch (Exception error) when (error is InvalidDataException or EncoderFallbackException or IOException or UnauthorizedAccessException)
        {
            string encodeFailureMessage = $"Could not encode class save. {error.Message}";
            GD.PushWarning(encodeFailureMessage);

            return Error.InvalidData;
        }
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";

        using (var file = GodotFile.Open(pending, GodotFile.ModeFlags.Write))
        {
            if (file is null)
            {
                return GodotFile.GetOpenError();
            }

            var written = file.StoreBuffer(snapshot);
            file.Flush();
            saveResult = file.GetError();
            if (!written && saveResult == Error.Ok)
            {
                saveResult = Error.FileCantWrite;
            }
        }

        if (saveResult == Error.Ok)
        {
            saveResult = DirAccess.RenameAbsolute(pending, path);
        }

        if (saveResult == Error.Ok)
        {
            _active = ReadAauStyles(saved, path).SavedClass;
            Social.RebindSavedCards(_active);
            _savedId = id;
            CatalogChanged?.Invoke();
        }
        else
        {
            DirAccess.RemoveAbsolute(pending);
        }

        return saveResult;
    }

    public Error EraseSave(string id)
    {
        if (ReadSave(id) is null)
        {
            return Error.FileNotFound;
        }

        string savePath = SavePath(id);
        var result = DirAccess.RemoveAbsolute(savePath);
        if (result == Error.Ok)
        {
            CatalogChanged?.Invoke();
        }

        return result;
    }

    public static string ClassNameText(ClassData classDetails)
    {
        global::System.FormattableString classNameFormat = $"{classDetails.University}  {classDetails.Year}-{classDetails.ClassNumber}";

        return FormattableString.Invariant(classNameFormat);
    }

    private static string SavePath(string id)
    {
        using var folder = DirAccess.Open(Directory);
        string name = id + ".sav";
        var files = folder?.GetFiles();
        var existing = files?.FirstOrDefault(
            file => file.Equals(name, StringComparison.Ordinal))
            ?? files?.FirstOrDefault(
                file => file.Equals(name, StringComparison.OrdinalIgnoreCase));

        string saveDirectory = Directory;
        string saveFilename = existing ?? name;

        return Path.Combine(saveDirectory, saveFilename);
    }

    private static bool IsSaveName(string id)
    {
        return id.Length > 0 && id is not ("." or "..") && id.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 &&
        id.All(
            character => !char.IsControl(character));
    }

    private static ClassData CopyClass(ClassData classToCopy)
    {
        return classToCopy with
        {
            Clubs = classToCopy.Clubs.ToArray(),
            Roster = new(classToCopy.Roster)
        };
    }

    private static ClassData? NormalizeClass(ClassData classToNormalize)
    {
        if (!IsText(classToNormalize.University, MaximumUniversityCharacters) || !classToNormalize.University.Any(
            character => character > ' ') ||
            classToNormalize.Year is < 1 or > MaximumClassNumber || classToNormalize.ClassNumber is < 1 or > MaximumClassNumber ||
            classToNormalize.Clubs.Count != ClubCount || classToNormalize.Roster.Count > SeatCount)
        {
            return null;
        }

        foreach (var club in classToNormalize.Clubs)
        {
            if (!IsText(club.Name, MaximumClubCharacters) || club.Category is < 0 or > MaximumClubCategory)
            {
                return null;
            }
        }

        var roster = new Dictionary<int, RosterMember>();
        foreach (var (seat, member) in classToNormalize.Roster)
        {
            if (seat is < 0 or >= SeatCount || NormalizeMember(member) is not { } normalized)
            {
                return null;
            }

            roster.Add(seat, normalized);
        }

        return classToNormalize with
        {
            Roster = roster
        };
    }

    private static RosterMember? NormalizeMember(RosterMember member)
    {
        if (!IsText(member.Family, MaximumMemberNameCharacters) || !IsText(member.Given, MaximumMemberNameCharacters) ||
            (member.Family.Length == 0 && member.Given.Length == 0) || member.NativeCard is null ||
            member.Gender is < 0 or > 1 || member.Club is < 0 or > MaximumClubCategory ||
            member.Portrait.EnumerateRunes().Count() > MaxPortraitLength)
        {
            return null;
        }

        var filename = member.CardFilename;

        return IsText(filename, MaximumCardFilenameCharacters) && filename.GetFile() == filename &&
            filename.GetExtension().Equals("png", StringComparison.OrdinalIgnoreCase)
            ? member
            : member with
            {
                CardFilename = ""
            };
    }

    private static bool IsText(string? candidateText, int limit)
    {
        return candidateText is not null && !candidateText.Contains('\n') && !candidateText.Contains('\r') && candidateText.EnumerateRunes().Count() <= limit;
    }
}
