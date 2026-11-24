using AAReborn.Content.Original;
using System.Numerics;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;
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
    Ai,
    AiExitLocked
}

internal sealed record EncounterPositionCommand(EncounterStyle Style, EncounterStyle? Previous, bool SwapRoles, bool RecordStyle);
internal sealed record EncounterPositionPlayback(Func<EncounterStyle, EncounterPlaybackRoles, Exception?> LoadMotion, Action ReleaseOutsideFinish,
    Action<EncounterStyle> Present, Action<EncounterStyle, Exception> ReportLoadFailure);
internal sealed record EncounterEndingAdvance(EncounterEndingPhase Previous, EncounterEndingPhase Current);

internal enum EncounterClimaxMode
{
    None = 0,
    Internal = 1,
    Outside = 2,
}

internal readonly record struct EncounterPreviousPosition(EncounterStyle? Style, bool InitiatorIsPrimary, int ClimaxRoleMask);
internal readonly record struct EncounterPlaybackRoles(bool InitiatorPrimary, bool InitiatorFeminine, bool Swapped);
internal readonly record struct CampusEncounterEnding(int Partner, int? Result);

internal sealed class CampusEncounterSession
{
    private enum EncounterPart
    {
        Vaginal = 1,
        Anal = 2,
        Oral = 8,
        Penile = 128,
    }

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
    private static readonly int[] SimulationGroups = [0, 0, 0, 1, 1, 2, 2, 2, 2];
    private readonly int _compatibility;
    private readonly int _reversedCompatibility;
    private bool _protectionCounted;
    private int _styleCount;
    private int _matchedPreferences;
    private bool _finalized;
    private bool _aftermathResolved;
    private EncounterPositionId? _pendingClimax;
    private int _simulationEnergy;

    internal bool HasViolentInitiator => Initiator.Actor.HasTrait(ViolentTrait);

    internal CampusEncounterSession(
        CampusEncounterRequest request,
        CampusSocialState.Actor initiator,
        CampusSocialState.Actor recipient,
        int cycleRisk,
        int routeFlags,
        bool protection)
    {
        Request = request;
        Initiator = new(initiator);
        Recipient = new(recipient);
        InitiatorIsFirst = InitiatorComesFirst(initiator, recipient);
        var firstOrderedActor = InitiatorIsFirst ? initiator : recipient;
        var secondOrderedActor = InitiatorIsFirst ? recipient : initiator;
        _compatibility = firstOrderedActor.CompatibilityWith(secondOrderedActor.Seat);
        _reversedCompatibility = secondOrderedActor.CompatibilityWith(firstOrderedActor.Seat);
        PairMode = initiator.Gender != recipient.Gender ? (int)EncounterPairMode.Mixed : initiator.Gender == 1 ? (int)EncounterPairMode.Female : (int)EncounterPairMode.Male;
        // 48DEE0 chooses the mixed-pair playback order independently of the saved actor order.
        PlaybackRoles = new(recipient.Gender == 1, recipient.Gender != 1, false);
        int averageEnergy = (firstOrderedActor.AbilityValues[0] + firstOrderedActor.AbilityValues[1]) / 2;
        InitialEnergy = Math.Clamp(averageEnergy, 0, MaximumInitialEnergy);
        _simulationEnergy = InitialEnergy;
        Condom = protection;
        CycleRisk = cycleRisk;
        RouteFlags = routeFlags;
        Lovers = firstOrderedActor.HasLover(secondOrderedActor.Seat);
    }

    internal EncounterPlaybackRoles PlaybackRoles
    {
        get; private set;
    }
    internal bool RequestedRoleSwap
    {
        get; private set;
    }
    internal bool RenderedStarted
    {
        get; set;
    }
    internal bool RenderedEnded
    {
        get; set;
    }
    internal bool InterruptionStarted
    {
        get; set;
    }
    internal bool InterruptionPending
    {
        get; private set;
    }
    internal bool ControlsLocked
    {
        get; private set;
    }
    internal bool Ending
    {
        get; private set;
    }
    internal bool Finishing
    {
        get; private set;
    }
    internal EncounterEndingPhase EndingPhase
    {
        get; private set;
    }
    internal AauEncounterRoles ModuleRoles => PlaybackRoles.InitiatorPrimary
        ? new(Request.InitiatorSeat, Request.RecipientSeat)
        : new(Request.RecipientSeat, Request.InitiatorSeat);

