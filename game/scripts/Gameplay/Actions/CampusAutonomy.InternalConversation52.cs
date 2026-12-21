using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NeverMindConversationAction = (int)CampusAction.NeverMind;

    private bool BeginPublicNeverMindConversation(Routine routine)
    {
        if (routine.Plan.Action != NeverMindConversationAction || routine.Plan.TargetSeat is not { } targetSeat || routine.Plan.AboutSeat.HasValue || _routines.GetValueOrDefault(routine.Seat) != routine)
            return false;

        // This executor owns only normal public pairs. Do not manufacture the
        // manual UI, scene-owned alternate 1A, or unported activity flag 32 path.
        if (IsManualPlayer(routine.Seat) || IsManualPlayer(targetSeat) || IsManualRoutineHeld(routine) || _manualAiActivities.ContainsKey(routine.Seat) || _manualAiActivities.ContainsKey(targetSeat) || _encounterParticipants.Contains(routine.Seat) || _encounterParticipants.Contains(targetSeat) || routine.EncounterOutcome is not null || routine.Gathering is not null || routine.FollowingPlayer || routine.ObservingFight || routine.TravelOnly)
            return false;

        if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat) || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner))
            return false;

        PublicContact? actorContact = ContactForSeat(routine.Seat);
        PublicContact? targetContact = ContactForSeat(targetSeat);

        if ((actorContact is not null && actorContact.Initiator != routine) || (targetContact is not null && targetContact.Initiator != routine))
            return false;

        if (actor.Room is < 0 or >= PublicActivityRoomLimit || partner.Room is < 0 or >= PublicActivityRoomLimit)
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (!_social.CanResolvePublicNeverMindConversation(routine.Seat, targetSeat) || !TryDetachContactTarget(targetSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);

        return _social.ResolvePublicNeverMindConversation(routine.Seat, targetSeat, _draw, StartController);

        void StartController(CampusSocialOutcome provisionalOutcome)
        {
            routine.Accepted = false;
            routine.RefusalGesture = false;
            routine.Stage = RoutineStage.Acting;
            routine.Points.Clear();
            routine.MotionPending = false;
            Transform3D actorPose = Face(actor.Pose, partner.Pose.Origin);
            Transform3D recipientPose = Face(partner.Pose, actor.Pose.Origin);
            _world.Move(routine.Seat, actor.Room, actorPose);
            _world.Move(targetSeat, partner.Room, recipientPose);

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = NeverMindConversationAction,
                Partner = targetSeat
            });

            _world.SetMotion(targetSeat, new CampusActorMotion(false)
            {
                Action = NeverMindConversationAction,
                Partner = routine.Seat
            });

            IEnumerable<CampusSpeechLine> lines = _lowTalk.Select(provisionalOutcome, _class, _social);

            foreach (CampusSpeechLine line in lines)
                routine.Speech.Enqueue(line);

            PlayNextLine(routine);
        }
    }
}