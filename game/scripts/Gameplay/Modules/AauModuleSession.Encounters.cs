using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Modules;

internal sealed record AauEncounterContext(int DominantSeat, int SubmissiveSeat, CampusEncounterSession Encounter, bool Skipped = false) : AauEventContext
{
    internal int Position { get; set; } = -1;
    internal bool SwapRequested { get; set; }
}

internal sealed record AauEncounterEndContext(int ActiveSeat, int PassiveSeat) : AauEventContext;

internal sealed partial class AauModuleSession
{
    private sealed class ModuleEncounterView(int initiatorSeat, int recipientSeat, int originalPlayerSeat)
    {
        internal int InitiatorSeat { get; } = initiatorSeat;
        internal int RecipientSeat { get; } = recipientSeat;
        internal int OriginalPlayerSeat { get; } = originalPlayerSeat;
        internal ModuleActorIdentity? Player { get; set; }
        internal ModuleActorIdentity? Target { get; set; }
        internal CampusEncounterSession? Encounter { get; set; }
        internal CampusConversationSession? EndingTalk { get; set; }
        internal AauPlayerTalkContext? ClosingFrame { get; set; }
        internal bool CloseRequested { get; set; }
        internal Dictionary<CampusSocialState.Actor, EncounterActorActivity> SavedActivities { get; } = [];

        internal void RememberActivity(CampusSocialState.Actor actor)
        {
            SavedActivities.TryAdd(actor, new(actor.NpcStatusOverride, actor.NpcInteractionLock));
        }
    }

    private readonly record struct EncounterActorActivity(CampusAiState? Status, byte InteractionLock);

    private ModuleEncounterView? _moduleEncounterView;
    private CampusEncounterSession? _renderedEncounter;
    private CampusEncounterSession? _skippedEncounter;
    private bool _encounterAiRequested;
    private bool _encounterExitLocked = true;
    private bool _condomOverride;
    private bool _condomValue;

    private ModuleEncounterView? EncounterPerspective => _moduleEncounterView is { Player: { } player } view && IsCurrentActor(player) ? view : null;
    private int ScriptPlayerSeat => EncounterPerspective?.Player?.Seat ?? _game.ModulePlayerSeat;

