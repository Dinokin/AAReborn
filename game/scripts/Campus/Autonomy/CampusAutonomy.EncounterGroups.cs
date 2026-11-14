using Godot;

internal sealed partial class CampusAutonomy
{
    private const int EncounterGroupAction = 117;
    private const double EncounterGroupFacingSeconds = 1;

    private enum EncounterGroupRoute
    {
        PlayerInitiator = 0,
        PlayerParticipant = 1,
        NonChat = 2,
    }

    private enum EncounterGroupPhase
    {
        Announce = 0,
        Hold = 1,
        WaitForProposal = 2,
        AwaitAnswer = 3,
        WaitForReply = 4,
        Dispatch = 5,
        CancelAfterProposal = 6,
    }

    private sealed class EncounterGroupState(CampusGroupTask task, EncounterGroupRoute route)
    {
        internal CampusGroupTask Task = task;
        internal readonly EncounterGroupRoute Route = route;
        internal EncounterGroupPhase Phase;
        internal IReadOnlyList<CampusEncounterRequest> Encounters = task.Encounters;
        internal int? ReplySeat;
        internal double FacingUntil;
        internal bool Holding;
    }

    internal Action? PlayerEncounterGroupFall
    {
        get; set;
    }

    internal Action? PlayerEncounterGroupCost
    {
        get; set;
    }

    private bool BeginEncounterGroup(int observer, int room, HashSet<int> busy)
    {
        bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(room) == true &&
            !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
            !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
        var available = new List<NpcCandidate>();
        foreach (int seat in _class.Roster.Keys)
        {
            if (seat == observer || !TryTargetLocation(seat, out var location) || location.Room != room ||
                IsManualPlayer(seat) && !canAskPlayer)
            {
                continue;
            }

            var activity = ReadAiActivity(seat);
            if (activity.CanBeContacted == false || activity.F79 || activity.Flag14 || activity.Flag16 || activity.Flag32 ||
                activity.Action is NativeObserverAction102 or NativeObserverAction103 || _manualInteractionSeats.Contains(seat) ||
                !IsAvailableOrdinaryTarget(seat, busy))
            {
                continue;
            }

            var candidate = new NpcCandidate(seat, room);
            available.Add(candidate);
        }

        var group = _groupRules.BeginIncoming(
            EncounterGroupAction,
            observer,
            room,
            _class,
            _period,
            available,
            _social,
            Draw,
            _clock,
            null);
        if (group is null)
        {
            return false;
        }

        var gathering = new Gathering(
            group.Action,
            group.Initiator,
            group.Room,
            group.Participants,
            group);
        StartGathering(gathering);
        busy.UnionWith(gathering.Seats);

        return true;
    }

    private void StartEncounterGathering(Gathering gathering)
    {
        var group = gathering.Group!;
        var route = IsManualPlayer(group.Initiator) ? EncounterGroupRoute.PlayerInitiator :
            HasManualPlayer(gathering) ? EncounterGroupRoute.PlayerParticipant : EncounterGroupRoute.NonChat;
        var state = new EncounterGroupState(group, route)
        {
            Holding = route != EncounterGroupRoute.NonChat,
        };
        gathering.EncounterGroup = state;
        _gatherings.Add(gathering);
        foreach (int seat in gathering.Seats)
        {
            if (IsManualPlayer(seat))
            {
                continue;
            }

            var plan = new NpcPlan(EncounterGroupAction, null, gathering.Room);
            var routine = new Routine(seat, plan, running: false)
            {
                Gathering = gathering,
                Stage = Stage.Gathering,
            };
            _routines[seat] = routine;
            _actors.SetMotion(seat, false, action: EncounterGroupAction);
        }
    }

    private IReadOnlyList<CampusEncounterRequest> SelectEncounterGroupPairs(CampusGroupTask group)
    {
        global::CampusSocialState receiverSocial = _social;
        global::CampusGroupTask computedTask = group;
        global::ClassData computedDetails = _class;
        global::System.Func<int> computedDraw = Draw;
        global::NpcPlanner computedPlanner = _planner;
        int computedRoomOccupants = RoomOccupants(group.Room);

        return receiverSocial.SelectGroupEncounterPairs(
            computedTask,
            computedDetails,
            computedDraw,
            computedPlanner,
            computedRoomOccupants,
            CanSeeEncounterForGroup);
    }

    private bool CanSeeEncounterForGroup(int observer)
    {
        if (!TryTargetLocation(observer, out var location))
        {
            return false;
        }

        var requests = _npcEncounters.Values.Select(
            encounter => encounter.Session.Request);
        if (_observedEncounter is { } manual)
        {
            requests = requests.Append(manual);
        }

        foreach (var request in requests)
        {
            if (HasVisibleEncounterMotion(request) && TryTargetLocation(request.InitiatorSeat, out var first) &&
                TryTargetLocation(request.RecipientSeat, out var second) && first.Room == location.Room &&
                second.Room == location.Room &&
                (CanObserveEncounter(location.Pose, first.Pose) || CanObserveEncounter(location.Pose, second.Pose)))
            {
                return true;
            }
        }

        return false;
    }