    internal bool TrySwapRenderedRoles(bool intro, Action<EncounterPlaybackRoles> loadMotion, Action present, AauModuleRuntime? modules)
    {
        var roles = PlanRoleSwap(intro);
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
        modules?.UpdateEncounterRoles(ModuleRoles);

        return true;
    }

    internal void MotionLoaded(EncounterPlaybackRoles roles)
    {
        PlaybackRoles = roles;
    }

    internal void PositionControlsPresented(EncounterStyle style)
    {
        ControlsLocked = style.Category >= (int)EncounterStyleCategory.CaressClimax;
    }

    internal void ReleaseEndingControls()
    {
        Finishing = false;
        ControlsLocked = false;
    }

    internal bool TryPrepareInterruption()
    {
        if (Ending || InterruptionPending)
            return false;

        InterruptionPending = true;

        return true;
    }

    internal bool TryPresentInterruption()
    {
        if (Ending)
            return false;

        InterruptionPending = false;

        return true;
    }

    internal void InterruptionControlsPresented()
    {
        ControlsLocked = true;
    }

    internal void CompleteInterruption()
    {
        Ending = true;
    }

    internal void ObserveLiquidHit(bool covered)
    {
        var participant = Initiator.Gender == 1 ? Initiator : Recipient;
        participant.LiquidCovered |= covered;
    }

    internal bool CanChangeRenderedPosition()
    {
        return !Ending && !Finishing && !ControlsLocked && !InterruptionPending;
    }

    internal EncounterInputMode InputMode(AauModuleRuntime? modules)
    {
        if (!EncounterAiOptions.MasterEnabled || (!UsesEncounterAi && modules?.EncounterAiRequested != true))
            return EncounterInputMode.Manual;

        return modules?.EncounterExitLocked == false ? EncounterInputMode.Ai : EncounterInputMode.AiExitLocked;
    }

    internal bool CanApplyWardrobe(bool visible, bool enabled)
    {
        return !Ending && !Finishing && visible && enabled;
    }

    internal bool TryRequestEnd()
    {
        if (Ending || Finishing)
            return false;

        Ending = true;

        return true;
    }

    internal EncounterPositionResult ChangeRenderedPosition(EncounterPositionCommand command, EncounterPositionPlayback playback, AauModuleRuntime? modules, IReadOnlyList<EncounterStyle> choices)
    {
        var style = command.Style;
        if (!CanChangeRenderedPosition() || command.RecordStyle && !CanSelectPosition(style))
            return EncounterPositionResult.Blocked;

        if (TryRefuseStyle(style, PlanPositionRoles(style, command.SwapRoles).InitiatorPrimary))
            return EncounterPositionResult.Refused;

        // Both button paths reach 0x48197F after refusal. The swap updates the native role pointers before selecting the position.
        if (modules is not null)
        {
            var roles = ModuleRoles;
            if (command.SwapRoles != RequestedRoleSwap)
            {
                roles = new(roles.Passive, roles.Active);
                modules.UpdateEncounterRoles(roles);
            }

            if (modules.DispatchEncounterPosition(style.NativeOrder, roles) is { } replacementOrder)
                style = ResolveRequestedPosition(style, choices, replacementOrder);
        }

        var previous = CapturePreviousPosition(command.Previous, PlaybackRoles.InitiatorPrimary);
        var playbackRoles = PlanPositionRoles(style, command.SwapRoles);
        if (playback.LoadMotion(style, playbackRoles) is { } failure)
        {
            modules?.UpdateEncounterRoles(ModuleRoles);
            playback.ReportLoadFailure(style, failure);

            return EncounterPositionResult.Unavailable;
        }

        PlaybackRoles = playbackRoles;
        RequestedRoleSwap = command.SwapRoles;
        modules?.UpdateEncounterRoles(ModuleRoles);
        playback.ReleaseOutsideFinish();
        PositionMotionReady(previous, style, EndingPhase == EncounterEndingPhase.Completion);
        playback.Present(style);
        CommitRenderedPosition(style, command.Previous, playbackRoles.InitiatorPrimary, command.RecordStyle);

        return EncounterPositionResult.Changed;
    }

    private EncounterStyle ResolveRequestedPosition(EncounterStyle style, IReadOnlyList<EncounterStyle> choices, int replacementOrder)
    {
        // DEVIATION: original indexes the replacement directly; now retains the candidate for invalid or unavailable rows. Reason: keep playback valid for the current pair.
        if ((uint)replacementOrder >= (uint)choices.Count)
            return style;

        var replacement = choices[replacementOrder];

        return replacement.NativeOrder == replacementOrder && replacement.IsAvailableForPair(PairMode) ? replacement : style;
    }

