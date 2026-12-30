using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int TouchEncounterSelector = 15;
    private const int FirstPairedEncounterSelector = 16;
    private const int FirstBothEyesClosedStyle = 19;
    private const int LastBothEyesClosedStyle = 24;
    private const int FemaleEncounterGender = 1;
    private const int NativeIntroMotionSelector = 16;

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
        }
    };

    private readonly HashSet<int> _encounterParticipants = [];
    private RenderedEncounterPose? _renderedEncounterPose;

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
            if (_encounterParticipants.Contains(routine.Seat) || (routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat)) || (routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } otherParticipantSeat && _encounterParticipants.Contains(otherParticipantSeat)))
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
            foreach (Routine observerRoutine in _routines.Values.Where(routine => routine.Plan.Action is (int)CampusAction.ContestEncounter or (int)CampusAction.EncounterObserved or (int)CampusAction.JoinThreeCharacterEncounter && ((routine.Plan.TargetSeat is { } targetSeat && _encounterParticipants.Contains(targetSeat)) || (routine.Plan.AboutSeat is { } otherParticipantSeat && _encounterParticipants.Contains(otherParticipantSeat)))).ToArray())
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

    private sealed record RenderedEncounterPose(CampusActorLocation Player, SelectedPlayerIdentity PlayerIdentity, CampusActorLocation Partner, SelectedPlayerIdentity PartnerIdentity)
    {
        internal required int EncounterRoom { get; init; }
    }
}