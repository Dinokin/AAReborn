using Godot;

internal sealed record CampusEncounterInterruption(
    int ObserverSeat,
    int Action,
    int TargetSeat,
    int OtherSeat);

internal sealed partial class CampusAutonomy
{
    private const double EncounterObservationDelaySeconds = 10;
    private const float ConcealedEncounterNearDistance = 2;
    private const float PublicEncounterNearDistance = 50;
    private const float ConcealedEncounterViewDistance = 18;
    private const float PublicEncounterViewDistance = 180;
    private const float ConcealedEncounterViewAngle = Mathf.Pi / 8;
    private const float PublicEncounterViewAngle = Mathf.Pi / 2;
    private const int FemaleEncounterGender = 1;
    private const float EncounterFallbackWeight = 1;
    private const int NativeEncounterInterruption67 = 67;
    private const int NativeIntroMotionSelector = 16;
    private static readonly float EncounterRandomUnit = BitConverter.Int32BitsToSingle(0x38000100);
    private readonly HashSet<int> _encounterParticipants = [];
    private readonly Dictionary<int, double> _encounterObservationTime = [];
    private CampusEncounterRequest? _observedEncounter;
    private CampusEncounterInterruption? _activeEncounterInterruption;
    internal Func<bool>? EncounterObservationAllowed
    {
        get; set;
    }
    internal Func<bool>? EncounterTerminalAllowed
    {
        get; set;
    }

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;
    internal event Action<CampusSpecialRemoval>? SpecialNoticeRemovalRequested;

    internal void ObserveEncounter(CampusEncounterRequest request)
    {
        _observedEncounter = request;
    }

    internal void UpdateEncounterStyle(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (_observedEncounter is not { } request)
        {
            return;
        }

        string selectorField = style.Fields[EncounterStyleSelectorColumn];
        int selector = int.Parse(selectorField, System.Globalization.CultureInfo.InvariantCulture);
        SetEncounterPairMotion(request, selector, initiatorIsPrimary);
    }

    internal void UpdateEncounterIntro(CampusEncounterRequest request, bool initiatorIsPrimary)
    {
        SetEncounterPairMotion(request, NativeIntroMotionSelector, initiatorIsPrimary);
    }

    private void SetEncounterPairMotion(CampusEncounterRequest request, int selector, bool initiatorIsPrimary)
    {
        int secondSeat = initiatorIsPrimary ? request.RecipientSeat : request.InitiatorSeat;
        int secondGender = _class.Roster[secondSeat].Gender;
        bool recipientIsPrimary = !initiatorIsPrimary;
        var firstGesture = CampusMotion.EncounterGesture(selector, initiatorIsPrimary, secondGender);
        var secondGesture = CampusMotion.EncounterGesture(selector, recipientIsPrimary, secondGender);
        _actors.SetMotion(
            request.InitiatorSeat,
            false,
            action: request.Action,
            partner: request.RecipientSeat,
            gesture: firstGesture);
        _actors.SetMotion(
            request.RecipientSeat,
            false,
            action: request.Action,
            partner: request.InitiatorSeat,
            gesture: secondGesture);
    }

    internal void CompleteEncounterInterruption()
    {
        if (DetachEncounterInterruption() is not { } interruption)
        {
            return;
        }

        _actors.SetMotion(interruption.ObserverSeat, false);
        if (!IsManualPlayer(interruption.ObserverSeat))
        {
            _ready[interruption.ObserverSeat] = _clock + IdleDelay(interruption.ObserverSeat, suppressTurn: true);
        }
    }

    private CampusEncounterInterruption? DetachEncounterInterruption()
    {
        if (_activeEncounterInterruption is not { } interruption)
        {
            return null;
        }

        _activeEncounterInterruption = null;
        if (interruption.Action != (int)CampusAction.ContestEncounter)
        {
            foreach (int seat in new[]
            {
                interruption.ObserverSeat,
                interruption.TargetSeat,
                interruption.OtherSeat
            })
            {
                _encounterRoleFlags.Remove(seat);
            }
        }

        if (_routines.TryGetValue(interruption.ObserverSeat, out var routine) && routine.Stage == Stage.PlayerPrompt &&
            routine.Plan.Action == interruption.Action && routine.Plan.TargetSeat == interruption.TargetSeat &&
            routine.Plan.AboutSeat == interruption.OtherSeat)
        {
            _routines.Remove(interruption.ObserverSeat);
            routine.Speech.Clear();
        }

        _encounterReactionActors.Remove(interruption.ObserverSeat);

        return interruption;
    }

