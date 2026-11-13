using Godot;

internal sealed record CampusEncounterInterruption(
    int ObserverSeat,
    int Action,
    int TargetSeat,
    int OtherSeat);

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _encounterParticipants = [];
    private readonly Dictionary<int, double> _encounterObservationTime = [];
    private readonly HashSet<int> _encounterIgnoredBy = [];
    private CampusEncounterRequest? _observedEncounter;
    private CampusEncounterInterruption? _activeEncounterInterruption;
    internal Func<bool>? EncounterObservationAllowed
    {
        get; set;
    }

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;
    internal event Action<CampusSpecialRemoval>? SpecialNoticeRemovalRequested;

    internal void ObserveEncounter(CampusEncounterRequest request)
    {
        _observedEncounter = request;
    }

    internal void CompleteEncounterInterruption()
    {
        if (_activeEncounterInterruption is not { } interruption)
        {
            return;
        }

        _activeEncounterInterruption = null;
        if (_routines.TryGetValue(interruption.ObserverSeat, out var routine))
        {
            Finish(routine);
        }
    }

    internal bool IsEncounterParticipant(int seat)
    {
        return _encounterParticipants.Contains(seat);
    }

    internal void ReserveEncounter(int first, int second)
    {
        _encounterParticipants.Clear();
        _encounterParticipants.Add(first);
        _encounterParticipants.Add(second);
        foreach (var routine in _routines.Values.ToArray())
        {
            if (_encounterParticipants.Contains(routine.Seat) ||
                routine.Plan.TargetSeat is { } target && _encounterParticipants.Contains(target) ||
                routine.Plan.Action is 63 or 64 or 65 && routine.Plan.AboutSeat is { } other &&
                    _encounterParticipants.Contains(other))
            {
                Finish(routine);
            }
        }

        foreach (var gathering in _gatherings.Where(
            task =>
                     task.Seats.Any(_encounterParticipants.Contains)).ToArray())
        {
            foreach (var routine in _routines.Values.Where(
                routine => routine.Gathering == gathering).ToArray())
            {
                Finish(routine);
            }

            _gatherings.Remove(gathering);
        }
    }

    internal void ReleaseEncounter()
    {
        CompleteEncounterInterruption();
        // Approaches belong to this pair, even when their dialogue has not
        // started. A replacement must not inherit the previous pair's observers.
        foreach (var routine in _routines.Values.Where(
            routine => routine.Plan.Action is 66 or 67).ToArray())
        {
            Finish(routine);
        }

        _observedEncounter = null;
        EncounterObservationAllowed = null;
        _encounterIgnoredBy.Clear();
        foreach (int seat in _encounterParticipants)
        {
            if (!IsManualPlayer(seat))
            {
                _ready[seat] = _clock + IdleDelay(seat);
            }
        }

        _encounterParticipants.Clear();
    }

    // 511240 combines the near and view-cone lists; private rooms (40..60)
    // are excluded by both original collectors, 4EB410 and 4EB5D0.
    internal static bool CanObserveEncounter(Transform3D observer, Transform3D target, bool concealed = false)
    {
        var direction = target.Origin - observer.Origin;
        float distance = direction.Length();
        if (distance <= (concealed ? 2 : 50))
        {
            return true;
        }

        if (distance > (concealed ? 18 : 180))
        {
            return false;
        }

        return observer.Basis.Z.AngleTo(direction) <= (concealed ? Mathf.Pi / 8 : Mathf.Pi / 2);
    }

    private bool PlanEncounterObservation(int observer, HashSet<int> busy)
    {
        if (_observedEncounter is not { Room: >= 0 and < 40 } request || EncounterObservationAllowed?.Invoke() == false ||
            _activeEncounterInterruption is not null ||
            !_actors.TryGetLocation(observer, out var actor) ||
            !TryTargetLocation(request.InitiatorSeat, out var first) ||
            !TryTargetLocation(request.RecipientSeat, out var second))
        {
            return false;
        }

        bool seen = actor.Room == first.Room && actor.Room == second.Room &&
            (CanObserveEncounter(actor.Pose, first.Pose) || CanObserveEncounter(actor.Pose, second.Pose));
        if (!seen)
        {
            // 51B0A0 removes a remembered pair once its actors leave perception.
            _encounterIgnoredBy.Remove(observer);

            return false;
        }
        if (_encounterIgnoredBy.Contains(observer) || _encounterObservationTime.GetValueOrDefault(observer) < 10)
        {
            return false;
        }

        var others = _actors.Seats.Where(
            seat => seat != observer &&
            _actors.TryGetLocation(seat, out var other) && other.Room == actor.Room).ToList();
        if (IsManualPlayer(_class.PlayerSeat) && observer != _class.PlayerSeat && _playerLocation().Room == actor.Room &&
            !others.Contains(_class.PlayerSeat))
        {
            others.Add(_class.PlayerSeat);
        }

        var engaged = _routines.Values.Where(
            routine => routine.Stage is
            Stage.Acting or Stage.Gathering or Stage.PlayerPrompt)
            .Select(
                routine => routine.Seat)
            .ToHashSet();
        engaged.UnionWith(_encounterParticipants);
        //590E10 row119 reads A.64!=−1.106/107 never assign that role on
        //either actor merely by storing their one-sided selected model.
        var paired = _routines.Values.Where(
            routine => routine.Plan.TargetSeat.HasValue && !IsOrdinaryLink(routine))
            .SelectMany(
                routine => new[]
                {
                    routine.Seat,
                    routine.Plan.TargetSeat!.Value
                })
            .ToHashSet();
        paired.UnionWith(_encounterParticipants);
        var weights = _social.EncounterObserverWeights(
            observer,
            request.InitiatorSeat,
            request.RecipientSeat,
            others,
            _encounterParticipants,
            engaged,
            pairedSeats: paired,
            firstForced: request.Action == 38);
        if (weights is null || weights.All(
            weight => weight == 0))
        {
            return false;
        }

        int[] operations = [21, 20, 3, 4, 19, 8, 9, 10, 11, 12, 18, 2];
        long total = 0;
        for (int index = 0; index < weights.Length; index++)
        {
            if (!EncounterObserverOperationEnabled(operations[index]))
            {
                weights[index] = 0;
            }

            total += Math.Max(0, weights[index]);
        }
        int operation = 18; // 5938D0's fallback when every weighted operation is disabled.
        if (total > 0)
        {
            double roll = Draw() / 32768.0 * total;
            for (int index = 0; index < weights.Length; index++)
            {
                roll -= Math.Max(0, weights[index]);
                if (roll < 0)
                {
                    operation = operations[index];
                    break;
                }
            }
        }
        if (operation == 18)
        {
            _encounterIgnoredBy.Add(observer);

            return false;
        }
        if (operation is not (3 or 4))
        {
            // Keep the native competing weights; joining, following and room
            // escape are separate reaction tasks, not aliases for an interruption.
            return false;
        }

        // 594D20 chooses the pair member with the weaker Love level; ties draw.
        int firstLove = _social.RelationshipLevel(observer, request.InitiatorSeat, 0);
        int secondLove = _social.RelationshipLevel(observer, request.RecipientSeat, 0);
        int target = firstLove == secondLove ? (Draw() % 2 == 0 ? request.RecipientSeat : request.InitiatorSeat)
            : firstLove > secondLove ? request.InitiatorSeat : request.RecipientSeat;
        int otherSeat = target == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;
        var plan = new NpcPlan(
            operation == 3 ? 66 : 67,
            target,
            actor.Room,
            otherSeat);
        var routine = new Routine(observer, plan, ShouldRun(observer, actor.Room, plan));
        if (!PrepareLeg(routine))
        {
            return false;
        }

        _routines[observer] = routine;
        busy.Add(observer);

        return true;
    }

    private static bool EncounterObserverOperationEnabled(int operation)
    {
        bool Setting(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (operation is 3 or 4 or 19 &&
            (Setting("disable_npc_to_pc_action") || Setting("disable_npc_to_pc_interruption")))
        {
            return false;
        }

        return !((operation is 21 or 20 or 3 && Setting("disable_intimate_actions")) ||
            (operation == 3 && Setting("disable_fighting_over_someone")) ||
            (operation is 3 or 19 && Setting("disable_sexual_acts_outside_scenes")) ||
            (operation is 21 or 10 && Setting("disable_everyone_actions")) ||
            (operation is 11 or 12 or 2 && Setting("prevent_npc_escape")));
    }

    private bool BeginEncounterInterruption(Routine routine)
    {
        if (routine.Plan.Action is not (66 or 67))
        {
            return false;
        }

        if (_observedEncounter is not { } request || _activeEncounterInterruption is not null ||
            routine.Plan.TargetSeat is not { } target || routine.Plan.AboutSeat is not { } other ||
            !((target == request.InitiatorSeat && other == request.RecipientSeat) ||
              (target == request.RecipientSeat && other == request.InitiatorSeat)) ||
            !TryTargetLocation(target, out var partner) || !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
        {
            return PrepareLeg(routine);
        }
        // 43D7F0 resolves an offscreen teacher dismissal before starting dialogue.
        // Visible player cases use 43B7B0/415B50 after the interruption finishes.
        if (SpecialNoticeRemovalRequested is not null && routine.Seat != _class.PlayerSeat &&
            target != _class.PlayerSeat && other != _class.PlayerSeat &&
            _social.CompleteTeacherDismissal(
                routine.Plan.Action,
                routine.Seat,
                target,
                other) is { } removal)
        {
            Finish(routine);
            SpecialNoticeRemovalRequested.Invoke(removal);

            return true;
        }
        routine.Stage = Stage.PlayerPrompt;
        _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target);
        _activeEncounterInterruption = new(
            routine.Seat,
            routine.Plan.Action,
            target,
            other);
        EncounterInterruptionRequested?.Invoke(_activeEncounterInterruption);

        return true;
    }
}