    internal EncounterPlaybackRoles PlanPositionRoles(EncounterStyle style, bool swapped)
    {
        bool mixed = PairMode == (int)EncounterPairMode.Mixed;
        bool changesRoles = swapped != PlaybackRoles.Swapped;
        bool primary = PlaybackRoles.InitiatorPrimary ^ changesRoles;
        bool feminine = PlaybackRoles.InitiatorFeminine ^ (changesRoles && !mixed);
        // The swap exchanges the native role codes independently of the models' gender.
        bool roleOne = feminine ^ (swapped && mixed);
        if (style.ForcedPrimaryGender is { } role && (primary == roleOne) != (role == 1))
            primary = !primary;

        return new(primary, feminine, swapped);
    }

    internal EncounterPlaybackRoles PlanRoleSwap(bool intro)
    {
        bool mixed = PairMode == (int)EncounterPairMode.Mixed;

        return new(PlaybackRoles.InitiatorPrimary ^ (!intro || !mixed), PlaybackRoles.InitiatorFeminine ^ !mixed, !PlaybackRoles.Swapped);
    }

    internal CampusEncounterRequest Request
    {
        get;
    }
    internal Participant Initiator
    {
        get;
    }
    internal Participant Recipient
    {
        get;
    }
    internal bool Lovers
    {
        get;
    }
    internal bool InitiatorIsFirst
    {
        get;
    }
    internal int? RetreatingCompanionSeat
    {
        get; set;
    }

    // 4408A0 keeps the PC first; 440640 orders an NPC mixed pair male first.
    internal static bool InitiatorComesFirst(CampusSocialState.Actor initiator, CampusSocialState.Actor recipient)
    {
        if (GameSession.EffectiveAutoPlayer)
        {
            return initiator.Gender == 0 || recipient.Gender == 1;
        }

        return initiator.IsPlayer || !recipient.IsPlayer && (initiator.Gender == 0 || recipient.Gender == 1);
    }

