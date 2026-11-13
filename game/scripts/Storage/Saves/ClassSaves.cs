using System.Text;
using Godot;
using GodotFile = Godot.FileAccess;

public sealed record Club(string Name, int Category);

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
    internal (int Seat, byte[] Card)? SelectedPlayer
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
    internal byte[]? NativeCard
    {
        get; init;
    }
    internal byte[]? ImportedCardData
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
    } = -1;
}

public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData Data);
public sealed record ClassCatalog(IReadOnlyList<ClassSave> Records, int Unreadable);

public partial class ClassSaves : Node
{
    private enum ClassPhase
    {
        Night, Morning, Campus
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

    private ClassData? _active;
    private string _savedId = "";
    private long _elapsedMs;
    private ulong _startedAt;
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
        _startedAt = Time.GetTicksMsec();
    }

    public void ResumeClass(ClassSave record)
    {
        _active = CopyClass(record.Data);
        Social.Load(_active);
        _phase = ClassPhase.Night;
        _savedId = record.Id;
        _elapsedMs = record.PlaytimeMs;
        _startedAt = Time.GetTicksMsec();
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
            CycleDay = active.CycleDay % 42 + 1,
            Weekday = (DayOfWeek)(((int)active.Weekday + 1) % 7),
        };
        Social.AdvanceDay();
        _phase = ClassPhase.Morning;

        return true;
    }

    internal bool TryLeaveBedroom()
    {
        if (!CanLeaveBedroom)
        {
            return false;
        }

        _phase = ClassPhase.Campus;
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
            SelectedPlayer = (seat, card)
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

        _active.Roster[seat] = normalized;
        Social.SyncRoster(_active);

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
        if (_active is null || removal.Reason is < 0 or > 2 || removal.Seat == _active.PlayerSeat ||
            !_active.Roster.ContainsKey(removal.Seat))
        {
            return false;
        }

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

        foreach (var (index, member) in _active.Roster.ToArray())
        {
            if (member.Gender == source.Gender)
            {
                _active.Roster[index] = member with
                {
                    Wardrobe = saved
                };
            }
        }
    }

    public bool ReplaceRoster(Dictionary<int, RosterMember> roster)
    {
        if (_active is null || NormalizeClass(_active with
        {
            Roster = roster
        }) is not { } normalized)
        {
            return false;
        }

        _active = normalized;
        Social.SyncRoster(_active);

        return true;
    }

    public ClassCatalog Catalog()
    {
        if (!DirAccess.DirExistsAbsolute(Directory))
        {
            return new([], GodotFile.FileExists(Directory) ? 1 : 0);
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

            if (ReadPath(Path.Combine(Directory, file), file.GetBaseName()) is { } record)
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
        return IsSaveName(id) ? ReadPath(SavePath(id), id) : null;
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
            return ClassSaveFile.Read(file.GetBuffer((long)file.GetLength()), id, (long)GodotFile.GetModifiedTime(path));
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public Error SaveActive(bool replace = false)
    {
        if (_active is null || NormalizeClass(_active) is not { } data || !IsSaveName(ActiveId()))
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

        var result = DirAccess.MakeDirRecursiveAbsolute(Directory);
        if (result != Error.Ok)
        {
            return result;
        }

        long elapsed = _elapsedMs + (long)(Time.GetTicksMsec() - _startedAt);
        byte[] snapshot;
        ClassSave saved;
        try
        {
            snapshot = ClassSaveFile.Write(data, elapsed, Social);
            if (snapshot.Length > MaxSaveBytes)
            {
                return Error.InvalidData;
            }

            saved = ClassSaveFile.Read(snapshot, id, 0);
        }
        catch (Exception error) when (error is InvalidDataException or EncoderFallbackException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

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
            result = file.GetError();
            if (!written && result == Error.Ok)
            {
                result = Error.FileCantWrite;
            }
        }

        if (result == Error.Ok)
        {
            result = DirAccess.RenameAbsolute(pending, path);
        }

        if (result == Error.Ok)
        {
            _active = saved.Data;
            Social.RebindSavedCards(_active);
            _savedId = id;
            CatalogChanged?.Invoke();
        }
        else
        {
            DirAccess.RemoveAbsolute(pending);
        }

        return result;
    }

    public Error EraseSave(string id)
    {
        if (ReadSave(id) is null)
        {
            return Error.FileNotFound;
        }

        var result = DirAccess.RemoveAbsolute(SavePath(id));
        if (result == Error.Ok)
        {
            CatalogChanged?.Invoke();
        }

        return result;
    }

    public static string ClassNameText(ClassData data)
    {
        return FormattableString.Invariant($"{data.University}  {data.Year}-{data.ClassNumber}");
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

        return Path.Combine(Directory, existing ?? name);
    }

    private static bool IsSaveName(string id)
    {
        return id.Length > 0 && id is not ("." or "..") && id.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 &&
        id.All(
            character => !char.IsControl(character));
    }

    private static ClassData CopyClass(ClassData data)
    {
        return data with
        {
            Clubs = data.Clubs.ToArray(),
            Roster = new(data.Roster)
        };
    }

    private static ClassData? NormalizeClass(ClassData data)
    {
        if (!IsText(data.University, 63) || !data.University.Any(
            character => character > ' ') ||
            data.Year is < 1 or > 9 || data.ClassNumber is < 1 or > 9 ||
            data.Clubs.Count != 8 || data.Roster.Count > SeatCount)
        {
            return null;
        }

        foreach (var club in data.Clubs)
        {
            if (!IsText(club.Name, 23) || club.Category is < 0 or > 7)
            {
                return null;
            }
        }

        var roster = new Dictionary<int, RosterMember>();
        foreach (var (seat, member) in data.Roster)
        {
            if (seat is < 0 or >= SeatCount || NormalizeMember(member) is not { } normalized)
            {
                return null;
            }

            roster.Add(seat, normalized);
        }

        return data with
        {
            Roster = roster
        };
    }

    private static RosterMember? NormalizeMember(RosterMember member)
    {
        if (!IsText(member.Family, 64) || !IsText(member.Given, 64) ||
            (member.Family.Length == 0 && member.Given.Length == 0) || member.NativeCard is null ||
            member.Gender is < 0 or > 1 || member.Club is < 0 or > 7 ||
            member.Portrait.EnumerateRunes().Count() > MaxPortraitLength)
        {
            return null;
        }

        var filename = member.CardFilename;

        return IsText(filename, 255) && filename.GetFile() == filename &&
            filename.GetExtension().Equals("png", StringComparison.OrdinalIgnoreCase)
            ? member
            : member with
            {
                CardFilename = ""
            };
    }

    private static bool IsText(string? value, int limit)
    {
        return value is not null && !value.Contains('\n') && !value.Contains('\r') && value.EnumerateRunes().Count() <= limit;
    }
}
