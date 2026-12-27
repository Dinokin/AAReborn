using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay;

public partial class GameSession : Node
{
    public const int SeatCount = ClassData.SeatCount;
    public const int TeacherSeat = ClassData.TeacherSeat;

    private const int DaysPerWeek = 7;
    private const int PlaytimeMillisecondsPerSecond = 1000;

    private ClassData? _active;
    private int _classGeneration;
    private double _elapsedMs;
    private ClassPhase _phase;
    private string _savedId = "";

    public static GameSession Instance { get; private set; } = null!;

    internal CampusSocialState Social { get; } = new();

    internal bool IsMorning => _phase == ClassPhase.Morning;

    internal CampusRoom Bedroom => _active is { } active && active.Roster.TryGetValue(active.PlayerSeat, out RosterMember? player) && player.Gender == 1 ? CampusRoom.FemaleHome : CampusRoom.MaleHome;

    internal bool CanSleep => _phase == ClassPhase.Night && _active is { Roster.Count: > 0 };

    internal bool CanLeaveBedroom => IsMorning && _active is { } active && active.Roster.ContainsKey(active.PlayerSeat);

    internal DayOfWeek Weekday => _active?.Weekday ?? DayOfWeek.Sunday;

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _ExitTree()
    {
        _publishing?.GetAwaiter().GetResult();
        CloseModules();

        if (Instance == this)
            Instance = null!;
    }

    public void BeginClass(ClassData details)
    {
        CloseModules();
        Assets.ResetClassCaches(true);
        ResetCampusCheckpoint();
        _classGeneration++;

        _active = details with
        {
            Clubs = details.Clubs.ToArray(),
            Roster = new Dictionary<int, RosterMember>(),
            NativeState = null,
            Progress = null,
            RemovedMembers = [],
            SelectedPlayer = null
        };

        Social.Load(_active);
        _phase = ClassPhase.Night;
        _savedId = "";
        _elapsedMs = 0;
        OpenModules(null);
    }

    internal void RecordPlaytime(double delta)
    {
        _elapsedMs += delta * PlaytimeMillisecondsPerSecond;
        Modules?.AdvanceWorldTime(delta);
    }

    public void EndClass()
    {
        CloseModules();
        Assets.ResetClassCaches(false);
        ResetCampusCheckpoint();
        _classGeneration++;
        _active = null;
        Social.Load(null);
        _phase = ClassPhase.Night;
        _savedId = "";
    }

    internal bool TrySleep()
    {
        if (!CanSleep)
            return false;

        BeginModuleSleep();

        _active = _active! with
        {
            CycleDay = _active.CycleDay % ClassData.CycleDays + 1,
            Weekday = (DayOfWeek)(((int)_active.Weekday + 1) % DaysPerWeek)
        };

        Social.AdvanceDay(_active.Weekday);
        _phase = ClassPhase.Morning;
        BeginModuleMorning();

        return true;
    }

    internal bool TryLeaveBedroom(bool skipPeriodSettlement = false)
    {
        if (!CanLeaveBedroom)
            return false;

        bool resuming = _loadedCampusResume is not null;
        _phase = ClassPhase.Campus;
        _loadedCampusResume = null;

        if (skipPeriodSettlement)
        {
            BeginModuleCampusPeriod(resuming);

            return true;
        }

        Social.SettlePeriod(CampusPeriod.BeforeClass, _active!.Weekday, _active.Roster.Keys);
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

    internal bool TrySelectPlayer(int seat) => IsMorning && SelectPlayer(seat);

    private bool SelectPlayer(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out RosterMember? member) || member.NativeCard is null)
            return false;

        ApplySelectedPlayer(new SelectedPlayerIdentity(seat, member.CharacterId));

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

    public ClassData? ActiveDetails() => _active is null ? null : CopyClass(_active);

    public string ActiveId() => _active is null ? "" : _savedId.Length == 0 ? FormattableString.Invariant($"{_active.University} Year {_active.Year} Class {_active.ClassNumber}") : _savedId;

    private static ClassData CopyClass(ClassData classToCopy) => classToCopy with
    {
        Clubs = classToCopy.Clubs.ToArray(),
        Roster = new Dictionary<int, RosterMember>(classToCopy.Roster),
        RemovedMembers = new Dictionary<int, RemovedClassMember>(classToCopy.RemovedMembers)
    };

    private enum ClassPhase
    {
        Night = 0,
        Morning = 1,
        Campus = 2
    }
}