using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusPeriodTiming(bool Timed, double DeadlineSeconds);
internal sealed record CampusPeriodCheckpoint(double Elapsed, double IdleElapsed, CampusPeriod? SkipDestination);

internal sealed class CampusPeriodClock(CampusSocialState social, ClassData details, Func<string, string, byte[]?> readMember)
{
    internal const int SecondsPerMinute = 60;
    private const int MillisecondsPerSecond = 1000;
    private const float IdleStaminaFraction = 0.03f;
    private const int FirstShiftedCostAction = 32;
    private const int SpecialDoorCommandCostRow = 49;
    private const int FirstGroupCostAction = 116;
    private const int SecondGroupCostAction = (int)CampusAction.GroupEncounter;
    private const int GroupCommandCostOffset = 48;
    private int[]? _commandCosts;
    private double _elapsed;
    private double _idleElapsed;
    private CampusPeriod? _skipDestination;

    internal CampusPeriod Period { get; private set; }

    internal int ElapsedSeconds => (int)_elapsed;

    internal CampusPeriodCheckpoint CaptureCheckpoint() => new(_elapsed, _idleElapsed, _skipDestination);

    internal void RestoreCheckpoint(CampusPeriodCheckpoint checkpoint, CampusPeriod period)
    {
        Period = period;
        _elapsed = checkpoint.Elapsed;
        _idleElapsed = checkpoint.IdleElapsed;
        _skipDestination = checkpoint.SkipDestination;
    }

    internal void SetElapsedSeconds(int seconds)
    {
        int milliseconds = unchecked(seconds * MillisecondsPerSecond);
        _elapsed = (double)milliseconds / MillisecondsPerSecond;
    }

    internal void Reset(CampusPeriod period)
    {
        int playerSeat = details.PlayerSeat;
        Period = period;
        _elapsed = 0;
        _idleElapsed = 0;
        social.SetStamina(playerSeat, social.StaminaCapacity(playerSeat));
    }

    internal bool Start(CampusPeriod period)
    {
        bool changed = Period != period;
        Reset(period);

        return changed;
    }

    internal bool Tick(double delta, CampusPeriodTiming timing, bool playerEncounterActive)
    {
        if (!CampusSchedule.IsFreeTime(Period))
            return false;

        if (timing.Timed)
        {
            _elapsed += delta;

            return _elapsed >= timing.DeadlineSeconds;
        }

        if (playerEncounterActive)
            return false;

        int playerSeat = details.PlayerSeat;
        // 448AC0 applies a three-percent capacity cost once per minute.
        _idleElapsed += delta;

        if (_idleElapsed >= SecondsPerMinute)
        {
            social.SpendPeriodStamina(playerSeat, (int)(social.StaminaCapacity(playerSeat) * IdleStaminaFraction));
            _idleElapsed = 0;
        }

        // 4F1340 expires an untimed period only after stamina becomes negative.
        return social.Stamina(playerSeat) < 0 || (_elapsed > 0 && _elapsed >= timing.DeadlineSeconds);
    }

    internal void AdvanceDuringEncounter(double delta, bool timed)
    {
        if (timed)
            _elapsed += delta;
    }

    internal double RemainingFraction(CampusPeriodTiming timing)
    {
        if (timing.Timed)
            return 1 - _elapsed / timing.DeadlineSeconds;

        int playerSeat = details.PlayerSeat;
        int capacity = social.StaminaCapacity(playerSeat);

        return capacity > 0 ? (double)social.Stamina(playerSeat) / capacity : 0;
    }

    internal void ChargeConversation(CampusSocialOutcome? outcome, bool timed)
    {
        int playerSeat = details.PlayerSeat;

        if (timed || outcome is not { Response: (int)CampusResponse.Accepted } || outcome.InitiatorSeat != playerSeat)
            return;

        ChargeCommand(outcome.Action, playerSeat);
    }

    internal void ChargeGroupEncounter(bool timed)
    {
        if (!timed)
            ChargeCommand((int)CampusAction.GroupEncounter, details.PlayerSeat);
    }

    private void ChargeCommand(int action, int seat)
    {
        _commandCosts ??= readMember("jg2p00_00_00", "jg2_00_00_05.lst") is { } costs ? OriginalTableFormat.ReadCommandCosts(costs) : [];

        if (CommandCost(action, _commandCosts) is { } cost)
            social.SpendPeriodStamina(seat, cost);
    }

    private static int? CommandCost(int action, IReadOnlyList<int> costs)
    {
        int costRow = action switch
        {
            >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or >= (int)CampusAction.GoAway and <= (int)CampusAction.GatherAround => action,
            >= FirstShiftedCostAction and <= (int)CampusAction.FollowMe => action - 1,
            (int)CampusAction.SpecialDoorEncounter => SpecialDoorCommandCostRow,
            FirstGroupCostAction or SecondGroupCostAction => action - GroupCommandCostOffset,
            _ => -1
        };

        return (uint)costRow < costs.Count ? costs[costRow] : null;
    }

    internal void ChargeEncounterStyle(EncounterStyle style, CampusEncounterSession session, bool timed)
    {
        int playerSeat = session.Request.ScenePlayerSeat(details.PlayerSeat);

        if (timed || social.Stamina(playerSeat) <= 0)
            return;

        if (session.RenderedStyleCost(style) is { } cost)
            social.SpendPeriodStamina(playerSeat, cost);
    }

    internal void SkipClass()
    {
        _skipDestination = CampusSchedule.SkipClassDestination(Period);
    }

    internal CampusPeriod NextPeriod(ClassData details, bool absentFromOuting) => _skipDestination ?? CampusSchedule.NextPeriod(Period, details.Weekday, details.CycleDay, absentFromOuting);

    internal void ClearSkipClass()
    {
        _skipDestination = null;
    }
}