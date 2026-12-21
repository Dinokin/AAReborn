using System.Runtime.CompilerServices;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int TouchEncounterSelector = 15;
    private const int FirstPairedEncounterSelector = 16;
    private const int FirstBothEyesClosedStyle = 19;
    private const int LastBothEyesClosedStyle = 24;

    private const double EncounterObservationDelaySeconds = 10;
    private const float ConcealedEncounterNearDistance = 2;
    private const float PublicEncounterNearDistance = 50;
    private const float ConcealedEncounterViewDistance = 18;
    private const float PublicEncounterViewDistance = 180;
    private const float ConcealedEncounterViewAngle = Mathf.Pi / 8;
    private const float PublicEncounterViewAngle = Mathf.Pi / 2;
    private const int FemaleEncounterGender = 1;
    private const int StopEncounterAction = 67;

    private const int NativeIntroMotionSelector = 16;

    private static readonly CampusGesture[,] EncounterGestures =
    {
        {
            CampusGesture.HugGive, CampusGesture.HugReceive
        },
        {
            CampusGesture.HeadPatGive, CampusGesture.HeadPatReceive
        },
        {
            CampusGesture.TouchFemaleGive, CampusGesture.TouchFemaleReceive
        },
        {
            CampusGesture.EncounterPrimarySelector19, CampusGesture.EncounterSecondarySelector19
        },
        {
            CampusGesture.EncounterPrimarySelector20, CampusGesture.EncounterSecondarySelector20
        },
        {
            CampusGesture.EncounterPrimarySelector21, CampusGesture.EncounterSecondarySelector21
        },
        {
            CampusGesture.EncounterPrimarySelector22, CampusGesture.EncounterSecondarySelector22
        },
        {
            CampusGesture.EncounterPrimarySelector23, CampusGesture.EncounterSecondarySelector23
        },
        {
            CampusGesture.EncounterPrimarySelector24, CampusGesture.EncounterSecondarySelector24
        },
        {
            CampusGesture.EncounterPrimarySelector25, CampusGesture.EncounterSecondarySelector25
        }
    };

    private readonly Dictionary<int, double> _encounterObservationTime = [];
    private readonly HashSet<int> _encounterParticipants = [];
    private CampusEncounterInterruption? _activeEncounterInterruption;
    private CampusEncounterRequest? _observedEncounter;

    private RenderedEncounterPose? _renderedEncounterPose;
    internal int? EncounterInterruptionObserverSeat => _activeEncounterInterruption?.ObserverSeat;
    internal Func<bool>? EncounterObservationAllowed { get; set; }
    internal Func<bool>? EncounterTerminalAllowed { get; set; }

    // 56D5E0 maps H_Style's selector to two distinct native gesture IDs.
    internal static CampusGesture? EncounterGesture(int selector, bool playsFirstClip, int secondGender)
    {
        if (selector == TouchEncounterSelector)
            return secondGender == 0 ? playsFirstClip ? CampusGesture.TouchMaleGive : CampusGesture.TouchMaleReceive : playsFirstClip ? CampusGesture.TouchFemaleGive : CampusGesture.TouchFemaleReceive;

        int gesturePairIndex = selector - FirstPairedEncounterSelector;

        return (uint)gesturePairIndex < EncounterGestures.GetLength(0) ? EncounterGestures[gesturePairIndex, playsFirstClip ? 0 : 1] : null;
    }

    private static CampusEyeExpression EncounterEyes(int selector, bool playsFirstClip)
    {
        if (selector < TouchEncounterSelector || selector >= FirstPairedEncounterSelector + EncounterGestures.GetLength(0))
            return CampusEyeExpression.Neutral;

        return !playsFirstClip || selector is FirstPairedEncounterSelector or >= FirstBothEyesClosedStyle and <= LastBothEyesClosedStyle ? CampusEyeExpression.Closed : CampusEyeExpression.Neutral;
    }

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;
    internal event Action<CampusSpecialRemoval>? SpecialNoticeRemovalRequested;

    internal void ObserveEncounter(CampusEncounterRequest request)
    {
        _observedEncounter = request;
    }

    internal bool IsEncounterWatched()
    {
        if (_observedEncounter is not { EncounterRoom: >= 0 and < PublicActivityRoomLimit } request)
            return false;

        foreach (int seat in _class.Roster.Keys)
        {
            if (TryTargetLocation(seat, out CampusActorLocation observer) && observer.Room == request.EncounterRoom && !IsEncounterParticipant(seat) && CanObserveEncounterRequest(observer, request))
                return true;
        }

        return false;
    }

    internal void UpdateEncounterStyle(CampusEncounterRequest request, EncounterStyle style, bool initiatorPlaysFirstClip)
    {
        SetEncounterPairMotion(request, style.MotionVoiceSelector, initiatorPlaysFirstClip);
    }

    internal void UpdateEncounterIntro(CampusEncounterRequest request, bool initiatorPlaysFirstClip)
    {
        SetEncounterPairMotion(request, NativeIntroMotionSelector, initiatorPlaysFirstClip);
    }

    private void SetEncounterPairMotion(CampusEncounterRequest request, int selector, bool initiatorPlaysFirstClip)
    {
        int secondSeat = initiatorPlaysFirstClip ? request.RecipientSeat : request.InitiatorSeat;
        int secondGender = _class.Roster[secondSeat].Gender;

        _world.SetMotion(request.InitiatorSeat, new CampusActorMotion(false)
        {
            Action = request.ActionId,
            Partner = request.RecipientSeat,
            Gesture = EncounterGesture(selector, initiatorPlaysFirstClip, secondGender),
            EyeExpression = EncounterEyes(selector, initiatorPlaysFirstClip)
        });

        _world.SetMotion(request.RecipientSeat, new CampusActorMotion(false)
        {
            Action = request.ActionId,
            Partner = request.InitiatorSeat,
            Gesture = EncounterGesture(selector, !initiatorPlaysFirstClip, secondGender),
            EyeExpression = EncounterEyes(selector, !initiatorPlaysFirstClip)
        });
    }

    internal void CompleteEncounterInterruption()
    {
        if (DetachEncounterInterruption() is not { } interruption)
            return;

        _world.SetMotion(interruption.ObserverSeat, new CampusActorMotion(false));

        if (!IsManualPlayer(interruption.ObserverSeat))
            _ready[interruption.ObserverSeat] = Clock + IdleDelay(interruption.ObserverSeat, suppressTurn: true);
    }

    private CampusEncounterInterruption? DetachEncounterInterruption()
    {
        if (_activeEncounterInterruption is not { } interruption)
            return null;

        _activeEncounterInterruption = null;

        if (interruption.ActionId != (int)CampusAction.ContestEncounter)
            foreach (int participantSeat in new[]
            {
                interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat
            })
                _encounterRoleFlags.Remove(participantSeat);

        if (_routines.TryGetValue(interruption.ObserverSeat, out Routine? routine) && routine.Stage == RoutineStage.PlayerPrompt && routine.Plan.Action == interruption.ActionId && routine.Plan.TargetSeat == interruption.TargetSeat && routine.Plan.AboutSeat == interruption.OtherSeat)
        {
            _routines.Remove(interruption.ObserverSeat);
            routine.Speech.Clear();
        }

        _encounterReactionActors.Remove(interruption.ObserverSeat);

        return interruption;
    }

    internal bool IsEncounterParticipant(int participantSeat)
    {
        if (_encounterParticipants.Contains(participantSeat) || IsThreeCharacterParticipant(participantSeat))
            return true;

        foreach (NpcEncounterState encounter in _npcEncounters.Values)
        {
            if (encounter.Session.Request.Includes(participantSeat))
                return true;
        }

        return false;
    }

    internal void StageRenderedEncounter(CampusEncounterRequest request)
    {
        ReserveEncounter(request.InitiatorSeat, request.RecipientSeat);
        StageEncounterPose(request);
    }

    internal void StageEncounterPose(CampusEncounterRequest request)
    {
        if (_renderedEncounterPose is { } staged)
        {
            if (staged.EncounterRoom == request.EncounterRoom && request.Includes(staged.PlayerIdentity.Seat) && request.Includes(staged.PartnerIdentity.Seat))
                return;

            RestoreRenderedEncounterPose();
        }

        int playerSeat = _class.PlayerSeat;

        if (!request.Includes(playerSeat))
            return;

        int partner = request.InitiatorSeat == playerSeat ? request.RecipientSeat : request.InitiatorSeat;
        CampusActorLocation player = _world.PlayerLocation;
        bool privateRoom = CampusRoomId.IsPrivateRoom(request.EncounterRoom);

        if (_world.Location(partner) is not { } location || (!privateRoom && location.Room != player.Room))
            return;

        _renderedEncounterPose = new RenderedEncounterPose(player, new SelectedPlayerIdentity(playerSeat, _class.Roster[playerSeat].CharacterId), location, new SelectedPlayerIdentity(partner, _class.Roster[partner].CharacterId))
        {
            EncounterRoom = request.EncounterRoom
        };

        if (privateRoom && (player.Room != request.EncounterRoom || location.Room != request.EncounterRoom))
        {
            // 5ABE90 transfers the pair without applying a new campus anchor.
            PlaceRenderedEncounterPlayer(player with
            {
                Room = request.EncounterRoom
            });

            _world.Move(partner, request.EncounterRoom, location.Pose);

            return;
        }

        const float midpointWeight = 0.5f;
        Basis facing = request.RecipientSeat == playerSeat ? player.Pose.Basis : location.Pose.Basis;
        Vector3 midpoint = player.Pose.Origin.Lerp(location.Pose.Origin, midpointWeight);
        var pose = new Transform3D(facing, midpoint);
        _world.SetPlayerPose(pose);
        _world.Move(partner, player.Room, pose);
    }

    internal bool RestoreRenderedEncounterPose()
    {
        if (_renderedEncounterPose is not { } original)
            return false;

        _renderedEncounterPose = null;

        if (_class.PlayerSeat == original.PlayerIdentity.Seat && _class.Roster.GetValueOrDefault(original.PlayerIdentity.Seat)?.CharacterId == original.PlayerIdentity.CharacterId)
            PlaceRenderedEncounterPlayer(original.Player);

        int partner = original.PartnerIdentity.Seat;

        if (_class.Roster.GetValueOrDefault(partner)?.CharacterId == original.PartnerIdentity.CharacterId && _world.Location(partner) is not null)
            _world.Move(partner, original.Partner.Room, original.Partner.Pose);

        return true;
    }

    private void PlaceRenderedEncounterPlayer(CampusActorLocation location)
    {
        if (location.Room == _world.PlayerLocation.Room)
            _world.SetPlayerPose(location.Pose);
        else if (_world.HasAutoPlayer)
            _world.Move(_class.PlayerSeat, location.Room, location.Pose);
        else
            _world.EnterPlayerRoom(location.Room, location.Pose);
    }

    internal void ReserveEncounter(int firstReservedSeat, int secondReservedSeat)
    {
        _encounterParticipants.Clear();
        _encounterParticipants.Add(firstReservedSeat);
        _encounterParticipants.Add(secondReservedSeat);

        foreach (int reservedSeat in _encounterParticipants)
        {
            _encounterRoleFlags.Remove(reservedSeat);
            _encounterContinuations.Remove(reservedSeat);
        }

        foreach (Routine routine in _routines.Values.ToArray())
        {
            if (_encounterParticipants.Contains(routine.Seat) || (routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat)) || (routine.Plan.Action is >= FirstNativeInterruptionAction and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } otherParticipantSeat && _encounterParticipants.Contains(otherParticipantSeat)))
                Finish(routine);
        }

        foreach (Gathering gathering in _gatherings.Where(task => task.Seats.Any(_encounterParticipants.Contains)).ToArray())
        {
            foreach (Routine routine in _routines.Values.Where(routine => routine.Gathering == gathering).ToArray())
                Finish(routine);

            RemoveCancelledGathering(gathering);
        }
    }

    internal void ReleaseEncounter()
    {
        ReleaseEncounterState(true);
    }

    private void ReleaseEncounterState(bool assignIdle)
    {
        CampusEncounterInterruption? interruption = DetachEncounterInterruption();
        bool threeCharacter = _threeCharacterEncounter is not null;

        // Approaches belong to this pair, even when their dialogue has not
        // started. A replacement must not inherit the previous pair's observers.
        if (assignIdle)
            foreach (Routine observerRoutine in _routines.Values.Where(routine => routine.Plan.Action is (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter && ((routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat)) || (routine.Plan.AboutSeat is { } otherParticipantSeat && _encounterParticipants.Contains(otherParticipantSeat)))).ToArray())
                Finish(observerRoutine);

        _observedEncounter = null;
        EndThreeCharacterEncounter(assignIdle);
        EncounterObservationAllowed = null;

        if (interruption is null && !threeCharacter)
            foreach (int reservedSeat in _encounterParticipants)
            {
                _encounterRoleFlags.Remove(reservedSeat);
                _world.SetMotion(reservedSeat, new CampusActorMotion(false));

                if (assignIdle && !IsManualPlayer(reservedSeat))
                    _ready[reservedSeat] = Clock + IdleDelay(reservedSeat);
            }

        _encounterParticipants.Clear();
    }

    // 511240 combines the near and view-cone lists; private rooms (40..60)
    // are excluded by both original collectors, 4EB410 and 4EB5D0.
    internal static bool CanObserveEncounter(Transform3D observer, Transform3D targetPose, bool concealed = false) => EncounterVisibility(observer, targetPose, concealed) != Visibility.Outside;

    private static Visibility EncounterVisibility(Transform3D observer, Transform3D targetPose, bool concealed = false)
    {
        Vector3 direction = targetPose.Origin - observer.Origin;
        float distance = direction.Length();

        if (distance <= (concealed ? ConcealedEncounterNearDistance : PublicEncounterNearDistance))
            return Visibility.Near;

        if (distance > (concealed ? ConcealedEncounterViewDistance : PublicEncounterViewDistance))
            return Visibility.Outside;

        return observer.Basis.Z.AngleTo(direction) <= (concealed ? ConcealedEncounterViewAngle : PublicEncounterViewAngle) ? Visibility.Seen : Visibility.Outside;
    }

    private bool PlanEncounterObservation(int observer, HashSet<int> busy)
    {
        if (IsEncounterParticipant(observer) || _world.Location(observer) is not { } observerLocation)
            return false;

        double elapsed = _encounterObservationTime.GetValueOrDefault(observer) + _publicContactFrameMilliseconds / ReactionMillisecondsPerSecond;
        _encounterObservationTime[observer] = Math.Min(EncounterObservationDelaySeconds, elapsed);

        if (elapsed < EncounterObservationDelaySeconds)
            return false;

        EncounterSnapshot snapshot = default;
        Span<CampusEncounterRequest> requests = _npcEncounters.Count <= GameSession.SeatCount ? snapshot : new CampusEncounterRequest[_npcEncounters.Count + 1];
        var requestCount = 0;

        foreach (NpcEncounterState encounter in _npcEncounters.Values)
            requests[requestCount++] = encounter.Session.Request;

        CampusEncounterRequest? manual = _observedEncounter;
        Func<bool>? manualGate = EncounterObservationAllowed;
        bool calledManualGate = manual is not null && manualGate is not null;

        if (manual is not null && manualGate?.Invoke() == false)
            manual = null;

        if (requestCount == 0)
            return manual is not null && CanObserveEncounterRequest(observerLocation, manual) && !RemembersEncounterPair(manual) && PlanVisiblePair(manual, calledManualGate || manual.Includes(_class.PlayerSeat));

        if (manual is not null)
            requests[requestCount++] = manual;

        // Injected draws and player lookups can change the scene after a pair was filtered.
        bool revalidateSelection = _callbacks.Draw is not null || calledManualGate;
        var eligibleCount = 0;

        for (var index = 0; index < requestCount; index++)
        {
            CampusEncounterRequest request = requests[index];
            revalidateSelection |= request.Includes(_class.PlayerSeat);

            if (CanObserveEncounterRequest(observerLocation, request))
                requests[eligibleCount++] = request;
        }

        if (eligibleCount == 0)
            return false;

        Span<bool> used = eligibleCount <= GameSession.SeatCount + 1 ? stackalloc bool[eligibleCount] : new bool[eligibleCount];
        used.Clear();

        for (var attempt = 0; attempt < eligibleCount; attempt++)
        {
            int selected = CampusRandom.DrawUntriedIndex(used, _draw);
            CampusEncounterRequest request = requests[selected];

            if (RemembersEncounterPair(request))
                continue;

            //5938D0 stops at the first unremembered pair, including zero weights.
            return PlanVisiblePair(request, revalidateSelection);
        }

        return false;

        bool RemembersEncounterPair(CampusEncounterRequest request)
        {
            bool firstRemembered = _publicReactions.RemembersPair(observer, request.InitiatorSeat, request.RecipientSeat, NpcReactionCategory.Encounter);
            bool secondRemembered = _publicReactions.RemembersPair(observer, request.RecipientSeat, request.InitiatorSeat, NpcReactionCategory.Encounter);

            return firstRemembered && secondRemembered;
        }

        bool PlanVisiblePair(CampusEncounterRequest request, bool revalidate)
        {
            if (!revalidate)
                return PlanEncounterPairObservation(observer, busy, request, observerLocation.Room);

            return _world.Location(observer) is { } currentLocation && CanObserveEncounterRequest(currentLocation, request) && PlanEncounterPairObservation(observer, busy, request, currentLocation.Room);
        }
    }

    private bool CanObserveEncounterRequest(in CampusActorLocation observer, CampusEncounterRequest request) => request.EncounterRoom is >= 0 and < PublicActivityRoomLimit &&
        (request != _observedEncounter || _activeEncounterInterruption is null) &&
        TryTargetLocation(request.InitiatorSeat, out CampusActorLocation initiatorLocation) &&
        TryTargetLocation(request.RecipientSeat, out CampusActorLocation recipientLocation) &&
        observer.Room == initiatorLocation.Room &&
        observer.Room == recipientLocation.Room &&
        (CanObserveEncounter(observer.Pose, initiatorLocation.Pose) || CanObserveEncounter(observer.Pose, recipientLocation.Pose)) &&
        HasVisibleEncounterMotion(request);

    private bool HasVisibleEncounterMotion(CampusEncounterRequest request) => ReadAiActivity(request.InitiatorSeat).GestureId is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25 ||
        ReadAiActivity(request.RecipientSeat).GestureId is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25;

    private bool PlanEncounterPairObservation(int observer, HashSet<int> busy, CampusEncounterRequest request, int room)
    {
        var others = new List<int>();

        foreach ((int seat, CampusActorLocation location) in _world.Locations)
        {
            if (seat != observer && location.Room == room)
                others.Add(seat);
        }

        if (IsManualPlayer(_class.PlayerSeat) && observer != _class.PlayerSeat && _callbacks.PlayerLocation().Room == room && !others.Contains(_class.PlayerSeat))
            others.Add(_class.PlayerSeat);

        var encounterParticipantCount = 0;
        var hasObservationMode = false;

        foreach (int seat in others)
        {
            if (!_class.Roster.ContainsKey(seat))
                continue;

            if (IsEncounterParticipant(seat))
                encounterParticipantCount++;

            // 590E10 row119 reads A.64!=−1. A one-sided selection does not set that role.
            hasObservationMode |= ReadAiActivity(seat).ObservationMode != CampusObservationMode.None;
        }

        int[] weights = _social.EncounterObserverWeights(observer, request, new EncounterObserverRoom(others, encounterParticipantCount, hasObservationMode));

        if (CampusEncounterObserverRules.SelectPairOperation(weights, OperationEnabled, _draw) is not { } reactionToken)
            return false;

        int reactionTargetSeat;

        if (reactionToken == (int)NpcReactionToken.JoinThreeCharacter)
        {
            reactionTargetSeat = _class.Roster[request.InitiatorSeat].Gender == FemaleEncounterGender ? request.InitiatorSeat : _class.Roster[request.RecipientSeat].Gender == FemaleEncounterGender ? request.RecipientSeat : NoActivitySeat;
        }
        else
        {
            int firstLove = _social.RelationshipLevel(observer, request.InitiatorSeat, PublicReactionLoveAxis);
            int secondLove = _social.RelationshipLevel(observer, request.RecipientSeat, PublicReactionLoveAxis);
            reactionTargetSeat = firstLove == secondLove ? _draw() % 2 == 0 ? request.RecipientSeat : request.InitiatorSeat : firstLove > secondLove ? request.InitiatorSeat : request.RecipientSeat;
        }

        int originalOtherSeat = reactionTargetSeat == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;

        if (reactionToken is (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate)
            (reactionTargetSeat, originalOtherSeat) = (originalOtherSeat, reactionTargetSeat);

        if (reactionTargetSeat >= 0)
            _social.RecordEncounterReactionPrelude(observer, reactionTargetSeat, originalOtherSeat);

        if (reactionToken == (int)NpcReactionToken.AlternatePartner)
            reactionTargetSeat = SelectEncounterAlternativePartner(observer, room);

        if (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.AlternatePartner && reactionTargetSeat < 0)
            return false;

        if (reactionToken == (int)NpcReactionToken.EncounterGroup)
            reactionTargetSeat = NoActivitySeat;

        var reactionChoice = new NpcReactionChoice((int)NpcReactionCategory.Encounter, reactionToken, reactionTargetSeat, originalOtherSeat);

        if (reactionToken is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons)
            SummonEncounterObservers(room, reactionChoice, busy);

        PrepareEncounterReaction(observer, reactionToken);
        _social.ApplyEncounterObservation(reactionToken, observer, reactionTargetSeat, originalOtherSeat, _draw);
        _social.RecordEncounterReactionHistory(observer, reactionToken, reactionTargetSeat, originalOtherSeat, false);
        _encounterContinuations.Remove(observer);
        bool accepted;

        switch ((NpcReactionToken)reactionToken)
        {
            case NpcReactionToken.Remember:
                accepted = RememberEncounterObservation();

                break;
            case NpcReactionToken.Escape:
                accepted = EscapeEncounterObservation();

                break;
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
                accepted = DispatchEncounterObservationTask();

                break;
            case NpcReactionToken.EncounterGroup:
                accepted = BeginEncounterObserverGroup();

                break;
            case NpcReactionToken.None:
            case NpcReactionToken.NoneAlternate:
                accepted = AcceptEmptyEncounterObservation();

                break;
            case NpcReactionToken.ContestEncounter:
            case NpcReactionToken.StopEncounter:
            case NpcReactionToken.FightIntervention:
            case NpcReactionToken.ContestConversation:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            default:
                accepted = BeginEncounterObserverRoutine();

                break;
        }

        ReleaseUnusedEncounterReaction(observer, reactionToken, accepted);

        return accepted;

        bool OperationEnabled(int operation) => EncounterPairOperationEnabled(observer, operation, request);

        bool RememberEncounterObservation()
        {
            _publicReactions.CompletePairChoice(observer, reactionChoice);
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool EscapeEncounterObservation()
        {
            BeginPublicReactionEscape(observer, room, reactionChoice, busy);
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool DispatchEncounterObservationTask()
        {
            bool accepted = DispatchEncounterObserverTask(observer, room, reactionChoice, busy);

            if (accepted)
                _encounterObservationTime[observer] = 0;

            return accepted;
        }

        bool BeginEncounterObserverGroup()
        {
            _encounterObservationTime[observer] = 0;

            return BeginEncounterGroup(observer, room, busy);
        }

        bool AcceptEmptyEncounterObservation()
        {
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool BeginEncounterObserverRoutine()
        {
            EncounterObserverApproach approach = (NpcReactionToken)reactionToken switch
            {
                NpcReactionToken.ContestEncounter => new EncounterObserverApproach(CampusAction.ContestEncounter, CampusLowTalk.PublicVoiceCue.ContestApproach),
                NpcReactionToken.StopEncounter => new EncounterObserverApproach(CampusAction.EncounterObserved, CampusLowTalk.PublicVoiceCue.InterventionApproach),
                NpcReactionToken.JoinThreeCharacter => new EncounterObserverApproach(CampusAction.JoinThreeCharacterEncounter, CampusLowTalk.PublicVoiceCue.JoinOrAlternateApproach),
                NpcReactionToken.AlternatePartner => new EncounterObserverApproach(CampusAction.InviteToEncounter, CampusLowTalk.PublicVoiceCue.JoinOrAlternateApproach),
                NpcReactionToken.None
                    or NpcReactionToken.NoneAlternate
                    or NpcReactionToken.Escape
                    or NpcReactionToken.FightIntervention
                    or NpcReactionToken.ContestConversation
                    or NpcReactionToken.ConversationIntervention
                    or NpcReactionToken.Observe
                    or NpcReactionToken.ObserveAlternate
                    or NpcReactionToken.Gather
                    or NpcReactionToken.OutgoingSummons
                    or NpcReactionToken.IncomingSummons
                    or NpcReactionToken.SummonTeacher
                    or NpcReactionToken.GoAway
                    or NpcReactionToken.Insult
                    or NpcReactionToken.Fight
                    or NpcReactionToken.PublicSlap
                    or NpcReactionToken.Remember
                    or NpcReactionToken.EncounterGroup => throw new InvalidOperationException("Unknown native encounter observer operation."),
                _ => throw new InvalidOperationException("Unknown native encounter observer operation.")
            };

            var plan = new NpcPlan((int)approach.Action, reactionTargetSeat, room, reactionToken == (int)NpcReactionToken.AlternatePartner ? null : originalOtherSeat);
            bool observerRunning = ShouldRun(observer, room, plan);
            var routine = new Routine(observer, plan, observerRunning);

            if (!PrepareLeg(routine))
            {
                routine.Stage = RoutineStage.PendingRoute;
                _world.SetMotion(observer, new CampusActorMotion(false));
            }

            _routines[observer] = routine;
            busy.Add(observer);
            _encounterObservationTime[observer] = 0;
            PlayPublicVoiceCue(observer, room, approach.Cue);

            return true;
        }
    }

    private bool EncounterPairOperationEnabled(int observer, int reactionToken, CampusEncounterRequest request)
    {
        bool playerPair = request.Includes(_class.PlayerSeat);
        bool autoPlayer = observer == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;

        if (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.JoinThreeCharacter && (_social.Modules?.SuppressesEncounterInterruptions(request) == true || !CampusIntrusionReactionRules.InteractionEnabled(NativeContactAndInterruptionMode, playerPair, autoPlayer, CampusSocialRules.AdditionalFlag)))
            return false;

        return EncounterGlobalOperationEnabled(reactionToken);
    }

    private static bool EncounterGlobalOperationEnabled(int reactionToken) => !((reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.ContestEncounter && CampusSocialRules.AdditionalFlag("disable_intimate_actions")) ||
        (reactionToken == (int)NpcReactionToken.ContestEncounter && CampusSocialRules.AdditionalFlag("disable_fighting_over_someone")) ||
        (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.JoinThreeCharacter && CampusSocialRules.AdditionalFlag("disable_sexual_acts_outside_scenes")) ||
        (reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.Gather && CampusSocialRules.AdditionalFlag("disable_everyone_actions")) ||
        (reactionToken is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or (int)NpcReactionToken.Escape && CampusSocialRules.AdditionalFlag("prevent_npc_escape")));

    private bool BeginEncounterInterruption(Routine routine)
    {
        if (routine.Plan.Action is not ((int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter))
            return false;

        if (routine.Plan.TargetSeat is not { } targetSeat || routine.Plan.AboutSeat is not { } otherParticipantSeat || !TryTargetLocation(targetSeat, out CampusActorLocation partner) || _world.Location(routine.Seat) is not { } actor)
            return false;

        if (_observedEncounter is not { } request || !((targetSeat == request.InitiatorSeat && otherParticipantSeat == request.RecipientSeat) || (targetSeat == request.RecipientSeat && otherParticipantSeat == request.InitiatorSeat)))
            return BeginPublicConversationReaction(routine);

        if (_activeEncounterInterruption is not null)
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        routine.Stage = RoutineStage.PlayerPrompt;

        foreach (int participantSeat in new[]
        {
            routine.Seat, targetSeat, otherParticipantSeat
        })
        {
            CampusAiActivity activity = ReadAiActivity(participantSeat);
            _encounterRoleFlags[participantSeat] = new EncounterRoleFlags(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            _encounterReactionActors.Remove(participantSeat);
        }

        int intervenorSeat = routine.Seat;
        int intervenorRoom = actor.Room;
        Transform3D intervenorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(intervenorSeat, intervenorRoom, intervenorFacingPose);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        _activeEncounterInterruption = new CampusEncounterInterruption(routine.Seat, routine.Plan.Action, targetSeat, otherParticipantSeat);
        EncounterInterruptionRequested?.Invoke(_activeEncounterInterruption);

        return true;
    }

    [InlineArray(GameSession.SeatCount + 1)]
    private struct EncounterSnapshot
    {
        private CampusEncounterRequest _first;
    }

    private readonly record struct EncounterObserverApproach(CampusAction Action, CampusLowTalk.PublicVoiceCue Cue);

    private sealed record RenderedEncounterPose(CampusActorLocation Player, SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Partner, SelectedPlayerIdentity PartnerIdentity)
    {
        internal required int EncounterRoom { get; init; }
    }

    private enum Visibility
    {
        Outside,
        Near,
        Seen
    }
}