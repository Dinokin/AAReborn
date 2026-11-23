using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int AutomaticKissMotionAction = (int)CampusAction.Kiss;
    private const int AutomaticMaleHomeRoom = (int)CampusRoom.MaleHome;
    private const int AutomaticFemaleHomeRoom = (int)CampusRoom.FemaleHome;
    private const int GoodMorningKissAction = (int)CampusAction.GoodMorningKiss;
    private const int GoodbyeKissAction = (int)CampusAction.GoodbyeKiss;
    private const int UnpromptedKissAction = (int)CampusAction.UnpromptedKiss;
    private const int StopFollowingAction = (int)CampusAction.StopFollowing;
    private const float AutomaticPoseMidpoint = .5f;

    private bool BeginPublicAutomaticAlias(Routine routine)
    {
        if (!(routine.Plan.Action is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction or (int)CampusAction.PromisedDate || CampusSocialState.IsForcedConversation(routine.Plan.Action)) || routine.Plan.TargetSeat is not { } targetSeat)
        {
            return false;
        }

        if (IsManualPlayer(targetSeat))
        {
            bool requiresManualConversation = routine.Plan.Action == (int)CampusAction.PromisedDate || CampusSocialState.IsForcedConversation(routine.Plan.Action);

            return requiresManualConversation && BeginOrdinaryActivity(routine);
        }

        if (_world.Location(routine.Seat) is not { } actor ||
            !TryTargetLocation(targetSeat, out var partner))
        {
            return false;
        }

        if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        bool isConcernReport = routine.Plan.Action is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex;
        bool canResolve = isConcernReport
            ? routine.Plan.AboutSeat is { } subject && _social.CanResolveConcernReport(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            subject)
            : _social.CanResolveAutomaticAlias(routine.Plan.Action, routine.Seat, targetSeat);
        if (!canResolve || !TryDetachContactTarget(targetSeat))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            targetSeat,
            actor.Room,
            Draw);

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = true;
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });
        _world.SetMotion(targetSeat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });

        var resolvedOutcome = isConcernReport
            ? _social.ResolveConcernReport(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            routine.Plan.AboutSeat!.Value,
            StartController)
            : _social.ResolveAutomaticAlias(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            Draw,
            StartController);

        return resolvedOutcome is not null;

        void StartController(CampusSocialOutcome outcome)
        {
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            if (outcome.Action == (int)CampusAction.ForcedBreakUp)
                BeginAauConversation(routine, outcome.Action, targetSeat);

            _publicAffections[routine] = new(outcome, _clock)
            {
                GestureProcessed = true,
            };
            AdvancePublicAffectionVoice(routine);

            if (routine.Plan.Action == (int)CampusAction.PromisedDate || CampusSocialState.IsForcedConversation(routine.Plan.Action) && routine.Plan.Action is not (GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction))
            {
                return;
            }

            CampusAffectionGestures gestures;
            Basis facing;
            if (routine.Plan.Action == StopFollowingAction)
            {
                //43E600 reverses selector12 only for91.
                gestures = new(CampusGesture.RefusalSecond, CampusGesture.RefusalFirst);
                facing = actor.Pose.Basis;
            }
            else
            {
                var sender = _class.Roster[routine.Seat];
                int senderHeight = RosterCard.ReadCampusHeightCategory(sender.NativeCard);
                var recipient = _class.Roster[targetSeat];
                int recipientHeight = RosterCard.ReadCampusHeightCategory(recipient.NativeCard);
                int heightDifference = senderHeight - recipientHeight;
                int recipientGender = _class.Roster[targetSeat].Gender;
                gestures = CampusMotion.Affection(AutomaticKissMotionAction, heightDifference, recipientGender);
                facing = partner.Pose.Basis;
            }

            //56DAD0 copies the second model's basis and averages the positions.
            routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
            var midpoint = actor.Pose.Origin.Lerp(partner.Pose.Origin, AutomaticPoseMidpoint);
            var pose = new Transform3D(facing, midpoint);
            _world.Move(routine.Seat, actor.Room, pose);
            _world.Move(targetSeat, partner.Room, pose);
            _world.SetMotion(routine.Seat, new(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat,
                Gesture = gestures.Initiator
            });
            _world.SetMotion(targetSeat, new(false)
            {
                Action = routine.Plan.Action,
                Partner = routine.Seat,
                Gesture = gestures.Recipient
            });
        }
    }

    private void CompletePublicAffection(Routine routine)
    {
        ForgetPublicAffection(routine);

        if (routine.Plan.Action == PromisedDateAction && StartPairedActivity(routine))
            return;

        if (routine.Plan.Action != GoodbyeKissAction || routine.Plan.TargetSeat is not { } recipient)
        {
            Finish(routine);

            return;
        }

        //438D10 restores both matrices and retains85's sender role for439510.
        //The sender requests walking task2 directly, consuming no idle RNG.
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _social.RecordAutomaticParting(routine.Seat, recipient);

        int destination = AutomaticMaleHomeRoom + _class.Roster[routine.Seat].Gender;
        var departurePlan = new NpcPlan((int)CampusAction.None, null, destination);
        var departure = new Routine(routine.Seat, departurePlan, running: false)
        {
            AutomaticPartingDeparture = true,
        };
        _routines[routine.Seat] = departure;

        if (!IsManualPlayer(recipient))
        {
            _world.SetMotion(recipient, new(false));
            _ready[recipient] = _clock + IdleDelay(recipient, suppressTurn: true);
        }

        if (!PrepareLeg(departure))
        {
            departure.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(departure.Seat, new(false));
        }
    }
}