    internal int CompatibilityBand
    {
        get
        {
            int compatibility = UsesReversedCompatibilityOrder ? _reversedCompatibility : _compatibility;

            return BandForCompatibility(compatibility);
        }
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

    internal bool UsesReversedCompatibilityOrder
    {
        get
        {
            return !Simulated && (RouteFlags & ReversedOriginalOrderFlag) != 0;
        }
    }

    // Native original slot zero is the context player, unless 0x80000 reverses it.
    internal bool OriginalFirstIsInitiator(int playerSeat)
    {
        return (Request.InitiatorSeat == playerSeat) == ((RouteFlags & ReversedOriginalOrderFlag) == 0);
    }

    internal int ReceivingRouteFlags(bool initiator, int playerSeat)
    {
        // 0x47A170 passes the PC marker regardless of scene order.
        const int receivingRouteMask = AcceptingForcedRouteFlag | UnwillingForcedRouteFlag;
        int seat = initiator ? Request.InitiatorSeat : Request.RecipientSeat;
        int routeShift = seat == playerSeat ? PlayerReceivingRouteShift : 0;

        return (RouteFlags >> routeShift) & receivingRouteMask;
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

    internal int InitialEnergy
    {
        get;
    }
    internal int PairMode
    {
        get;
    }
    internal bool Condom
    {
        get; set;
    }
    internal int CycleRisk
    {
        get;
    }
    internal int RouteFlags
    {
        get; set;
    }
    internal int ContactPartMask
    {
        get; private set;
    }
    internal int ProtectionUses
    {
        get; private set;
    }
    internal bool Simulated
    {
        get; private set;
    }
    internal bool UsesEncounterAi
    {
        get; set;
    }
    internal bool HasStyle
    {
        get
        {
            return _styleCount > 0;
        }
    }

    // 0x4792A0, including the 0x4793E0 override for repeated matching preferences.
    internal int CompatibilityDelta
    {
        get
        {
            if (_matchedPreferences >= SharedPreferenceRequiredCount)
            {
                return RepeatedPreferenceCompatibilityBonus;
            }

            if (_matchedPreferences == 1)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            uint initiatorPreferenceBits = (uint)Initiator.MatchedPreferences;
            int initiatorPreferenceCount = BitOperations.PopCount(initiatorPreferenceBits);
            if (initiatorPreferenceCount >= DistinctPreferenceBonusCount)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            uint recipientPreferenceBits = (uint)Recipient.MatchedPreferences;
            int recipientPreferenceCount = BitOperations.PopCount(recipientPreferenceBits);
            if (recipientPreferenceCount >= DistinctPreferenceBonusCount)
            {
                return MultiplePreferenceCompatibilityBonus;
            }

            return (Initiator.MatchedPreferences != 0, Recipient.MatchedPreferences != 0) switch
            {
                (true, true) => BothPreferenceCompatibilityBonus,
                (true, false) or (false, true) => OnePreferenceCompatibilityBonus,
                _ => _styleCount > 0 ? AnyStyleCompatibilityBonus : 0,
            };
        }
    }

    internal bool TryFinalize()
    {
        if (_finalized)
        {
            return false;
        }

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
        var participant = isFirstOrderedParticipant == InitiatorIsFirst ? Initiator : Recipient;
        participant.StoppedInPublic = stopped;
        participant.ContinuedInPublic = !stopped;
    }

    internal bool TryRefuseStyle(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (Simulated || _finalized || (RouteFlags & RefusalExcludedRouteFlags) != 0)
        {
            return false;
        }

        var self = Initiator.Actor.IsPlayer ? Recipient : Initiator;
        var partner = self == Initiator ? Recipient : Initiator;
        if (self.Gender == 0)
        {
            return false;
        }

        bool primary = (self == Initiator) == initiatorIsPrimary;
        int part = EncounterStyle.PartsMask(style.Parts(primary));
        if ((part & (int)EncounterPart.Vaginal) == 0)
        {
            return false;
        }

        EncounterCounterKind refusal;
        switch ((EncounterStyleCategory)style.Category)
        {
            case EncounterStyleCategory.Vaginal:
            case EncounterStyleCategory.VaginalClimax:
                if (self.Actor.Virtue < 3 || self.Experienced)
                {
                    return false;
                }
                refusal = EncounterCounterKind.VaginalRefusals;
                break;
            case EncounterStyleCategory.Anal:
            case EncounterStyleCategory.AnalClimax:
                if (self.Actor.Virtue < 2 || self.AnalExperience)
                {
                    return false;
                }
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
        {
            return false;
        }

        self.Actor.Status.AddEncounterCounter(refusal, 1, partner.Actor.Seat);
        self.FirstContactRefused = true;

        return true;
    }

    internal EncounterPreviousPosition CapturePreviousPosition(EncounterStyle? style, bool initiatorIsPrimary)
    {
        return new(style, initiatorIsPrimary, style is null ? 0 : ClimaxRoleMask(style, initiatorIsPrimary));
    }

    internal void PositionMotionReady(EncounterPreviousPosition previous, EncounterStyle next, bool leavingCompletion)
    {
        if (leavingCompletion && previous.Style is { Category: >= (int)EncounterStyleCategory.CaressClimax } previousStyle)
            LeaveCompletion(previousStyle, previous.InitiatorIsPrimary, previous.ClimaxRoleMask, completed: false);

        if (next.Category < (int)EncounterStyleCategory.CaressClimax)
            EnterOrdinaryPosition();
    }

    internal void CommitRenderedPosition(EncounterStyle style, EncounterStyle? previous, bool initiatorIsPrimary, bool recordStyle)
    {
        if (recordStyle || !ReferenceEquals(previous, style))
            RecordStyle(style, initiatorIsPrimary, complete: style.Category < (int)EncounterStyleCategory.CaressClimax);
    }

    internal bool BeginRenderedEnding(EncounterStyle style, bool initiatorIsPrimary)
    {
        EnterPreClimax(style, initiatorIsPrimary, ClimaxRoleMask(style, initiatorIsPrimary));
        EndingPhase = EncounterEndingPhase.Initial;
        Finishing = true;

        return PairMode == (int)EncounterPairMode.Mixed && style.Ending == EncounterEndingOption.InternalOrOutside;
    }

    internal EncounterEndingAdvance? ObserveEndingPlayback(EncounterStyle style, bool voicesFinished, bool motionFinished)
    {
        var previous = EndingPhase;
        EncounterEndingPhase? next = previous switch
        {
            EncounterEndingPhase.Initial when voicesFinished => EncounterEndingPhase.Climax,
            EncounterEndingPhase.Climax when motionFinished && voicesFinished => EncounterEndingPhase.Recovery,
            EncounterEndingPhase.Climax when motionFinished => EncounterEndingPhase.Completion,
            EncounterEndingPhase.Completion when voicesFinished => EncounterEndingPhase.Recovery,
            EncounterEndingPhase.Initial or EncounterEndingPhase.Climax or EncounterEndingPhase.Completion or EncounterEndingPhase.Recovery => null,
            _ => throw new InvalidOperationException("Unknown encounter ending phase.")
        };
        if (next is not { } current)
            return null;

        if (previous == EncounterEndingPhase.Completion)
            CompleteRenderedRecovery(style, PlaybackRoles.InitiatorPrimary);

        EndingPhase = current;

        return new(previous, current);
    }

    internal bool UsesAutomaticOutsideFinish(EncounterStyle style)
    {
        return PairMode == (int)EncounterPairMode.Mixed && style.Ending == EncounterEndingOption.Outside;
    }

    internal void CompleteRenderedRecovery(EncounterStyle style, bool initiatorIsPrimary)
    {
        LeaveCompletion(style, initiatorIsPrimary, ClimaxRoleMask(style, initiatorIsPrimary), completed: true);
    }

    internal CampusEncounterEnding EndingForPlayer(int playerSeat)
    {
        int partner = Request.InitiatorSeat == playerSeat ? Request.RecipientSeat : Request.InitiatorSeat;
        var participant = partner == Request.InitiatorSeat ? Initiator : Recipient;

        return new(partner, participant.EndingResultCode);
    }

    private int ClimaxRoleMask(EncounterStyle style, bool initiatorIsPrimary)
    {
        var matches = CurrentPreferenceMatches(style);
        int primary = initiatorIsPrimary ? matches.Initiator : matches.Recipient;
        int secondary = initiatorIsPrimary ? matches.Recipient : matches.Initiator;

        return (primary > 0 ? 1 : 0) | (secondary > 0 ? 2 : 0);
    }

    internal void EnterOrdinaryPosition()
    {
        Initiator.ClimaxCarry = Recipient.ClimaxCarry = false;
    }

    internal void EnterPreClimax(EncounterStyle style, bool initiatorIsPrimary, int completionRoleMask)
    {
        var primary = initiatorIsPrimary ? Initiator : Recipient;
        var secondary = primary == Initiator ? Recipient : Initiator;
        Enter(primary, 1, '責');
        Enter(secondary, 2, '受');

        void Enter(Participant participant, int participantRoleBit, char marker)
        {
            participant.CompletionMarked = (completionRoleMask & participantRoleBit) != 0 && (style.ClimaxRoles.Contains(marker) || style.ClimaxRoles.Contains('両')) && participant.ClimaxCarry;
            participant.UsedClimaxCarry |= participant.CompletionMarked;
        }
    }

    internal void LeaveCompletion(EncounterStyle style, bool initiatorIsPrimary, int completionRoleMask, bool completed)
    {
        if (completed || Simulated)
        {
            return;
        }

        var primary = initiatorIsPrimary ? Initiator : Recipient;
        var secondary = primary == Initiator ? Recipient : Initiator;
        Leave(primary, 1, '責');
        Leave(secondary, 2, '受');

        void Leave(Participant participant, int participantRoleBit, char marker)
        {
            if ((completionRoleMask & participantRoleBit) != 0 && (style.ClimaxRoles.Contains(marker) || style.ClimaxRoles.Contains('両')) && !participant.CompletionMarked)
            {
                participant.ClimaxCarry = true;
            }
        }
    }

    internal void RecordStyle(
        EncounterStyle style,
        bool initiatorIsPrimary,
        int climaxMode = (int)EncounterClimaxMode.None,
        bool complete = true)
    {
        var primaryParticipant = initiatorIsPrimary ? Initiator : Recipient;
        var secondaryParticipant = primaryParticipant == Initiator ? Recipient : Initiator;
        ApplyStyle(
            style,
            primaryParticipant,
            secondaryParticipant,
            climaxMode,
            complete);
    }

    internal void CompleteClimax(EncounterStyle style, bool initiatorIsPrimary, int climaxMode = (int)EncounterClimaxMode.None)
    {
        if (_finalized || _pendingClimax != style.Id)
        {
            return;
        }

        _pendingClimax = null;
        var primaryParticipant = initiatorIsPrimary ? Initiator : Recipient;
        var secondaryParticipant = primaryParticipant == Initiator ? Recipient : Initiator;
        int firstPart = EncounterStyle.PartsMask(style.Parts(primary: true));
        int secondPart = EncounterStyle.PartsMask(style.Parts(primary: false));
        int effectiveClimaxMode = climaxMode != 0 ? climaxMode : StyleClimaxMode(style);
        // 497130 scores the outside finish after switching the current preference mask.
        if (effectiveClimaxMode == (int)EncounterClimaxMode.Outside && StyleClimaxMode(style) != (int)EncounterClimaxMode.Outside)
            RecordPreferenceMatches(primaryParticipant, secondaryParticipant, EffectivePreferenceMask(style, EncounterClimaxMode.Outside));

        RecordClimax(
            style,
            primaryParticipant,
            secondaryParticipant,
            firstPart,
            secondPart,
            effectiveClimaxMode);
    }

    private void ApplyStyle(
        EncounterStyle style,
        Participant primaryParticipant,
        Participant secondaryParticipant,
        int climaxMode,
        bool complete)
    {
        if (_finalized || !style.IsAvailableForPair(PairMode))
        {
            return;
        }

        int styleCategory = style.Category;
        int contactPartMask = styleCategory is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax ? (int)EncounterPart.Vaginal : styleCategory is (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax ? (int)EncounterPart.Anal : 0;
        ContactPartMask |= contactPartMask;
        _styleCount++;
        int firstPart = EncounterStyle.PartsMask(style.Parts(primary: true));
        int secondPart = EncounterStyle.PartsMask(style.Parts(primary: false));
        if ((firstPart & (int)EncounterPart.Oral) != 0)
        {
            primaryParticipant.PrimaryOralStyles++;
        }
        primaryParticipant.FirstExperience |= !primaryParticipant.Experienced && (primaryParticipant.Gender == 0 ? contactPartMask != 0 : (firstPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        secondaryParticipant.FirstExperience |= !secondaryParticipant.Experienced && (secondaryParticipant.Gender == 0 ? contactPartMask != 0 : (secondPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        primaryParticipant.FirstAnalExperience |= !primaryParticipant.AnalExperience && (firstPart & contactPartMask & (int)EncounterPart.Anal) != 0;
        secondaryParticipant.FirstAnalExperience |= !secondaryParticipant.AnalExperience && (secondPart & contactPartMask & (int)EncounterPart.Anal) != 0;

        bool isClimaxStyle = styleCategory is >= (int)EncounterStyleCategory.CaressClimax and <= (int)EncounterStyleCategory.AnalClimax;
        _pendingClimax = isClimaxStyle && !complete ? style.Id : null;
        int effectiveClimaxMode = isClimaxStyle ? climaxMode != 0 ? climaxMode : StyleClimaxMode(style) : 0;
        int stylePreferenceMask = EffectivePreferenceMask(style, (EncounterClimaxMode)effectiveClimaxMode);
        RecordPreferenceMatches(primaryParticipant, secondaryParticipant, stylePreferenceMask);

        if ((stylePreferenceMask & KissingPreferenceMask) != 0)
        {
            primaryParticipant.Kissed = secondaryParticipant.Kissed = true;
        }

        bool protectedVaginalContact = Condom && styleCategory is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax;
        if (protectedVaginalContact && !_protectionCounted)
        {
            ProtectionUses++;
        }

        _protectionCounted = protectedVaginalContact;
        if (isClimaxStyle && complete)
        {
            RecordClimax(
                style,
                primaryParticipant,
                secondaryParticipant,
                firstPart,
                secondPart,
                effectiveClimaxMode);
        }

        if (effectiveClimaxMode != 0)
        {
            _protectionCounted = false;
        }
    }

    private void RecordPreferenceMatches(Participant primary, Participant secondary, int stylePreferenceMask)
    {
        int primaryMatch = primary.Preferences & stylePreferenceMask;
        int secondaryMatch = secondary.Preferences & stylePreferenceMask;
        primary.MatchedPreferences |= primaryMatch;
        secondary.MatchedPreferences |= secondaryMatch;
        if ((primaryMatch & secondaryMatch) != 0)
            _matchedPreferences++;
    }

    private void RecordClimax(
        EncounterStyle style,
        Participant primaryParticipant,
        Participant secondaryParticipant,
        int firstPart,
        int secondPart,
        int climaxModeCode)
    {
        // 0x487940 applies separate marks for each eligible role and for a shared climax.
        string role = style.ClimaxRoles;
        bool primaryClimaxes = (role.Contains('責') || role.Contains('両')) && (climaxModeCode != (int)EncounterClimaxMode.Outside || primaryParticipant.Gender == 0);
        bool secondaryClimaxes = (role.Contains('受') || role.Contains('両')) && (climaxModeCode != (int)EncounterClimaxMode.Outside || secondaryParticipant.Gender == 0);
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
        {
            return;
        }

        switch ((EncounterClimaxMode)climaxModeCode)
        {
            case EncounterClimaxMode.None:
                return;
            case EncounterClimaxMode.Internal:
                RecordInternalClimax(
                    primaryParticipant,
                    secondaryParticipant,
                    firstPart,
                    secondPart);
                break;
            case EncounterClimaxMode.Outside:
                primaryParticipant.Outside++;
                secondaryParticipant.Outside++;
                break;
            default:
                return;
        }
    }

    private void RecordInternalClimax(
        Participant primaryParticipant,
        Participant secondaryParticipant,
        int firstPart,
        int secondPart)
    {
        if (PairMode == (int)EncounterPairMode.Mixed && HasParts((int)EncounterPart.Vaginal, (int)EncounterPart.Penile))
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
        else if (HasParts((int)EncounterPart.Anal, (int)EncounterPart.Penile))
        {
            primaryParticipant.Anal++;
            secondaryParticipant.Anal++;
        }
        else if (HasParts((int)EncounterPart.Oral, (int)EncounterPart.Penile))
        {
            primaryParticipant.Oral++;
            secondaryParticipant.Oral++;
        }

        bool HasParts(int receivingPartMask, int penetratingPartMask)
        {
            return primaryParticipant.Gender == 0 && (firstPart & penetratingPartMask) != 0 && (secondPart & receivingPartMask) != 0 ||
            secondaryParticipant.Gender == 0 && (secondPart & penetratingPartMask) != 0 && (firstPart & receivingPartMask) != 0;
        }
    }

    internal void Simulate(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        while (AdvanceSimulation(
            styles,
            draw) is not null)
        {
        }
    }

    internal EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        Simulated = true;
        if (_finalized || _simulationEnergy <= 0)
        {
            return null;
        }

        bool firstStyle = _styleCount == 0;
        var selected = ChooseStyle(
            styles,
            draw,
            isFirstStyle: firstStyle);
        if (selected is null)
        {
            return null;
        }

        _simulationEnergy -= Math.Max(selected.StaminaCost, MinimumSimulationCost);
        int climaxModeCode = selected.Category >= (int)EncounterStyleCategory.CaressClimax ? StyleClimaxMode(selected) : 0;
        if (selected.Ending == EncounterEndingOption.InternalOrOutside && selected.Category >= (int)EncounterStyleCategory.CaressClimax)
        {
            climaxModeCode = (int)EncounterClimaxMode.Internal + (draw() & 1);
        }

        var firstOrderedParticipant = InitiatorIsFirst ? Initiator : Recipient;
        var secondOrderedParticipant = InitiatorIsFirst ? Recipient : Initiator;
        ApplyStyle(
            selected,
            firstOrderedParticipant,
            secondOrderedParticipant,
            climaxModeCode,
            complete: true);

        return selected;
    }

    internal bool CanSelectPosition(EncounterStyle style)
    {
        return !_finalized && style.IsAvailableForPair(PairMode) && style.CompatibilityRequired <= CompatibilityBand;
    }

    private EncounterStyle? ChooseStyle(IReadOnlyList<EncounterStyle> styles, Func<int> draw, bool isFirstStyle)
    {
        int preferences = Initiator.Preferences | Recipient.Preferences;
        float preferenceWeight = Math.Clamp(_compatibility, 0, MaximumCompatibility) * (MaximumPreferenceWeight / MaximumCompatibility);
        var styleGroups = styles
            .Where(
                style => CanSelectPosition(style) &&
                (uint)style.Category < SimulationGroups.Length && (!isFirstStyle || style.Category < (int)EncounterStyleCategory.CaressClimax))
            .GroupBy(
                style => SimulationGroups[style.Category])
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(
                    style => style.StaminaCost).ToArray());
        var tickets = new[]
        {
            0,
            0,
            0,
            1,
            1,
            2
        }.Where(
            styleGroups.ContainsKey).ToArray();
        if (tickets.Length == 0)
        {
            return null;
        }

        var candidates = styleGroups[tickets[draw() % tickets.Length]];
        float candidateBonus = candidates.Length * SimulationRankBonusRate;
        float rankBonus = Math.Max(1, candidateBonus);
        float rankStep = rankBonus / candidates.Length;
        var weights = new float[candidates.Length];
        float total = 0;
        for (int candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
        {
            float preferred = (candidates[candidateIndex].AuthoredPreferenceMask & preferences) != 0 ? preferenceWeight : 0;
            float rankWeight = rankBonus - rankStep * candidateIndex;
            float candidateWeight = preferred + Math.Max(1, rankWeight);
            total += candidateWeight;
            weights[candidateIndex] = total;
        }
        float selectionThreshold = draw() / MaximumSimulationDraw * total;
        int choice = Array.FindIndex(
            weights,
            cumulativeWeight => selectionThreshold < cumulativeWeight);

        return choice < 0 ? candidates[0] : candidates[choice];
    }

    internal readonly record struct PreferenceMatches(int Initiator, int Recipient, bool Shared);

    internal PreferenceMatches CurrentPreferenceMatches(EncounterStyle style, EncounterClimaxMode? climaxMode = null)
    {
        var effectiveClimaxMode = climaxMode ?? (style.Category >= (int)EncounterStyleCategory.CaressClimax ? (EncounterClimaxMode)StyleClimaxMode(style) : EncounterClimaxMode.None);
        int stylePreferenceMask = EffectivePreferenceMask(style, effectiveClimaxMode);
        uint initiatorMatchBits = (uint)(Initiator.Preferences & stylePreferenceMask);
        uint recipientMatchBits = (uint)(Recipient.Preferences & stylePreferenceMask);

        int initiatorMatches = BitOperations.PopCount(initiatorMatchBits);
        int recipientMatches = BitOperations.PopCount(recipientMatchBits);
        bool shared = (initiatorMatchBits & recipientMatchBits) != 0;

        return new(initiatorMatches, recipientMatches, shared);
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
                stylePreferenceMask |= EncounterStyle.PartsMask(style.Parts(primary: true)) == (int)EncounterPart.Oral || EncounterStyle.PartsMask(style.Parts(primary: false)) == (int)EncounterPart.Oral ? SwallowingPreferenceMask : CreampiesPreferenceMask;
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

    private static int StyleClimaxMode(EncounterStyle style)
    {
        return style.Ending switch
        {
            EncounterEndingOption.Outside => (int)EncounterClimaxMode.Outside,
            EncounterEndingOption.InternalOrOutside => (int)EncounterClimaxMode.Internal,
            _ => (int)EncounterClimaxMode.None
        };
    }



    internal sealed class Participant(CampusSocialState.Actor actor)
    {
        internal CampusSocialState.Actor Actor { get; } = actor;
        internal bool FirstContactRefused
        {
            get; set;
        }
        internal int PrimaryOralStyles
        {
            get; set;
        }
        internal bool UsedClimaxCarry
        {
            get; set;
        }
        internal bool LiquidCovered
        {
            get; set;
        }
        internal bool ClimaxCarry
        {
            get; set;
        }
        internal bool CompletionMarked
        {
            get; set;
        }

        internal int? EndingResultCode
        {
            get; set;
        }

        internal bool StoppedInPublic
        {
            get; set;
        }
        internal bool ContinuedInPublic
        {
            get; set;
        }
        internal int Gender
        {
            get;
        } = actor.Gender;
        internal int Preferences
        {
            get; set;
        } = actor.EncounterPreferences;
        internal bool Experienced
        {
            get; set;
        } = actor.HasEncounterExperience;
        internal bool AnalExperience
        {
            get; set;
        } = actor.HasAnalExperience;
        internal int MatchedPreferences
        {
            get; set;
        }
        internal bool FirstExperience
        {
            get; set;
        }
        internal bool FirstAnalExperience
        {
            get; set;
        }
        internal bool Kissed
        {
            get; set;
        }
        internal int Climaxes
        {
            get; set;
        }
        internal int SharedClimaxes
        {
            get; set;
        }
        internal bool ClimaxOnSecondStyle
        {
            get; set;
        }
        internal int Internal
        {
            get; set;
        }
        internal int Protected
        {
            get; set;
        }
        internal int Outside
        {
            get; set;
        }
        internal int Oral
        {
            get; set;
        }
        internal int Anal
        {
            get; set;
        }
    }
}
