using AAReborn.Gameplay.Class;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Encounters;

internal enum EncounterPositionResult
{
    Blocked,
    Refused,
    Unavailable,
    Changed
}

internal enum EncounterSpeedBand
{
    Any = -1,
    Slow = 0,
    Medium = 1,
    Fast = 2
}

internal enum EncounterInputMode
{
    Manual,
    AiExitAllowed,
    AiExitLocked
}

internal sealed record EncounterPositionCommand(EncounterStyle Style, EncounterStyle? Previous, bool SwapRoles, bool CheckAvailability);

internal sealed record EncounterPositionPlayback(Func<EncounterStyle, EncounterPlaybackRoles, Exception?> LoadMotion, Action ReleaseOutsideFinish, Action<EncounterStyle> Present, Action<EncounterStyle, Exception> ReportLoadFailure)
{
    internal Func<EncounterPositionCommand, EncounterPositionCommand>? ResolveModulePosition { get; init; }
}

internal readonly record struct EncounterPreviousPosition(EncounterStyle? Style, bool InitiatorIsPrimary, int ClimaxRoleMask);
internal readonly record struct EncounterPlaybackRoles(bool InitiatorPrimary, bool InitiatorFeminine, bool Swapped);

internal sealed partial class CampusEncounterSession
{
    internal const float MinimumMediumSpeed = 1;
    internal const float MaximumMediumSpeed = 2.5f;
    private EncounterAiSequence? _ai;

    internal EncounterPlaybackRoles PlaybackRoles { get; private set; }

    internal bool InitiatorPlaysFirstCampusClip => !InitiatorHasNativeRoleOne(PlaybackRoles.InitiatorFeminine, PlaybackRoles.Swapped);

    internal bool RequestedRoleSwap { get; private set; }

    internal bool RenderedStarted { get; set; }

    internal bool InterruptionStarted { get; set; }

    internal bool InterruptionPending { get; private set; }

    internal bool ControlsLocked { get; private set; }

    // DEVIATION: original 47BB50 exposes role swap for female pairs; now male pairs can use it too. Reason: support AA2Unlimited's role-swap unlock for same-gender pairs.
    private bool CanSwapIntroRoles => PairMode is (int)EncounterPairMode.Female or (int)EncounterPairMode.Male;

    internal bool ModuleEncounterAi { get; set; }
    internal bool ModuleEncounterExitLocked { get; set; } = true;

    internal bool UsesEncounterAi { get; set; }

    internal EncounterInputMode AppliedInputMode { get; private set; }

    // 49B590 uses <1, 1..2.5 and >2.5 (float at 73656C).
    internal static EncounterSpeedBand SpeedBand(float speed) => speed < MinimumMediumSpeed ? EncounterSpeedBand.Slow : speed <= MaximumMediumSpeed ? EncounterSpeedBand.Medium : EncounterSpeedBand.Fast;

