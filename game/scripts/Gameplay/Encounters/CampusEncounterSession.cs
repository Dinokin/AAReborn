using System.Numerics;
using AAReborn.Characters.Personalities;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Encounters;

internal enum EncounterEndingPhase
{
    Initial = 0,
    Climax = 1,
    Completion = 2,
    Recovery = 3
}

internal enum EncounterPositionResult
{
    Blocked,
    Refused,
    Unavailable,
    Changed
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

internal sealed record EncounterEndingAdvance(EncounterEndingPhase Current, bool ClimaxRecorded);

internal enum EncounterClimaxMode
{
    None = 0,
    Internal = 1,
    Outside = 2
}

internal readonly record struct EncounterConditions(int CycleRisk, int RouteFlags, bool? ProtectionOverride);
internal readonly record struct EncounterPreviousPosition(EncounterStyle? Style, bool InitiatorIsPrimary, int ClimaxRoleMask);
internal readonly record struct EncounterPlaybackRoles(bool InitiatorPrimary, bool InitiatorFeminine, bool Swapped);
internal readonly record struct CampusEncounterEnding(int Partner, int? Result);

internal sealed class CampusEncounterSession
{
    internal const int HighCompatibilityBand = 3;
    private const int CompatibilityBandZeroMaximum = 99;
    private const int CompatibilityBandOneMaximum = 199;
    private const int CompatibilityBandTwoMaximum = 399;
    private const int CompatibilityBandThreeMaximum = 699;
    private const int SharedPreferenceRequiredCount = 2;
    private const int DistinctPreferenceBonusCount = 3;
    private const int RepeatedPreferenceCompatibilityBonus = 399;
    private const int MultiplePreferenceCompatibilityBonus = 199;
    private const int BothPreferenceCompatibilityBonus = 99;
    private const int OnePreferenceCompatibilityBonus = 50;
    private const int AnyStyleCompatibilityBonus = 25;
    private const int SecondStyleIndex = 2;
    private const int RefusalExcludedRouteFlags = 0x1e;
    private const int KissingPreferenceMask = 1 << (int)CreatorPreference.Kissing;
    private const int SwallowingPreferenceMask = 1 << (int)CreatorPreference.Swallowing;
    private const int CreampiesPreferenceMask = 1 << (int)CreatorPreference.Creampies;
    private const int BukkakePreferenceMask = 1 << (int)CreatorPreference.Bukkake;
    private const int UnprotectedPreferenceMask = (1 << (int)CreatorPreference.NoCondom) | CreampiesPreferenceMask;
    private const int MinimumSimulationCost = 30;
    internal const int AcceptingForcedRouteFlag = 0x2;
    internal const int UnwillingForcedRouteFlag = 0x4;
    internal const int PlayerReceivingRouteShift = 2;
    internal const int ReversedOriginalOrderFlag = 0x80000;
    private const int MaximumCompatibility = 999;
    private const int MaximumInitialEnergy = 999;
    private const int ViolentTrait = 18;
    private const float MaximumPreferenceWeight = 4f;
    private const float SimulationRankBonusRate = 0.05f;
    private const float MaximumSimulationDraw = 32767f;
    private static readonly int[] SimulationGroupTickets = [0, 0, 0, 1, 1, 2];
    private static readonly int[] SimulationGroups = [0, 0, 0, 1, 1, 2, 2, 2, 2];
    private readonly int _compatibility;
    private readonly int _reversedCompatibility;
    private bool _aftermathResolved;
    private EncounterAiSequence? _ai;
    private bool _finalized;
    private int _matchedPreferences;
    private EncounterPositionId? _pendingClimax;
    private bool _protectionCounted;
    private EncounterClimaxMode? _renderedFinishMode;
    private bool _sharedPreferenceCounted;
    private int _simulationEnergy;
    private int _styleCount;

