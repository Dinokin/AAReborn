using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Encounters;

internal enum EncounterEndingPhase
{
    Initial = 0,
    Climax = 1,
    Completion = 2,
    Recovery = 3
}

internal sealed record EncounterEndingAdvance(EncounterEndingPhase Current, bool ClimaxRecorded);

internal enum EncounterClimaxMode
{
    None = 0,
    Internal = 1,
    Outside = 2
}

internal readonly record struct CampusEncounterEnding(int Partner, int? Result);

internal sealed partial class CampusEncounterSession
{
    private EncounterPositionId? _pendingClimax;

    private EncounterClimaxMode? _renderedFinishMode;

    internal bool Ending { get; private set; }

    internal bool Finishing { get; private set; }

    internal EncounterEndingPhase EndingPhase { get; private set; }

    private void ReleaseEndingControls()
    {
        Finishing = false;
        ControlsLocked = false;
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
}