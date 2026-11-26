using AAReborn.Content.Original;
using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int TouchEncounterSelector = 15;
    private const int FirstPairedEncounterSelector = 16;
    private const int FirstBothEyesClosedStyle = 19;
    private const int LastBothEyesClosedStyle = 24;
    private static readonly CampusGesture[,] EncounterGestures =
    {

        {
            CampusGesture.HugGive,
            CampusGesture.HugReceive
        },

        {
            CampusGesture.HeadPatGive,
            CampusGesture.HeadPatReceive
        },

        {
            CampusGesture.TouchFemaleGive,
            CampusGesture.TouchFemaleReceive
        },

        {
            CampusGesture.EncounterPrimarySelector19,
            CampusGesture.EncounterSecondarySelector19
        },

        {
            CampusGesture.EncounterPrimarySelector20,
            CampusGesture.EncounterSecondarySelector20
        },

        {
            CampusGesture.EncounterPrimarySelector21,
            CampusGesture.EncounterSecondarySelector21
        },

        {
            CampusGesture.EncounterPrimarySelector22,
            CampusGesture.EncounterSecondarySelector22
        },

        {
            CampusGesture.EncounterPrimarySelector23,
            CampusGesture.EncounterSecondarySelector23
        },

        {
            CampusGesture.EncounterPrimarySelector24,
            CampusGesture.EncounterSecondarySelector24
        },

        {
            CampusGesture.EncounterPrimarySelector25,
            CampusGesture.EncounterSecondarySelector25
        },
    };

    // 56D5E0 maps H_Style's selector to two distinct native gesture IDs.
    internal static CampusGesture? EncounterGesture(int selector, bool playsFirstClip, int secondGender)
    {
        if (selector == TouchEncounterSelector)
        {
            return secondGender == 0
                ? playsFirstClip ? CampusGesture.TouchMaleGive : CampusGesture.TouchMaleReceive
                : playsFirstClip ? CampusGesture.TouchFemaleGive : CampusGesture.TouchFemaleReceive;
        }

        int gesturePairIndex = selector - FirstPairedEncounterSelector;

        return (uint)gesturePairIndex < EncounterGestures.GetLength(0) ? EncounterGestures[gesturePairIndex, playsFirstClip ? 0 : 1] : null;
    }

    private static CampusEyeExpression EncounterEyes(int selector, bool playsFirstClip)
    {
        if (selector < TouchEncounterSelector || selector >= FirstPairedEncounterSelector + EncounterGestures.GetLength(0))
            return CampusEyeExpression.Neutral;

        return !playsFirstClip || selector is FirstPairedEncounterSelector or >= FirstBothEyesClosedStyle and <= LastBothEyesClosedStyle
            ? CampusEyeExpression.Closed : CampusEyeExpression.Neutral;
    }

    private const double EncounterObservationDelaySeconds = 10;
    private const float ConcealedEncounterNearDistance = 2;
    private const float PublicEncounterNearDistance = 50;
    private const float ConcealedEncounterViewDistance = 18;
    private const float PublicEncounterViewDistance = 180;
    private const float ConcealedEncounterViewAngle = Mathf.Pi / 8;
    private const float PublicEncounterViewAngle = Mathf.Pi / 2;
    private const int FemaleEncounterGender = 1;
    private const int StopEncounterAction = 67;
    private readonly record struct EncounterObserverApproach(CampusAction Action, CampusLowTalk.PublicVoiceCue Cue);
    private const int NativeIntroMotionSelector = 16;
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
        _world.SetMotion(request.InitiatorSeat, new(false)
        {
            Action = request.ActionId,
            Partner = request.RecipientSeat,
            Gesture = EncounterGesture(selector, initiatorPlaysFirstClip, secondGender),
            EyeExpression = EncounterEyes(selector, initiatorPlaysFirstClip),
        });
        _world.SetMotion(request.RecipientSeat, new(false)
        {
            Action = request.ActionId,
            Partner = request.InitiatorSeat,
            Gesture = EncounterGesture(selector, !initiatorPlaysFirstClip, secondGender),
            EyeExpression = EncounterEyes(selector, !initiatorPlaysFirstClip),
        });
    }

    internal void CompleteEncounterInterruption()
    {
        if (DetachEncounterInterruption() is not { } interruption)
        {
            return;
        }

        _world.SetMotion(interruption.ObserverSeat, new(false));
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
        if (interruption.ActionId != (int)CampusAction.ContestEncounter)
        {
            foreach (int participantSeat in new[]
            {
                interruption.ObserverSeat,
                interruption.TargetSeat,
                interruption.OtherSeat
            })
            {
                _encounterRoleFlags.Remove(participantSeat);
            }
        }

        if (_routines.TryGetValue(interruption.ObserverSeat, out var routine) && routine.Stage == RoutineStage.PlayerPrompt &&
            routine.Plan.Action == interruption.ActionId && routine.Plan.TargetSeat == interruption.TargetSeat &&
            routine.Plan.AboutSeat == interruption.OtherSeat)
        {
            _routines.Remove(interruption.ObserverSeat);
            routine.Speech.Clear();
        }

        _encounterReactionActors.Remove(interruption.ObserverSeat);

        return interruption;
    }

    internal bool IsEncounterParticipant(int participantSeat)
    {
        return _encounterParticipants.Contains(participantSeat) || IsThreeCharacterParticipant(participantSeat) || _npcEncounters.Values.Any(
            encounter => encounter.Session.Request.InitiatorSeat == participantSeat || encounter.Session.Request.RecipientSeat == participantSeat);
    }

    private sealed record RenderedEncounterPose(CampusActorLocation Player, SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Partner, SelectedPlayerIdentity PartnerIdentity);

    private RenderedEncounterPose? _renderedEncounterPose;

    internal void StageRenderedEncounter(CampusEncounterRequest request)
    {
        ReserveEncounter(request.InitiatorSeat, request.RecipientSeat);
        int playerSeat = _class.PlayerSeat;
        int partner = request.InitiatorSeat == playerSeat ? request.RecipientSeat : request.InitiatorSeat;
        var player = _world.PlayerLocation;
        if (_world.Location(partner) is not { } location || location.Room != player.Room)
            return;

        const float midpointWeight = 0.5f;
        _renderedEncounterPose = new(player, new(playerSeat, _class.Roster[playerSeat].CharacterId), location, new(partner, _class.Roster[partner].CharacterId));
        var facing = request.RecipientSeat == playerSeat ? player.Pose.Basis : location.Pose.Basis;
        var midpoint = player.Pose.Origin.Lerp(location.Pose.Origin, midpointWeight);
        var pose = new Transform3D(facing, midpoint);
        _world.SetPlayerPose(pose);
        _world.Move(partner, player.Room, pose);
    }

    internal void RestoreRenderedEncounterPose()
    {
        if (_renderedEncounterPose is not { } original)
            return;

        _renderedEncounterPose = null;
        if (_class.PlayerSeat == original.PlayerIdentity.Seat && _class.Roster.GetValueOrDefault(original.PlayerIdentity.Seat)?.CharacterId == original.PlayerIdentity.CharacterId)
            _world.SetPlayerPose(original.Player.Pose);

        int partner = original.PartnerIdentity.Seat;
        if (_class.Roster.GetValueOrDefault(partner)?.CharacterId == original.PartnerIdentity.CharacterId && _world.Location(partner) is not null)
            _world.Move(partner, original.Partner.Room, original.Partner.Pose);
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

        foreach (var routine in _routines.Values.ToArray())
        {
            if (_encounterParticipants.Contains(routine.Seat) ||
                routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat) ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } otherParticipantSeat &&
                    _encounterParticipants.Contains(otherParticipantSeat))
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
            foreach (var observerRoutine in _routines.Values.Where(
                routine => routine.Plan.Action is (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter &&
                    (routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat) ||
                     routine.Plan.AboutSeat is { } otherParticipantSeat && _encounterParticipants.Contains(otherParticipantSeat))).ToArray())
            {
                Finish(observerRoutine);
            }
        }

        _observedEncounter = null;
        EndThreeCharacterEncounter(assignIdle);
        EncounterObservationAllowed = null;
        if (interruption is null && !threeCharacter)
        {
            foreach (int reservedSeat in _encounterParticipants)
            {
                _encounterRoleFlags.Remove(reservedSeat);
                _world.SetMotion(reservedSeat, new(false));
                if (assignIdle && !IsManualPlayer(reservedSeat))
                {
                    _ready[reservedSeat] = _clock + IdleDelay(reservedSeat);
                }
            }
        }

        _encounterParticipants.Clear();
    }

    // 511240 combines the near and view-cone lists; private rooms (40..60)
    // are excluded by both original collectors, 4EB410 and 4EB5D0.
    internal static bool CanObserveEncounter(Transform3D observer, Transform3D targetPose, bool concealed = false)
    {
        var direction = targetPose.Origin - observer.Origin;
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
        if (IsEncounterParticipant(observer) || _world.Location(observer) is not { } observerLocation)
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
            request => request.EncounterRoom is < 0 or >= PublicActivityRoomLimit ||
                request == _observedEncounter && _activeEncounterInterruption is not null ||
                !TryTargetLocation(request.InitiatorSeat, out var initiatorLocation) ||
                !TryTargetLocation(request.RecipientSeat, out var recipientLocation) ||
                observerLocation.Room != initiatorLocation.Room || observerLocation.Room != recipientLocation.Room ||
                !(CanObserveEncounter(observerLocation.Pose, initiatorLocation.Pose) || CanObserveEncounter(observerLocation.Pose, recipientLocation.Pose)) ||
                !HasVisibleEncounterMotion(request));

        var used = new bool[requests.Count];
        for (int attempt = 0; attempt < requests.Count; attempt++)
        {
            //4320E0 rebuilds and shuffles unused indices on every candidate draw.
            var untriedRequestIndices = Enumerable.Range(0, requests.Count)
                .Where(
                    candidateIndex => !used[candidateIndex])
                .ToArray();
            for (int shuffleIndex = 1; shuffleIndex < untriedRequestIndices.Length; shuffleIndex++)
            {
                int swap = Draw() % (shuffleIndex + 1);
                (untriedRequestIndices[shuffleIndex], untriedRequestIndices[swap]) = (untriedRequestIndices[swap], untriedRequestIndices[shuffleIndex]);
            }
            int selected = untriedRequestIndices[0];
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
        return ReadAiActivity(request.InitiatorSeat).GestureId is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25 ||
            ReadAiActivity(request.RecipientSeat).GestureId is >= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25;
    }

    private bool PlanEncounterPairObservation(int observer, HashSet<int> busy, CampusEncounterRequest request)
    {
        if (request.EncounterRoom is < 0 or >= PublicActivityRoomLimit ||
            request == _observedEncounter && _activeEncounterInterruption is not null ||
            _world.Location(observer) is not { } actor ||
            !TryTargetLocation(request.InitiatorSeat, out var initiatorLocation) ||
            !TryTargetLocation(request.RecipientSeat, out var recipientLocation))
        {
            return false;
        }

        bool seen = actor.Room == initiatorLocation.Room && actor.Room == recipientLocation.Room &&
            (CanObserveEncounter(actor.Pose, initiatorLocation.Pose) || CanObserveEncounter(actor.Pose, recipientLocation.Pose));
        if (!seen)
        {
            // 51B0A0 removes a remembered pair once its actors leave perception.
            return false;
        }
        if (!HasVisibleEncounterMotion(request))
        {
            return false;
        }

        var others = _world.Locations.Keys.Where(
            seat => seat != observer &&
            _world.Location(seat) is { } otherLocation && otherLocation.Room == actor.Room).ToList();
        if (IsManualPlayer(_class.PlayerSeat) && observer != _class.PlayerSeat && _callbacks.PlayerLocation().Room == actor.Room &&
            !others.Contains(_class.PlayerSeat))
        {
            others.Add(_class.PlayerSeat);
        }

        var engaged = _routines.Values.Where(
            routine => routine.Stage is
            RoutineStage.Acting or RoutineStage.Gathering or RoutineStage.PlayerPrompt)
            .Select(
                routine => routine.Seat)
            .ToHashSet();
        var encounterSeats = _class.Roster.Keys.Where(
            IsEncounterParticipant).ToHashSet();
        engaged.UnionWith(encounterSeats);
        //590E10 row119 reads A.64!=−1.106/107 never assign that role on
        //either actor merely by storing their one-sided selected model.
        var paired = _class.Roster.Keys.Where(
            seat => ReadAiActivity(seat).ObservationMode != CampusObservationMode.None)
            .ToHashSet();
        global::AAReborn.Gameplay.Class.Social.CampusSocialState observerSocialState = _social;
        int observerSeat = observer;
        int observedInitiatorSeat = request.InitiatorSeat;
        int observedRecipientSeat = request.RecipientSeat;
        global::System.Collections.Generic.IReadOnlyList<int> sameRoomOtherSeats = others;
        global::System.Collections.Generic.IReadOnlySet<int> activeEncounterSeats = encounterSeats;
        global::System.Collections.Generic.IReadOnlySet<int> busyActorSeats = engaged;
        global::System.Collections.Generic.IReadOnlySet<int> observationLinkedSeats = paired;
        bool isGroupEncounterPair = request.GroupActionId == EncounterGroupAction;
        bool isForcedEncounter = request.ActionId == (int)CampusAction.ForceEncounter;
        var weights = observerSocialState.EncounterObserverWeights(
            observerSeat,
            observedInitiatorSeat,
            observedRecipientSeat,
            sameRoomOtherSeats,
            activeEncounterSeats,
            busyActorSeats,
            pairedSeats: observationLinkedSeats,
            isGroupEncounterPair: isGroupEncounterPair,
            firstForced: isForcedEncounter);
        if (CampusEncounterObserverRules.SelectPairOperation(weights, OperationEnabled, Draw) is not { } reactionToken)
            return false;

        bool OperationEnabled(int operation)
        {
            return EncounterPairOperationEnabled(observer, operation, request);
        }

        int reactionTargetSeat;
        if (reactionToken == (int)NpcReactionToken.JoinThreeCharacter)
        {
            reactionTargetSeat = _class.Roster[request.InitiatorSeat].Gender == FemaleEncounterGender ? request.InitiatorSeat :
                _class.Roster[request.RecipientSeat].Gender == FemaleEncounterGender ? request.RecipientSeat : NoActivitySeat;
        }
        else
        {
            int firstLove = _social.RelationshipLevel(observer, request.InitiatorSeat, PublicReactionLoveAxis);
            int secondLove = _social.RelationshipLevel(observer, request.RecipientSeat, PublicReactionLoveAxis);
            reactionTargetSeat = firstLove == secondLove ? (Draw() % 2 == 0 ? request.RecipientSeat : request.InitiatorSeat)
                : firstLove > secondLove ? request.InitiatorSeat : request.RecipientSeat;
        }

        int originalOtherSeat = reactionTargetSeat == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;
        if (reactionToken is (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate)
        {
            (reactionTargetSeat, originalOtherSeat) = (originalOtherSeat, reactionTargetSeat);
        }

        if (reactionTargetSeat >= 0)
        {
            _social.RecordEncounterReactionPrelude(observer, reactionTargetSeat, originalOtherSeat);
        }

        if (reactionToken == (int)NpcReactionToken.AlternatePartner)
        {
            reactionTargetSeat = SelectEncounterAlternativePartner(observer, actor.Room);
        }
        if (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.AlternatePartner && reactionTargetSeat < 0)
        {
            return false;
        }
        if (reactionToken == (int)NpcReactionToken.EncounterGroup)
        {
            reactionTargetSeat = NoActivitySeat;
        }

        var reactionChoice = new NpcReactionChoice(
            (int)NpcReactionCategory.Encounter,
            reactionToken,
            reactionTargetSeat,
            originalOtherSeat);
        if (reactionToken is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons)
        {
            SummonEncounterObservers(actor.Room, reactionChoice, busy);
        }

        PrepareEncounterReaction(observer, reactionToken);
        _social.ApplyEncounterObservation(
            reactionToken,
            observer,
            reactionTargetSeat,
            originalOtherSeat,
            Draw);
        _social.RecordEncounterReactionHistory(
            observer,
            reactionToken,
            reactionTargetSeat,
            originalOtherSeat,
            continuation: false);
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

        bool RememberEncounterObservation()
        {
            _publicReactions.CompletePairChoice(observer, reactionChoice);
            _encounterObservationTime[observer] = 0;

            return true;
        }

        bool EscapeEncounterObservation()
        {
            bool escaped = BeginPublicReactionEscape(
                observer,
                actor.Room,
                reactionChoice,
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
                reactionChoice,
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
            EncounterObserverApproach approach = (NpcReactionToken)reactionToken switch
            {
                NpcReactionToken.ContestEncounter => new(CampusAction.ContestEncounter, CampusLowTalk.PublicVoiceCue.ContestApproach),
                NpcReactionToken.StopEncounter => new(CampusAction.EncounterObserved, CampusLowTalk.PublicVoiceCue.InterventionApproach),
                NpcReactionToken.JoinThreeCharacter => new(CampusAction.JoinThreeCharacterEncounter, CampusLowTalk.PublicVoiceCue.JoinOrAlternateApproach),
                NpcReactionToken.AlternatePartner => new(CampusAction.InviteToEncounter, CampusLowTalk.PublicVoiceCue.JoinOrAlternateApproach),
                NpcReactionToken.None or NpcReactionToken.NoneAlternate or NpcReactionToken.Escape or NpcReactionToken.FightIntervention or NpcReactionToken.ContestConversation or NpcReactionToken.ConversationIntervention or NpcReactionToken.Observe or NpcReactionToken.ObserveAlternate or NpcReactionToken.Gather or NpcReactionToken.OutgoingSummons or NpcReactionToken.IncomingSummons or NpcReactionToken.SummonTeacher or NpcReactionToken.GoAway or NpcReactionToken.Insult or NpcReactionToken.Fight or NpcReactionToken.PublicSlap or NpcReactionToken.Remember or NpcReactionToken.EncounterGroup => throw new InvalidOperationException("Unknown native encounter observer operation."),
                _ => throw new InvalidOperationException("Unknown native encounter observer operation."),
            };
            var plan = new NpcPlan(
                (int)approach.Action,
                reactionTargetSeat,
                actor.Room,
                reactionToken == (int)NpcReactionToken.AlternatePartner ? null : originalOtherSeat);
            int observerSeat = observer;
            global::AAReborn.Gameplay.AI.NpcPlan observerPlan = plan;
            bool observerRunning = ShouldRun(observer, actor.Room, plan);
            var routine = new Routine(observerSeat, observerPlan, observerRunning);
            if (!PrepareLeg(routine))
            {
                routine.Stage = RoutineStage.PendingRoute;
                _world.SetMotion(observer, new(false));
            }

            _routines[observer] = routine;
            busy.Add(observer);
            _encounterObservationTime[observer] = 0;
            PlayPublicVoiceCue(observer, actor.Room, approach.Cue);

            return true;
        }
    }

    private bool EncounterPairOperationEnabled(int observer, int reactionToken, CampusEncounterRequest request)
    {
        bool playerPair = request.InitiatorSeat == _class.PlayerSeat || request.RecipientSeat == _class.PlayerSeat;
        bool autoPlayer = observer == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;
        if (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.JoinThreeCharacter && !CampusIntrusionReactionRules.InteractionEnabled(
            NativeContactAndInterruptionMode,
            playerPair,
            autoPlayer,
            CampusSocialRules.AdditionalFlag))
        {
            return false;
        }

        return EncounterGlobalOperationEnabled(reactionToken);
    }

    private static bool EncounterGlobalOperationEnabled(int reactionToken)
    {
        bool Setting(string settingKey)
        {
            return CampusSocialRules.AdditionalFlag(settingKey);
        }

        return !((reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.ContestEncounter && Setting("disable_intimate_actions")) ||
            (reactionToken == (int)NpcReactionToken.ContestEncounter && Setting("disable_fighting_over_someone")) ||
            (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.JoinThreeCharacter && Setting("disable_sexual_acts_outside_scenes")) ||
            (reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.Gather && Setting("disable_everyone_actions")) ||
            (reactionToken is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or (int)NpcReactionToken.Escape && Setting("prevent_npc_escape")));
    }

    private bool BeginEncounterInterruption(Routine routine)
    {
        if (routine.Plan.Action is not ((int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter))
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } targetSeat || routine.Plan.AboutSeat is not { } otherParticipantSeat ||
            !TryTargetLocation(targetSeat, out var partner) || _world.Location(routine.Seat) is not { } actor)
        {
            return false;
        }

        if (_observedEncounter is not { } request ||
            !((targetSeat == request.InitiatorSeat && otherParticipantSeat == request.RecipientSeat) ||
              (targetSeat == request.RecipientSeat && otherParticipantSeat == request.InitiatorSeat)))
        {
            return BeginPublicConversationReaction(routine);
        }

        if (_activeEncounterInterruption is not null)
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }
        routine.Stage = RoutineStage.PlayerPrompt;
        foreach (int participantSeat in new[]
        {
            routine.Seat,
            targetSeat,
            otherParticipantSeat
        })
        {
            var activity = ReadAiActivity(participantSeat);
            _encounterRoleFlags[participantSeat] = new(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            _encounterReactionActors.Remove(participantSeat);
        }

        int intervenorSeat = routine.Seat;
        int intervenorRoom = actor.Room;
        global::Godot.Transform3D intervenorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(intervenorSeat, intervenorRoom, intervenorFacingPose);
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });
        _activeEncounterInterruption = new(
            routine.Seat,
            routine.Plan.Action,
            targetSeat,
            otherParticipantSeat);
        EncounterInterruptionRequested?.Invoke(_activeEncounterInterruption);

        return true;
    }
}