    private void ContinueEncounterGathering(Gathering gathering)
    {
        var state = gathering.EncounterGroup!;
        if (gathering.Failed || state.Task.Participants.Prepend(state.Task.Initiator).Any(
            seat => !_class.Roster.ContainsKey(seat) || !TryTargetLocation(seat, out var location) || location.Room != gathering.Room))
        {
            ReleaseEncounterGathering(gathering, dispatch: false, fall: false);

            return;
        }

        switch (state.Phase)
        {
            case EncounterGroupPhase.Announce:
                AnnounceEncounterGroup(gathering, state);
                state.Phase = EncounterGroupPhase.Hold;
                break;
            case EncounterGroupPhase.Hold:
                HoldEncounterGroup(gathering, state);
                break;
            case EncounterGroupPhase.WaitForProposal:
                ContinueEncounterGroupProposal(gathering, state);
                break;
            case EncounterGroupPhase.AwaitAnswer:
                break;
            case EncounterGroupPhase.WaitForReply:
                ContinueEncounterGroupReply(gathering, state);
                break;
            case EncounterGroupPhase.Dispatch:
                DispatchEncounterGroup(gathering, state);
                break;
            case EncounterGroupPhase.CancelAfterProposal:
                CancelEncounterGroupAfterProposal(gathering);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state.Phase));
        }
    }

    private void ContinueEncounterGroupReply(Gathering gathering, EncounterGroupState state)
    {
        if (_clock >= gathering.GroupSpeechUntil)
        {
            state.Phase = EncounterGroupPhase.Dispatch;
        }
    }

    private void DispatchEncounterGroup(Gathering gathering, EncounterGroupState state)
    {
        if (state.Route == EncounterGroupRoute.PlayerParticipant)
        {
            state.Encounters = SelectEncounterGroupPairs(state.Task);
        }

        ReleaseEncounterGathering(gathering, dispatch: true, fall: true);
    }

    private void CancelEncounterGroupAfterProposal(Gathering gathering)
    {
        if (_clock >= gathering.GroupSpeechUntil)
        {
            ReleaseEncounterGathering(gathering, dispatch: false, fall: false);
        }
    }

    private void AnnounceEncounterGroup(Gathering gathering, EncounterGroupState state)
    {
        _encounterReactionActors.Remove(gathering.Initiator);
        if (state.Route != EncounterGroupRoute.NonChat)
        {
            var member = _class.Roster[gathering.Initiator];
            var voice = EncounterGroupProposalVoice(member);
            gathering.GroupSpeechUntil = _clock + (voice?.GetLength() ?? 0);
            if (voice is not null)
            {
                SpeechStarted?.Invoke(gathering.Initiator, gathering.Room, voice);
            }
        }

        if (state.Route == EncounterGroupRoute.PlayerInitiator)
        {
            PlayerGroupCall?.Invoke();
        }
        else
        {
            _actors.SetMotion(
                gathering.Initiator,
                false,
                action: EncounterGroupAction,
                gesture: CampusGesture.CallGroup);
        }

        if (state.Route == EncounterGroupRoute.NonChat)
        {
            state.Encounters = SelectEncounterGroupPairs(state.Task);
        }

        state.FacingUntil = _clock + EncounterGroupFacingSeconds;
    }

    private void HoldEncounterGroup(Gathering gathering, EncounterGroupState state)
    {
        if (state.Task.Participants.Count == 0 ||
            state.Route != EncounterGroupRoute.PlayerParticipant && state.Encounters.Count == 0)
        {
            state.Phase = EncounterGroupPhase.CancelAfterProposal;

            return;
        }

        if (state.Route == EncounterGroupRoute.PlayerInitiator)
        {
            PlayerEncounterGroupCost?.Invoke();
        }

        if (state.Route == EncounterGroupRoute.PlayerParticipant)
        {
            state.ReplySeat = _class.PlayerSeat;
        }
        else
        {
            var replies = state.Task.Participants.ToArray();
            CampusSocialState.Shuffle(
                replies,
                Draw);
            state.ReplySeat = replies[0];
        }
        state.Holding = true;
        foreach (int seat in state.Task.Participants)
        {
            if (!IsManualPlayer(seat) && _actors.TryGetLocation(seat, out var participant) &&
                TryTargetLocation(gathering.Initiator, out var initiator))
            {
                var facing = Face(participant.Pose, initiator.Pose.Origin);
                _actors.Move(seat, participant.Room, facing);
            }
        }

        state.Phase = EncounterGroupPhase.WaitForProposal;
    }

    private void ContinueEncounterGroupProposal(Gathering gathering, EncounterGroupState state)
    {
        if (state.Route == EncounterGroupRoute.PlayerParticipant)
        {
            if (_clock >= state.FacingUntil)
            {
                state.Phase = EncounterGroupPhase.AwaitAnswer;
                OpenIncomingGroup?.Invoke(state.Task);
            }

            return;
        }

        if (_clock < gathering.GroupSpeechUntil ||
            state.Route == EncounterGroupRoute.NonChat && _clock < state.FacingUntil)
        {
            return;
        }

        if (state.Route == EncounterGroupRoute.PlayerInitiator && state.ReplySeat is { } reply)
        {
            const int acceptedGroupReply = 49;
            PlayGroupSpeech(
                gathering,
                reply,
                acceptedGroupReply,
                null);
            state.Phase = EncounterGroupPhase.WaitForReply;
        }
        else
        {
            state.Phase = EncounterGroupPhase.Dispatch;
        }
    }

    private bool AnswerIncomingEncounterGroup(CampusGroupTask invitation, int response)
    {
        var gathering = _gatherings.FirstOrDefault(
            candidate => candidate.EncounterGroup is { Phase: EncounterGroupPhase.AwaitAnswer } state &&
                ReferenceEquals(state.Task, invitation));
        if (gathering is null)
        {
            return false;
        }

        var state = gathering.EncounterGroup!;
        bool joins = response == (int)CampusResponse.Accepted;
        var participants = joins ? invitation.Participants : invitation.Participants.Where(
            seat => seat != _class.PlayerSeat).ToArray();
        state.Task = invitation with
        {
            Participants = participants,
            PlayerResponded = true,
        };
        state.Phase = participants.Count == 0 ? EncounterGroupPhase.CancelAfterProposal : EncounterGroupPhase.Dispatch;

        return joins;
    }

    private CampusAiActivity? ReadEncounterGatheringActivity(int seat)
    {
        if (ReadEncounterGroupApproachActivity(seat) is { } approaching)
        {
            return approaching;
        }

        foreach (var gathering in _gatherings)
        {
            if (gathering.EncounterGroup is not { } state ||
                seat != state.Task.Initiator && !state.Task.Participants.Contains(seat))
            {
                continue;
            }

            int? computedMotion = _actors.NativeGesture(seat);

            return new CampusAiActivity(
                State: (int)CampusAiState.Idle,
                Action: EncounterGroupAction,
                Motion: computedMotion,
                CanBeContacted: false,
                Flag14: state.Holding);
        }

        return null;
    }

    private void ReleaseEncounterGathering(Gathering gathering, bool dispatch, bool fall)
    {
        var state = gathering.EncounterGroup!;
        var encounters = dispatch ? state.Encounters : [];
        var paired = encounters.SelectMany(
            request => new[]
            {
                request.InitiatorSeat,
                request.RecipientSeat
            }).ToHashSet();
        _gatherings.Remove(gathering);
        foreach (int seat in gathering.Seats)
        {
            if (_routines.TryGetValue(seat, out var routine) && routine.Gathering == gathering)
            {
                _routines.Remove(seat);
                _actors.SetMotion(seat, false);
                if (!paired.Contains(seat) && !fall)
                {
                    _ready[seat] = _clock + IdleDelay(seat);
                }
            }
        }

        bool includesPlayer = state.Task.Participants.Any(
            IsManualPlayer);
        if (state.Route == EncounterGroupRoute.PlayerInitiator || includesPlayer)
        {
            if (PlayerActivityFinished is { } finished)
            {
                bool hasEncounters = encounters.Count > 0;
                finished(
                    EncounterGroupAction,
                    state.Task.Initiator,
                    state.Task.Participants,
                    hasEncounters,
                    null);
            }
        }

        if (fall)
        {
            foreach (int seat in state.Task.Participants.Append(state.Task.Initiator))
            {
                if (!paired.Contains(seat))
                {
                    BeginUnpairedEncounterGroupFall(seat, gathering.Room);
                }
            }
        }

        if (encounters.Count > 0)
        {
            foreach (var request in encounters)
            {
                StartGroupEncounterApproach(request);
            }
        }
    }

    private void BeginUnpairedEncounterGroupFall(int seat, int room)
    {
        if (!_class.Roster.ContainsKey(seat))
        {
            return;
        }

        double until = _clock + IdleDelay(seat, fallen: true);
        _ready[seat] = until;
        var plan = new NpcPlan((int)CampusAction.None, null, room);
        var fallen = new Routine(seat, plan, running: false)
        {
            Stage = Stage.Acting,
            Until = until,
        };
        _routines[seat] = fallen;
        _publicSlapRecovery[seat] = (fallen, until);
        if (IsManualPlayer(seat))
        {
            PlayerEncounterGroupFall?.Invoke();
        }
        else
        {
            _actors.SetMotion(
                seat,
                false,
                gesture: CampusGesture.FightFall);
        }
    }
}