    internal bool IsEncounterParticipant(int seat)
    {
        return _encounterParticipants.Contains(seat) || IsThreeCharacterParticipant(seat) || _npcEncounters.Values.Any(
            encounter => encounter.Session.Request.InitiatorSeat == seat || encounter.Session.Request.RecipientSeat == seat);
    }

    internal void ReserveEncounter(int first, int second)
    {
        _encounterParticipants.Clear();
        _encounterParticipants.Add(first);
        _encounterParticipants.Add(second);
        foreach (int seat in _encounterParticipants)
        {
            _encounterRoleFlags.Remove(seat);
            _encounterContinuations.Remove(seat);
        }

        foreach (var routine in _routines.Values.ToArray())
        {
            if (_encounterParticipants.Contains(routine.Seat) ||
                routine.Plan.TargetSeat is { } target && _encounterParticipants.Contains(target) ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } other &&
                    _encounterParticipants.Contains(other))
            {
                Finish(routine);
            }
        }

        foreach (var gathering in _gatherings.Where(
            task =>
                     task.Seats.Any(
                         _encounterParticipants.Contains)).ToArray())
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
        ReleaseEncounterState(assignIdle: true);
    }

    private void ReleaseEncounterState(bool assignIdle)
    {
        var interruption = DetachEncounterInterruption();
        bool threeCharacter = _threeCharacterEncounter is not null;
        // Approaches belong to this pair, even when their dialogue has not
        // started. A replacement must not inherit the previous pair's observers.
        if (assignIdle)
        {
            foreach (var routine in _routines.Values.Where(
                routine => routine.Plan.Action is (int)CampusAction.ContestEncounter or NativeEncounterInterruption67 or (int)CampusAction.JoinThreeCharacterEncounter &&
                    (routine.Plan.TargetSeat is { } target && _encounterParticipants.Contains(target) ||
                     routine.Plan.AboutSeat is { } other && _encounterParticipants.Contains(other))).ToArray())
            {
                Finish(routine);
            }
        }

        _observedEncounter = null;
        EndThreeCharacterEncounter(assignIdle);
        EncounterObservationAllowed = null;
        if (interruption is null && !threeCharacter)
        {
            foreach (int seat in _encounterParticipants)
            {
                _encounterRoleFlags.Remove(seat);
                _actors.SetMotion(seat, false);
                if (assignIdle && !IsManualPlayer(seat))
                {
                    _ready[seat] = _clock + IdleDelay(seat);
                }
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
        if (distance <= (concealed ? ConcealedEncounterNearDistance : PublicEncounterNearDistance))
        {
            return true;
        }

        if (distance > (concealed ? ConcealedEncounterViewDistance : PublicEncounterViewDistance))
        {
            return false;
        }

        return observer.Basis.Z.AngleTo(direction) <= (concealed ? ConcealedEncounterViewAngle : PublicEncounterViewAngle);
    }

    private bool PlanEncounterObservation(int observer, HashSet<int> busy)
    {
        if (IsEncounterParticipant(observer) || !_actors.TryGetLocation(observer, out var observerLocation))
        {
            return false;
        }

        double elapsed = _encounterObservationTime.GetValueOrDefault(observer) + _publicContactFrameMilliseconds / ReactionMillisecondsPerSecond;
        _encounterObservationTime[observer] = Math.Min(EncounterObservationDelaySeconds, elapsed);
        if (elapsed < EncounterObservationDelaySeconds)
        {
            return false;
        }

        var requests = _npcEncounters.Values.Select(
            encounter => encounter.Session.Request).ToList();
        if (_observedEncounter is { } manual && EncounterObservationAllowed?.Invoke() != false)
        {
            requests.Add(manual);
        }

        requests.RemoveAll(
            request => request.Room is < 0 or >= PublicActivityRoomLimit ||
                request == _observedEncounter && _activeEncounterInterruption is not null ||
                !TryTargetLocation(request.InitiatorSeat, out var first) ||
                !TryTargetLocation(request.RecipientSeat, out var second) ||
                observerLocation.Room != first.Room || observerLocation.Room != second.Room ||
                !(CanObserveEncounter(observerLocation.Pose, first.Pose) || CanObserveEncounter(observerLocation.Pose, second.Pose)) ||
                !HasVisibleEncounterMotion(request));

        var used = new bool[requests.Count];
        for (int attempt = 0; attempt < requests.Count; attempt++)
        {
            //4320E0 rebuilds and shuffles unused indices on every candidate draw.
            var unused = Enumerable.Range(0, requests.Count)
                .Where(
                    index => !used[index])
                .ToArray();
            for (int index = 1; index < unused.Length; index++)
            {
                int swap = Draw() % (index + 1);
                (unused[index], unused[swap]) = (unused[swap], unused[index]);
            }
            int selected = unused[0];
            used[selected] = true;
            var request = requests[selected];
            bool firstRemembered = _publicReactions.RemembersPair(
                observer,
                request.InitiatorSeat,
                request.RecipientSeat,
                NpcReactionCategory.Encounter);
            bool secondRemembered = _publicReactions.RemembersPair(
                observer,
                request.RecipientSeat,
                request.InitiatorSeat,
                NpcReactionCategory.Encounter);
            if (firstRemembered && secondRemembered)
            {
                continue;
            }

            //5938D0 stops at the first unremembered pair, including zero weights.
            return PlanEncounterPairObservation(observer, busy, request);
        }

        return false;
    }

    private bool HasVisibleEncounterMotion(CampusEncounterRequest request)
    {
        return ReadAiActivity(request.InitiatorSeat).Motion is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimary19 or >= (int)CampusGesture.EncounterSecondary20 and <= (int)CampusGesture.EncounterPrimary25 ||
            ReadAiActivity(request.RecipientSeat).Motion is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimary19 or >= (int)CampusGesture.EncounterSecondary20 and <= (int)CampusGesture.EncounterPrimary25;
    }

    private bool PlanEncounterPairObservation(int observer, HashSet<int> busy, CampusEncounterRequest request)
    {
        if (request.Room is < 0 or >= PublicActivityRoomLimit ||
            request == _observedEncounter && _activeEncounterInterruption is not null ||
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
            return false;
        }
        if (!HasVisibleEncounterMotion(request))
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
        var encounterSeats = _class.Roster.Keys.Where(
            IsEncounterParticipant).ToHashSet();
        engaged.UnionWith(encounterSeats);
        //590E10 row119 reads A.64!=−1.106/107 never assign that role on
        //either actor merely by storing their one-sided selected model.
        var paired = _class.Roster.Keys.Where(
            seat => ReadAiActivity(seat).Activity64 != NoEncounterObservationMode)
            .ToHashSet();
        global::CampusSocialState receiverSocial = _social;
        int computedObserver = observer;
        int computedFirst = request.InitiatorSeat;
        int computedSecond = request.RecipientSeat;
        global::System.Collections.Generic.IReadOnlyList<int> computedSameRoomOthers = others;
        global::System.Collections.Generic.IReadOnlySet<int> computedEncounterSeats = encounterSeats;
        global::System.Collections.Generic.IReadOnlySet<int> computedBusySeats = engaged;
        global::System.Collections.Generic.IReadOnlySet<int> computedPairedSeats = paired;
        bool computedPairNative32 = request.GroupAction == EncounterGroupAction;
        bool computedFirstForced = request.Action == (int)CampusAction.ForceEncounter;
        var weights = receiverSocial.EncounterObserverWeights(
            computedObserver,
            computedFirst,
            computedSecond,
            computedSameRoomOthers,
            computedEncounterSeats,
            computedBusySeats,
            pairedSeats: computedPairedSeats,
            pairNative32: computedPairNative32,
            firstForced: computedFirstForced);
        if (weights.Aggregate(
            0,
            (sum, weight) => unchecked(sum + weight)) == 0)
        {
            return false;
        }

        int[] operations = [(int)NpcReactionToken.EncounterGroup, (int)NpcReactionToken.AlternatePartner, (int)NpcReactionToken.Action66, (int)NpcReactionToken.Action67, (int)NpcReactionToken.JoinThreeCharacter, (int)NpcReactionToken.Observe, (int)NpcReactionToken.ObserveAlternate, (int)NpcReactionToken.Gather, (int)NpcReactionToken.OutgoingSummons, (int)NpcReactionToken.IncomingSummons, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape];
        float total = 0;
        bool hasChoices = false;
        for (int index = 0; index < weights.Length; index++)
        {
            if (!EncounterPairOperationEnabled(observer, operations[index], request))
            {
                weights[index] = 0;
            }

            total += weights[index];
            hasChoices |= weights[index] != 0;
        }
        bool fallback = !hasChoices;
        if (fallback)
        {
            total = EncounterFallbackWeight;
        }

        float roll = Draw() * EncounterRandomUnit * total;
        int operation = fallback ? (int)NpcReactionToken.Remember : (int)NpcReactionToken.None;
        if (!fallback)
        {
            float end = 0;
            for (int index = 0; index < weights.Length; index++)
            {
                if (weights[index] == 0)
                {
                    continue;
                }

                float start = end;
                end += weights[index];
                if (start <= roll && roll <= end)
                {
                    operation = operations[index];
                    break;
                }
            }
        }
        int target;
        if (operation == (int)NpcReactionToken.JoinThreeCharacter)
        {
            target = _class.Roster[request.InitiatorSeat].Gender == FemaleEncounterGender ? request.InitiatorSeat :
                _class.Roster[request.RecipientSeat].Gender == FemaleEncounterGender ? request.RecipientSeat : NoActivitySeat;
        }
        else
        {
            int firstLove = _social.RelationshipLevel(observer, request.InitiatorSeat, PublicReactionLoveAxis);
            int secondLove = _social.RelationshipLevel(observer, request.RecipientSeat, PublicReactionLoveAxis);
            target = firstLove == secondLove ? (Draw() % 2 == 0 ? request.RecipientSeat : request.InitiatorSeat)
                : firstLove > secondLove ? request.InitiatorSeat : request.RecipientSeat;
        }

        int otherSeat = target == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;
        if (operation is (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate)
        {
            (target, otherSeat) = (otherSeat, target);
        }

        if (target >= 0)
        {
            _social.RecordEncounterReactionPrelude(observer, target, otherSeat);
        }

        if (operation == (int)NpcReactionToken.AlternatePartner)
        {
            target = SelectEncounterAlternativePartner(observer, actor.Room);
        }
        if (operation is (int)NpcReactionToken.Action66 or (int)NpcReactionToken.Action67 or (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.AlternatePartner && target < 0)
        {
            return false;
        }
        if (operation == (int)NpcReactionToken.EncounterGroup)
        {
            target = NoActivitySeat;
        }

        var choice = new NpcReactionChoice(
            (int)NpcReactionCategory.Encounter,
            operation,
            target,
            otherSeat);
        if (operation is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons)
        {
            SummonEncounterObservers(actor.Room, choice, busy);
        }

        PrepareEncounterReaction(observer, operation);
        _social.ApplyEncounterObservation(
            operation,
            observer,
            target,
            otherSeat,
            Draw);
        _social.RecordEncounterReactionHistory(
            observer,
            operation,
            target,
            otherSeat,
            continuation: false);
        CompleteEncounterReaction(observer, operation);
        switch ((NpcReactionToken)operation)
        {
            case NpcReactionToken.Remember:
                return RememberEncounterObservation();
            case NpcReactionToken.Escape:
                return EscapeEncounterObservation();
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
                return DispatchEncounterObservationTask();
            case NpcReactionToken.EncounterGroup:
                return BeginEncounterObserverGroup();
            case NpcReactionToken.None:
            case NpcReactionToken.NoneAlternate:
                return AcceptEmptyEncounterObservation();
            case NpcReactionToken.Action66:
            case NpcReactionToken.Action67:
            case NpcReactionToken.Action65:
            case NpcReactionToken.Action63:
            case NpcReactionToken.Action64:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            default:
                return BeginEncounterObserverRoutine();
        }

        bool RememberEncounterObservation()
        {
            _publicReactions.CompletePairChoice(observer, choice);
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool EscapeEncounterObservation()
        {
            bool escaped = BeginPublicReactionEscape(
                observer,
                actor.Room,
                choice,
                busy);
            if (escaped)
            {
                _encounterObservationTime[observer] = 0;
            }

            return escaped;
        }

        bool DispatchEncounterObservationTask()
        {
            bool accepted = DispatchEncounterObserverTask(
                observer,
                actor.Room,
                choice,
                busy);
            if (accepted)
            {
                _encounterObservationTime[observer] = 0;
            }

            return accepted;
        }

        bool BeginEncounterObserverGroup()
        {
            _encounterObservationTime[observer] = 0;

            return BeginEncounterGroup(observer, actor.Room, busy);
        }

        bool AcceptEmptyEncounterObservation()
        {
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool BeginEncounterObserverRoutine()
        {
            int action = (NpcReactionToken)operation switch
            {
                NpcReactionToken.Action66 => (int)CampusAction.ContestEncounter,
                NpcReactionToken.Action67 => NativeEncounterInterruption67,
                NpcReactionToken.JoinThreeCharacter => (int)CampusAction.JoinThreeCharacterEncounter,
                NpcReactionToken.AlternatePartner => (int)CampusAction.InviteToEncounter,
                NpcReactionToken.None or NpcReactionToken.NoneAlternate or NpcReactionToken.Escape or NpcReactionToken.Action65 or NpcReactionToken.Action63 or NpcReactionToken.Action64 or NpcReactionToken.Observe or NpcReactionToken.ObserveAlternate or NpcReactionToken.Gather or NpcReactionToken.OutgoingSummons or NpcReactionToken.IncomingSummons or NpcReactionToken.SummonTeacher or NpcReactionToken.GoAway or NpcReactionToken.Insult or NpcReactionToken.Fight or NpcReactionToken.PublicSlap or NpcReactionToken.Remember or NpcReactionToken.EncounterGroup => throw new InvalidOperationException("Unknown native encounter observer operation."),
                _ => throw new InvalidOperationException("Unknown native encounter observer operation."),
            };
            var plan = new NpcPlan(
                action,
                target,
                actor.Room,
                otherSeat);
            int computedSeat = observer;
            global::NpcPlan computedPlan = plan;
            bool computedRunning = ShouldRun(observer, actor.Room, plan);
            var routine = new Routine(computedSeat, computedPlan, computedRunning);
            if (!PrepareLeg(routine))
            {
                routine.Stage = Stage.PendingRoute;
                _actors.SetMotion(observer, false);
            }

            _routines[observer] = routine;
            busy.Add(observer);
            _encounterObservationTime[observer] = 0;

            return true;
        }
    }

    private static bool EncounterObserverOperationEnabled(int operation)
    {
        bool Setting(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (operation is (int)NpcReactionToken.Action66 or (int)NpcReactionToken.Action67 or (int)NpcReactionToken.JoinThreeCharacter &&
            (Setting("disable_npc_to_pc_action") || Setting("disable_npc_to_pc_interruption")))
        {
            return false;
        }

        return EncounterGlobalOperationEnabled(operation);
    }

    private bool EncounterPairOperationEnabled(int observer, int operation, CampusEncounterRequest request)
    {
        bool playerPair = request.InitiatorSeat == _class.PlayerSeat || request.RecipientSeat == _class.PlayerSeat;
        bool autoPlayer = observer == _class.PlayerSeat && CampusSocialRules.AdditionalFlag("pc_auto_mode");
        if (operation is (int)NpcReactionToken.Action66 or (int)NpcReactionToken.Action67 or (int)NpcReactionToken.JoinThreeCharacter && !CampusIntrusionReactionRules.InteractionEnabled(
            NativePairInterruptionMode,
            playerPair,
            autoPlayer,
            CampusSocialRules.AdditionalFlag))
        {
            return false;
        }

        return EncounterGlobalOperationEnabled(operation);
    }

    private static bool EncounterGlobalOperationEnabled(int operation)
    {
        bool Setting(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        return !((operation is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.Action66 && Setting("disable_intimate_actions")) ||
            (operation == (int)NpcReactionToken.Action66 && Setting("disable_fighting_over_someone")) ||
            (operation is (int)NpcReactionToken.Action66 or (int)NpcReactionToken.JoinThreeCharacter && Setting("disable_sexual_acts_outside_scenes")) ||
            (operation is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.Gather && Setting("disable_everyone_actions")) ||
            (operation is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or (int)NpcReactionToken.Escape && Setting("prevent_npc_escape")));
    }

    private bool BeginEncounterInterruption(Routine routine)
    {
        if (routine.Plan.Action is not ((int)CampusAction.ContestEncounter or NativeEncounterInterruption67 or (int)CampusAction.JoinThreeCharacterEncounter))
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } target || routine.Plan.AboutSeat is not { } other ||
            !TryTargetLocation(target, out var partner) || !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        if (_observedEncounter is not { } request ||
            !((target == request.InitiatorSeat && other == request.RecipientSeat) ||
              (target == request.RecipientSeat && other == request.InitiatorSeat)))
        {
            return BeginPublicConversationReaction(routine);
        }

        if (_activeEncounterInterruption is not null)
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance)
        {
            return PrepareLeg(routine);
        }
        routine.Stage = Stage.PlayerPrompt;
        foreach (int seat in new[]
        {
            routine.Seat,
            target,
            other
        })
        {
            var activity = ReadAiActivity(seat);
            _encounterRoleFlags[seat] = new(activity.Flag2D, activity.Flag2E);
            _encounterReactionActors.Remove(seat);
        }

        global::CampusPopulation receiverActors = _actors;
        int computedSeat2 = routine.Seat;
        int computedRoom = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, partner.Pose.Origin);
        receiverActors.Move(computedSeat2, computedRoom, computedPose);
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