    internal CampusEncounterSession(CampusEncounterRequest request, CampusSocialState.Actor initiator, CampusSocialState.Actor recipient, EncounterConditions conditions)
    {
        Request = request;
        Initiator = new Participant(initiator);
        Recipient = new Participant(recipient);
        InitiatorIsFirst = request.ModuleStarted || InitiatorComesFirst(initiator, recipient);
        Participant first = InitiatorIsFirst ? Initiator : Recipient;
        Participant second = InitiatorIsFirst ? Recipient : Initiator;
        _compatibility = first.Actor.CompatibilityWith(second.Actor.Seat);
        _reversedCompatibility = second.Actor.CompatibilityWith(first.Actor.Seat);
        PairMode = initiator.Gender != recipient.Gender ? (int)EncounterPairMode.Mixed : initiator.Gender == 1 ? (int)EncounterPairMode.Female : (int)EncounterPairMode.Male;
        RouteFlags = conditions.RouteFlags;
        CycleRisk = conditions.CycleRisk;

        if (PairMode == (int)EncounterPairMode.Mixed)
        {
            // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
            Participant partner = request.ModuleStarted || first.Actor.IsPlayer ? second : first;
            CondomRequired = conditions.ProtectionOverride != false && CampusEncounterLaunch.RequiresProtection(partner, CycleRisk, RouteFlags);
            Condom = conditions.ProtectionOverride ?? CondomRequired;
        }

        if (PairMode == (int)EncounterPairMode.Male)
        {
            // DEVIATION: AA2Unlimited normally starts the context player in role 1; now role 0 leads by default. Reason: the player should start in the leading role.
            int contextPlayer = request.ModuleStarted || !recipient.IsPlayer ? initiator.Seat : recipient.Seat;
            bool initiatorLeads = OriginalFirstIsInitiator(contextPlayer);
            PlaybackRoles = new EncounterPlaybackRoles(initiatorLeads, !initiatorLeads, false);
        }
        else
        {
            // 48DEE0 chooses the mixed-pair playback order independently of the saved actor order.
            PlaybackRoles = new EncounterPlaybackRoles(recipient.Gender == 1, recipient.Gender != 1, false);
        }

        int averageEnergy = (first.Actor.AbilityValues[0] + first.Actor.AbilityValues[1]) / 2;
        InitialEnergy = Math.Clamp(averageEnergy, 0, MaximumInitialEnergy);
        _simulationEnergy = InitialEnergy;
        Lovers = first.Actor.HasLover(second.Actor.Seat);
    }

    internal bool HasViolentInitiator => Initiator.Actor.HasTrait(ViolentTrait);

    internal EncounterPlaybackRoles PlaybackRoles { get; private set; }

    internal bool InitiatorPlaysFirstCampusClip => !InitiatorHasNativeRoleOne(PlaybackRoles.InitiatorFeminine, PlaybackRoles.Swapped);

    internal bool RequestedRoleSwap { get; private set; }

    internal bool RenderedStarted { get; set; }

    internal bool InterruptionStarted { get; set; }

    internal bool InterruptionPending { get; private set; }

    internal bool ControlsLocked { get; private set; }

    internal bool Ending { get; private set; }

    internal bool Finishing { get; private set; }

    internal EncounterEndingPhase EndingPhase { get; private set; }

    // DEVIATION: original 47BB50 exposes role swap for female pairs; now male pairs can use it too. Reason: support AA2Unlimited's role-swap unlock for same-gender pairs.
    private bool CanSwapIntroRoles => PairMode is (int)EncounterPairMode.Female or (int)EncounterPairMode.Male;

    internal CampusEncounterRequest Request { get; }

    internal Participant Initiator { get; }

    internal Participant Recipient { get; }

    internal bool Lovers { get; }

    internal bool InitiatorIsFirst { get; }

    internal int? RetreatingCompanionSeat { get; set; }

    internal int CompatibilityBand
    {
        get
        {
            int compatibility = UsesReversedCompatibilityOrder ? _reversedCompatibility : _compatibility;

            return BandForCompatibility(compatibility);
        }
    }

    internal bool UsesReversedCompatibilityOrder => !Simulated && (RouteFlags & ReversedOriginalOrderFlag) != 0;

    internal int InitialEnergy { get; }

    internal int PairMode { get; }

    internal bool Condom { get; private set; }

    internal bool CondomRequired { get; }

    internal bool HadUnprotectedVaginalContact { get; private set; }

    internal int CycleRisk { get; }

    internal int RouteFlags { get; set; }

    internal bool ModuleEncounterAi { get; set; }
    internal bool ModuleEncounterExitLocked { get; set; } = true;

    internal int ContactPartMask { get; private set; }

    internal int ProtectionUses { get; private set; }

