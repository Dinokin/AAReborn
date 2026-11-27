using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal enum CampusPlayerContactStatus
{
    Unavailable,
    Available,
    Interruptible,
}

internal readonly record struct CampusPlayerContact(CampusPlayerContactStatus Status, int? PartnerSeat = null);

internal sealed partial class CampusAutonomy
{
    internal CampusPlayerContactStatus ReadPlayerContactStatus(int seat)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity)
            return CampusPlayerContactStatus.Unavailable;

        return activity.ControllerTargetSeat.HasValue && activity.AiState is (int)CampusAiState.ContactRecipient or (int)CampusAiState.Executing
            ? CampusPlayerContactStatus.Interruptible : CampusPlayerContactStatus.Available;
    }

    internal CampusPlayerContact ResolvePlayerContact(int seat, int currentRoom)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity || activity.RoomId != currentRoom ||
            !CanStartPlayerActivity(seat) ||
            _routines.GetValueOrDefault(seat)?.OrdinaryLink is { PendingInitialization: true } ||
            activity.AiState == (int)CampusAiState.ContactPursuit && !CanReceiveOrdinaryContact(seat, activity) ||
            (CampusAction)activity.ActionId is CampusAction.RevealPregnancy or CampusAction.GustOfWind or CampusAction.ThreeCharacterEncounter)
        {
            return new(CampusPlayerContactStatus.Unavailable);
        }

        if (activity.AiState == (int)CampusAiState.TargetTracking && activity.ControllerTargetSeat != _class.PlayerSeat &&
            activity.LinkedPartnerSeat == NoActivitySeat && activity.ActionId != StalkAction)
        {
            return new(CampusPlayerContactStatus.Unavailable);
        }

        if (activity.AiState != (int)CampusAiState.Executing)
            return new(CampusPlayerContactStatus.Available);

        if (activity.ControllerTargetSeat is not { } partner || partner == _class.PlayerSeat ||
            ActiveConversation(seat) is not { } routine ||
            CampusSocialState.IsEncounterConversation(routine.Plan.Action) && !_npcEncounters.ContainsKey(routine))
        {
            return new(CampusPlayerContactStatus.Unavailable);
        }

        var partnerActivity = ReadAiActivity(partner);

        return partnerActivity is { AiState: (int)CampusAiState.Executing } && partnerActivity.RoomId == currentRoom && partnerActivity.ControllerTargetSeat == seat
            ? new(CampusPlayerContactStatus.Interruptible, partner) : new(CampusPlayerContactStatus.Unavailable);
    }

    private CampusAiActivity? ReadPlayerContactActivity(int seat)
    {
        if (!_class.Roster.ContainsKey(seat) || _world.Location(seat) is not { } location || CampusRoomId.IsPrivateRoom(location.Room) ||
            _social.ActorAt(seat)?.IsNpcInteractionLocked == true || IsPublicSlapRecovering(seat) ||
            _routines.GetValueOrDefault(seat) is { AutomaticPartingDeparture: true } or { PublicReactionEscape: true } ||
            ContactForSeat(seat) is { ControllerStarting: false })
        {
            return null;
        }

        var activity = ReadAiActivity(seat);

        if (activity.AiState == (int)CampusAiState.ContactInitiator || activity.HasGroupEncounterPairContext)
            return null;

        return (CampusAction)activity.ActionId switch
        {
            CampusAction.ContestConversation or CampusAction.ConversationIntervention or CampusAction.FightIntervention or
                CampusAction.ContestEncounter or CampusAction.EncounterObserved or CampusAction.SpecialDoorEncounter or
                CampusAction.PromisedDate => null,
            _ => activity,
        };
    }

    private void BeginNpcContact(int seat)
    {
        if (_social.ActorAt(seat) is { IsNpcInteractionLocked: true } actor)
            actor.NpcInteractionLock = default;
    }

    private bool BeginOrdinaryActivity(Routine routine)
    {
        var plan = routine.Plan;
        if (_world.Location(routine.Seat) is not { } actor)
        {
            return false;
        }

        if (!plan.TargetSeat.HasValue && routine.Gathering is null)
        {
            if (plan.Action == PrepareForPeriodAction)
            {
                _world.SchoolDay.Prepare(routine.Seat, actor.Room);
            }
            // 56E980 resolves solo training when local movement completes (or
            // times out), then requests idle0. There is no extra room dwell.
            bool inMatchingTrainingRoom = plan.Action switch
            {
                SoloIntelligenceTrainingAction => actor.Room == (int)CampusRoom.Library,
                SoloStrengthTrainingAction => actor.Room == (int)CampusRoom.AthleticField,
                SoloClubTrainingAction => actor.Room == CampusSchedule.ClubRoomId(routine.Seat, _class),
                _ => false,
            };
            if (inMatchingTrainingRoom)
            {
                _social.CompleteTraining(
                    routine.Seat,
                    plan.Action,
                    Draw);
            }

            Finish(routine);

            return true;
        }
        if (plan.TargetSeat is { } targetSeat)
        {
            if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            {
                return false;
            }

            if (!TryTargetLocation(targetSeat, out var partner))
            {
                return false;
            }
            // 559330 recomputes distance against the target's current pose before the transition.
            if (!HasReachedContactTarget(routine, actor, partner))
            {
                return PrepareLeg(routine);
            }

            if (plan.Action is TogetherForeverAction or MurderAction)
            {
                return BeginSpecialAttack(routine, targetSeat);
            }
            if (plan.Action == PregnancyRevealAction)
            {
                return BeginPregnancyReveal(routine, targetSeat);
            }

            if (IsManualPlayer(targetSeat))
            {
                if (PlayerPrompt?.Invoke(routine.Seat, plan) != true)
                {
                    return false;
                }

                routine.Stage = RoutineStage.PlayerPrompt;
                BeginNpcContact(routine.Seat);
                BeginNpcContact(targetSeat);
                _world.SetMotion(routine.Seat, new(false)
                {
                    Action = plan.Action,
                    Partner = targetSeat
                });

                return true;
            }
            if (!TryDetachContactTarget(targetSeat))
            {
                return false;
            }
            BeginNpcContact(routine.Seat);
            BeginNpcContact(targetSeat);
            if (plan.Action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or (int)CampusAction.FollowMe or (int)CampusAction.MeetLater || CampusSocialState.IsEncounterConversation(plan.Action))
            {
                _social.CompletePublicMeetingContact(
                    routine.Seat,
                    targetSeat,
                    actor.Room,
                    Draw);
            }
            var conversation = new CampusConversationRequest((CampusAction)plan.Action, routine.Seat, targetSeat, plan.AboutSeat);
            var context = new CampusConversationContext(_class, _period, actor.Room, RoomOccupants(actor.Room))
            {
                MeetingRoom = plan.OrderRoom,
                FollowRoom = plan.Action == (int)CampusAction.FollowMe ? SelectFollowResponseRoom(routine.Seat, actor.Room) : null,
                DisplacedCommand = plan.DisplacedCommand
            };
            var outcome = _conversations.ResolveNpc(conversation, context, Draw, QueueSpeech);
            if (CampusSocialState.IsEncounterConversation(plan.Action))
                routine.EncounterOutcome = outcome;

            if (outcome is null)
            {
                return false;
            }

            routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
            if (plan.Action == (int)CampusAction.FollowMe)
            {
                routine.Plan = plan with
                {
                    OrderRoom = context.FollowRoom
                };
            }

            routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && HasRefusal(plan.Action);
            int initiatorFacingSeat = routine.Seat;
            int initiatorRoom = actor.Room;
            Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
            _world.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
            int recipientFacingSeat = targetSeat;
            int recipientRoom = partner.Room;
            Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
            _world.Move(recipientFacingSeat, recipientRoom, recipientFacingPose);
            _world.SetMotion(targetSeat, new(false)
            {
                Action = plan.Action,
                Partner = routine.Seat
            });
        }
        routine.Stage = RoutineStage.Acting;
        int actingSeat = routine.Seat;
        int actingAction = plan.Action;
        int actingPartnerSeat = plan.TargetSeat ?? NoActivitySeat;
        _world.SetMotion(actingSeat, new(false)
        {
            Action = actingAction,
            Partner = actingPartnerSeat
        });
        if (plan.TargetSeat.HasValue)
        {
            PlayNextLine(routine);
        }

        return true;

        void QueueSpeech(CampusSocialOutcome outcome)
        {
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }
        }
    }
}
