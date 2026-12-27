using System.Runtime.CompilerServices;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double EncounterObservationDelaySeconds = 10;
    private readonly Dictionary<int, double> _encounterObservationTime = [];
    private CampusEncounterRequest? _observedEncounter;

    internal Func<bool>? EncounterObservationAllowed { get; set; }

    internal void ObserveEncounter(CampusEncounterRequest request)
    {
        _observedEncounter = request;
    }

    internal bool IsEncounterWatched()
    {
        if (_observedEncounter is not { EncounterRoom: >= 0 and < CampusRoomId.PublicRoomCount } request)
            return false;

        foreach (int seat in _class.Roster.Keys)
        {
            if (TryTargetLocation(seat, out CampusActorLocation observer) && observer.Room == request.EncounterRoom && !IsEncounterParticipant(seat) && CanObserveEncounterRequest(observer, request))
                return true;
        }

        return false;
    }

    private void ObserveEncounterWitnesses(int observer, IReadOnlyList<int> perceived)
    {
        CampusAiActivity observerActivity = ReadAiActivity(observer);

        if (observerActivity.AiState == (int)CampusAiState.Executing || observerActivity.IsEncounterActive)
            return;

        foreach (int visible in perceived)
        {
            CampusAiActivity visibleActivity = ReadAiActivity(visible);

            if (!visibleActivity.IsEncounterActive || visibleActivity.PartnerSeat is not { } partner || partner == observer || visibleActivity.GestureId is not (>= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25))
                continue;

            CampusAiActivity partnerActivity = ReadAiActivity(partner);

            if (partnerActivity.IsEncounterActive && partnerActivity.PartnerSeat == visible && partnerActivity.ActionId == visibleActivity.ActionId)
            {
                _social.RecordEncounterWitness(observer, visible, partner);

                if (!visibleActivity.HasGroupEncounterPairContext && !partnerActivity.HasGroupEncounterPairContext)
                    _social.ObserveEncounterPair(observer, visible, partner);
            }
        }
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

    private bool CanObserveEncounterRequest(in CampusActorLocation observer, CampusEncounterRequest request) => request.EncounterRoom is >= 0 and < CampusRoomId.PublicRoomCount &&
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

        if (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.JoinThreeCharacter && (_social.Modules?.SuppressesEncounterInterruptions(request) == true || !CampusInteractionRules.InteractionEnabled(NativeContactAndInterruptionMode, playerPair, autoPlayer, CampusSocialRules.AdditionalFlag)))
            return false;

        return EncounterGlobalOperationEnabled(reactionToken);
    }

    private static bool EncounterGlobalOperationEnabled(int reactionToken) => !((reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.ContestEncounter && CampusSocialRules.AdditionalFlag("disable_intimate_actions")) ||
        (reactionToken == (int)NpcReactionToken.ContestEncounter && CampusSocialRules.AdditionalFlag("disable_fighting_over_someone")) ||
        (reactionToken is (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.JoinThreeCharacter && CampusSocialRules.AdditionalFlag("disable_sexual_acts_outside_scenes")) ||
        (reactionToken is (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.Gather && CampusSocialRules.AdditionalFlag("disable_everyone_actions")) ||
        (reactionToken is (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or (int)NpcReactionToken.Escape && CampusSocialRules.AdditionalFlag("prevent_npc_escape")));

    [InlineArray(GameSession.SeatCount + 1)]
    private struct EncounterSnapshot
    {
        private CampusEncounterRequest _first;
    }

    private readonly record struct EncounterObserverApproach(CampusAction Action, CampusLowTalk.PublicVoiceCue Cue);
}