    internal bool Simulated { get; private set; }

    internal bool UsesEncounterAi { get; set; }

    internal EncounterInputMode AppliedInputMode { get; private set; }

    internal bool HasStyle => _styleCount > 0;

    // 0x4792A0, including the 0x4793E0 override for repeated matching preferences.
    internal int CompatibilityDelta
    {
        get
        {
            if (_matchedPreferences >= SharedPreferenceRequiredCount)
                return RepeatedPreferenceCompatibilityBonus;

            if (_matchedPreferences == 1)
                return MultiplePreferenceCompatibilityBonus;

            var initiatorPreferenceBits = (uint)Initiator.MatchedPreferences;
            int initiatorPreferenceCount = BitOperations.PopCount(initiatorPreferenceBits);

            if (initiatorPreferenceCount >= DistinctPreferenceBonusCount)
                return MultiplePreferenceCompatibilityBonus;

            var recipientPreferenceBits = (uint)Recipient.MatchedPreferences;
            int recipientPreferenceCount = BitOperations.PopCount(recipientPreferenceBits);

            if (recipientPreferenceCount >= DistinctPreferenceBonusCount)
                return MultiplePreferenceCompatibilityBonus;

            return (Initiator.MatchedPreferences != 0, Recipient.MatchedPreferences != 0) switch
            {
                (true, true) => BothPreferenceCompatibilityBonus,
                (true, false) or (false, true) => OnePreferenceCompatibilityBonus,
                _ => _styleCount > 0 ? AnyStyleCompatibilityBonus : 0
            };
        }
    }

    internal PreferenceMatches CurrentPreferenceMatches { get; private set; }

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

