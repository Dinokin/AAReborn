using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private void BeginAauConversation(Routine routine, int action, int recipient)
    {
        if (_social.Modules?.HasSubscribers(AauEventId.ConversationEnded) == true)
            routine.ActiveAauConversation = new(action, recipient);
    }

    private void EndOrdinaryAauConversation(Routine routine)
    {
        if (routine.ActiveAauConversation is not { TargetSeat: { } recipient } conversation)
            return;

        routine.ActiveAauConversation = null;
        _social.Modules?.EndConversation(routine.Seat, recipient, conversation.Action, Draw);
    }

    private void BeginNpcContact(int seat)
    {
        if (_social.ActorAt(seat) is { IsNpcInteractionLocked: true } actor)
            actor.NpcInteractionLock = default;

        _social.Modules?.BeginNpcContact(seat);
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

            BeginAauConversation(routine, plan.Action, targetSeat);

            routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
            if (plan.Action == (int)CampusAction.FollowMe)
            {
                routine.Plan = plan with
                {
                    OrderRoom = context.FollowRoom
                };
            }

            routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(plan.Action);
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
