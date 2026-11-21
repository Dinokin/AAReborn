using Godot;

internal sealed partial class CampusAutonomy
{
    private const double PublicContactWaitLimitMilliseconds = 5000;
    private const int PublicPursuitMinimumMilliseconds = 120000;
    private const int PublicPursuitDelayChoices = 60001;
    private const int PublicContactMinimumFrameMilliseconds = 17;
    private const int PublicContactMaximumFrameMilliseconds = 50;
    private const float PublicContactTurnRateScale = .1f;

    private sealed class PublicContact(Routine initiator, int recipient, CampusAiActivity previousRecipientActivity)
    {
        internal readonly Routine Initiator = initiator;
        internal readonly int Recipient = recipient;
        internal readonly int RecipientPreviousActionId = previousRecipientActivity.ActionId;
        internal readonly int RecipientPreviousAiState = previousRecipientActivity.AiState;
        internal Routine? PendingMover;
        internal bool RecipientInitialized;
        internal bool ControllerStarting;
        internal double WaitMilliseconds;
        internal float TurnProgress;
        internal float TurnRate;
        internal Quaternion TurnFrom;
        internal Quaternion TurnTo;
    }

    private readonly Dictionary<Routine, PublicContact> _publicContacts = [];
    private readonly HashSet<int> _publicContactIdle = [];
    private double _publicContactFrameMilliseconds;

    //579A30 emits desired3 for these ordinary/public operations. Follow Me49
    //and reaction8 use56FF40's separate desired4 controller and clocks.
    private static bool UsesPublicContactPursuit(Routine routine)
    {
        int actionId = routine.Plan.Action;
        bool isPublicPursuitAction = actionId is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or (int)CampusAction.Insult or (int)CampusAction.Fight or (int)CampusAction.AskToIgnore or >= (int)CampusAction.AskToWear and <= (int)CampusAction.InviteToEncounter or (int)CampusAction.GoAway or
            NeverMindConversationAction or PromisedDateAction or >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction or (int)CampusAction.PublicSlap or GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction;

        return isPublicPursuitAction && routine.Plan.TargetSeat.HasValue && !routine.FollowingPlayer &&
            !routine.ObservingFight && routine.Gathering is null;
    }

    private void InitializePublicContactPursuit(Routine routine)
    {
        if (!UsesPublicContactPursuit(routine) || routine.PublicPursuitInitialized)
        {
            return;
        }
        //571F90 calls5754F0, initializes physical2, then draws this ONE clock.
        routine.PublicPursuitLimitMilliseconds = PublicPursuitMinimumMilliseconds + Draw() % PublicPursuitDelayChoices;
        routine.PublicPursuitElapsedMilliseconds = 0;
        routine.PublicPursuitInitialized = true;
    }

    private bool UpdatePublicContactPursuit(Routine routine)
    {
        if (IsEncounterGroupApproach(routine) || !UsesPublicContactPursuit(routine) || !routine.PublicPursuitInitialized ||
            routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt or RoutineStage.ContactWaiting)
        {
            return false;
        }

        routine.PublicPursuitElapsedMilliseconds += _publicContactFrameMilliseconds;
        if (routine.PublicPursuitElapsedMilliseconds < routine.PublicPursuitLimitMilliseconds)
        {
            // 575700 checks the target's current room using the pursuing actor's gender.
            bool roomBlocksPursuit = routine.Plan.TargetSeat is { } targetSeat && TryTargetLocation(targetSeat, out var target) &&
                (target.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom ||
                    !IsManualPlayer(routine.Seat) && CampusIntrusionReactionRules.WrongGenderRoom(target.Room, _class.Roster[routine.Seat].Gender));
            if (!roomBlocksPursuit)
                return false;
        }
        //572A40 tests its deadline before physical contact;573960 cancels only
        //the pursuing actor. The recipient has not been taken over yet.
        Finish(routine);

        return true;
    }

