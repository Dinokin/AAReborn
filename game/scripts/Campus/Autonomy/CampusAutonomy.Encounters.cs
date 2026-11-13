using Godot;

internal sealed partial class CampusAutonomy
{
    internal int RoomOccupants(int room)
    {
        return _actors.Seats.Append(_class.PlayerSeat)
            .Distinct()
        .Count(
            seat => TryTargetLocation(seat, out var location) && location.Room == room);
    }

    private bool FinishNpcEncounterConversation(Routine routine)
    {
        if (routine.EncounterOutcome is not { Response: 1 } outcome ||
            !_actors.TryGetLocation(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetLocation(outcome.RecipientSeat, out var recipient) || initiator.Room != recipient.Room)
        {
            return false;
        }

        routine.EncounterOutcome = null;
        if (_social.GetEncounterRequest(outcome, initiator.Room) is { } encounter)
        {
            EncountersReady?.Invoke([encounter]);
        }

        if (outcome.Action != 47)
        {
            return false;
        }

        var (give, receive) = CampusMotion.Affection(47, 0, _class.Roster[outcome.RecipientSeat].Gender);
        double duration = Math.Max(_actors.GestureDuration(outcome.InitiatorSeat, give),
            _actors.GestureDuration(outcome.RecipientSeat, receive));
        if (duration <= 0)
        {
            return false;
        }

        routine.TouchPoses = (initiator.Room, initiator.Pose, recipient.Pose);
        var aligned = new Transform3D(recipient.Pose.Basis, initiator.Pose.Origin.Lerp(recipient.Pose.Origin, 0.5f));
        _actors.Move(outcome.InitiatorSeat, initiator.Room, aligned);
        _actors.Move(outcome.RecipientSeat, recipient.Room, aligned);
        _actors.SetMotion(
            outcome.InitiatorSeat,
            false,
            action: 47,
            partner: outcome.RecipientSeat,
            gesture: give);
        _actors.SetMotion(
            outcome.RecipientSeat,
            false,
            action: 47,
            partner: outcome.InitiatorSeat,
            gesture: receive);
        routine.Until = _clock + duration;

        return true;
    }

    private void RestoreNpcTouch(Routine routine)
    {
        if (routine.TouchPoses is not { } pose || routine.Plan.TargetSeat is not { } target)
        {
            return;
        }

        _actors.Move(routine.Seat, pose.Room, pose.Initiator);
        _actors.Move(target, pose.Room, pose.Recipient);
        routine.TouchPoses = null;
    }
}
