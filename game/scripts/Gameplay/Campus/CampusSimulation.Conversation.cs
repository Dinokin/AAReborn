using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal enum CampusContactKind
{
    Greeting,
    Incoming,
    FightReply,
    DoorReply,
    PublicSlap,
    EncounterEnding,
    Home
}

internal readonly record struct CampusContactRequest(int Partner, CampusContactKind Kind, NpcPlan? Incoming, int? DateInitiator);
internal readonly record struct CampusContactOpening(CampusActorLocation Location, int? InterruptedPartner, int? DateInitiator, CampusGreetingContext? Greeting, bool Busy = false);

internal readonly record struct CampusContactClosure(int Partner)
{
    internal CampusSocialOutcome? Outcome { get; init; }
    internal CampusEncounterRequest? InterruptedEncounter { get; init; }
    internal CampusEncounterInterruptionResult? EncounterResult { get; init; }
    internal int? InterruptedPartner { get; init; }
    internal CampusManualIntervention? Intervention { get; init; }
    internal bool CompletedDate { get; init; }
    internal bool DepartingDate { get; init; }
    internal bool PublicSlapCompleted { get; init; }
    internal bool FightReply { get; init; }
    internal bool HasGreeting { get; init; }
}

internal readonly record struct CampusContactRelease(CampusManualFight? Fight, bool Fallen, bool DeferFightEnd);

internal sealed partial class CampusSimulation
{
    private bool _fightImpact;
    private CampusManualFight? Fight { get; set; }
    internal CampusManualFight? ActiveFight => Fight is { InProgress: true } fight ? fight : null;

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

    internal CampusGesture BeginFight(CampusSocialOutcome outcome)
    {
        Fight = new CampusManualFight(_session.Social, outcome, Details.PlayerSeat);
        _fightImpact = false;
        PlayerBusy = true;
        int player = Details.PlayerSeat;
        int partner = Fight.Partner;

        World.SetMotion(partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = player,
            Gesture = CampusAutonomy.FightStance(_session.Social.FightStyle(partner))
        });

