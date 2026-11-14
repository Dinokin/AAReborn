internal sealed partial class CampusAutonomy
{
    private const int InternalConversation52Action = (int)CampusAction.NeverMind;
    private const float InternalConversation52ContactTolerance = .01f;

    private bool BeginNormalPublicConversation52(Routine routine)
    {
        if (routine.Plan.Action != InternalConversation52Action || routine.Plan.TargetSeat is not { } target ||
            routine.Plan.AboutSeat.HasValue || _routines.GetValueOrDefault(routine.Seat) != routine)
        {
            return false;
        }

        // This executor owns only normal public pairs. Do not manufacture the
        // manual UI, scene-owned alternate 1A, or unported activity flag 32 path.
        if (IsManualPlayer(routine.Seat) || IsManualPlayer(target) || IsManualRoutineHeld(routine) ||
            _manualAiActivities.ContainsKey(routine.Seat) || _manualAiActivities.ContainsKey(target) ||
            _encounterParticipants.Contains(routine.Seat) || _encounterParticipants.Contains(target) ||
            routine.EncounterOutcome is not null || routine.Gathering is not null ||
            routine.FollowingPlayer || routine.ObservingFight || routine.TravelOnly)
        {
            return false;
        }

        if (HasConversationPartner(routine.Seat) || HasConversationPartner(target) ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner))
        {
            return false;
        }
        var actorContact = ContactForSeat(routine.Seat);
        var targetContact = ContactForSeat(target);
        if (actorContact is not null && actorContact.Initiator != routine ||
            targetContact is not null && targetContact.Initiator != routine)
        {
            return false;
        }
        if (actor.Room is < 0 or >= PublicActivityRoomLimit || partner.Room is < 0 or >= PublicActivityRoomLimit)
        {
            return false;
        }

        float distance = FlatDistance(actor.Pose.Origin, partner.Pose.Origin);
        float maximumDistance = ConversationSpacing + InternalConversation52ContactTolerance;
        if (actor.Room != partner.Room || distance > maximumDistance)
        {
            return PrepareLeg(routine);
        }
        if (!_social.CanResolveNormalPublicConversation52(routine.Seat, target) || !TryDetachContactTarget(target))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        var outcome = _social.ResolveNormalPublicConversation52(
            routine.Seat,
            target,
            Draw,
            StartController);

        return outcome is not null;

        void StartController(CampusSocialOutcome result)
        {
            routine.Accepted = false;
            routine.RefusalGesture = false;
            routine.Stage = Stage.Acting;
            routine.Points.Clear();
            routine.MotionPending = false;
            var actorPose = Face(actor.Pose, partner.Pose.Origin);
            var recipientPose = Face(partner.Pose, actor.Pose.Origin);
            _actors.Move(routine.Seat, actor.Room, actorPose);
            _actors.Move(target, partner.Room, recipientPose);
            _actors.SetMotion(
                routine.Seat,
                false,
                action: InternalConversation52Action,
                partner: target);
            _actors.SetMotion(
                target,
                false,
                action: InternalConversation52Action,
                partner: routine.Seat);

            var lines = _lowTalk.Select(result, _class, _social);
            foreach (var line in lines)
            {
                routine.Speech.Enqueue(line);
            }
            PlayNextLine(routine);
        }
    }
}