    private bool BeginContactOrActivity(Routine routine)
    {
        ConvertPromisedDateContact(routine);
        if (IsEncounterGroupApproach(routine))
        {
            return BeginEncounterGroupPairContact(routine);
        }

        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } targetSeat ||
            routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction ||
            IsManualPlayer(targetSeat) && !routine.Plan.OrdinaryGroup.HasValue)
        {
            //572A40→572610 reuses an existing pair for a triple.
            return BeginActivity(routine);
        }

        if (!_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(targetSeat, out var recipient))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, recipient))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(targetSeat))
        {
            CheckOrdinaryContact(routine, actor.Room);

            return BeginActivity(routine);
        }

        var previousRecipientActivity = ReadAiActivity(targetSeat);
        var previousMover = _routines.GetValueOrDefault(targetSeat);
        if (previousRecipientActivity.CanBeContacted != true || _manualInteractionSeats.Contains(targetSeat) ||
            _encounterParticipants.Contains(targetSeat) || !TryDetachContactTarget(targetSeat))
        {
            //5745E0 can reject a reached target without ending task3.
            _actors.SetMotion(
                routine.Seat,
                false,
                actionId: routine.Plan.Action,
                partner: targetSeat);

            return true;
        }

        CheckOrdinaryContact(routine, actor.Room);
        var contact = new PublicContact(routine, targetSeat, previousRecipientActivity)
        {
            PendingMover = previousMover
        };
        _publicContacts[routine] = contact;
        ProduceGreetingStartled(targetSeat);
        ClearIdleGreetingPose(targetSeat);
        ClearIdleGreetingPose(routine.Seat);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = RoutineStage.ContactWaiting;
        //572A40 requests initiator6 and recipient5. The current initiator's
        //56E210 initializes6 now; recipient5 initializes in its own roster slot.
        _actors.SetMotion(
            routine.Seat,
            false,
            actionId: routine.Plan.Action,
            partner: targetSeat);
        global::CampusPopulation initiatorPopulation = _actors;
        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, recipient.Pose.Origin);
        initiatorPopulation.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);
        if (previousMover is not null)
        {
            //15 suppresses the old task handler, not55BF20's physical pass.
            //The cached mover loses translation ownership only at5init.
            global::CampusPopulation pendingMoverPopulation = _actors;
            int pendingMoverSeat = targetSeat;
            bool pendingMoverWalking = previousMover.MotionPending;
            bool pendingMoverRunning = previousMover.Running;
            int pendingMoverActionId = previousMover.MotionActionId;
            float pendingMoverAnimationRate = previousMover.AnimationRate * MovementScaleFor(targetSeat);
            pendingMoverPopulation.SetMotion(
                pendingMoverSeat,
                pendingMoverWalking,
                pendingMoverRunning,
                pendingMoverActionId,
                animationRate: pendingMoverAnimationRate);
        }

        return true;
    }

    private PublicContact? ContactForSeat(int actorSeat)
    {
        return _publicContacts.Values.FirstOrDefault(
            contact =>
        contact.Initiator.Seat == actorSeat || contact.Recipient == actorSeat);
    }

    private bool IsPublicContactIdlePending(int actorSeat)
    {
        return _publicContactIdle.Contains(actorSeat) &&
        !_routines.ContainsKey(actorSeat) && ActiveConversation(actorSeat) is null && !_manualInteractionSeats.Contains(actorSeat) &&
        !_encounterParticipants.Contains(actorSeat) && !IsManualPlayer(actorSeat);
    }

    //Called once in the shuffled actor pass, before its ordinary routine handler.
    private bool UpdatePublicContactSeat(int actorSeat)
    {
        //A later command/controller supersedes this deferred idle request.
        //Never stop its motion, replace its ready clock, or draw another idle.
        if (_publicContactIdle.Contains(actorSeat) && !IsPublicContactIdlePending(actorSeat))
        {
            _publicContactIdle.Remove(actorSeat);
        }

        if (_publicContactIdle.Remove(actorSeat))
        {
            if (_class.Roster.ContainsKey(actorSeat) && TryTargetLocation(actorSeat, out _))
            {
                _actors.SetMotion(actorSeat, false);
                _ready[actorSeat] = _clock + IdleDelay(actorSeat);
            }

            return true;
        }
        if (ContactForSeat(actorSeat) is not { } contact)
        {
            return false;
        }

        if (_manualInteractionSeats.Contains(contact.Initiator.Seat) || _manualInteractionSeats.Contains(contact.Recipient) ||
            _encounterParticipants.Contains(contact.Initiator.Seat) || _encounterParticipants.Contains(contact.Recipient))
        {
            return true;
        }

        if (_routines.GetValueOrDefault(contact.Initiator.Seat) != contact.Initiator ||
            !TryTargetLocation(contact.Recipient, out var recipient) ||
            !_actors.TryGetLocation(contact.Initiator.Seat, out var actor) || actor.Room != recipient.Room)
        {
            TryCancelPublicContact(contact.Initiator);

            return UpdatePublicContactSeat(actorSeat);
        }
        if (actorSeat != contact.Recipient)
        {
            return true;
        }

        if (!contact.RecipientInitialized)
        {
            //56FBB0 sets74=0, retaining the old operation until43C610 chooses
            //the initiating actor's operation. Old action−1 still consumes its
            //56C6A0 draw; the new reciprocal link supplies its relationship bonus.
            var standingPlan = new NpcPlan(contact.RecipientPreviousActionId, contact.Initiator.Seat, recipient.Room);
            var standing = new Routine(actorSeat, standingPlan, false);
            float rate = AnimationRate(standing) * MovementScaleFor(actorSeat);
            var member = _class.Roster[actorSeat];
            contact.TurnRate = CampusMotion.TurningRate(member, rate);
            contact.TurnFrom = recipient.Pose.Basis.GetRotationQuaternion();
            contact.TurnTo = Face(recipient.Pose, actor.Pose.Origin).Basis.GetRotationQuaternion();
            contact.PendingMover = null;
            contact.RecipientInitialized = true;
            _actors.SetMotion(
                actorSeat,
                false,
                actionId: contact.RecipientPreviousActionId,
                partner: contact.Initiator.Seat,
                animationRate: rate);

            return true;
        }
        contact.WaitMilliseconds += _publicContactFrameMilliseconds;
        //56FD30 calls56FCD0 BEFORE56FE70: timeout wins over a turn that
        //completed during the same frame's preceding physical-controller pass.
        if (contact.WaitMilliseconds >= PublicContactWaitLimitMilliseconds)
        {
            TryCancelPublicContact(contact.Initiator);

            return UpdatePublicContactSeat(actorSeat);
        }
        if (!(contact.TurnProgress >= 1))
        {
            return true;
        }
        //56FD30 requests7,570E60 stands both models and sets reciprocal7,
        //then438BE0/43C0E0 owns the response/effect controller in this slot.
        contact.ControllerStarting = true;
        _actors.SetMotion(
            contact.Initiator.Seat,
            false,
            actionId: contact.Initiator.Plan.Action,
            partner: contact.Recipient);
        _actors.SetMotion(
            contact.Recipient,
            false,
            actionId: contact.Initiator.Plan.Action,
            partner: contact.Initiator.Seat);
        if (BeginActivity(contact.Initiator))
        {
            _publicContacts.Remove(contact.Initiator);
        }
        else
        {
            contact.ControllerStarting = false;
            TryCancelPublicContact(contact.Initiator);
            UpdatePublicContactSeat(actorSeat);
        }

        return true;
    }

    private void AdvancePublicContactMotion(int recipientSeat)
    {
        if (ContactForSeat(recipientSeat) is not { } contact || contact.Recipient != recipientSeat)
        {
            return;
        }

        if (_manualInteractionSeats.Contains(contact.Initiator.Seat) || _manualInteractionSeats.Contains(contact.Recipient) ||
            _encounterParticipants.Contains(contact.Initiator.Seat) || _encounterParticipants.Contains(contact.Recipient))
        {
            return;
        }

        if (!contact.RecipientInitialized)
        {
            if (contact.PendingMover is { } pending)
            {
                global::CampusAutonomy.Routine pendingMoverRoutine = pending;
                float pendingMotionDeltaSeconds = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond) * MovementScaleFor(pending.Seat);
                AdvanceMotion(pendingMoverRoutine, pendingMotionDeltaSeconds);
            }

            return;
        }
        if (contact.TurnProgress >= 1 || !TryTargetLocation(contact.Recipient, out var recipient))
        {
            return;
        }
        //556430 clamps frame milliseconds17..50, then scales turn progress.
        int clampedFrameMilliseconds = (int)Math.Clamp(_publicContactFrameMilliseconds, PublicContactMinimumFrameMilliseconds, PublicContactMaximumFrameMilliseconds);
        float rate = contact.TurnRate * PublicContactTurnRateScale;
        float turnProgress = clampedFrameMilliseconds * (1f / PublicContactMinimumFrameMilliseconds) * rate + contact.TurnProgress;
        contact.TurnProgress = Math.Clamp(turnProgress, 0, 1);
        global::CampusPopulation turningPopulation = _actors;
        int turningRecipientSeat = contact.Recipient;
        int recipientRoom = recipient.Room;
        global::Godot.Quaternion turnRotation = contact.TurnFrom.Slerp(contact.TurnTo, contact.TurnProgress);
        global::Godot.Basis turnBasis = new Basis(turnRotation);
        global::Godot.Transform3D turnPose = new Transform3D(
            turnBasis, recipient.Pose.Origin);
        turningPopulation.Move(turningRecipientSeat, recipientRoom, turnPose);
    }

    private bool TryCancelPublicContact(Routine routine)
    {
        if (!_publicContacts.Remove(routine, out var contact))
        {
            return false;
        }

        CancelEncounterGroupApproach(routine);
        if (_routines.GetValueOrDefault(routine.Seat) == routine)
        {
            _routines.Remove(routine.Seat);
        }

        foreach (int participantSeat in new[]
        {
            routine.Seat,
            contact.Recipient
        })
        {
            _actors.SetMotion(participantSeat, false);
            if (_class.Roster.ContainsKey(participantSeat))
            {
                _publicContactIdle.Add(participantSeat);
            }
        }

        return true;
    }
}
