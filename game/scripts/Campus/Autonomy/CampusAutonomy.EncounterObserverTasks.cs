internal sealed partial class CampusAutonomy
{
    private const int NativeObserverAction102 = 102;
    private const int NativeObserverAction103 = 103;
    private const int NativeObserverAction106 = 106;

    private bool DispatchEncounterObserverTask(
        int observer,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        switch ((NpcReactionToken)choice.Token)
        {
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
                return BeginPublicFightObservation(
                    observer,
                    room,
                    choice,
                    busy);
            case NpcReactionToken.Gather:
                return BeginPublicReactionGather(
                    observer,
                    room,
                    choice,
                    busy);
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
                return BeginPublicReactionEscape(
                    observer,
                    room,
                    choice,
                    busy);
            case NpcReactionToken.None:
            case NpcReactionToken.Escape:
            case NpcReactionToken.Action65:
            case NpcReactionToken.Action63:
            case NpcReactionToken.Action64:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.Action66:
            case NpcReactionToken.Action67:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                throw new ArgumentOutOfRangeException(nameof(choice));
        }
    }

    private void SummonEncounterObservers(int room, NpcReactionChoice choice, HashSet<int> busy)
    {
        const int strongestLoveLevel = 0;
        bool outgoing = choice.Token == (int)NpcReactionToken.OutgoingSummons;
        bool autoPlayer = CampusSocialRules.AdditionalFlag("pc_auto_mode");
        var candidates = new List<int>();
        if (outgoing)
        {
            foreach (int owner in new[]
            {
                choice.TargetSeat,
                choice.OtherSeat ?? NoActivitySeat
            })
            {
                if (owner < 0)
                {
                    continue;
                }

                for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
                {
                    if (seat != _class.PlayerSeat && !candidates.Contains(seat) &&
                        _class.Roster.ContainsKey(seat) && _social.RelationshipLevel(owner, seat, 0) == strongestLoveLevel)
                    {
                        candidates.Add(seat);
                    }
                }
            }
        }
        else
        {
            for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
            {
                if (seat == choice.TargetSeat || seat == choice.OtherSeat || seat == _class.PlayerSeat && !autoPlayer ||
                    !_class.Roster.ContainsKey(seat))
                {
                    continue;
                }

                if (_social.RelationshipLevel(seat, choice.TargetSeat, 0) == strongestLoveLevel ||
                    choice.OtherSeat is { } other && _social.RelationshipLevel(seat, other, 0) == strongestLoveLevel)
                {
                    candidates.Add(seat);
                }
            }
        }

        foreach (int candidate in candidates)
        {
            if (!CanSummonEncounterObserver(candidate))
            {
                continue;
            }

            _routines.Remove(candidate);
            var plan = new NpcPlan((int)CampusAction.None, null, room);
            var routine = new Routine(candidate, plan, running: true)
            {
                Stage = Stage.PendingRoute,
            };
            _social.RecordEncounterObserverSummons(candidate);

            _routines[candidate] = routine;
            busy.Add(candidate);
        }
    }

    private bool CanSummonEncounterObserver(int seat)
    {
        const int firstPrivateRoom = 40;
        const int lastPrivateRoom = 60;
        if (IsManualPlayer(seat) || !_actors.TryGetLocation(seat, out var location) ||
            location.Room is >= firstPrivateRoom and <= lastPrivateRoom || _manualInteractionSeats.Contains(seat))
        {
            return false;
        }

        var activity = ReadAiActivity(seat);
        if (activity.F79 || activity.Flag16 || activity.Flag14 || activity.Flag32 || activity.CanBeContacted == false ||
            activity.Action is NativeObserverAction102 or NativeObserverAction103)
        {
            return false;
        }

        return activity.State is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel or (int)CampusAiState.ContactPursuit ||
            activity is { State: (int)CampusAiState.NativeTask4, Action: NativeObserverAction106 } or { State: (int)CampusAiState.LookOnly, Action: NativeOperation107 };
    }
}
