using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const ulong PostConversationDelayMilliseconds = 250;
    private CampusConversation? _conversation;

    private bool OpenIncomingConversation(int seat, NpcPlan plan)
    {
        if (_map.Visible || InDoorway)
            return false;

        return OpenConversation(seat, new ConversationPresentation(CampusContactKind.Incoming)
        {
            Incoming = plan
        });
    }

    private bool OpenConversation(int partnerSeat, ConversationPresentation presentation)
    {
        var request = new CampusContactRequest(partnerSeat, presentation.Kind, presentation.Incoming, presentation.DateInitiator);

        if (!CanNavigate || _simulation.OpenContact(request) is not { } opening)
            return false;

        if (opening.Busy)
        {
            ShowNotice("That classmate is busy.");

            return false;
        }

        PendingConversationPartner? preparation = presentation.Kind is CampusContactKind.Greeting or CampusContactKind.Incoming or CampusContactKind.PublicSlap ? TakeConversationPartner(partnerSeat, presentation.Kind == CampusContactKind.PublicSlap) : null;
        PendingConversationPartner? interruption = opening.InterruptedPartner is { } otherSeat ? TakeInterruptionPartner(otherSeat) : null;
        _population.MarkClassmate(null);
        StopWalking();
        _simulation.FaceContact(request, opening);
        _actor.Transform = _world.PlayerLocation.Pose;

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        CampusSocialState social = GameSession.Instance.Social;
        CampusEncounterRequest? entryEncounter = presentation.Door?.Encounter;
        Control? entryBackdrop = entryEncounter is not null ? EncounterBackdrop(entryEncounter) : null;

        if (entryEncounter is not null)
            _autonomy!.StageEncounterPose(entryEncounter);

        int conversationRoom = entryEncounter?.EncounterRoom ?? _currentRoom;
        int roomOccupants = _autonomy!.RoomOccupants(conversationRoom);

        void RequestCue(CampusCue cue)
        {
            CueRequested?.Invoke(cue);
        }

        _conversation = new CampusConversation
        {
            Name = "Conversation",
            RoomId = conversationRoom,
            RoomWind = _population.WindForRoom(conversationRoom),
            Period = Period,
            RoomOccupants = roomOccupants,
            MeetingWorld = _world,
            FightResult = presentation.Fight,
            InitialReply = presentation.Door,
            DialogueRoom = entryBackdrop is null ? _room : null,
            EntryBackdrop = entryBackdrop,
            HomeContinuation = presentation.Home,
            EncounterEndingResult = presentation.Ending?.Result,
            PreviousEncounterAppearance = presentation.Ending?.Appearance,
            IsPromisedDate = opening.DateInitiator.HasValue,
            DateInitiatorSeat = opening.DateInitiator,
            DateReturnOutcomeTier = presentation.DateOutcome,
            GreetingContext = opening.Greeting,
            PreparedPartner = presentation.Ending?.Models,
            PartnerPreparation = preparation,
            InterruptionPreparation = interruption
        };

        _conversation.Configure(_details, social, partnerSeat);

        if (presentation.Kind == CampusContactKind.PublicSlap)
        {
            _conversation.ConfigurePublicSlap();
        }
        else if (!opening.DateInitiator.HasValue && presentation.Incoming is { } proposal)
        {
            _conversation.ConfigureIncoming(proposal, partnerSeat);
        }
        else if (opening.InterruptedPartner is { } interruptedPartnerSeat)
        {
            CampusEncounterRequest? interruptedEncounter = _autonomy.BeginPlayerEncounterInterruption(partnerSeat, interruptedPartnerSeat);
            _conversation.ConfigureInterruption(interruptedPartnerSeat, interruptedEncounter);
        }

        StopConversationVoices(_conversation);
        _conversation.ThreeCharacterEncounterStarted += BeginThreeCharacterEncounter;
        _conversation.Closed += CloseConversation;
        _conversation.ActionResolved += ApplyConversationAction;
        _conversation.ReplyStarted += StartPairedGesture;
        _conversation.CueRequested += RequestCue;
        _conversation.GreetingStartledConsumed += () => _autonomy!.ConsumeGreetingStartled(partnerSeat);
        _conversation.GustReactionRequested += BeginGustReaction;
        _hud.Hide();
        PauseRoomActors(true);
        AddChild(_conversation);
        RefreshSimulationReservations();

        return true;
    }

    private void CloseConversation()
    {
        if (_conversation is not { } conversation)
            return;

        StopPairedGesture();

        if (VoiceListenerRoom != _currentRoom)
            StopNpcVoice();

        _conversation = null;

        CampusContactRelease release = _simulation.CloseContact(new CampusContactClosure(conversation.PartnerSeat)
        {
            InterruptedEncounter = conversation.InterruptedEncounter,
            EncounterResult = conversation.EncounterResult,
            InterruptedPartner = conversation.ResolvedInterruptionPartner,
            CompletedDate = conversation.CompletedDate,
            DepartingDate = conversation.DepartingDate,
            Intervention = conversation.ManualIntervention,
            PublicSlapCompleted = conversation.PublicSlapCompleted,
            FightReply = conversation.FightResult is not null,
            HasGreeting = conversation.GreetingContext is not null,
            Outcome = conversation.Outcome
        });

        if (release.Fallen)
            ShowFallenPlayer();
        else if (release.Fight is not null)
            _avatar?.ClearGesture();

        conversation.DeferFightConversationEnd = release.DeferFightEnd;
        CharacterModel.PreparedEncounterModels? partner = conversation.PartnerModels;

        if (conversation.EncounterResult is { Restart: true } restart)
            StoreConversationPartner(conversation.TakeRestartPartner(restart));

        RemoveChild(conversation);
        conversation.QueueFree();
        PauseRoomActors(false);

        if (_simulation.ResumeAfterContact(conversation.GustReaction))
            ShowFallenPlayer();

        RefreshSimulationReservations();
        _hud.SetTarget("");
        _hud.Show();
        _campusPressAllowedAt = Time.GetTicksMsec() + PostConversationDelayMilliseconds;
        release.Fight?.EndConversation();

        if (conversation.EncounterResult is { } encounterResult && conversation.InterruptedEncounter is { } interruptedEncounter)
        {
            GameSession.Instance.CompletePlayerEncounterInterruption(interruptedEncounter, encounterResult, _autonomy);
            EncounterInterruptionResolved?.Invoke(interruptedEncounter, encounterResult);
            RefreshHud();

            return;
        }

        if (conversation.DepartingDate)
        {
            BeginPromisedDateDeparture(conversation.PartnerSeat, conversation.DateInitiatorSeat!.Value);
            RefreshSimulationReservations();

            return;
        }

        if (conversation.CompletedDate)
        {
            RefreshSimulationReservations();
            RefreshHud();

            return;
        }

        if (conversation.EncounterEndingResult is not null && BeginHomeEncounterReturn())
        {
            RefreshSimulationReservations();
            RefreshHud();

            return;
        }

        CampusReplyResult reply = conversation.ResolveReplyContinuation(_currentRoom);

        if (!GameSettings.Instance.HighPolyCampus && reply.Continuation is not (CampusReplyContinuation.Encounter or CampusReplyContinuation.DoorEncounter))
            StoreConversationPartner(partner);

        switch (reply.Continuation)
        {
            case CampusReplyContinuation.DoorEncounter:
                BeginSpecialDoorEncounter(reply.Encounter!, partner);

                break;
            case CampusReplyContinuation.Encounter:
                RequestEncounters([reply.Encounter!], partner);

                break;
            case CampusReplyContinuation.Recruitment:
                ApplyRecruitment(reply.Outcome!, CampusRecruitmentMilestone.ReplyClosed);

                break;
            case CampusReplyContinuation.Fight:
                StartFight(reply.Outcome!);

                break;
            case CampusReplyContinuation.Follow:
                _simulation.StartFollowingNpc(reply.Outcome!, conversation.DisplacedCommand, StopWalking);

                break;
            case CampusReplyContinuation.Activity:
                _simulation.StartPlayerActivity(reply.Outcome!, QueueRoomRoute, StopWalking);

                if (Travel.DismissalDestination is not null)
                {
                    RefreshSimulationReservations();
                    RefreshHud();
                }

                break;
            case CampusReplyContinuation.None:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        RefreshSimulationReservations();
        RefreshHud();
    }

    private void ApplyConversationAction(CampusSocialOutcome outcome)
    {
        _periodClock.ChargeConversation(outcome, TimedPeriod);
        // 458D70 updates the manual recipient's club before the reply effects.
        ApplyRecruitment(outcome, CampusRecruitmentMilestone.Accepted);
    }

    private void ApplyRecruitment(CampusSocialOutcome outcome, CampusRecruitmentMilestone milestone)
    {
        if (GameSession.Instance.ApplyCampusRecruitment(_details, outcome, milestone) is { } member && outcome.RecipientSeat == _details.PlayerSeat)
            _player = member;
    }

    private readonly record struct ConversationPresentation(CampusContactKind Kind)
    {
        internal NpcPlan? Incoming { get; init; }
        internal CampusConversation.FightReply? Fight { get; init; }
        internal CampusConversation.DoorReply? Door { get; init; }
        internal CampusConversation.EncounterEnding? Ending { get; init; }
        internal CampusSocialOutcome? Home { get; init; }
        internal int? DateOutcome { get; init; }
        internal int? DateInitiator { get; init; }
    }
}