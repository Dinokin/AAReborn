using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly CampusConversationActions _conversations;

    internal Func<int, NpcPlan, bool>? PlayerPrompt { get; set; }
    internal Action<int, int>? PlayerConversationApproaching { get; set; }

    internal static bool HasRefusal(int action) => action is >= (int)CampusAction.Apologize and <= (int)CampusAction.Reprimand
        or >= (int)CampusAction.GetAlongWithSomeone and <= (int)CampusAction.SpreadBadRumor
        or >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.MeetLater
        or >= (int)CampusAction.RequestMassage and <= (int)CampusAction.SkipClassSurpriseEncounter
        or (int)CampusAction.ShowUnderwear
        or >= (int)CampusAction.ExchangeItems and <= (int)CampusAction.LewdReward
        or (int)CampusAction.SpecialDoorEncounter;

    private void FacePublicPair(Routine routine, int targetSeat, CampusActorLocation actor, CampusActorLocation partner)
    {
        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);
        int recipientRoom = partner.Room;
        Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(targetSeat, recipientRoom, recipientFacingPose);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        _world.SetMotion(targetSeat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });
    }

    private Routine? ActiveConversation(int participantSeat)
    {
        foreach (Routine routine in _routines.Values)
        {
            if (routine is { Stage: RoutineStage.Acting, Plan.TargetSeat: { } partner } && (routine.Seat == participantSeat || partner == participantSeat || (routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat == participantSeat)))
                return routine;
        }

        return null;
    }

    internal bool HasConversationPartner(int participantSeat) => ActiveConversation(participantSeat) is not null;

    internal void CompleteInterruption(int participantSeat, int partner)
    {
        if (ActiveConversation(participantSeat) is { } routine && (routine.Seat == partner || routine.Plan.TargetSeat == partner))
            Finish(routine);
    }

    internal void ReleasePlayerPrompt(int actorSeat)
    {
        if (_routines.TryGetValue(actorSeat, out Routine? routine) && routine.Stage == RoutineStage.PlayerPrompt)
        {
            if (routine.Plan.Action == (int)CampusAction.GoodbyeKiss)
                CompletePublicAffection(routine);
            else
                Finish(routine);
        }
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
            CompleteSoloActivity(routine, plan.Action, actor.Room);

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

            if (plan.Action is (int)CampusAction.TogetherForever or (int)CampusAction.Murder)
                return BeginSpecialAttack(routine, targetSeat);

            if (plan.Action == (int)CampusAction.RevealPregnancy)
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

            CampusSocialOutcome? outcome = ResolveNpcConversation(routine, conversation, context);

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
    }

    private CampusSocialOutcome? ResolveNpcConversation(Routine routine, CampusConversationRequest conversation, in CampusConversationContext context)
    {
        return _conversations.ResolveNpc(conversation, context, _draw, QueueSpeech);

        void QueueSpeech(CampusSocialOutcome outcome)
        {
            QueuePublicSpeech(routine, outcome);
        }
    }
}