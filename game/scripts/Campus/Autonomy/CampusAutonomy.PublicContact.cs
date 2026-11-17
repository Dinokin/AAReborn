using Godot;

internal sealed partial class CampusAutonomy
{
    private const double PublicContactWaitLimitMilliseconds = 5000;
    private const int PublicPursuitMinimumMilliseconds = 120000;
    private const int PublicPursuitDelayChoices = 60001;
    private const int PublicContactMinimumFrameMilliseconds = 17;
    private const int PublicContactMaximumFrameMilliseconds = 50;
    private const float PublicContactTurnRateScale = .1f;

    private sealed class PublicContact(Routine initiator, int recipient, CampusAiActivity previous)
    {
        internal readonly Routine Initiator = initiator;
        internal readonly int Recipient = recipient;
        internal readonly int PreviousAction = previous.Action;
        internal readonly int PreviousState = previous.State;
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
        int action = routine.Plan.Action;
        bool publicOperation = action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or (int)CampusAction.Insult or (int)CampusAction.Fight or (int)CampusAction.AskToIgnore or >= (int)CampusAction.AskToWear and <= (int)CampusAction.InviteToEncounter or (int)CampusAction.GoAway or
            InternalConversation52Action or PromisedDateAction103 or >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction or (int)CampusAction.PublicSlap or GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction;

        return publicOperation && routine.Plan.TargetSeat.HasValue && !routine.FollowingPlayer &&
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
            routine.Stage is Stage.Acting or Stage.PlayerPrompt or Stage.ContactWaiting)
        {
            return false;
        }