    internal bool TrySwapRenderedIntroRoles(Action<EncounterPlaybackRoles> loadMotion, Action present)
    {
        var roles = new EncounterPlaybackRoles(!PlaybackRoles.InitiatorPrimary, !PlaybackRoles.InitiatorFeminine, !PlaybackRoles.Swapped);

        try
        {
            loadMotion(roles);
            MotionLoaded(roles);
            present();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        RequestedRoleSwap = !RequestedRoleSwap;

        return true;
    }

    internal void MotionLoaded(EncounterPlaybackRoles roles)
    {
        PlaybackRoles = roles;
    }

    internal bool TryPrepareInterruption()
    {
        if (Ending || InterruptionPending)
            return false;

        InterruptionPending = true;
        _ai = null;

        return true;
    }

    internal bool TryPresentInterruption()
    {
        if (Ending)
            return false;

        InterruptionPending = false;
        ControlsLocked = true;

        return true;
    }

    internal void CompleteInterruption()
    {
        Ending = true;
    }

    internal bool CanChangeRenderedPosition() => !Ending && !Finishing && !ControlsLocked && !InterruptionPending;

    internal bool CanSwapRenderedRoles(EncounterStyle? style) => CanChangeRenderedPosition() && (style is null ? CanSwapIntroRoles : style.Category < (int)EncounterStyleCategory.CaressClimax);

    // DEVIATION: original 478B00 fixed protection at launch. Allow the male player to change optional protection before a climax without rewriting earlier contact.
    internal bool ShowCondomToggle(int playerSeat, EncounterStyle? style) => PairMode == (int)EncounterPairMode.Mixed && playerSeat == (Initiator.Gender == 0 ? Request.InitiatorSeat : Request.RecipientSeat) && CanChangeRenderedPosition() && style is not { Category: >= (int)EncounterStyleCategory.CaressClimax };

    internal bool TryToggleCondom(int playerSeat, EncounterStyle? style)
    {
        if (CondomRequired || !ShowCondomToggle(playerSeat, style))
            return false;

        Condom = !Condom;

        if (style is not null)
        {
            RecordProtection(ContactParts(style));
            RecordPreferenceMatches(EffectivePreferenceMask(style, EncounterClimaxMode.None), true);
        }

        return true;
    }

    internal EncounterInputMode InputMode()
    {
        if (!EncounterAiOptions.MasterEnabled || (!UsesEncounterAi && !ModuleEncounterAi))
            return EncounterInputMode.Manual;

        return ModuleEncounterExitLocked ? EncounterInputMode.AiExitLocked : EncounterInputMode.AiExitAllowed;
    }

    internal bool CanAdjustSpeed(EncounterStyle? style) => !Finishing && style is { Category: < (int)EncounterStyleCategory.CaressClimax };

    internal bool CanUsePlayerWardrobe(EncounterStyle? style) => style is { Category: < (int)EncounterStyleCategory.CaressClimax } && CanChangeRenderedPosition() && InputMode() == EncounterInputMode.Manual;

    internal bool CanShowPositionCategory(int category) => !ControlsLocked && AllowsCategory(category, !HasStyle);

    internal bool CanChoosePlayerPosition(EncounterStyle style) => CanChangeRenderedPosition() && AllowsCategory(style.Category, !HasStyle) && CanSelectPosition(style) && InputMode() == EncounterInputMode.Manual;

    private static bool AllowsCategory(int category, bool first) => !first || category < (int)EncounterStyleCategory.CaressClimax;

    internal bool CanApplyWardrobe(bool visible) => !Ending && !Finishing && visible;

    internal void SynchronizeAi(EncounterInputMode mode, IReadOnlyList<EncounterStyle> styles, double now)
    {
        AppliedInputMode = mode;

        if (mode == EncounterInputMode.Manual)
            // DEVIATION: discard pending AI commands on manual takeover so the player keeps control. Preserve the stage timeline.
            _ai?.CancelPendingWardrobe();
        else
            _ai ??= new EncounterAiSequence(styles, new Random(), now);
    }

    internal float? TickAi(double now, float speed, bool outsideShotsPending, EncounterAiCommands commands)
    {
        if (AppliedInputMode == EncounterInputMode.Manual || !CanAdvanceAi(outsideShotsPending))
            return null;

        return _ai?.Tick(this, now, speed, commands);
    }

    internal void AiPositionApplied(EncounterAiCommands commands)
    {
        if (_ai is not null && InputMode() != EncounterInputMode.Manual)
            _ai.ScheduleStageWardrobe(Finishing, commands.Wardrobe);
    }

    internal bool CanAdvanceAi(bool outsideShotsPending) =>
        // DEVIATION: original queues commands and changes speed while finishing. Now AI waits for the last shot. Reason: preserve playback without blocking AI for the lifetime of the pose.
        !Ending && !Finishing && !outsideShotsPending;

    internal bool CanPlayerExit(EncounterStyle? style)
    {
        // 496310 unlocks End at the outside-finish handoff. 496910 unlocks it after ordinary completion.
        bool waitingForRecovery = _renderedFinishMode != EncounterClimaxMode.Outside && EndingPhase == EncounterEndingPhase.Completion && style is { Category: >= (int)EncounterStyleCategory.CaressClimax };

        return !Finishing && !waitingForRecovery && InputMode() != EncounterInputMode.AiExitLocked;
    }

    internal bool TryRequestEnd()
    {
        if (Ending || Finishing)
            return false;

        Ending = true;
        _ai = null;

        return true;
    }

    internal EncounterPositionResult ChangeRenderedPosition(EncounterPositionCommand command, EncounterPositionPlayback playback)
    {
        EncounterStyle style = command.Style;

        if (!CanChangeRenderedPosition() || (command.CheckAvailability && !CanSelectPosition(style)))
            return EncounterPositionResult.Blocked;

        if (playback.ResolveModulePosition?.Invoke(command) is { } resolved && CanSelectPosition(resolved.Style))
        {
            command = resolved;
            style = command.Style;
        }

        EncounterPlaybackRoles playbackRoles = PlanPositionRoles(style, command.SwapRoles);

        if (TryRefuseStyle(style, playbackRoles.InitiatorPrimary))
            return EncounterPositionResult.Refused;

        EncounterPreviousPosition previous = CapturePreviousPosition(command.Previous, PlaybackRoles.InitiatorPrimary);

        if (playback.LoadMotion(style, playbackRoles) is { } failure)
        {
            playback.ReportLoadFailure(style, failure);

            return EncounterPositionResult.Unavailable;
        }

        PlaybackRoles = playbackRoles;
        RequestedRoleSwap = command.SwapRoles;
        playback.ReleaseOutsideFinish();
        PositionMotionReady(previous, style, EndingPhase == EncounterEndingPhase.Completion);
        playback.Present(style);
        ApplyStyle(style, playbackRoles.InitiatorPrimary, EncounterClimaxMode.None, style.Category < (int)EncounterStyleCategory.CaressClimax);

        ControlsLocked = style.Category >= (int)EncounterStyleCategory.CaressClimax;

        return EncounterPositionResult.Changed;
    }

    internal EncounterPlaybackRoles PlanPositionRoles(EncounterStyle style, bool swapped)
    {
        bool mixed = PairMode == (int)EncounterPairMode.Mixed;
        bool changesRoles = swapped != PlaybackRoles.Swapped;
        bool primary = PlaybackRoles.InitiatorPrimary ^ changesRoles;
        bool feminine = PlaybackRoles.InitiatorFeminine ^ (changesRoles && !mixed);

        if (style.ForcedPrimaryGender is { } role && primary == InitiatorHasNativeRoleOne(feminine, swapped) != (role == 1))
            primary = !primary;

        return new EncounterPlaybackRoles(primary, feminine, swapped);
    }

    internal EncounterPlaybackRoles PlanOutsideFinishRoles() =>
        // 497130 puts native role 1 in the second physical slot before scoring.
        PlaybackRoles with
        {
            InitiatorPrimary = !InitiatorHasNativeRoleOne(PlaybackRoles.InitiatorFeminine, PlaybackRoles.Swapped)
        };

    private bool InitiatorHasNativeRoleOne(bool initiatorFeminine, bool swapped) =>
        // 0x481EB0 assigns campus clips by this role code, independently of the detailed animation order.
        initiatorFeminine ^ (swapped && PairMode == (int)EncounterPairMode.Mixed);

    internal int? RenderedStyleCost(EncounterStyle style)
    {
        const float compatibilityCostReduction = 0.25f;
        const int exemptRouteFlags = 0x6000;
        const int paidRouteFlag = 0x8000;

        if ((RouteFlags & exemptRouteFlags) != 0 && (RouteFlags & paidRouteFlag) == 0)
            return null;

        // 478E00 charges each position entry.
        return (int)(style.StaminaCost * (1 - CompatibilityBand * compatibilityCostReduction));
    }

    internal bool TryRefuseStyle(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (Simulated || _finalized || (RouteFlags & RefusalExcludedRouteFlags) != 0)
            return false;

        Participant self = Request.ModuleStarted || Initiator.Actor.IsPlayer ? Recipient : Initiator;
        Participant partner = self == Initiator ? Recipient : Initiator;

        if (self.Gender == 0)
            return false;

        bool primary = self == Initiator == initiatorIsPrimary;
        int part = style.RolePartsMask(primary);

        if ((part & (int)EncounterPart.Vaginal) == 0)
            return false;

        EncounterCounterKind refusal;

        switch ((EncounterStyleCategory)style.Category)
        {
            case EncounterStyleCategory.Vaginal:
            case EncounterStyleCategory.VaginalClimax:
                if (self.Actor.Virtue < 3 || self.Experienced)
                    return false;

                refusal = EncounterCounterKind.VaginalRefusals;

                break;
            case EncounterStyleCategory.Anal:
            case EncounterStyleCategory.AnalClimax:
                if (self.Actor.Virtue < 2 || self.AnalExperience)
                    return false;

                refusal = EncounterCounterKind.AnalRefusals;

                break;
            case EncounterStyleCategory.Caress:
            case EncounterStyleCategory.Oral:
            case EncounterStyleCategory.Mutual:
            case EncounterStyleCategory.CaressClimax:
            case EncounterStyleCategory.OralClimax:
                return false;
            default:
                throw new InvalidOperationException();
        }

        if (self.Actor.Status.EncounterCounter(refusal, partner.Actor.Seat) != 0)
            return false;

        self.Actor.Status.AddEncounterCounter(refusal, 1, partner.Actor.Seat);
        self.FirstContactRefused = true;

        return true;
    }

    internal EncounterPreviousPosition CapturePreviousPosition(EncounterStyle? style, bool initiatorIsPrimary) => new(style, initiatorIsPrimary, style is null ? 0 : ClimaxRoleMask(initiatorIsPrimary));

    private void PositionMotionReady(EncounterPreviousPosition previous, EncounterStyle next, bool leavingCompletion)
    {
        if (leavingCompletion && previous.Style is { Category: >= (int)EncounterStyleCategory.CaressClimax } previousStyle)
            LeaveCompletion(previousStyle, previous.InitiatorIsPrimary, previous.ClimaxRoleMask);

        int contact = ContactParts(next);

        if (contact == 0 || contact != ContactParts(previous.Style))
            Initiator.ExpressionActive = Recipient.ExpressionActive = false;

        if (next.Category < (int)EncounterStyleCategory.CaressClimax)
        {
            Initiator.ClimaxCarry = Recipient.ClimaxCarry = false;
            Initiator.PreClimaxExpressionEvent = Recipient.PreClimaxExpressionEvent = false;
        }
    }
}