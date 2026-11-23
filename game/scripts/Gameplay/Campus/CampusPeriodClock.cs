using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusPeriodTiming(bool Timed, double DeadlineSeconds);

internal sealed class CampusPeriodClock(CampusSocialState social, ClassData details, Func<string, string, byte[]?> readMember)
{
    internal const int SecondsPerMinute = 60;
    private const float IdleStaminaFraction = 0.03f;
    private double _elapsed;
    private double _idleElapsed;
    private CampusPeriod? _skipDestination;
    private int[]? _commandCosts;

    internal CampusPeriod Period
    {
        get; private set;
    }
    internal bool ScheduledResultShown
    {
        get; set;
    }

    internal void Reset(CampusPeriod period)
    {
        int playerSeat = details.PlayerSeat;
        Period = period;
        ScheduledResultShown = false;
        _elapsed = 0;
        _idleElapsed = 0;
        social.SetStamina(playerSeat, social.StaminaCapacity(playerSeat));
        social.Modules?.SetTimingPeriodElapsed(Period, _elapsed);
    }

    internal bool Start(CampusPeriod period, ClassData details)
    {
        bool changed = Period != period;
        Reset(period);
        if (changed)
            social.Modules?.ChangeTimingPeriod(details, period);

        return changed;
    }

    internal bool Tick(double delta, CampusPeriodTiming timing, bool playerEncounterActive)
    {
        if (!CampusSchedule.IsFreeTime(Period))
            return false;

        ApplyModuleTimer();
        if (timing.Timed)
        {
            AdvanceElapsed(delta);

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
        return social.Stamina(playerSeat) < 0 || _elapsed > 0 && _elapsed >= timing.DeadlineSeconds;
    }

    internal void AdvanceDuringEncounter(double delta, bool timed)
    {
        ApplyModuleTimer();
        if (timed)
            AdvanceElapsed(delta);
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
        if (timed || outcome is not { Response: (int)CampusResponse.Accepted } accepted || accepted.InitiatorSeat != playerSeat)
            return;

        ChargeCommand(accepted.Action, playerSeat);
    }

    internal void ChargeGroupEncounter(bool timed)
    {
        if (!timed)
            ChargeCommand((int)CampusAction.GroupEncounter, details.PlayerSeat);
    }

    private void ChargeCommand(int action, int seat)
    {
        _commandCosts ??= readMember("jg2p00_00_00", "jg2_00_00_05.lst") is { } costs ? OriginalTableFormat.ReadCommandCosts(costs) : [];
        if (CampusSchedule.CommandCost(action, _commandCosts) is { } cost)
            social.SpendPeriodStamina(seat, cost);
    }

    internal void ChargeEncounterStyle(EncounterStyle style, CampusEncounterSession session, bool timed)
    {
        int playerSeat = details.PlayerSeat;
        if (timed || social.Stamina(playerSeat) <= 0)
            return;

        if (session.RenderedStyleCost(style) is { } cost)
            social.SpendPeriodStamina(playerSeat, cost);
    }

    internal void SkipClass()
    {
        _skipDestination = CampusSchedule.SkipClassDestination(Period);
    }

    internal CampusPeriod NextPeriod(ClassData details, bool absentFromOuting)
    {
        return _skipDestination ?? CampusSchedule.NextPeriod(Period, details.Weekday, details.CycleDay, absentFromOuting);
    }

    internal void ClearSkipClass()
    {
        _skipDestination = null;
    }

    private void ApplyModuleTimer()
    {
        if (social.Modules?.ConsumePeriodTimer(Period) is { } seconds)
            _elapsed = seconds;
    }

    private void AdvanceElapsed(double delta)
    {
        _elapsed += delta;
        social.Modules?.SetTimingPeriodElapsed(Period, _elapsed);
    }
}
