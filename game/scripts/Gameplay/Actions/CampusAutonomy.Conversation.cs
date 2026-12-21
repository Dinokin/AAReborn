using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal enum CampusPlayerContactStatus
{
    Unavailable,
    Available,
    Interruptible
}

internal readonly record struct CampusPlayerContact(CampusPlayerContactStatus Status, int? PartnerSeat = null);

internal sealed partial class CampusAutonomy
{
    internal int? ModulePursuitTarget => _world.PlayerTravel.PursuitSeat;

    internal int? ModuleTalkAbout(int seat) => _routines.GetValueOrDefault(seat)?.Plan.AboutSeat;

    internal CampusPlayerContactStatus ReadPlayerContactStatus(int seat)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity)
            return CampusPlayerContactStatus.Unavailable;

        return activity is { ControllerTargetSeat: not null, AiState: (int)CampusAiState.ContactRecipient or (int)CampusAiState.Executing } ? CampusPlayerContactStatus.Interruptible : CampusPlayerContactStatus.Available;
    }

    internal CampusPlayerContact ResolvePlayerContact(int seat, int currentRoom)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity || activity.RoomId != currentRoom || !CanStartPlayerActivity(seat) || _routines.GetValueOrDefault(seat)?.OrdinaryLink is { PendingInitialization: true } || (activity.AiState == (int)CampusAiState.ContactPursuit && !CanReceiveOrdinaryContact(seat, activity)) || (CampusAction)activity.ActionId is CampusAction.RevealPregnancy or CampusAction.GustOfWind or CampusAction.ThreeCharacterEncounter)
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        if (activity.AiState == (int)CampusAiState.TargetTracking && activity.ControllerTargetSeat != _class.PlayerSeat && activity.LinkedPartnerSeat == NoActivitySeat && activity.ActionId != StalkAction)
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        if (activity.AiState != (int)CampusAiState.Executing)
            return new CampusPlayerContact(CampusPlayerContactStatus.Available);

        if (activity.ControllerTargetSeat is not { } partner || partner == _class.PlayerSeat || ActiveConversation(seat) is not { } routine || (CampusSocialState.IsEncounterConversation(routine.Plan.Action) && !_npcEncounters.ContainsKey(routine)))
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        CampusAiActivity partnerActivity = ReadAiActivity(partner);

        return partnerActivity is { AiState: (int)CampusAiState.Executing } && partnerActivity.RoomId == currentRoom && partnerActivity.ControllerTargetSeat == seat ? new CampusPlayerContact(CampusPlayerContactStatus.Interruptible, partner) : new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);
    }

    private CampusAiActivity? ReadPlayerContactActivity(int seat)
    {
        if (!_class.Roster.ContainsKey(seat) || _world.Location(seat) is not { } location || CampusRoomId.IsPrivateRoom(location.Room) || _social.ActorAt(seat)?.IsNpcInteractionLocked == true || IsPublicSlapRecovering(seat) || _routines.GetValueOrDefault(seat) is { AutomaticPartingDeparture: true } or { PublicReactionEscape: true } || ContactForSeat(seat) is { ControllerStarting: false })
            return null;

        CampusAiActivity activity = ReadAiActivity(seat);

        // 4E1DC0 and 5745E0 both reject the activity hold set by 59FC10.
        if (activity.PreserveActivity || activity.AiState == (int)CampusAiState.ContactInitiator || activity.HasGroupEncounterPairContext)
            return null;

        return (CampusAction)activity.ActionId switch
        {
            CampusAction.ContestConversation or CampusAction.ConversationIntervention or CampusAction.FightIntervention or CampusAction.ContestEncounter or CampusAction.EncounterObserved or CampusAction.SpecialDoorEncounter or CampusAction.PromisedDate => null,
            _ => activity
        };
    }

    private void BeginNpcContact(int seat)
    {
        if (_social.ActorAt(seat) is { IsNpcInteractionLocked: true } actor)
            actor.NpcInteractionLock = 0;
    }

    private bool BeginOrdinaryActivity(Routine routine)
    {
        NpcPlan plan = routine.Plan;

        if (_world.Location(routine.Seat) is not { } actor)
            return false;

        if (!plan.TargetSeat.HasValue && routine.Gathering is null)
        {
            if (plan.Action == PrepareForPeriodAction)
                _world.SchoolDay.Prepare(routine.Seat, actor.Room);

            // 56E980 resolves solo training when local movement completes (or
            // times out), then requests idle0. There is no extra room dwell.
            bool inMatchingTrainingRoom = plan.Action switch
            {
                SoloIntelligenceTrainingAction => actor.Room == (int)CampusRoom.Library,
                SoloStrengthTrainingAction => actor.Room == (int)CampusRoom.AthleticField,
                SoloClubTrainingAction => actor.Room == CampusSchedule.ClubRoomId(routine.Seat, _class),
                _ => false
            };

            if (inMatchingTrainingRoom)
                _social.CompleteTraining(routine.Seat, plan.Action, _draw);

            Finish(routine);

            return true;
        }

        if (plan.TargetSeat is { } targetSeat)
        {
            if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
                return false;

            if (!TryTargetLocation(targetSeat, out CampusActorLocation partner))
                return false;

            // 559330 recomputes distance against the target's current pose before the transition.
            if (!HasReachedContactTarget(routine, actor, partner))
                return PrepareLeg(routine);

            if (plan.Action is TogetherForeverAction or MurderAction)
                return BeginSpecialAttack(routine, targetSeat);

            if (plan.Action == PregnancyRevealAction)
                return BeginPregnancyReveal(routine, targetSeat);

            if (IsManualPlayer(targetSeat))
            {
                if (PlayerPrompt?.Invoke(routine.Seat, plan) != true)
                    return false;

                routine.Stage = RoutineStage.PlayerPrompt;
                BeginNpcContact(routine.Seat);
                BeginNpcContact(targetSeat);

                _world.SetMotion(routine.Seat, new CampusActorMotion(false)
                {
                    Action = plan.Action,
                    Partner = targetSeat
                });

                return true;
            }

            if (!TryDetachContactTarget(targetSeat))
                return false;

            BeginNpcContact(routine.Seat);
            BeginNpcContact(targetSeat);

            if (plan.Action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or (int)CampusAction.FollowMe or (int)CampusAction.MeetLater || CampusSocialState.IsEncounterConversation(plan.Action))
                _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);

            var conversation = new CampusConversationRequest((CampusAction)plan.Action, routine.Seat, targetSeat, plan.AboutSeat);

            var context = new CampusConversationContext(_class, _period, actor.Room, RoomOccupants(actor.Room))
            {
                MeetingRoom = plan.OrderRoom,
                FollowRoom = plan.Action == (int)CampusAction.FollowMe ? SelectFollowResponseRoom(routine.Seat, actor.Room) : null,
                DisplacedCommand = plan.DisplacedCommand
            };

            CampusSocialOutcome? outcome = _conversations.ResolveNpc(conversation, context, _draw, QueueSpeech);

            if (CampusSocialState.IsEncounterConversation(plan.Action))
                routine.EncounterOutcome = outcome;

            if (outcome is null)
                return false;

            routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;

            if (plan.Action == (int)CampusAction.FollowMe)
                routine.Plan = plan with
                {
                    OrderRoom = context.FollowRoom
                };

            routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && HasRefusal(plan.Action);
            int initiatorFacingSeat = routine.Seat;
            int initiatorRoom = actor.Room;
            Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
            _world.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
            int recipientRoom = partner.Room;
            Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
            _world.Move(targetSeat, recipientRoom, recipientFacingPose);

            _world.SetMotion(targetSeat, new CampusActorMotion(false)
            {
                Action = plan.Action,
                Partner = routine.Seat
            });
        }

        routine.Stage = RoutineStage.Acting;
        int actingSeat = routine.Seat;
        int actingAction = plan.Action;
        int actingPartnerSeat = plan.TargetSeat ?? NoActivitySeat;

        _world.SetMotion(actingSeat, new CampusActorMotion(false)
        {
            Action = actingAction,
            Partner = actingPartnerSeat
        });

        if (plan.TargetSeat.HasValue)
            PlayNextLine(routine);

        return true;

        void QueueSpeech(CampusSocialOutcome outcome)
        {
            foreach (CampusSpeechLine line in _lowTalk.Select(outcome, _class, _social))
                routine.Speech.Enqueue(line);
        }
    }
}