    private void ReleaseEndingControls()
    {
        Finishing = false;
        ControlsLocked = false;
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

    internal void ObserveLiquidHit(bool covered)
    {
        Participant participant = Initiator.Gender == 1 ? Initiator : Recipient;
        participant.LiquidCovered |= covered;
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

    // 4408A0 keeps the PC first; 440640 orders an NPC mixed pair male first.
    internal static bool InitiatorComesFirst(CampusSocialState.Actor initiator, CampusSocialState.Actor recipient)
    {
        if (GameSession.EffectiveAutoPlayer)
            return initiator.Gender == 0 || recipient.Gender == 1;

        return initiator.IsPlayer || (!recipient.IsPlayer && (initiator.Gender == 0 || recipient.Gender == 1));
    }

    internal static int BandForCompatibility(int compatibility)
    {
        return compatibility switch
        {
            <= CompatibilityBandZeroMaximum => 0,
            <= CompatibilityBandOneMaximum => 1,
            <= CompatibilityBandTwoMaximum => 2,
            <= CompatibilityBandThreeMaximum => HighCompatibilityBand,
            _ => 4
        };
    }

    // Native original slot zero is the context player, unless 0x80000 reverses it.
    internal bool OriginalFirstIsInitiator(int playerSeat) => Request.InitiatorSeat == playerSeat == ((RouteFlags & ReversedOriginalOrderFlag) == 0);

    internal int ReceivingRouteFlags(bool initiator, int playerSeat)
    {
        // 0x47A170 passes the PC marker regardless of scene order.
        int seat = initiator ? Request.InitiatorSeat : Request.RecipientSeat;
        int routePlayerSeat = Request.ModuleRoute is not null ? Request.RoutePlayerSeat(playerSeat) : playerSeat;

        return GetReceivingRouteFlags(RouteFlags, seat == routePlayerSeat);
    }

    internal static int GetReceivingRouteFlags(int routeFlags, bool routePlayer)
    {
        const int receivingRouteMask = AcceptingForcedRouteFlag | UnwillingForcedRouteFlag;

        return (routeFlags >> (routePlayer ? PlayerReceivingRouteShift : 0)) & receivingRouteMask;
    }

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

    internal bool TryFinalize()
    {
        if (_finalized)
            return false;

        _finalized = true;

        return true;
    }

    internal bool TryResolveAftermath()
    {
        if (_aftermathResolved)
            return false;

        _aftermathResolved = true;

        return true;
    }

    internal void RecordPublicReaction(bool stopped, bool isFirstOrderedParticipant)
    {
        Participant participant = isFirstOrderedParticipant == InitiatorIsFirst ? Initiator : Recipient;
        participant.StoppedInPublic = stopped;
        participant.ContinuedInPublic = !stopped;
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

    internal static int ContactParts(EncounterStyle? style)
    {
        return style?.Category switch
        {
            (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax => (int)EncounterPart.Vaginal,
            (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax => (int)EncounterPart.Anal,
            _ => 0
        };
    }

    internal bool BeginRenderedEnding(EncounterStyle style, bool initiatorIsPrimary)
    {
        EnterPreClimax(style, initiatorIsPrimary, ClimaxRoleMask(initiatorIsPrimary));
        EndingPhase = EncounterEndingPhase.Initial;
        Finishing = true;

        return PairMode != (int)EncounterPairMode.Female && style.Ending == EncounterEndingOption.InternalOrOutside;
    }

    internal EncounterEndingAdvance? ObserveEndingPlayback(EncounterStyle style, bool voicesFinished, bool motionFinished)
    {
        EncounterEndingPhase previous = EndingPhase;

        EncounterEndingPhase? next = previous switch
        {
            EncounterEndingPhase.Initial when voicesFinished => EncounterEndingPhase.Climax,
            // 4967D0 enters completion at the motion endpoint before it checks the voices.
            EncounterEndingPhase.Climax when motionFinished => EncounterEndingPhase.Completion,
            EncounterEndingPhase.Climax or EncounterEndingPhase.Completion when voicesFinished => EncounterEndingPhase.Recovery,
            EncounterEndingPhase.Initial or EncounterEndingPhase.Climax or EncounterEndingPhase.Completion or EncounterEndingPhase.Recovery => null,
            _ => throw new InvalidOperationException("Unknown encounter ending phase.")
        };

        if (next is not { } current)
            return null;

        bool climaxRecorded = previous == EncounterEndingPhase.Climax && CompleteClimax(style, PlaybackRoles.InitiatorPrimary);
        EndingPhase = current;

        // 4967D0 enables position changes at the motion boundary while speech can still play.
        if (current != EncounterEndingPhase.Climax)
            ReleaseEndingControls();

        return new EncounterEndingAdvance(current, climaxRecorded);
    }

    internal bool UsesAutomaticOutsideFinish(EncounterStyle style) => PairMode != (int)EncounterPairMode.Female && style.Ending == EncounterEndingOption.Outside;

    internal CampusEncounterEnding EndingForPlayer(int playerSeat)
    {
        int partner = Request.InitiatorSeat == playerSeat ? Request.RecipientSeat : Request.InitiatorSeat;
        Participant participant = partner == Request.InitiatorSeat ? Initiator : Recipient;

        return new CampusEncounterEnding(partner, participant.EndingResultCode);
    }

    private int ClimaxRoleMask(bool initiatorIsPrimary)
    {
        PreferenceMatches matches = CurrentPreferenceMatches;
        int primary = initiatorIsPrimary ? matches.Initiator : matches.Recipient;
        int secondary = initiatorIsPrimary ? matches.Recipient : matches.Initiator;

        return (primary > 0 ? 1 : 0) | (secondary > 0 ? 2 : 0);
    }

    private void EnterPreClimax(EncounterStyle style, bool initiatorIsPrimary, int completionRoleMask)
    {
        Participant primary = initiatorIsPrimary ? Initiator : Recipient;
        Participant secondary = primary == Initiator ? Recipient : Initiator;
        Enter(primary, 1, '責');
        Enter(secondary, 2, '受');

        void Enter(Participant participant, int participantRoleBit, char marker)
        {
            participant.PreClimaxExpressionEvent = (completionRoleMask & participantRoleBit) != 0 && (style.ClimaxRoles.Contains(marker) || style.ClimaxRoles.Contains('両')) && participant.ClimaxCarry;

            if (participant.PreClimaxExpressionEvent)
            {
                participant.ExpressionActive = true;
                participant.UsedClimaxCarry = true;
            }
        }
    }

    private void LeaveCompletion(EncounterStyle style, bool initiatorIsPrimary, int completionRoleMask)
    {
        Participant primary = initiatorIsPrimary ? Initiator : Recipient;
        Participant secondary = primary == Initiator ? Recipient : Initiator;
        Leave(primary, 1, '責');
        Leave(secondary, 2, '受');

        void Leave(Participant participant, int participantRoleBit, char marker)
        {
            if ((completionRoleMask & participantRoleBit) != 0 && (style.ClimaxRoles.Contains(marker) || style.ClimaxRoles.Contains('両')) && !participant.ExpressionActive)
                participant.ClimaxCarry = true;
        }
    }

    internal void ClimaxMotionStarted(EncounterStyle style)
    {
        EnterRenderedFinish(style, style.Ending == EncounterEndingOption.InternalOrOutside ? EncounterClimaxMode.Internal : EncounterClimaxMode.None);
    }

    internal void OutsideFinishStarted(EncounterStyle style, bool initiatorWasPrimary)
    {
        EnterRenderedFinish(style, EncounterClimaxMode.Outside);
        CompleteClimax(style, initiatorWasPrimary);
        ReleaseEndingControls();
    }

    private void EnterRenderedFinish(EncounterStyle style, EncounterClimaxMode mode)
    {
        if (_finalized || _pendingClimax != style.Id || _renderedFinishMode is not null)
            return;

        _renderedFinishMode = mode;
        Initiator.PreClimaxExpressionEvent = Recipient.PreClimaxExpressionEvent = false;
        RecordPreferenceMatches(EffectivePreferenceMask(style, mode));
    }

    internal void SkipUnavailableFinish()
    {
        _pendingClimax = null;
        Initiator.PreClimaxExpressionEvent = Recipient.PreClimaxExpressionEvent = false;
        EndingPhase = EncounterEndingPhase.Recovery;
        ReleaseEndingControls();
    }

    private bool CompleteClimax(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (_finalized || _pendingClimax != style.Id || _renderedFinishMode is not { } mode)
            return false;

        _pendingClimax = null;
        Participant primaryParticipant = initiatorIsPrimary ? Initiator : Recipient;
        Participant secondaryParticipant = primaryParticipant == Initiator ? Recipient : Initiator;
        RecordClimax(style, primaryParticipant, secondaryParticipant, mode);

        if (mode != EncounterClimaxMode.None)
            _protectionCounted = false;

        return true;
    }

    private void ApplyStyle(EncounterStyle style, bool initiatorIsPrimary, EncounterClimaxMode mode, bool complete)
    {
        if (_finalized || !style.IsAvailableForPair(PairMode))
            return;

        Participant primaryParticipant = initiatorIsPrimary ? Initiator : Recipient;
        Participant secondaryParticipant = primaryParticipant == Initiator ? Recipient : Initiator;
        int styleCategory = style.Category;
        int contactPartMask = ContactParts(style);
        ContactPartMask |= contactPartMask;
        _styleCount++;
        int firstPart = style.RolePartsMask(true);
        int secondPart = style.RolePartsMask(false);

        if ((firstPart & (int)EncounterPart.Oral) != 0)
            primaryParticipant.PrimaryOralStyles++;

        primaryParticipant.FirstExperience |= !primaryParticipant.Experienced && (primaryParticipant.Gender == 0 ? contactPartMask != 0 : (firstPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        secondaryParticipant.FirstExperience |= !secondaryParticipant.Experienced && (secondaryParticipant.Gender == 0 ? contactPartMask != 0 : (secondPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        primaryParticipant.FirstAnalExperience |= !primaryParticipant.AnalExperience && (firstPart & contactPartMask & (int)EncounterPart.Anal) != 0;
        secondaryParticipant.FirstAnalExperience |= !secondaryParticipant.AnalExperience && (secondPart & contactPartMask & (int)EncounterPart.Anal) != 0;

        bool isClimaxStyle = styleCategory is >= (int)EncounterStyleCategory.CaressClimax and <= (int)EncounterStyleCategory.AnalClimax;
        _pendingClimax = isClimaxStyle && !complete ? style.Id : null;
        _renderedFinishMode = null;
        int stylePreferenceMask = EffectivePreferenceMask(style, mode);
        RecordPreferenceMatches(stylePreferenceMask);

        if ((stylePreferenceMask & KissingPreferenceMask) != 0)
            primaryParticipant.Kissed = secondaryParticipant.Kissed = true;

        RecordProtection(contactPartMask);

        if (isClimaxStyle && complete)
            RecordClimax(style, primaryParticipant, secondaryParticipant, mode);

        if (mode != EncounterClimaxMode.None)
            _protectionCounted = false;
    }

    private void RecordProtection(int contactPartMask)
    {
        bool vaginal = contactPartMask == (int)EncounterPart.Vaginal;
        HadUnprotectedVaginalContact |= vaginal && !Condom;
        bool protectedVaginalContact = vaginal && Condom;

        if (protectedVaginalContact && !_protectionCounted)
            ProtectionUses++;

        _protectionCounted = protectedVaginalContact;
    }

    private void RecordPreferenceMatches(int stylePreferenceMask, bool protectionChanged = false)
    {
        int initiatorMatch = Initiator.Preferences & stylePreferenceMask;
        int recipientMatch = Recipient.Preferences & stylePreferenceMask;
        bool shared = (initiatorMatch & recipientMatch) != 0;
        Initiator.MatchedPreferences |= initiatorMatch;
        Recipient.MatchedPreferences |= recipientMatch;

        if (!protectionChanged)
            _sharedPreferenceCounted = false;

        if (shared && !_sharedPreferenceCounted)
        {
            _matchedPreferences++;
            _sharedPreferenceCounted = true;
        }

        CurrentPreferenceMatches = new PreferenceMatches(BitOperations.PopCount((uint)initiatorMatch), BitOperations.PopCount((uint)recipientMatch));
    }

    private void RecordClimax(EncounterStyle style, Participant primaryParticipant, Participant secondaryParticipant, EncounterClimaxMode mode)
    {
        // 0x487940 applies separate marks for each eligible role and for a shared climax.
        string role = style.ClimaxRoles;
        bool primaryClimaxes = (role.Contains('責') || role.Contains('両')) && (mode != EncounterClimaxMode.Outside || primaryParticipant.Gender == 0);
        bool secondaryClimaxes = (role.Contains('受') || role.Contains('両')) && (mode != EncounterClimaxMode.Outside || secondaryParticipant.Gender == 0);

        if (primaryClimaxes && secondaryClimaxes)
        {
            primaryParticipant.SharedClimaxes++;
            secondaryParticipant.SharedClimaxes++;
        }
        else if (primaryClimaxes)
        {
            primaryParticipant.Climaxes++;
        }
        else if (secondaryClimaxes)
        {
            secondaryParticipant.Climaxes++;
        }

        if (_styleCount == SecondStyleIndex)
        {
            primaryParticipant.ClimaxOnSecondStyle = primaryClimaxes;
            secondaryParticipant.ClimaxOnSecondStyle = secondaryClimaxes;
        }

        if (PairMode == (int)EncounterPairMode.Female)
            return;

        switch (mode)
        {
            case EncounterClimaxMode.None:
                return;
            case EncounterClimaxMode.Internal:
                RecordInternalClimax(primaryParticipant, secondaryParticipant, style.RolePartsMask(true), style.RolePartsMask(false));

                break;
            case EncounterClimaxMode.Outside:
                primaryParticipant.Outside++;
                secondaryParticipant.Outside++;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    private void RecordInternalClimax(Participant primaryParticipant, Participant secondaryParticipant, int firstPart, int secondPart)
    {
        if (PairMode == (int)EncounterPairMode.Mixed && HasParts((int)EncounterPart.Vaginal))
        {
            if (Condom)
            {
                primaryParticipant.Protected++;
                secondaryParticipant.Protected++;
            }
            else
            {
                primaryParticipant.Internal++;
                secondaryParticipant.Internal++;
            }
        }
        else if (HasParts((int)EncounterPart.Anal))
        {
            primaryParticipant.Anal++;
            secondaryParticipant.Anal++;
        }
        else if (HasParts((int)EncounterPart.Oral))
        {
            primaryParticipant.Oral++;
            secondaryParticipant.Oral++;
        }

        bool HasParts(int receivingPartMask) => (primaryParticipant.Gender == 0 && (firstPart & (int)EncounterPart.Penile) != 0 && (secondPart & receivingPartMask) != 0) || (secondaryParticipant.Gender == 0 && (secondPart & (int)EncounterPart.Penile) != 0 && (firstPart & receivingPartMask) != 0);
    }

    internal void Simulate(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        SimulationSelection? subsequentSelection = null;

        while (AdvanceSimulation(styles, draw, ref subsequentSelection) is not null)
        {
        }
    }

    internal EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        SimulationSelection? subsequentSelection = null;

        return AdvanceSimulation(styles, draw, ref subsequentSelection);
    }

    private EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw, ref SimulationSelection? subsequentSelection)
    {
        Simulated = true;

        if (_finalized || _simulationEnergy <= 0)
            return null;

        EncounterStyle? selected = ChooseStyle(styles, draw, _styleCount == 0, ref subsequentSelection);

        if (selected is null)
            return null;

        _simulationEnergy -= Math.Max(selected.StaminaCost, MinimumSimulationCost);
        EncounterClimaxMode mode = selected.Category >= (int)EncounterStyleCategory.CaressClimax ? StyleClimaxMode(selected) : EncounterClimaxMode.None;

        if (selected.Ending == EncounterEndingOption.InternalOrOutside && selected.Category >= (int)EncounterStyleCategory.CaressClimax)
            mode = (draw() & 1) == 0 ? EncounterClimaxMode.Internal : EncounterClimaxMode.Outside;

        if (mode == EncounterClimaxMode.Internal)
        {
            Participant first = InitiatorIsFirst ? Initiator : Recipient;
            Participant second = InitiatorIsFirst ? Recipient : Initiator;
            RollExpression(first, '責');
            RollExpression(second, '受');
        }

        // 440BD0 rolls before the pose-entry reset in 478E00.
        if (ContactParts(selected) == 0)
            Initiator.ExpressionActive = Recipient.ExpressionActive = false;

        ApplyStyle(selected, InitiatorIsFirst, mode, true);

        return selected;

        void RollExpression(Participant participant, char climaxRole)
        {
            if (!participant.ExpressionActive && (selected.ClimaxRoles.Contains(climaxRole) || selected.ClimaxRoles.Contains('両')) && (draw() & 1) != 0)
                participant.ExpressionActive = true;
        }
    }

    internal bool CanSelectPosition(EncounterStyle style) => !_finalized && style.IsAvailableForPair(PairMode) && style.CompatibilityRequired <= CompatibilityBand;

    private EncounterStyle? ChooseStyle(IReadOnlyList<EncounterStyle> styles, Func<int> draw, bool isFirstStyle, ref SimulationSelection? subsequentSelection)
    {
        int preferences = Initiator.Preferences | Recipient.Preferences;
        float preferenceWeight = Math.Clamp(_compatibility, 0, MaximumCompatibility) * (MaximumPreferenceWeight / MaximumCompatibility);
        SimulationSelection selection = subsequentSelection ?? BuildSimulationSelection(styles, isFirstStyle);

        if (!isFirstStyle)
            subsequentSelection = selection;

        int[] tickets = selection.Tickets;

        if (tickets.Length == 0)
            return null;

        int group = tickets[draw() % tickets.Length];
        SimulationCandidate[] candidates = selection.Groups[group];

        if (candidates.Length > 1 && !selection.Sorted[group])
        {
            candidates = candidates.OrderByDescending(candidate => candidate.StaminaCost).ToArray();
            selection.Groups[group] = candidates;
            selection.Sorted[group] = true;
        }

        float candidateBonus = candidates.Length * SimulationRankBonusRate;
        float rankBonus = Math.Max(1, candidateBonus);
        float rankStep = rankBonus / candidates.Length;
        const int stackWeightLimit = 256;
        Span<float> weights = candidates.Length <= stackWeightLimit ? stackalloc float[candidates.Length] : new float[candidates.Length];
        float total = 0;

        for (var candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
        {
            float preferred = (candidates[candidateIndex].Style.AuthoredPreferenceMask & preferences) != 0 ? preferenceWeight : 0;
            float rankWeight = rankBonus - rankStep * candidateIndex;
            float candidateWeight = preferred + Math.Max(1, rankWeight);
            total += candidateWeight;
            weights[candidateIndex] = total;
        }

        float selectionThreshold = draw() / MaximumSimulationDraw * total;

        for (var choice = 0; choice < weights.Length; choice++)
        {
            if (selectionThreshold < weights[choice])
                return candidates[choice].Style;
        }

        return candidates[0].Style;
    }

    private SimulationSelection BuildSimulationSelection(IReadOnlyList<EncounterStyle> styles, bool isFirstStyle)
    {
        bool IsEligible(EncounterStyle style) => CanSelectPosition(style) && (uint)style.Category < SimulationGroups.Length && AllowsCategory(style.Category, isFirstStyle);

        var groups = styles.Where(IsEligible).GroupBy(style => SimulationGroups[style.Category]).ToDictionary(group => group.Key, ReadCandidates);

        return new SimulationSelection(groups, SimulationGroupTickets.Where(groups.ContainsKey).ToArray());

        static SimulationCandidate[] ReadCandidates(IGrouping<int, EncounterStyle> group)
        {
            // The original sort reads stamina before the group draw and skips the key for a singleton.
            if (group.Count() == 1)
                return [new SimulationCandidate(group.First(), 0)];

            return group.Select(style => new SimulationCandidate(style, style.StaminaCost)).ToArray();
        }
    }

    private int EffectivePreferenceMask(EncounterStyle style, EncounterClimaxMode climaxMode)
    {
        // 4791F0 augments the authored bits with the finish and protection state.
        int stylePreferenceMask = style.AuthoredPreferenceMask;

        switch (climaxMode)
        {
            case EncounterClimaxMode.None:
                break;
            case EncounterClimaxMode.Internal:
                stylePreferenceMask |= style.RolePartsMask(true) == (int)EncounterPart.Oral || style.RolePartsMask(false) == (int)EncounterPart.Oral ? SwallowingPreferenceMask : CreampiesPreferenceMask;

                break;
            case EncounterClimaxMode.Outside:
                stylePreferenceMask |= BukkakePreferenceMask;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(climaxMode));
        }

        if (Condom || PairMode == (int)EncounterPairMode.Female)
            stylePreferenceMask &= ~UnprotectedPreferenceMask;

        return stylePreferenceMask;
    }

    private static EncounterClimaxMode StyleClimaxMode(EncounterStyle style)
    {
        return style.Ending switch
        {
            EncounterEndingOption.Outside => EncounterClimaxMode.Outside,
            EncounterEndingOption.InternalOrOutside => EncounterClimaxMode.Internal,
            EncounterEndingOption.Default => EncounterClimaxMode.None,
            _ => throw new ArgumentOutOfRangeException(nameof(style))
        };
    }

    private enum EncounterPart
    {
        Vaginal = 1,
        Anal = 2,
        Oral = 8,
        Penile = 128
    }

    private readonly record struct SimulationCandidate(EncounterStyle Style, int StaminaCost);

    private readonly record struct SimulationSelection(Dictionary<int, SimulationCandidate[]> Groups, int[] Tickets)
    {
        internal bool[] Sorted { get; } = new bool[SimulationGroups.Length];
    }

    internal readonly record struct PreferenceMatches(int Initiator, int Recipient);


    internal sealed class Participant(CampusSocialState.Actor actor)
    {
        internal CampusSocialState.Actor Actor { get; } = actor;

        internal bool FirstContactRefused { get; set; }

        internal int PrimaryOralStyles { get; set; }

        internal bool UsedClimaxCarry { get; set; }

        internal bool LiquidCovered { get; set; }

        internal bool ClimaxCarry { get; set; }

        internal bool ExpressionActive { get; set; }

        internal bool PreClimaxExpressionEvent { get; set; }

        internal int? EndingResultCode { get; set; }

        internal bool StoppedInPublic { get; set; }

        internal bool ContinuedInPublic { get; set; }

        internal int Gender { get; } = actor.Gender;

        internal int Preferences { get; } = actor.EncounterPreferences;

        internal bool PrefersUnprotected => (Preferences & UnprotectedPreferenceMask) != 0;

        internal bool Experienced { get; } = actor.HasEncounterExperience;

        internal bool AnalExperience { get; } = actor.HasAnalExperience;

        internal int MatchedPreferences { get; set; }

        internal bool FirstExperience { get; set; }

        internal bool FirstAnalExperience { get; set; }

        internal bool Kissed { get; set; }

        internal int Climaxes { get; set; }

        internal int SharedClimaxes { get; set; }

        internal bool ClimaxOnSecondStyle { get; set; }

        internal int Internal { get; set; }

        internal int Protected { get; set; }

        internal int Outside { get; set; }

        internal int Oral { get; set; }

        internal int Anal { get; set; }
    }
}