        routine.PublicPursuitElapsedMilliseconds += _publicContactFrameMilliseconds;
        if (routine.PublicPursuitElapsedMilliseconds < routine.PublicPursuitLimitMilliseconds)
        {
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

        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } target ||
            IsManualPlayer(target) || routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction)
        {
            //572A40→572610 reuses an existing pair for a triple. Manual PC
            //contact retains the screen-owned prompt path.
            return BeginActivity(routine);
        }

        if (!_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var recipient))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, recipient))
        {
            return PrepareLeg(routine);
        }

        var previous = ReadAiActivity(target);
        var previousMover = _routines.GetValueOrDefault(target);
        if (previous.CanBeContacted != true || _manualInteractionSeats.Contains(target) ||
            _encounterParticipants.Contains(target) || !TryDetachContactTarget(target))
        {
            //5745E0 can reject a reached target without ending task3.
            _actors.SetMotion(
                routine.Seat,
                false,
                action: routine.Plan.Action,
                partner: target);

            return true;
        }

        var contact = new PublicContact(routine, target, previous)
        {
            PendingMover = previousMover
        };
        _publicContacts[routine] = contact;
        ProduceGreetingStartled(target);
        ClearIdleGreetingPose(target);
        ClearIdleGreetingPose(routine.Seat);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = Stage.ContactWaiting;
        //572A40 requests initiator6 and recipient5. The current initiator's
        //56E210 initializes6 now; recipient5 initializes in its own roster slot.
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target);
        global::CampusPopulation receiverActors = _actors;
        int computedSeat = routine.Seat;
        int computedRoom = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, recipient.Pose.Origin);
        receiverActors.Move(computedSeat, computedRoom, computedPose);
        if (previousMover is not null)
        {
            //15 suppresses the old task handler, not55BF20's physical pass.
            //The cached mover loses translation ownership only at5init.
            global::CampusPopulation receiverActors2 = _actors;
            int computedSeat2 = target;
            bool computedWalking = previousMover.MotionPending;
            bool computedRunning = previousMover.Running;
            int computedAction = previousMover.MotionAction;
            float computedAnimationRate = previousMover.AnimationRate * MovementScaleFor(target);
            receiverActors2.SetMotion(
                computedSeat2,
                computedWalking,
                computedRunning,
                computedAction,
                animationRate: computedAnimationRate);
        }

        return true;
    }

    private PublicContact? ContactForSeat(int seat)
    {
        return _publicContacts.Values.FirstOrDefault(
            contact =>
        contact.Initiator.Seat == seat || contact.Recipient == seat);
    }

    private bool IsPublicContactIdlePending(int seat)
    {
        return _publicContactIdle.Contains(seat) &&
        !_routines.ContainsKey(seat) && ActiveConversation(seat) is null && !_manualInteractionSeats.Contains(seat) &&
        !_encounterParticipants.Contains(seat) && !IsManualPlayer(seat);
    }

    //Called once in the shuffled actor pass, before its ordinary routine handler.
    private bool UpdatePublicContactSeat(int seat)
    {
        //A later command/controller supersedes this deferred idle request.
        //Never stop its motion, replace its ready clock, or draw another idle.
        if (_publicContactIdle.Contains(seat) && !IsPublicContactIdlePending(seat))
        {
            _publicContactIdle.Remove(seat);
        }

        if (_publicContactIdle.Remove(seat))
        {
            if (_class.Roster.ContainsKey(seat) && TryTargetLocation(seat, out _))
            {
                _actors.SetMotion(seat, false);
                _ready[seat] = _clock + IdleDelay(seat);
            }

            return true;
        }
        if (ContactForSeat(seat) is not { } contact)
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

            return UpdatePublicContactSeat(seat);
        }
        if (seat != contact.Recipient)
        {
            return true;
        }

        if (!contact.RecipientInitialized)
        {
            //56FBB0 sets74=0, retaining the old operation until43C610 chooses
            //the initiating actor's operation. Old action−1 still consumes its
            //56C6A0 draw; the new reciprocal link supplies its relationship bonus.
            var standingPlan = new NpcPlan(contact.PreviousAction, contact.Initiator.Seat, recipient.Room);
            var standing = new Routine(seat, standingPlan, false);
            float rate = AnimationRate(standing) * MovementScaleFor(seat);
            var member = _class.Roster[seat];
            contact.TurnRate = CampusMotion.TurningRate(member, rate);
            contact.TurnFrom = recipient.Pose.Basis.GetRotationQuaternion();
            contact.TurnTo = Face(recipient.Pose, actor.Pose.Origin).Basis.GetRotationQuaternion();
            contact.PendingMover = null;
            contact.RecipientInitialized = true;
            _actors.SetMotion(
                seat,
                false,
                action: contact.PreviousAction,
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

            return UpdatePublicContactSeat(seat);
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
            action: contact.Initiator.Plan.Action,
            partner: contact.Recipient);
        _actors.SetMotion(
            contact.Recipient,
            false,
            action: contact.Initiator.Plan.Action,
            partner: contact.Initiator.Seat);
        if (BeginActivity(contact.Initiator))
        {
            _publicContacts.Remove(contact.Initiator);
        }
        else
        {
            contact.ControllerStarting = false;
            TryCancelPublicContact(contact.Initiator);
            UpdatePublicContactSeat(seat);
        }

        return true;
    }

    private void AdvancePublicContactMotion(int seat)
    {
        if (ContactForSeat(seat) is not { } contact || contact.Recipient != seat)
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
                global::CampusAutonomy.Routine computedRoutine = pending;
                float computedDelta = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond) * MovementScaleFor(pending.Seat);
                AdvanceMotion(computedRoutine, computedDelta);
            }

            return;
        }
        if (contact.TurnProgress >= 1 || !TryTargetLocation(contact.Recipient, out var recipient))
        {
            return;
        }
        //556430 clamps frame milliseconds17..50, then scales turn progress.
        int milliseconds = (int)Math.Clamp(_publicContactFrameMilliseconds, PublicContactMinimumFrameMilliseconds, PublicContactMaximumFrameMilliseconds);
        float rate = contact.TurnRate * PublicContactTurnRateScale;
        float turnProgress = milliseconds * (1f / PublicContactMinimumFrameMilliseconds) * rate + contact.TurnProgress;
        contact.TurnProgress = Math.Clamp(turnProgress, 0, 1);
        global::CampusPopulation receiverActors3 = _actors;
        int computedSeat3 = contact.Recipient;
        int computedRoom2 = recipient.Room;
        global::Godot.Quaternion computedQuaternion = contact.TurnFrom.Slerp(contact.TurnTo, contact.TurnProgress);
        global::Godot.Basis computedBasis6 = new Basis(computedQuaternion);
        global::Godot.Transform3D computedPose2 = new Transform3D(
            computedBasis6, recipient.Pose.Origin);
        receiverActors3.Move(computedSeat3, computedRoom2, computedPose2);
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

        foreach (int seat in new[]
        {
            routine.Seat,
            contact.Recipient
        })
        {
            _actors.SetMotion(seat, false);
            if (_class.Roster.ContainsKey(seat))
            {
                _publicContactIdle.Add(seat);
            }
        }

        return true;
    }
}
