using AAReborn.Storage.Cards;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Modules.Compatibility.AA2U.Lua;
using AAReborn.Settings;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession : Node
{
    private enum ClassPhase
    {
        Night = 0,
        Morning = 1,
        Campus = 2
    }

    public const int SeatCount = ClassData.SeatCount;
    public const int TeacherSeat = ClassData.TeacherSeat;

    private const int CycleDays = 42;
    private const int DaysPerWeek = 7;
    private const int MaximumRemovalReason = 2;
    private const int PlaytimeMillisecondsPerSecond = 1000;

    private ClassData? _active;
    private string _savedId = "";
    private double _elapsedMs;
    private ClassPhase _phase;
    private AauLuaHost? _luaHost;
    private string? _luaStartupProblem;

    public static GameSession Instance
    {
        get;
        private set;
    } = null!;
    internal CampusSocialState Social
    {
        get;
    } = new();
    internal AauModuleRuntime? Modules => Social.Modules;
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
        if (GameSettings.Instance is { } settings)
            settings.AutoPlayerPreferenceWritten -= ClearAutoPlayerOverride;

        _luaHost?.Dispose();
        _luaHost = null;
        if (Instance == this)
        {
            Instance = null!;
        }
    }

    public override void _Ready()
    {
        if (GameSettings.Instance is { } settings)
            settings.AutoPlayerPreferenceWritten += ClearAutoPlayerOverride;
    }

    public override void _Process(double delta)
    {
        Modules?.TickTiming();
    }

    public void BeginClass(ClassData details)
    {
        ResetCampusCheckpoint();
        ClearScriptedEncounter();
        SetClassAutoPlayer(null);
        PrepareLuaClass();
        _active = details with
        {
            Clubs = details.Clubs.ToArray(),
            Roster = new(),
            NativeState = null,
            Progress = null,
            RemovedMembers = [],
            SelectedPlayer = null
        };
        Social.Load(_active);
        Social.BeginPeriodTiming(CampusPeriod.Home);
        Social.Modules = CreateModuleRuntime(new());
        Social.Modules.InitializeTiming(_active, CampusPeriod.Home);
        Social.Modules.ConnectLua(_luaHost, _luaStartupProblem);
        _luaHost?.Emit("load_class", new AauValue(true));
        _phase = ClassPhase.Night;
        _savedId = "";
        _elapsedMs = 0;
    }

    public void ResumeClass(ClassSave record)
    {
        ClearScriptedEncounter();
        SetClassAutoPlayer(null);
        PrepareLuaClass();
        var loaded = CharacterCardAssets.InstallClass(ClassSaveStore.RestoreStyles(record).SavedClass, Assets.DataDirectory);
        ResetCampusCheckpoint();
        if (record.Resume is { Period: not null and not CampusPeriod.Home } campusResume)
            _loadedCampusResume = campusResume;

        _active = loaded;
        Social.Load(_active);
        var resumePeriod = record.Resume?.Period ?? CampusPeriod.Home;
        Social.BeginPeriodTiming(resumePeriod);
        Social.Modules = CreateModuleRuntime(new(record.ModuleStorage));
        Social.Modules.InitializeTiming(_active, resumePeriod);
        Social.Modules.ConnectLua(_luaHost, _luaStartupProblem);
        if (record.Resume is { Period: null })
        {
            Social.BeginPeriodTiming(null);
            Social.Modules.BeginTimingMorning(_active);
        }

        foreach (var (seat, member) in _active.Roster.ToArray())
            if (_active.Roster.GetValueOrDefault(seat)?.CharacterId == member.CharacterId)
                Social.Modules.AddMember(seat, member, transferred: false);

        _luaHost?.Emit("load_class", new AauValue(true));

        _phase = record.Resume is { Period: not CampusPeriod.Home } ? ClassPhase.Morning : ClassPhase.Night;
        _savedId = record.Id;
        _elapsedMs = record.PlaytimeMs;
    }

    internal void RecordPlaytime(double delta)
    {
        _elapsedMs += delta * PlaytimeMillisecondsPerSecond;
    }

    public void EndClass()
    {
        ResetCampusCheckpoint();
        ClearScriptedEncounter();
        _luaHost?.Detach();
        Social.Modules = null;
        _active = null;
        Social.Load(null);
        _phase = ClassPhase.Night;
        _savedId = "";
        SetClassAutoPlayer(null);
    }

    private void PrepareLuaClass()
    {
        if (_luaHost is null)
        {
            try
            {
                _luaHost = AauLuaHost.Open(Assets.DataDirectory);
                _luaStartupProblem = null;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                _luaStartupProblem = $"Could not initialize AA2U Lua: {error.Message}";
            }
        }

        _luaHost?.Emit("load_class", new AauValue(false));
    }

    internal bool TrySleep()
    {
        if (_phase != ClassPhase.Night || _active is not { Roster.Count: > 0 } active)
        {
            return false;
        }

        Social.BeginPeriodTiming(null);
        Modules?.BeginTimingSleep(active);

        // PeriodEnded handlers can change the selected player and class roster.
        var endingDay = _active!;
        _active = endingDay with
        {
            CycleDay = endingDay.CycleDay % CycleDays + 1,
            Weekday = (DayOfWeek)(((int)endingDay.Weekday + 1) % DaysPerWeek),
        };
        Social.AdvanceDay(_active.Weekday);
        Social.BeginPeriodTiming(null);
        Modules?.BeginTimingMorning(_active);
        _phase = ClassPhase.Morning;

        return true;
    }

    internal bool TryLeaveBedroom(bool skipPeriodSettlement = false)
    {
        if (!CanLeaveBedroom)
        {
            return false;
        }

        _phase = ClassPhase.Campus;
        _loadedCampusResume = null;
        if (skipPeriodSettlement)
        {
            return true;
        }

        int[] loadedSeats = _active!.Roster.Keys.ToArray();
        ChangeCampusTimingPeriod(_active, CampusPeriod.BeforeClass);
        Social.SettlePeriod(CampusPeriod.BeforeClass, _active.Weekday, loadedSeats);

        return true;
    }

    internal void ReturnFromCampus()
    {
        if (_phase == ClassPhase.Campus)
        {
            _phase = ClassPhase.Night;
            ResetCampusCheckpoint();
        }
    }

    internal bool TrySelectPlayer(int seat)
    {
        return IsMorning && SelectPlayer(seat);
    }

    private bool SelectPlayer(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out var member) || member.NativeCard is null)
        {
            return false;
        }

        ApplySelectedPlayer(new(seat, member.CharacterId));

        return true;
    }

    private void ApplySelectedPlayer(SelectedPlayerIdentity selected)
    {
        _active = _active! with
        {
            SelectedPlayer = selected
        };
        Social.SyncRoster(_active);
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

        var installed = CharacterCardAssets.Install(normalized, Assets.DataDirectory);
        var previous = _active.Roster.GetValueOrDefault(seat);
        bool rosterChanged = previous?.CharacterId != installed.CharacterId;
        if (rosterChanged && previous is not null)
            Modules?.RemoveMember(seat);

        if (rosterChanged)
        {
            var roster = new Dictionary<int, RosterMember>(_active.Roster.Count + 1);
            foreach (var (memberSeat, memberInSeat) in _active.Roster)
                if (memberSeat != seat)
                    roster.Add(memberSeat, memberInSeat);

            roster.Add(seat, installed);
            _active = _active with
            {
                Roster = roster
            };
        }
        else
        {
            _active.Roster[seat] = installed;
        }
        bool newcomers = _phase == ClassPhase.Night;
        Social.SyncRoster(_active, newcomers);
        if (rosterChanged)
            Modules?.AddMember(seat, installed, transferred: true);

        return true;
    }

    public void RemoveMember(int seat)
    {
        if (_active is not { } active || !active.Roster.ContainsKey(seat))
            return;

        Modules?.RemoveMember(seat);
        if (_active is { } current)
        {
            current.Roster.Remove(seat);
            Social.SyncRoster(current);
        }
    }

    internal bool CompleteSpecialRemoval(CampusSpecialRemoval removal, AauCardExpulsion? expulsion = null)
    {
        var playerAttack = removal.PlayerAttack;
        if (_active is not { } active || removal.Reason is < 0 or > MaximumRemovalReason ||
            !active.Roster.TryGetValue(removal.Seat, out var victim) ||
            playerAttack is not null && victim.CharacterId != playerAttack.InjuredCharacterId ||
            playerAttack is null && removal.Seat == active.PlayerSeat && !GameSession.EffectiveAutoPlayer ||
            Modules?.IsRemovingMember(removal.Seat) == true)
        {
            return false;
        }

        if (removal.Attack is { } attack && attack.ActivityFor(removal.Seat) is { } attackActivity)
        {
            int target = attackActivity.ControllerTargetSeat is { } seat && active.Roster.ContainsKey(seat) ? seat : -1;
            expulsion = new(target, attackActivity.ActionId, attack);
        }

        if (Modules is { } modules)
            modules.RemoveMember(removal.Seat, expulsion ?? new(-1, (int)CampusAction.None), RecordExpulsion);
        else
            RecordExpulsion();
        bool removedPlayer = removal.Seat == _active!.PlayerSeat;
        _active.Roster.Remove(removal.Seat);
        if (removedPlayer)
        {
            SelectedPlayerIdentity? selected = null;
            if (playerAttack is { Survivor: var survivor } && _active.Roster.GetValueOrDefault(survivor.Seat)?.CharacterId == survivor.CharacterId)
            {
                selected = survivor;
            }
            else if (_active.Roster.Count > 0)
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
        if (playerAttack is not null)
            Social.RecordPlayerSpecialAttackRemoval(removal);

        return true;

        void RecordExpulsion()
        {
            var current = _active!;
            // Original removal keeps the first record associated with a seat.
            if (current.RemovedMembers.ContainsKey(removal.Seat))
                return;

            var removed = current.Roster[removal.Seat];
            current.RemovedMembers.Add(removal.Seat, new(RemovalIdentity(removal.Seat), removal.Reason, removed.Club, removed.Portrait));
        }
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

        return new(member.CharacterId, member.Family, member.Given)
        {
            Personality = member.Personality,
            VoiceCode = Assets.Instance.Personalities.Find(member.Personality)?.VoiceCode ?? ""
        };
    }

    internal void ApplyWardrobe(int seat, WardrobeOutfit[] wardrobe, bool all)
    {
        if (_active is null || !_active.Roster.TryGetValue(seat, out var source) || wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
        {
            return;
        }

        var saved = wardrobe.ToArray();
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

        var installed = CharacterCardAssets.InstallClass(normalized, Assets.DataDirectory);
        var previous = _active.Roster;
        foreach (var (seat, member) in previous)
            if (installed.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
                Modules?.RemoveMember(seat);

        _active = installed;
        bool newcomers = _phase == ClassPhase.Night;
        Social.SyncRoster(_active, newcomers);
        foreach (var (seat, member) in installed.Roster)
            if (previous.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
                Modules?.AddMember(seat, member, transferred: true);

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
