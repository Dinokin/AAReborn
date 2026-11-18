using System.Text;
using Godot;

public partial class GameSession : Node
{
    private enum ClassPhase
    {
        Night = 0,
        Morning = 1,
        Campus = 2
    }

    public const int SeatCount = 25;
    public const int TeacherSeat = SeatCount - 1;

    private const int CycleDays = 42;
    private const int DaysPerWeek = 7;
    private const int MaximumRemovalReason = 2;
    private const int PlaytimeMillisecondsPerSecond = 1000;

    private ClassData? _active;
    private string _savedId = "";
    private double _elapsedMs;
    private ClassPhase _phase;

    public static GameSession Instance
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
            Progress = null,
            RemovedMembers = [],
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
            member.NativeCard is null)
        {
            return false;
        }

        _active = active with
        {
            SelectedPlayer = new(seat, member.CharacterId)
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
        return _active is null ? "" : _savedId.Length == 0 ? FormattableString.Invariant($"{_active.University} Year {_active.Year} Class {_active.ClassNumber}") : _savedId;
    }

    public bool SetMember(int seat, RosterMember member)
    {
        if (_active is null || seat is < 0 or >= SeatCount || ClassData.NormalizeMember(member) is not { } normalized)
        {
            return false;
        }

        if (_active.Roster.Any(entry => entry.Key != seat && entry.Value.CharacterId == normalized.CharacterId))
            normalized = normalized with
            {
                CharacterId = Guid.NewGuid()
            };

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
        // Original removal keeps the first record associated with a seat.
        if (!_active.RemovedMembers.ContainsKey(removal.Seat))
        {
            var removed = _active.Roster[removal.Seat];
            // DEVIATION: original removal records truncate names to fixed byte fields; now JSON retains the full name. Reason: retain the editable character identity.
            _active.RemovedMembers.Add(removal.Seat, new(RemovalIdentity(removal.Seat), removal.Reason, removed.Club, removed.Portrait));
        }

        _active.Roster.Remove(removal.Seat);
        if (removedPlayer)
        {
            SelectedPlayerIdentity? selected = null;
            if (_active.Roster.Count > 0)
            {
                var replacementPlayerEntry = _active.Roster.First();
                selected = new(replacementPlayerEntry.Key, replacementPlayerEntry.Value.CharacterId);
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
        return _active?.RemovedMembers.GetValueOrDefault(seat) is { } removed ? $"{removed.Identity.Family} {removed.Identity.Given}".Trim() : null;
    }

    internal RemovedMemberIdentity RemovalIdentity(int seat)
    {
        var active = _active!;
        if (active.RemovedMembers.GetValueOrDefault(seat) is { } previous)
            return previous.Identity;

        var member = active.Roster[seat];
        int personality = member.NativeCard is { } card ? RosterCard.CardPersonality(card) : member.Personality;

        return new(member.CharacterId, member.Family, member.Given)
        {
            Personality = personality,
            VoiceCode = OriginalPersonalityCatalog.ResourceCode(personality)
        };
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
        if (ClassData.Normalize(candidate) is not { } normalized)
        {
            return false;
        }

        _active = CharacterCardAssets.InstallClass(normalized, Assets.DataDirectory);
        bool newcomers = _phase == ClassPhase.Night;
        Social.SyncRoster(_active, newcomers);

        return true;
    }

    private static ClassData CopyClass(ClassData classToCopy)
    {
        return classToCopy with
        {
            Clubs = classToCopy.Clubs.ToArray(),
            Roster = new(classToCopy.Roster),
            RemovedMembers = new(classToCopy.RemovedMembers)
        };
    }
}
