using Godot;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<Gathering, int> _npcGathers = [];

    private bool IsNpcGather(Gathering gathering)
    {
        return gathering.Group is { Action: 62, PlayerResponded: false } &&
        !HasManualPlayer(gathering);
    }

    private bool ContinueNpcGather(Gathering gathering)
    {
        int phase = _npcGathers.GetValueOrDefault(gathering);
        switch (phase)
        {
            case 0:
                // 5A9CB0 calls 59DCD0 only when 5603A0 finds the caller in the PC's room.
                if (_actors.TryGetLocation(gathering.Initiator, out var caller) &&
                    caller.Room == _playerLocation().Room &&
                    _class.Roster.TryGetValue(gathering.Initiator, out var member) &&
                    CampusConversationLines.GroupLine(
                        _class,
                        member.Personality,
                        48,
                        null) is { } line)
                {
                    var voice = line.LoadVoice(member.Personality);
                    gathering.GroupSpeechUntil = _clock + Math.Max(Math.Clamp(line.Caption.Length * 0.045, 0.8, 4), voice?.GetLength() ?? 0);
                    if (voice is not null)
                    {
                        SpeechStarted?.Invoke(gathering.Initiator, caller.Room, voice);
                    }
                }
                _actors.SetMotion(
                    gathering.Initiator,
                    false,
                    action: 62,
                    gesture: CampusGesture.CallGroup);
                break;
            case 1:
                // 59D080 and request(P,0,2) hold everyone while the announcement plays.
                foreach (int seat in gathering.Seats)
                {
                    if (_routines.TryGetValue(seat, out var waiting))
                    {
                        WaitAtDestination(waiting);
                    }
                }
                // 5775D0 preserves low animation51 when the caller enters idle.
                _actors.SetMotion(
                    gathering.Initiator,
                    false,
                    action: 62,
                    gesture: CampusGesture.CallGroup);
                break;
            case 2:
                if (gathering.Invitees.Count == 0)
                {
                    if (_clock < gathering.GroupSpeechUntil)
                    {
                        return false;
                    }

                    _npcGathers.Remove(gathering);

                    return true;
                }
                break;
            case 3:
                if (_clock < gathering.GroupSpeechUntil)
                {
                    return false;
                }

                break;
            case 4:
                // Native phase4 commits 5A0BC0/5A0C10 before assigning participant routes.
                _social.BeginSocialGathering(gathering.Group!, Draw);
                gathering.WaitingToGather = false;
                foreach (int participant in gathering.Invitees)
                {
                    if (_routines.TryGetValue(participant, out var routine))
                    {
                        PrepareGatheringLeg(routine, gathering);
                    }
                }

                break;
            default:
                // 59EB90 releases the task on the following update, even during travel.
                _npcGathers.Remove(gathering);

                return true;
        }
        _npcGathers[gathering] = phase + 1;

        return false;
    }
}