    static partial void AddEncounterOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.StartHScene, StartScriptedEncounter);
        operations.Action(AauActionOpcode.RestoreEncounterPlayer, static (invocation, _) => invocation.Session.RestoreModulePlayer());
        operations.Action(AauActionOpcode.IsConsensualH, static (invocation, operands) => SetEncounterRouteFlags(invocation, operands[0].Integer));
        operations.Action(AauActionOpcode.SetH_AI, static (invocation, operands) => invocation.Session.SetEncounterAi(operands[0].Boolean));
        operations.Action(AauActionOpcode.Set_H_AI_LOCK, static (invocation, operands) => invocation.Session.SetEncounterExitLock(operands[0].Boolean));
        operations.Action(AauActionOpcode.SwitchActiveInH, static (invocation, _) => SwapEncounterRoles(invocation.Signal));
        operations.Action(AauActionOpcode.ChangeHPosition, static (invocation, operands) => SetEncounterPosition(invocation.Signal, operands[0].Integer));
        operations.Action(AauActionOpcode.CondomOverride, static (invocation, operands) => invocation.Session.SetCondomOverride(operands[0].Boolean));
        operations.Action(AauActionOpcode.CondomValue, static (invocation, operands) => invocation.Session.SetCondomValue(operands[0].Boolean));
        operations.Expression(AauIntegerOpcode.GetHPosition, static (invocation, _) => new(EncounterEvent(invocation.Signal)?.Position ?? -1));
        operations.Expression(AauIntegerOpcode.GetDominantInH, static (invocation, _) => new(EncounterEvent(invocation.Signal)?.DominantSeat ?? -1));
        operations.Expression(AauIntegerOpcode.GetSubmissiveInH, static (invocation, _) => new(EncounterEvent(invocation.Signal)?.SubmissiveSeat ?? -1));
        operations.Expression(AauIntegerOpcode.GetActiveInH, static (invocation, _) => new(ReadEncounterSlot(invocation, first: true)));
        operations.Expression(AauIntegerOpcode.GetPassiveInH, static (invocation, _) => new(ReadEncounterSlot(invocation, first: false)));
        operations.Expression(AauBooleanOpcode.GetCondomOverride, static (invocation, _) => new(invocation.Session._condomOverride));
        operations.Expression(AauBooleanOpcode.GetCondomValue, static (invocation, _) => new(invocation.Session._condomValue));
    }

    private static void StartScriptedEncounter(Invocation invocation, AauValue[] operands)
    {
        int? routeFlags = invocation.EncounterRouteFlags;
        invocation.EncounterRouteFlags = null;
        if (routeFlags.HasValue)
        {
            if (EncounterConversation(invocation) is { } conversation)
                conversation.ModuleRouteFlags = null;
            else if (invocation.Signal.Context is AauConversationEndContext { Outcome: { } outcome })
                outcome.ModuleRoute = null;
        }

        invocation.Session.StartScriptedEncounter(operands[0].Integer, operands[1].Integer, routeFlags);
    }

    private void StartScriptedEncounter(int initiator, int recipient, int? routeFlags)
    {
        if (_moduleEncounterView is not null || _renderedEncounter is not null || _skippedEncounter is not null)
            return;

        var view = new ModuleEncounterView(initiator, recipient, _game.ModulePlayerSeat)
        {
            Player = CurrentActor(initiator),
            Target = CurrentActor(recipient)
        };
        // DEVIATION: AA2U changes the global player pointer. Scope the override to the encounter so campus and save ownership follow the selected class member.
        _moduleEncounterView = view;
        try
        {
            _game.RequestModuleEncounter(initiator, recipient, routeFlags);
        }
        finally
        {
            if (_moduleEncounterView == view && view.Encounter is null)
            {
                // DEVIATION: a failed native Start H has no close event; a declined Reborn launch runs the same cleanup as a finished scene so triggers can rearm.
                view.Player = null;
                view.Target = null;
                RequestScriptedEncounterClose(view);
            }
        }
    }

    internal void ConfirmModuleEncounter(CampusEncounterSession encounter)
    {
        var request = encounter.Request;
        if (_moduleEncounterView is { Encounter: null } view && request.ModuleStarted && request.InitiatorSeat == view.InitiatorSeat && request.RecipientSeat == view.RecipientSeat)
            view.Encounter = encounter;
    }

    internal bool SuppressesEncounterInterruptions(CampusEncounterRequest request)
    {
        // Start H sets NoInterventionPC until cleanup restores the player's setting.
        return EncounterPerspective is { Encounter: { } encounter } && ReferenceEquals(encounter.Request, request);
    }

    private void SelectScriptPlayer(AauTriggerEvent signal, int seat)
    {
        if (EncounterPerspective is { } view)
        {
            if (CurrentActor(seat) is { } actor)
                view.Player = actor;
            return;
        }

        _game.SelectModulePlayer(signal, seat);
    }

    private void RestoreModulePlayer()
    {
        if (_moduleEncounterView is not { Player: { } player } view)
            return;

        view.Player = null;
        view.Target = null;
        if (IsCurrentActor(player))
            SetIdle(player.Seat);
        SetIdle(view.OriginalPlayerSeat);

        void SetIdle(int seat)
        {
            if (_game.Social.ActorAt(seat) is { } actor)
            {
                view.RememberActivity(actor);
                actor.NpcStatusOverride = CampusAiState.Idle;
            }
        }
    }

    internal bool StartRenderedEncounter(CampusEncounterSession encounter)
    {
        _renderedEncounter = encounter;
        encounter.ModuleEncounterAi = _encounterAiRequested;
        encounter.ModuleEncounterExitLocked = _encounterExitLocked;
        var context = EncounterRoles(encounter);
        Dispatch(new(AauEventId.EncounterStarted, ScriptPlayerSeat, context));

        return context.SwapRequested;
    }

    internal void StartSkippedEncounter(CampusEncounterSession encounter)
    {
        _skippedEncounter = encounter;
        if (HasListeners(AauEventId.EncounterStarted))
            Dispatch(new(AauEventId.EncounterStarted, ScriptPlayerSeat, EncounterRoles(encounter, skipped: true)));
    }

    internal void FinishSkippedEncounter(CampusEncounterSession encounter, bool completed)
    {
        if (_skippedEncounter != encounter)
            return;

        try
        {
            if (completed)
            {
                ConfirmModuleEncounter(encounter);
                NotifyEncounterEnded(encounter);
            }
        }
        finally
        {
            _skippedEncounter = null;
        }
    }

    internal AauEncounterContext ChooseRenderedPosition(CampusEncounterSession encounter, int position)
    {
        var context = EncounterRoles(encounter);
        context.Position = position;
        Dispatch(new(AauEventId.EncounterPositionChanged, ScriptPlayerSeat, context));

        return context;
    }

    internal void EndRenderedEncounter(CampusEncounterSession encounter, bool awaitAftermath = false)
    {
        if (_renderedEncounter != encounter)
        {
            if (!awaitAftermath)
                CompleteModuleEncounter(encounter);
            return;
        }

        _renderedEncounter = null;
        try
        {
            NotifyEncounterEnded(encounter);
        }
        finally
        {
            if (!awaitAftermath)
                CompleteModuleEncounter(encounter);
            if (encounter.UsesEncounterAi || _encounterAiRequested)
                ResetEncounterAi();
        }
    }

    private void NotifyEncounterEnded(CampusEncounterSession encounter)
    {
        if (!HasListeners(AauEventId.EncounterEnded))
            return;

        Dispatch(new(AauEventId.EncounterEnded, ScriptPlayerSeat, new AauEncounterEndContext(EncounterSlot(encounter, first: true), EncounterSlot(encounter, first: false))));
    }

    internal void CompleteModuleEncounter(CampusEncounterSession encounter, bool waitForEndingTalk = false)
    {
        if (_moduleEncounterView is not { } view || view.Encounter != encounter)
            return;

        if (waitForEndingTalk && _playerTalk is { } endingTalk)
            view.EndingTalk = endingTalk;
        else if (view.EndingTalk is null)
            RequestScriptedEncounterClose(view);
    }

    private void RequestScriptedEncounterClose(ModuleEncounterView view)
    {
        view.CloseRequested = true;
        CloseScriptedEncounter();
    }

    private void CloseScriptedEncounter()
    {
        // A launch may fail within an action. Let the initiating trigger finish setting up its cleanup state first.
        if (_dispatchDepth != 0 || _moduleEncounterView is not { CloseRequested: true } view)
            return;

        view.CloseRequested = false;
        try
        {
            DispatchPlayerConversationState(ScriptPlayerSeat, view.ClosingFrame ?? new(AauPlayerTalkState.Closed, 0, (int)CampusAction.EncounterEnding));
        }
        finally
        {
            RestoreModulePlayer();
            _moduleEncounterView = null;
            foreach (var (actor, activity) in view.SavedActivities)
            {
                if (!ReferenceEquals(_game.Social.ActorAt(actor.Seat), actor))
                    continue;

                actor.NpcStatusOverride = activity.Status;
                actor.NpcInteractionLock = activity.InteractionLock;
            }

            if (view.Encounter is not { RenderedStarted: true })
                ResetEncounterAi();
        }
    }

    private void TrackEncounterActivity(CampusSocialState.Actor actor)
    {
        if (_moduleEncounterView is { } view &&
            (actor.Seat == view.InitiatorSeat || actor.Seat == view.RecipientSeat || actor.Seat == view.OriginalPlayerSeat || actor.Seat == view.Player?.Seat || actor.Seat == view.Target?.Seat))
            view.RememberActivity(actor);
    }

    private AauEncounterResume? CaptureScriptedEncounter()
    {
        return _moduleEncounterView is { Encounter: not null } view
            ? new(view.InitiatorSeat, view.RecipientSeat, view.Player?.Seat, view.Target?.Seat)
            : null;
    }

    private void ResumeScriptedEncounter(AauEncounterResume encounter)
    {
        var view = new ModuleEncounterView(encounter.InitiatorSeat, encounter.RecipientSeat, _game.ModulePlayerSeat)
        {
            Player = CurrentActor(encounter.PlayerSeat),
            Target = CurrentActor(encounter.TargetSeat)
        };
        _moduleEncounterView = view;
        // The class save resumes on campus. Notify the triggers with their saved scene perspective and then release it.
        RequestScriptedEncounterClose(view);
    }

    private void ResetEncounterAi()
    {
        _encounterAiRequested = false;
        _encounterExitLocked = true;
    }

    internal bool EncounterProtection(bool stockProtection)
    {
        return _condomOverride ? _condomValue : stockProtection;
    }

    private static AauEncounterContext EncounterRoles(CampusEncounterSession encounter, bool skipped = false)
    {
        var request = encounter.Request;

        return encounter.InitiatorPlaysFirstCampusClip ? new(request.InitiatorSeat, request.RecipientSeat, encounter, skipped) : new(request.RecipientSeat, request.InitiatorSeat, encounter, skipped);
    }

    private static AauEncounterContext? EncounterEvent(AauTriggerEvent signal)
    {
        return signal.Id is AauEventId.EncounterStarted or AauEventId.EncounterPositionChanged ? signal.Context as AauEncounterContext : null;
    }

    private static void SwapEncounterRoles(AauTriggerEvent signal)
    {
        // Simulation uses the native saved actor order independently of rendered role swaps.
        if (EncounterEvent(signal) is { Skipped: false } context)
            context.SwapRequested = !context.SwapRequested;
    }

    private static void SetEncounterPosition(AauTriggerEvent signal, int position)
    {
        if (signal is { Id: AauEventId.EncounterPositionChanged, Context: AauEncounterContext context })
            context.Position = position;
    }

    private static int ReadEncounterSlot(Invocation invocation, bool first)
    {
        if (invocation.Signal.Context is AauEncounterEndContext ending)
            return first ? ending.ActiveSeat : ending.PassiveSeat;

        var encounter = EncounterEvent(invocation.Signal)?.Encounter ?? invocation.Session._renderedEncounter;

        return encounter is null ? -1 : invocation.Session.EncounterSlot(encounter, first);
    }

    private int EncounterSlot(CampusEncounterSession encounter, bool first)
    {
        int player = encounter.Request.ScenePlayerSeat(_game.ModulePlayerSeat);
        return encounter.OriginalFirstIsInitiator(player) == first ? encounter.Request.InitiatorSeat : encounter.Request.RecipientSeat;
    }

    private static CampusConversationSession? EncounterConversation(Invocation invocation)
    {
        return TalkContext(invocation)?.Conversation ?? (invocation.Signal.Context as AauConversationEndContext)?.Conversation;
    }

    private static void SetEncounterRouteFlags(Invocation invocation, int flags)
    {
        if (EncounterEvent(invocation.Signal) is { Encounter: { } encounter })
        {
            encounter.RouteFlags = flags;
            return;
        }

        // DEVIATION: AA2U writes a global route flag; AAReborn carries it through the owning interaction. Reason: other pairs can launch before that interaction continues.
        invocation.EncounterRouteFlags = flags;
        if (EncounterConversation(invocation) is { } conversation)
            conversation.ModuleRouteFlags = flags;
        else if (invocation.Signal.Context is AauConversationEndContext { Outcome: { Response: (int)CampusResponse.Accepted } outcome })
            outcome.ModuleRoute = invocation.Session._game.Social.BindModuleEncounterRoute(outcome.InitiatorSeat, outcome.RecipientSeat, flags);
    }

    private void SetEncounterAi(bool enabled)
    {
        if (_skippedEncounter is not null)
            return;

        _encounterAiRequested = enabled;
        if (_renderedEncounter is { } encounter)
            encounter.ModuleEncounterAi = enabled;
    }

    private void SetEncounterExitLock(bool locked)
    {
        if (_skippedEncounter is not null)
            return;

        _encounterExitLocked = locked;
        if (_renderedEncounter is { } encounter)
            encounter.ModuleEncounterExitLocked = locked;
    }

    private void SetCondomOverride(bool enabled)
    {
        _condomOverride = enabled;
    }

    private void SetCondomValue(bool enabled)
    {
        _condomValue = enabled;
    }
}
