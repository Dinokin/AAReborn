using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusSimulation
{
    private CampusEncounterRequest? _skipClassEncounter;

    internal bool PlayerBusy { get; private set; }
    internal CampusEncounterRequest? WorldEncounter { get; private set; }
    internal CampusEncounterRequest? GroupEncounterApproach { get; private set; }
    private CampusEncounterRequest? SpecialDoorEncounter { get; set; }

    internal void HoldPlayerForPresentation()
    {
        PlayerBusy = true;
    }

    internal void ReleasePlayer()
    {
        PlayerBusy = false;
    }

    internal HashSet<int> UpdateReservations(CampusConversationReservation? conversation)
    {
        var reservations = new CampusManualReservations
        {
            Conversation = conversation,
            IncomingGroup = Activities.IncomingGroup?.Task,
            Fight = Fight,
            GesturePartner = World.PairedGesturePartner,
            Outing = Activities.Outing,
            ShowFightFall = _fightImpact,
            PlayerBusy = PlayerBusy,
            Dismissing = World.PlayerTravel.DismissalDestination is not null
        };

        return Autonomy!.UpdateManualReservations(reservations);
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, Func<int, bool> queueRoomRoute, Action stopWalking)
    {
        int room = World.PlayerLocation.Room;

        if (CampusPlayerTravel.HandlesDismissal(outcome, Details.PlayerSeat))
        {
            if (Travel.DismissalRoom(outcome, room) is { } destination)
            {
                Autonomy?.TakeManualPlayerControl();
                Travel.StartDismissal(destination, queueRoomRoute);
            }

            return;
        }

        if (Autonomy is not { } autonomy || autonomy.ExecutePlayerOrder(outcome) || autonomy.PlanManualPlayerActivity(outcome, room, GameSession.EffectiveAutoPlayer) is not { } route || (!route.FollowsInitiator && route.Destination != room && !queueRoomRoute(route.Destination)))
            return;

        Activities.RememberActivity(outcome);

        if (route.FollowsInitiator)
            stopWalking();
        else if (route.Destination != room)
            Travel.SetActivityDestination(route.Destination, route.WalkInside);

        PlayerBusy = true;
        autonomy.StartPlayerActivity(outcome, route.Destination);
    }

    internal void StartFollowingNpc(CampusSocialOutcome outcome, CampusDeferredCommand? displacedCommand, Action stopWalking)
    {
        if (Autonomy is not { } autonomy || GameSession.EffectiveAutoPlayer || !autonomy.CanStartPlayerActivity(outcome.InitiatorSeat) || autonomy.SelectFollowResponseRoom(outcome.InitiatorSeat, World.PlayerLocation.Room) is not { } destination)
            return;

        // Automatic tasks must release the player before the guided trip reserves them.
        autonomy.TakeManualPlayerControl();
        stopWalking();
        PlayerBusy = true;
        autonomy.StartPlayerActivity(outcome, destination, displacedCommand);
    }

    internal void RecordSkipClass(CampusSocialOutcome outcome)
    {
        _session.Social.RecordSkipClass(outcome.InitiatorSeat, outcome.RecipientSeat, Clock.Period);
    }

    internal CampusEncounterRequest? CompleteSkipClass(CampusSocialOutcome outcome, int room)
    {
        SkipClassContinuation continuation = Autonomy!.CompleteSkipClass(outcome, room, Clock);
        _skipClassEncounter = continuation.DeferredEncounter ?? _skipClassEncounter;

        return continuation.ImmediateEncounter;
    }

    internal CampusEncounterRequest? TakeDeferredEncounter(int room)
    {
        if (_skipClassEncounter is not { } encounter)
            return null;

        _skipClassEncounter = null;

        return encounter with
        {
            EncounterRoom = room
        };
    }

    internal bool CanOpenIncomingGroup(int actionId, int room) => Travel.PursuitSeat is null && (!Travel.Walking || !CampusInteractionRules.PlayerInterruptionDisabled) && CampusGroupRules.InvitationReachesRoom(actionId, room, World.PlayerLocation.Room, World.Routes.HasExit);

    internal void BeginIncomingGroup(CampusGroupTask group)
    {
        Activities.OpenGroupInvitation(group);
        PlayerBusy = true;
    }

    internal void StartGroupCall(CampusGroupTask group)
    {
        World.SetMotion(group.Initiator, new CampusActorMotion(false)
        {
            Action = group.ActionId,
            Gesture = CampusGesture.CallGroup
        });
    }

    internal void AnswerIncomingGroup(CampusGroupTask group, CampusResponse response)
    {
        if (group.ActionId != (int)CampusAction.GroupEncounter)
            World.SetMotion(group.Initiator, new CampusActorMotion(false));

        PlayerBusy = Autonomy?.AnswerIncomingGroup(group, (int)response) == true;
    }

    internal void StartPlayerGroup(CampusGroupTask group)
    {
        PlayerBusy = true;
        Autonomy!.StartPlayerGroup(group);
    }

    internal Vector3? BeginGroupApproach(CampusEncounterRequest request, Action stopWalking)
    {
        if (World.Location(request.RecipientSeat) is not { } recipient || recipient.Room != World.PlayerLocation.Room)
            return null;

        stopWalking();
        GroupEncounterApproach = request;
        PlayerBusy = true;
        Travel.BeginPursuit(request.RecipientSeat, true);

        return recipient.Pose.Origin;
    }

    internal bool CompleteGroupApproach(int partner)
    {
        if (GroupEncounterApproach is not { } request || request.RecipientSeat != partner)
            return false;

        CancelGroupApproach(request);
        Autonomy?.CompletePlayerGroupEncounterApproach(partner);

        return true;
    }

    internal bool CancelGroupApproach(CampusEncounterRequest request)
    {
        if (GroupEncounterApproach != request)
            return false;

        GroupEncounterApproach = null;
        PlayerBusy = false;

        return true;
    }

    internal DoorTripResult BeginDoorTrip(int destination, int follower, CampusSocialOutcome outcome)
    {
        DoorTripResult result = Autonomy!.BeginDoorTrip(destination, follower, outcome);

        if (result == DoorTripResult.Walking)
            PlayerBusy = true;

        return result;
    }

    internal void BeginSpecialDoorEncounter(CampusEncounterRequest request)
    {
        PlayerBusy = true;
        SpecialDoorEncounter = request;
    }

    internal bool FinishSpecialDoorEncounter(CampusEncounterRequest request)
    {
        if (SpecialDoorEncounter != request)
            return false;

        SpecialDoorEncounter = null;
        PlayerBusy = false;

        return true;
    }

    internal bool CanStageEncounter(CampusEncounterRequest request) => WorldEncounter is null && Autonomy is not null && (request.ModuleStarted || request.Includes(Details.PlayerSeat));

    internal void StageEncounter(CampusEncounterRequest request)
    {
        WorldEncounter = request;

        if (!request.ModuleStarted)
            // DEVIATION: stop every pending hotspot on interruption so a later walk cannot open a stale picker.
            StopRoute();

        Autonomy!.StageRenderedEncounter(request);
        PlayerBusy = true;
    }

    internal void ReleaseEncounter()
    {
        WorldEncounter = null;
        Autonomy?.ReleaseEncounter();
        Autonomy?.RestoreRenderedEncounterPose();
        PlayerBusy = false;
    }
}