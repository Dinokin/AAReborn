using AAReborn.Storage.Cards;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;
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

    public static GameSession Instance
    {
        get;
        private set;
    } = null!;
    internal CampusSocialState Social
    {
        get;
    } = new();
    internal AauModuleSession? Modules { get; private set; }
    internal int ModulePlayerSeat => _active is { Roster.Count: > 0 } active ? active.PlayerSeat : -1;
    internal int ModuleCycleDay => _active?.CycleDay ?? 1;
    internal static bool EffectiveAutoPlayer => Instance?.Modules?.AutoPlayer ?? GameSettings.StoredAutoPlayer;
    internal event Action<string, bool>? ModuleNotice;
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
        CloseModules();
        if (Instance == this)
            Instance = null!;
    }

    public void BeginClass(ClassData details)
    {
        CloseModules();
        Assets.ResetClassCaches(classActive: true);
        ResetCampusCheckpoint();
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
        _phase = ClassPhase.Night;
        _savedId = "";
        _elapsedMs = 0;
        GameplayRandom.Randomize();
        OpenModules(null);
    }

    public void ResumeClass(ClassSave record)
    {
        switch (record.Resume?.SnapshotStatus)
        {
            case CampusSnapshotStatus.Invalid:
                throw new InvalidDataException("The campus snapshot is incomplete or damaged.");
            case CampusSnapshotStatus.UnsupportedVersion:
                throw new InvalidDataException("The campus snapshot was saved with an unsupported version.");
            case CampusSnapshotStatus.Complete:
            case CampusSnapshotStatus.Legacy:
            case null:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(record));
        }

        if (record.Resume?.Snapshot?.Autonomy.Planning is { } planning)
            NpcPlanner.ValidatePlanningReplay(planning, Assets.Instance.ReadMember);

        Assets.ResetClassCaches(classActive: true);
        ClassData loaded;
        try
        {
            loaded = CharacterCardAssets.InstallClass(record.SavedClass, Assets.DataDirectory);
        }
        catch
        {
            Assets.ResetClassCaches(classActive: _active is not null);
            throw;
        }

        CloseModules();
        ResetCampusCheckpoint();
        if (record.Resume is { Period: not null and not CampusPeriod.Home } campusResume)
            _loadedCampusResume = campusResume;

        _active = loaded;
        Social.Load(_active);

        _phase = record.Resume is { Period: not CampusPeriod.Home } ? ClassPhase.Morning : ClassPhase.Night;
        _savedId = record.Id;
        if (record.Resume?.Snapshot is { } snapshot)
        {
            _elapsedMs = snapshot.Session.PlaytimeMs;
            GameplayRandom.RestoreState(snapshot.Session.Random);
            Social.RestoreCheckpoint(snapshot.Social);
        }
        else
        {
            _elapsedMs = record.PlaytimeMs;
            GameplayRandom.Randomize();
        }
        OpenModules(record.ModuleState);
    }

    internal void RecordPlaytime(double delta)
    {
        _elapsedMs += delta * PlaytimeMillisecondsPerSecond;
        Modules?.AdvanceWorldTime(delta);
    }

    public void EndClass()
    {
        CloseModules();
        Assets.ResetClassCaches(classActive: false);
        ResetCampusCheckpoint();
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
        BeginModuleMorning();

        return true;
    }

    internal bool TryLeaveBedroom(bool skipPeriodSettlement = false)
    {
        if (!CanLeaveBedroom)
        {
            return false;
        }

        bool resuming = _loadedCampusResume is not null;
        _phase = ClassPhase.Campus;
        _loadedCampusResume = null;
        if (skipPeriodSettlement)
        {
            BeginModuleCampusPeriod(resuming);
            return true;
        }

        int[] loadedSeats = _active!.Roster.Keys.ToArray();
        Social.SettlePeriod(CampusPeriod.BeforeClass, _active.Weekday, loadedSeats);
        BeginModuleCampusPeriod(resuming);

        return true;
    }

    internal void ReturnFromCampus()
    {
        if (_phase == ClassPhase.Campus)
        {
            _phase = ClassPhase.Night;
            ApplyModuleCampusRoster();
            CompleteModuleCampusPeriod();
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

    internal RosterMember? ModuleMemberAt(int seat)
    {
        return _active?.Roster.GetValueOrDefault(seat);
    }

    internal void ShowModuleNotice(string message, bool important)
    {
        ModuleNotice?.Invoke(message, important);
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
        if (_active.Roster.GetValueOrDefault(seat)?.CharacterId != installed.CharacterId)
        {
            if (_active.Roster.TryGetValue(seat, out var previous) && !PrepareModuleRemoval(seat, previous.CharacterId))
                return false;

            var current = _active!;
            var roster = new Dictionary<int, RosterMember>(current.Roster.Count + 1);
            foreach (var (memberSeat, memberInSeat) in current.Roster)
                if (memberSeat != seat)
                    roster.Add(memberSeat, memberInSeat);

            roster.Add(seat, installed);
            _active = current with
            {
                Roster = roster
            };
        }
        else
        {
            _active.Roster[seat] = installed;
        }
        bool newcomers = _phase == ClassPhase.Night;
        SynchronizeRoster(newcomers);

        return true;
    }

    internal RosterMember? TransferOutMember(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out var departing))
            return null;

        bool playFarewell = active.SelectedPlayer is { } selected && active.Roster.TryGetValue(selected.Seat, out var player) &&
            selected.CharacterId == player.CharacterId && Social.HasStrongLove(seat, selected.Seat);
        RemoveMember(seat);

        return playFarewell ? departing : null;
    }

    public void RemoveMember(int seat)
    {
        if (ModuleMemberAt(seat) is not { } departing || !PrepareModuleRemoval(seat, departing.CharacterId))
            return;

        _active!.Roster.Remove(seat);
        SynchronizeRoster();
    }

    internal bool CompleteSpecialRemoval(CampusSpecialRemoval removal)
    {
        var playerAttack = removal.PlayerAttack;
        if (_active is not { } active || removal.Reason is < 0 or > MaximumRemovalReason ||
            !active.Roster.TryGetValue(removal.Seat, out var victim) ||
            playerAttack is not null && victim.CharacterId != playerAttack.InjuredCharacterId ||
            playerAttack is null && removal.Seat == active.PlayerSeat && !EffectiveAutoPlayer)
        {
            return false;
        }

        Modules?.RecordInvestigationRemoval(removal, victim.CharacterId);
        Modules?.DispatchCardExpelled(removal.Seat);
        if (!PrepareModuleRemoval(removal.Seat, victim.CharacterId))
            return false;

        active = _active!;
        // Original removal keeps the first record associated with a seat.
        if (!active.RemovedMembers.ContainsKey(removal.Seat))
            active.RemovedMembers.Add(removal.Seat, new(RemovalIdentity(removal.Seat), removal.Reason, victim.Club, victim.Portrait));

        bool removedPlayer = removal.Seat == active.PlayerSeat;
        active.Roster.Remove(removal.Seat);
        if (removedPlayer)
        {
            SelectedPlayerIdentity? selected = null;
            if (playerAttack is { Survivor: var survivor } && active.Roster.GetValueOrDefault(survivor.Seat)?.CharacterId == survivor.CharacterId)
            {
                selected = survivor;
            }
            else if (active.Roster.Count > 0)
            {
                var replacementPlayerEntry = active.Roster.First();
                selected = new(replacementPlayerEntry.Key, replacementPlayerEntry.Value.CharacterId);
            }
            _active = active with
            {
                SelectedPlayer = selected
            };
        }
        SynchronizeRoster();
        if (playerAttack is not null)
            Social.RecordPlayerSpecialAttackRemoval(removal);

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
        foreach (var (seat, departing) in _active.Roster.ToArray())
            if (ModuleMemberAt(seat)?.CharacterId == departing.CharacterId &&
                installed.Roster.GetValueOrDefault(seat)?.CharacterId != departing.CharacterId &&
                !PrepareModuleRemoval(seat, departing.CharacterId))
                return false;

        _active = installed;
        bool newcomers = _phase == ClassPhase.Night;
        SynchronizeRoster(newcomers);

        return true;
    }

    private void OpenModules(Formats.Reborn.AauModuleSave? saved)
    {
        var runtime = new AauModuleSession(this, Assets.DataDirectory, saved);
        Modules = runtime;
        Social.Modules = runtime;
        runtime.OpenRoster(_active!);
    }

    private void CloseModules()
    {
        Modules?.Close();
        Modules = null;
        Social.Modules = null;
        _moduleRosterChanges.Clear();
    }

    private bool PrepareModuleRemoval(int seat, Guid characterId)
    {
        var runtime = Modules;
        if (runtime?.Retire(seat, characterId) == false)
            return false;

        return runtime == Modules && ModuleMemberAt(seat)?.CharacterId == characterId;
    }

    private void SynchronizeRoster(bool newcomers = false)
    {
        Social.SyncRoster(_active, newcomers);
        Modules?.Synchronize(_active!);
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