        return CampusAutonomy.FightStance(_session.Social.FightStyle(player));
    }

    internal bool? ResolveFightImpact()
    {
        _fightImpact = true;

        if (Fight!.ResolveImpact() is not { } winner)
            return null;

        int player = Details.PlayerSeat;

        if (winner != player)
            return true;

        World.SetMotion(Fight.Partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = player,
            Gesture = CampusGesture.FightFall
        });

        return false;
    }

    internal void FinishFightPresentation()
    {
        Fight!.FinishPresentation();
        PlayerBusy = false;
    }

    internal void EndFightWithoutReply()
    {
        CampusManualFight fight = Fight!;
        ClearFight();
        World.SetMotion(fight.Partner, new CampusActorMotion(false));
        fight.EndConversation();
    }

    private void ClearFight()
    {
        Fight = null;
        _fightImpact = false;
    }

    internal void BeginGustReaction(int partner)
    {
        World.SetMotion(partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.GustOfWind,
            Partner = Details.PlayerSeat,
            Gesture = CampusAutonomy.FightReceive(_session.Social.FightStyle(partner))
        });
    }

    internal bool CanOpenPublicSlap(int initiator, NpcPlan plan) => plan is { Action: (int)CampusAction.PublicSlap } && plan.TargetSeat == Details.PlayerSeat && !Travel.InDoorway && Travel.PursuitSeat is null && _session.Social.CanBeginManualPublicSlap(initiator, Details.PlayerSeat);

    internal CampusManualIntervention? BeginManualIntervention(int observer, NpcPlan plan, CampusConversationReservation? conversation, Action stopPresentation)
    {
        if (plan.Action is not (>= (int)CampusAction.ContestConversation and <= (int)CampusAction.FightIntervention) || plan.TargetSeat is not { } selected || plan.AboutSeat is not { } other || Autonomy is null || Travel.InDoorway || World.Location(observer) is not { } actor || actor.Room != World.PlayerLocation.Room)
            return null;

        int npc = selected == Details.PlayerSeat ? other : selected;

        if (World.Location(npc) is not { } partner || partner.Room != actor.Room)
            return null;

        bool interruptible = plan.Action switch
        {
            (int)CampusAction.ContestConversation or (int)CampusAction.ConversationIntervention => conversation is { Intervention: null, OtherSeat: null, Action: not (int)CampusAction.PublicSlap } talk && talk.Partner == npc,
            (int)CampusAction.FightIntervention => !_fightImpact && ActiveFight?.CanInterrupt(selected, other) == true,
            _ => false
        };

        if (!interruptible || !_session.Social.CanBeginManualIntervention(plan.Action, observer, selected, other))
            return null;

        // The previous chat must be destroyed before the new action starts (5712D0, 4EB830).
        ActiveFight?.Cancel();
        stopPresentation();

        if (plan.Action == (int)CampusAction.ContestConversation)
            Autonomy.RetireManualConversation(npc);

        if (ActiveFight is not null)
        {
            PlayerBusy = false;
            EndFightWithoutReply();
        }

        return _session.Social.BeginManualIntervention(plan.Action, observer, selected, other, Autonomy.SetManualInterventionContext);
    }

    internal CampusContactOpening? OpenContact(CampusContactRequest request)
    {
        int seat = request.Partner;
        int room = World.PlayerLocation.Room;

        if (World.Location(seat) is not { } partner || (partner.Room != room && request.Kind is not (CampusContactKind.DoorReply or CampusContactKind.EncounterEnding)))
            return null;

        CampusPlayerContact? contact = request.Kind == CampusContactKind.Greeting ? Autonomy!.ResolvePlayerContact(seat, room) : null;

        if (contact is { Status: CampusPlayerContactStatus.Unavailable } || (request.Kind == CampusContactKind.PublicSlap && Autonomy?.CanStartPlayerActivity(seat) == false))
            return new CampusContactOpening(partner, null, null, null, true);

        bool greeting = request.Kind == CampusContactKind.Greeting && contact?.PartnerSeat is null;
        bool playerDate = greeting && Autonomy!.IsPromisedDateContact(Details.PlayerSeat, seat);
        bool date = playerDate || request.Incoming is { Action: (int)CampusAction.PromisedDate };
        CampusGreetingContext? context = greeting && !playerDate ? Autonomy!.BeginManualGreetingContact(seat) : null;

        if (playerDate)
            Autonomy!.BeginManualPromisedDateContact(seat);

        return new CampusContactOpening(partner, contact?.PartnerSeat, date ? request.DateInitiator ?? (playerDate ? Details.PlayerSeat : seat) : null, context);
    }

    internal void FaceContact(CampusContactRequest request, CampusContactOpening opening)
    {
        CampusActorLocation player = World.PlayerLocation;
        CampusActorLocation partner = opening.Location;

        if (partner.Room != player.Room)
            return;

        Vector3 towardPartner = partner.Pose.Origin - player.Pose.Origin;

        if (towardPartner.X == 0 && towardPartner.Z == 0)
            return;

        World.FacePlayer(Mathf.Atan2(towardPartner.X, towardPartner.Z));

        if (opening.InterruptedPartner is not null || request.Kind == CampusContactKind.PublicSlap)
            return;

        Vector3 towardPlayer = player.Pose.Origin - partner.Pose.Origin;
        var facing = new Basis(Vector3.Up, Mathf.Atan2(towardPlayer.X, towardPlayer.Z));
        World.Move(request.Partner, player.Room, new Transform3D(facing, partner.Pose.Origin));
    }

    internal CampusContactRelease CloseContact(in CampusContactClosure contact)
    {
        Autonomy?.CloseConversationInterruption(contact.InterruptedEncounter, contact.EncounterResult, contact.Partner, contact.InterruptedPartner);
        CampusManualFight? completedFight = contact.FightReply ? Fight : null;
        var fallen = false;

        if (contact.CompletedDate)
        {
            Autonomy?.CompletePromisedDateReturn(contact.Partner);
        }
        else if (!contact.DepartingDate)
        {
            if (contact.Intervention is { } intervention)
            {
                if (!intervention.Completed)
                    _session.Social.CancelManualIntervention(intervention);

                Autonomy?.CompleteManualInterventionPrompt(intervention.Observer);
            }
            else if (contact.PublicSlapCompleted)
            {
                Autonomy?.CompleteManualSlapPrompt(contact.Partner);
                fallen = true;
            }
            else if (completedFight is { Winner: { } winner })
            {
                Autonomy?.CompleteManualFight(completedFight.Outcome, winner);
                ClearFight();
                fallen = winner != Details.PlayerSeat;
            }
            else
            {
                Autonomy?.ReleaseConversationReservation(contact.Partner, contact.Outcome);
            }
        }

        if (contact.HasGreeting)
            Autonomy?.CompleteManualGreeting(contact.Partner);

        return new CampusContactRelease(completedFight, fallen, contact.Outcome is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted });
    }

    internal bool ResumeAfterContact(bool gustReaction)
    {
        if (!gustReaction)
            return false;

        // EndTalk can dispatch modules. Start recovery after that callback to preserve the order of random draws.
        Autonomy?.BeginManualFallRecovery(CampusAction.GustOfWind);

        return true;
    }
}