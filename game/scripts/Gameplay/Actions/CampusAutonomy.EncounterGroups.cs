using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Actions.Dialogue;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int EncounterGroupAction = 117;
    private const double EncounterGroupFacingSeconds = 1;

    internal enum EncounterGroupRoute
    {
        PlayerInitiator = 0,
        PlayerParticipant = 1,
        NonChat = 2,
    }

    internal enum EncounterGroupPhase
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
        internal LookOnlyTurn? LeaderTurn;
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

    private bool BeginEncounterGroup(int observer, int proposalRoom, HashSet<int> busy)
    {
        bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(EncounterGroupAction, proposalRoom) == true &&
            !GameSession.EffectiveAutoPlayer &&
            !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
        var available = new List<NpcCandidate>();
        foreach (int candidateSeat in _class.Roster.Keys)
        {
            if (candidateSeat == observer || !TryTargetLocation(candidateSeat, out var location) || location.Room != proposalRoom ||
                IsManualPlayer(candidateSeat) && !canAskPlayer)
            {
                continue;
            }

            var activity = ReadAiActivity(candidateSeat);
            if (activity.CanBeContacted == false || activity.IsEncounterActive || activity.PreserveActivity || activity.InteractionLocked || activity.HasGroupEncounterPairContext ||
                activity.ActionId is GroupExcludedSpecialDoorEncounterAction or GroupExcludedPromisedDateAction || _manualInteractionSeats.Contains(candidateSeat) ||
                !IsAvailableOrdinaryTarget(candidateSeat, busy))
            {
                continue;
            }

            var candidate = new NpcCandidate(candidateSeat, proposalRoom);
            available.Add(candidate);
        }

        var group = _groupRules.BeginIncoming(
            EncounterGroupAction,
            observer,
            proposalRoom,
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
            group.ActionId,
            group.Initiator,
            group.DestinationRoom,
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
        var groupState = new EncounterGroupState(group, route)
        {
            Holding = route != EncounterGroupRoute.NonChat,
        };
        gathering.EncounterGroup = groupState;
        _gatherings.Add(gathering);
        foreach (int participantSeat in gathering.Seats)
        {
            if (IsManualPlayer(participantSeat))
            {
                continue;
            }

            var plan = new NpcPlan(EncounterGroupAction, null, gathering.DestinationRoom);
            var routine = new Routine(participantSeat, plan, running: false)
            {
                Gathering = gathering,
                Stage = RoutineStage.Gathering,
            };
            _routines[participantSeat] = routine;
            _world.SetMotion(participantSeat, new(false)
            {
                Action = EncounterGroupAction
            });
        }
    }

    private IReadOnlyList<CampusEncounterRequest> SelectEncounterGroupPairs(CampusGroupTask group)
    {
        global::AAReborn.Gameplay.Class.Social.CampusSocialState pairSelectionSocialState = _social;
        global::AAReborn.Gameplay.Class.Social.CampusGroupTask pairSelectionTask = group;
        global::AAReborn.Gameplay.Class.ClassData classDetails = _class;
        global::System.Func<int> pairSelectionDraw = Draw;
        global::AAReborn.Gameplay.AI.NpcPlanner pairSelectionPlanner = _planner;
        int destinationOccupantCount = RoomOccupants(group.DestinationRoom);

        return pairSelectionSocialState.SelectGroupEncounterPairs(
            pairSelectionTask,
            classDetails,
            pairSelectionDraw,
            pairSelectionPlanner,
            destinationOccupantCount,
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
            if (HasVisibleEncounterMotion(request) && TryTargetLocation(request.InitiatorSeat, out var initiatorLocation) &&
                TryTargetLocation(request.RecipientSeat, out var recipientLocation) && initiatorLocation.Room == location.Room &&
                recipientLocation.Room == location.Room &&
                (CanObserveEncounter(location.Pose, initiatorLocation.Pose) || CanObserveEncounter(location.Pose, recipientLocation.Pose)))
            {
                return true;
            }
        }

        return false;
    }

    private void ContinueEncounterGathering(Gathering gathering)
    {
        var groupState = gathering.EncounterGroup!;
        if (gathering.Failed || groupState.Task.Participants.Prepend(groupState.Task.Initiator).Any(
            seat => !_class.Roster.ContainsKey(seat) || !TryTargetLocation(seat, out var location) || location.Room != gathering.DestinationRoom))
        {
            ReleaseEncounterGathering(gathering, dispatch: false, fall: false);

            return;
        }

        switch (groupState.Phase)
        {
            case EncounterGroupPhase.Announce:
                AnnounceEncounterGroup(gathering, groupState);
                groupState.Phase = EncounterGroupPhase.Hold;
                break;
            case EncounterGroupPhase.Hold:
                HoldEncounterGroup(gathering, groupState);
                break;
            case EncounterGroupPhase.WaitForProposal:
                ContinueEncounterGroupProposal(gathering, groupState);
                break;
            case EncounterGroupPhase.AwaitAnswer:
                break;
            case EncounterGroupPhase.WaitForReply:
                ContinueEncounterGroupReply(gathering, groupState);
                break;
            case EncounterGroupPhase.Dispatch:
                DispatchEncounterGroup(gathering, groupState);
                break;
            case EncounterGroupPhase.CancelAfterProposal:
                CancelEncounterGroupAfterProposal(gathering);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(groupState.Phase));
        }
    }

    private void ContinueEncounterGroupReply(Gathering gathering, EncounterGroupState groupState)
    {
        if (_clock >= gathering.GroupSpeechUntil)
        {
            groupState.Phase = EncounterGroupPhase.Dispatch;
        }
    }

    private void DispatchEncounterGroup(Gathering gathering, EncounterGroupState groupState)
    {
        if (groupState.Route == EncounterGroupRoute.PlayerParticipant)
        {
            groupState.Encounters = SelectEncounterGroupPairs(groupState.Task);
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

    private void AnnounceEncounterGroup(Gathering gathering, EncounterGroupState groupState)
    {
        _encounterReactionActors.Remove(gathering.Initiator);
        var playback = groupState.Route != EncounterGroupRoute.NonChat && _lowTalk.EncounterGroupProposalVoice(_class.Roster[gathering.Initiator]) is { } voice
            ? _callbacks.PlayPublicVoice?.Invoke(gathering.Initiator, gathering.DestinationRoom, voice) : null;
        PrepareGroupVoice(gathering, playback, StartAnnouncement);

        void StartAnnouncement(double duration)
        {
            // Convert the audio slot's real seconds to the scaled campus clock.
            gathering.GroupDialogueUntil = _clock + Engine.TimeScale * duration;
            gathering.GroupSpeechUntil = gathering.GroupDialogueUntil;
            if (groupState.Route == EncounterGroupRoute.PlayerInitiator)
            {
                PlayerGroupCall?.Invoke();
            }
            else
            {
                _world.SetMotion(gathering.Initiator, new(false)
                {
                    Action = EncounterGroupAction,
                    Gesture = CampusGesture.CallGroup
                });
            }

            if (groupState.Route == EncounterGroupRoute.NonChat)
                groupState.Encounters = SelectEncounterGroupPairs(groupState.Task);

            groupState.FacingUntil = _clock + EncounterGroupFacingSeconds;
        }
    }

    private void HoldEncounterGroup(Gathering gathering, EncounterGroupState groupState)
    {
        if (groupState.Task.Participants.Count == 0 ||
            groupState.Route != EncounterGroupRoute.PlayerParticipant && groupState.Encounters.Count == 0)
        {
            groupState.Phase = EncounterGroupPhase.CancelAfterProposal;

            return;
        }

        if (groupState.Route == EncounterGroupRoute.PlayerInitiator)
        {
            PlayerEncounterGroupCost?.Invoke();
        }

        if (groupState.Route == EncounterGroupRoute.PlayerParticipant)
        {
            groupState.ReplySeat = _class.PlayerSeat;
        }
        else
        {
            var replies = groupState.Task.Participants.ToArray();
            CampusRandom.Shuffle(
                replies,
                Draw);
            groupState.ReplySeat = replies[0];
        }
        // 5A9E90 starts state 8 on the leader with 59FD00's selected invitee.
        if (groupState.Route == EncounterGroupRoute.NonChat && groupState.ReplySeat is { } inviteeSeat &&
            TryTargetLocation(gathering.Initiator, out var leader) && TryTargetLocation(inviteeSeat, out var invitee))
        {
            groupState.LeaderTurn = BeginLookOnlyTurn(gathering.Initiator, leader.Pose, invitee.Pose.Origin);
        }

        groupState.Holding = true;
        foreach (int attendeeSeat in groupState.Task.Participants)
        {
            if (!IsManualPlayer(attendeeSeat) && _world.Location(attendeeSeat) is { } participant &&
                TryTargetLocation(gathering.Initiator, out var initiator))
            {
                var facing = Face(participant.Pose, initiator.Pose.Origin);
                _world.Move(attendeeSeat, participant.Room, facing);
            }
        }

        groupState.Phase = EncounterGroupPhase.WaitForProposal;
    }

    private void ContinueEncounterGroupProposal(Gathering gathering, EncounterGroupState groupState)
    {
        if (groupState.LeaderTurn is { Progress: < 1 } turn && TryTargetLocation(gathering.Initiator, out var leader))
            AdvanceLookOnlyTurn(turn, gathering.Initiator, leader);

        if (groupState.Route == EncounterGroupRoute.PlayerParticipant)
        {
            if (_clock >= groupState.FacingUntil)
            {
                groupState.Phase = EncounterGroupPhase.AwaitAnswer;
                OpenIncomingGroup?.Invoke(groupState.Task);
            }

            return;
        }

        if (_clock < gathering.GroupSpeechUntil ||
            groupState.Route == EncounterGroupRoute.NonChat && _clock < groupState.FacingUntil)
        {
            return;
        }

        if (groupState.Route == EncounterGroupRoute.PlayerInitiator && groupState.ReplySeat is { } reply)
        {
            const int acceptedGroupReply = 49;
            PlayGroupSpeech(
                gathering,
                reply,
                acceptedGroupReply,
                null);
            groupState.Phase = EncounterGroupPhase.WaitForReply;
        }
        else
        {
            groupState.Phase = EncounterGroupPhase.Dispatch;
        }
    }

    private bool AnswerIncomingEncounterGroup(CampusGroupTask invitation, int responseCode)
    {
        var gathering = _gatherings.FirstOrDefault(
            candidate => candidate.EncounterGroup is { Phase: EncounterGroupPhase.AwaitAnswer } awaitingGroupState &&
                ReferenceEquals(awaitingGroupState.Task, invitation));
        if (gathering is null)
        {
            return false;
        }

        var groupState = gathering.EncounterGroup!;
        bool playerAccepted = responseCode == (int)CampusResponse.Accepted;
        var participants = playerAccepted ? invitation.Participants : invitation.Participants.Where(
            seat => seat != _class.PlayerSeat).ToArray();
        groupState.Task = invitation with
        {
            Participants = participants,
            PlayerResponded = true,
        };
        groupState.Phase = participants.Count == 0 ? EncounterGroupPhase.CancelAfterProposal : EncounterGroupPhase.Dispatch;

        return playerAccepted;
    }

    private CampusAiActivity? ReadEncounterGatheringActivity(int actorSeat)
    {
        if (ReadEncounterGroupApproachActivity(actorSeat) is { } approaching)
        {
            return approaching;
        }

        foreach (var gathering in _gatherings)
        {
            if (gathering.EncounterGroup is not { } groupState ||
                actorSeat != groupState.Task.Initiator && !groupState.Task.Participants.Contains(actorSeat))
            {
                continue;
            }

            bool lookingAtInvitee = actorSeat == gathering.Initiator && groupState.LeaderTurn is not null;

            return new CampusAiActivity(
                AiState: (int)(lookingAtInvitee ? CampusAiState.LookOnly : CampusAiState.Idle),
                ActionId: EncounterGroupAction,
                ControllerTargetSeat: lookingAtInvitee ? groupState.ReplySeat : null,
                GestureId: _world.NativeGesture(actorSeat),
                CanBeContacted: false,
                PreserveActivity: groupState.Holding);
        }

        return null;
    }

    private void ReleaseEncounterGathering(Gathering gathering, bool dispatch, bool fall)
    {
        var groupState = gathering.EncounterGroup!;
        var encounters = dispatch ? groupState.Encounters : [];
        var paired = encounters.SelectMany(
            request => new[]
            {
                request.InitiatorSeat,
                request.RecipientSeat
            }).ToHashSet();
        _gatherings.Remove(gathering);
        foreach (int participantSeat in gathering.Seats)
        {
            if (_routines.TryGetValue(participantSeat, out var routine) && routine.Gathering == gathering)
            {
                _routines.Remove(participantSeat);
                _world.SetMotion(participantSeat, new(false));
                if (!paired.Contains(participantSeat) && !fall)
                {
                    _ready[participantSeat] = _clock + IdleDelay(participantSeat);
                }
            }
        }

        bool includesPlayer = groupState.Task.Participants.Any(
            IsManualPlayer);
        if (groupState.Route == EncounterGroupRoute.PlayerInitiator || includesPlayer)
        {
            if (PlayerActivityFinished is { } finished)
            {
                bool hasEncounters = encounters.Count > 0;
                finished(
                    EncounterGroupAction,
                    groupState.Task.Initiator,
                    groupState.Task.Participants,
                    hasEncounters,
                    null);
            }
        }

        if (fall)
        {
            foreach (int unpairedSeat in groupState.Task.Participants.Append(groupState.Task.Initiator))
            {
                if (!paired.Contains(unpairedSeat))
                {
                    BeginUnpairedEncounterGroupFall(unpairedSeat, gathering.DestinationRoom);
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

    private void BeginUnpairedEncounterGroupFall(int participantSeat, int recoveryRoom)
    {
        if (!_class.Roster.ContainsKey(participantSeat))
        {
            return;
        }

        double until = _clock + IdleDelay(participantSeat, fallen: true);
        _ready[participantSeat] = until;
        var fallenRecoveryPlan = new NpcPlan((int)CampusAction.None, null, recoveryRoom);
        var fallen = new Routine(participantSeat, fallenRecoveryPlan, running: false)
        {
            Stage = RoutineStage.Acting,
            Until = until,
        };
        _routines[participantSeat] = fallen;
        _publicSlapRecovery[participantSeat] = (fallen, until);
        if (IsManualPlayer(participantSeat))
        {
            PlayerEncounterGroupFall?.Invoke();
        }
        else
        {
            _world.SetMotion(participantSeat, new(false)
            {
                Gesture = CampusGesture.FightFall
            });
        }
    }
}
