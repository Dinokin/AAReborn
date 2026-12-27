using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double PublicContactWaitLimitMilliseconds = 5000;
    private const int PublicPursuitMinimumMilliseconds = 120000;
    private const int PublicPursuitDelayChoices = 60001;
    private readonly PublicContact?[] _contactsBySeat = new PublicContact?[GameSession.SeatCount];
    private readonly HashSet<int> _publicContactIdle = [];
    private readonly Dictionary<Routine, PublicContact> _publicContacts = [];
    private bool _contactsChanged;
    private double _publicContactFrameMilliseconds;

    //579A30 emits desired3 for these ordinary/public operations. Follow Me49
    //and reaction8 use56FF40's separate desired4 controller and clocks.
    internal static bool IsPublicContactPursuitAction(int actionId) => actionId is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome
        or (int)CampusAction.Insult
        or (int)CampusAction.Fight
        or (int)CampusAction.AskToIgnore
        or >= (int)CampusAction.AskToWear and <= (int)CampusAction.InviteToEncounter
        or (int)CampusAction.GoAway
        or (int)CampusAction.NeverMind
        or (int)CampusAction.PromisedDate
        or >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter
        or (int)CampusAction.PublicSlap
        or (int)CampusAction.GoodMorningKiss
        or (int)CampusAction.GoodbyeKiss
        or (int)CampusAction.UnpromptedKiss
        or (int)CampusAction.StopFollowing;

    private static bool UsesPublicContactPursuit(Routine routine) => IsPublicContactPursuitAction(routine.Plan.Action) && routine.Plan.TargetSeat.HasValue && !routine.FollowingPlayer && !routine.ObservingFight && routine.Gathering is null;

    private void InitializePublicContactPursuit(Routine routine)
    {
        if (UsesPublicContactPursuit(routine))
            StartPursuitTimer(routine);
    }

    private void StartPursuitTimer(Routine routine)
    {
        if (routine.PublicPursuitInitialized)
            return;

        //571F90 calls5754F0, initializes physical2, then draws this ONE clock.
        routine.PublicPursuitLimitMilliseconds = PublicPursuitMinimumMilliseconds + _draw() % PublicPursuitDelayChoices;
        routine.PublicPursuitElapsedMilliseconds = 0;
        routine.PublicPursuitInitialized = true;
    }

    private bool UpdatePublicContactPursuit(Routine routine)
    {
        if (IsEncounterGroupApproach(routine) || !UsesPublicContactPursuit(routine) || !routine.PublicPursuitInitialized || routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt or RoutineStage.ContactWaiting)
            return false;

        routine.PublicPursuitElapsedMilliseconds += _publicContactFrameMilliseconds;

        if (routine.PublicPursuitElapsedMilliseconds < routine.PublicPursuitLimitMilliseconds)
        {
            // 575700 checks the target's current room using the pursuing actor's gender.
            bool roomBlocksPursuit = routine.Plan.TargetSeat is { } targetSeat && TryTargetLocation(targetSeat, out CampusActorLocation target) && (CampusRoomId.IsPrivateRoom(target.Room) || (!IsManualPlayer(routine.Seat) && CampusRoomRules.WrongGenderRoom(target.Room, _class.Roster[routine.Seat].Gender)));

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
            return BeginEncounterGroupPairContact(routine);

        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } targetSeat || routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter)
            //572A40→572610 reuses an existing pair for a triple.
            return BeginActivity(routine);

        if (_world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation recipient))
            return false;

        if (!HasReachedContactTarget(routine, actor, recipient))
            return PrepareLeg(routine);

        CampusAiActivity previousRecipientActivity = ReadAiActivity(targetSeat);

        // DEVIATION: original can buffer a retry after 5745E0 rejects contact; now the NPC returns to idle. Reason: use the existing pursuit cleanup for blocked conversations.
        if (_manualInteractionSeats.Contains(targetSeat) ||
            previousRecipientActivity is
            {
                AiState: (int)CampusAiState.ContactRecipient or (int)CampusAiState.ContactInitiator or (int)CampusAiState.Executing,
                PartnerSeat: not null,
                IsEncounterActive: false
            })
            return false;

        if (IsManualPlayer(targetSeat))
        {
            CheckOrdinaryContact(routine, actor.Room);

            return BeginActivity(routine);
        }

        Routine? previousMover = _routines.GetValueOrDefault(targetSeat);
        // Priority reaction commands lack an ordinary selection group and keep their own admission rules.
        bool recipientAvailable = routine.Plan.OrdinaryGroup.HasValue ? CanReceiveOrdinaryContact(targetSeat, previousRecipientActivity) : previousRecipientActivity.CanBeContacted == true;

        if (!recipientAvailable || _encounterParticipants.Contains(targetSeat))
        {
            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat
            });

            return true;
        }

        _routines.Remove(targetSeat);
        CheckOrdinaryContact(routine, actor.Room);

        var contact = new PublicContact(routine, targetSeat, previousRecipientActivity)
        {
            PendingMover = previousMover
        };

        _contactsChanged = true;
        _publicContacts[routine] = contact;
        ProduceGreetingStartled(targetSeat);
        ClearIdleGreetingPose(targetSeat);
        ClearIdleGreetingPose(routine.Seat);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = RoutineStage.ContactWaiting;

        //572A40 requests initiator6 and recipient5. The current initiator's
        //56E210 initializes6 now; recipient5 initializes in its own roster slot.
        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        Transform3D initiatorFacingPose = Face(actor.Pose, recipient.Pose.Origin);
        _world.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);

        if (previousMover is not null)
        {
            if (previousRecipientActivity.AiState == (int)CampusAiState.ContactPursuit)
            {
                // The old physical mover reads the replacement target before the recipient initializes task 5.
                previousMover.Plan = previousMover.Plan with
                {
                    TargetSeat = routine.Seat
                };

                previousMover.Stage = RoutineStage.Approach;
                previousMover.Points.Clear();
            }

            //15 suppresses the old task handler, not55BF20's physical pass.
            //The cached mover loses translation ownership only at5init.
            bool pendingMoverWalking = previousMover.MotionPending;
            bool pendingMoverRunning = previousMover.Running;
            int pendingMoverActionId = previousMover.MotionActionId;
            float pendingMoverAnimationRate = previousMover.AnimationRate * MovementScaleFor(targetSeat);

            _world.SetMotion(targetSeat, new CampusActorMotion(pendingMoverWalking, pendingMoverRunning)
            {
                Action = pendingMoverActionId,
                Rate = pendingMoverAnimationRate
            });
        }

        return true;
    }

    private CampusAiActivity ReadContactActivity(PublicContact contact, int seat, int action, bool group)
    {
        bool receiver = seat == contact.Recipient;
        int partner = receiver ? contact.Initiator.Seat : contact.Recipient;
        int state = contact.ControllerStarting ? (int)CampusAiState.Executing : receiver ? contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.RecipientPreviousAiState : (int)CampusAiState.ContactInitiator;
        int activeAction = receiver && !contact.ControllerStarting ? contact.RecipientPreviousActionId : action;

        return new CampusAiActivity(state, activeAction, partner, partner, _world.NativeGesture(seat), CanBeContacted: false, HasGroupEncounterPairContext: group);
    }

    private PublicContact? ContactForSeat(int actorSeat)
    {
        if (_contactsChanged)
        {
            Array.Clear(_contactsBySeat);

            foreach (PublicContact contact in _publicContacts.Values)
            {
                _contactsBySeat[contact.Initiator.Seat] ??= contact;
                _contactsBySeat[contact.Recipient] ??= contact;
            }

            _contactsChanged = false;
        }

        return (uint)actorSeat < _contactsBySeat.Length ? _contactsBySeat[actorSeat] : null;
    }

    private bool IsPublicContactIdlePending(int actorSeat) => _publicContactIdle.Contains(actorSeat) && CanApplyPublicContactIdle(actorSeat);

    private bool CanApplyPublicContactIdle(int actorSeat) => !_routines.ContainsKey(actorSeat) && ActiveConversation(actorSeat) is null && !_manualInteractionSeats.Contains(actorSeat) && !_encounterParticipants.Contains(actorSeat) && !IsManualPlayer(actorSeat);

    //Called once in the shuffled actor pass, before its ordinary routine handler.
    private bool UpdatePublicContactSeat(int actorSeat)
    {
        //A later command/controller supersedes this deferred idle request.
        //Never stop its motion, replace its ready clock, or draw another idle.
        if (_publicContactIdle.Remove(actorSeat) && CanApplyPublicContactIdle(actorSeat))
        {
            if (_class.Roster.ContainsKey(actorSeat) && TryTargetLocation(actorSeat, out _))
            {
                _world.SetMotion(actorSeat, new CampusActorMotion(false));
                _ready[actorSeat] = Clock + IdleDelay(actorSeat);
            }

            return true;
        }

        if (ContactForSeat(actorSeat) is not { } contact)
            return false;

        if (_manualInteractionSeats.Contains(contact.Initiator.Seat) || _manualInteractionSeats.Contains(contact.Recipient) || _encounterParticipants.Contains(contact.Initiator.Seat) || _encounterParticipants.Contains(contact.Recipient))
            return true;

        if (_routines.GetValueOrDefault(contact.Initiator.Seat) != contact.Initiator || !TryTargetLocation(contact.Recipient, out CampusActorLocation recipient) || _world.Location(contact.Initiator.Seat) is not { } actor || actor.Room != recipient.Room)
        {
            TryCancelPublicContact(contact.Initiator);

            return UpdatePublicContactSeat(actorSeat);
        }

        if (actorSeat != contact.Recipient)
            return true;

        if (!contact.RecipientInitialized)
        {
            //56FBB0 sets74=0, retaining the old operation until43C610 chooses
            //the initiating actor's operation. Old action−1 still consumes its
            //56C6A0 draw; the new reciprocal link supplies its relationship bonus.
            var standingPlan = new NpcPlan(contact.RecipientPreviousActionId, contact.Initiator.Seat, recipient.Room);
            var standing = new Routine(actorSeat, standingPlan, false);
            float rate = AnimationRate(standing) * MovementScaleFor(actorSeat);
            RosterMember member = _class.Roster[actorSeat];
            contact.TurnRate = _world.TurningRate(member, rate);
            contact.TurnFrom = recipient.Pose.Basis.GetRotationQuaternion();
            contact.TurnTo = Face(recipient.Pose, actor.Pose.Origin).Basis.GetRotationQuaternion();
            contact.PendingMover = null;
            contact.RecipientInitialized = true;

            _world.SetMotion(actorSeat, new CampusActorMotion(true)
            {
                Action = contact.RecipientPreviousActionId,
                Partner = contact.Initiator.Seat,
                Rate = rate
            });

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
            return true;

        //56FD30 requests7,570E60 stands both models and sets reciprocal7,
        //then438BE0/43C0E0 owns the response/effect controller in this slot.
        contact.ControllerStarting = true;

        _world.SetMotion(contact.Initiator.Seat, new CampusActorMotion(false)
        {
            Action = contact.Initiator.Plan.Action,
            Partner = contact.Recipient
        });

        _world.SetMotion(contact.Recipient, new CampusActorMotion(false)
        {
            Action = contact.Initiator.Plan.Action,
            Partner = contact.Initiator.Seat
        });

        if (BeginActivity(contact.Initiator))
        {
            _contactsChanged = true;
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
            return;

        if (_manualInteractionSeats.Contains(contact.Initiator.Seat) || _manualInteractionSeats.Contains(contact.Recipient) || _encounterParticipants.Contains(contact.Initiator.Seat) || _encounterParticipants.Contains(contact.Recipient))
            return;

        if (!contact.RecipientInitialized)
        {
            if (contact.PendingMover is { } pending)
            {
                float pendingMotionDeltaSeconds = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond) * MovementScaleFor(pending.Seat);
                AdvanceMotion(pending, pendingMotionDeltaSeconds);
            }

            return;
        }

        if (contact.TurnProgress >= 1 || !TryTargetLocation(contact.Recipient, out CampusActorLocation recipient))
            return;

        //556430 clamps frame milliseconds17..50, then scales turn progress.
        var motion = new NativePlayback.Turn(contact.TurnFrom, contact.TurnTo, contact.TurnProgress, contact.TurnRate);
        motion.Advance(_publicContactFrameMilliseconds);
        contact.TurnProgress = motion.Progress;
        _world.Move(contact.Recipient, recipient.Room, new Transform3D(motion.Orientation, recipient.Pose.Origin));
    }

    private bool TryCancelPublicContact(Routine routine)
    {
        if (!_publicContacts.Remove(routine, out PublicContact? contact))
            return false;

        _contactsChanged = true;

        CancelEncounterGroupApproach(routine);

        if (_routines.GetValueOrDefault(routine.Seat) == routine)
            _routines.Remove(routine.Seat);

        foreach (int participantSeat in new[]
        {
            routine.Seat, contact.Recipient
        })
        {
            _world.SetMotion(participantSeat, new CampusActorMotion(false));

            if (_class.Roster.ContainsKey(participantSeat))
                _publicContactIdle.Add(participantSeat);
        }

        return true;
    }

    private sealed class PublicContact(Routine initiator, int recipient, CampusAiActivity previousRecipientActivity)
    {
        internal readonly Routine Initiator = initiator;
        internal readonly int Recipient = recipient;
        internal readonly int RecipientPreviousActionId = previousRecipientActivity.ActionId;
        internal readonly int RecipientPreviousAiState = previousRecipientActivity.AiState;
        internal bool ControllerStarting;
        internal Routine? PendingMover;
        internal bool RecipientInitialized;
        internal Quaternion TurnFrom;
        internal float TurnProgress;
        internal float TurnRate;
        internal Quaternion TurnTo;
        internal double WaitMilliseconds;
    }
}