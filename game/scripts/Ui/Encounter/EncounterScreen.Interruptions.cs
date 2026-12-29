using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private CampusConversation? _encounterInterruptionOverlay;

    // Leave GUI events available to the overlaid original conversation controls,
    // but withhold them from the underlying scene's wheel/camera/playback handlers.
    private bool IsInterruptionActive => Session.InterruptionPending || _encounterInterruptionOverlay is not null;

    internal bool PrepareForInterruption(Action ready)
    {
        if (_encounterInterruptionOverlay is not null || !Session.TryPrepareInterruption())
            return false;

        FinishAfterWardrobe(ShowInterruption);

        return true;

        void ShowInterruption()
        {
            _motion.CancelWardrobe();
            StopEncounterAudio();
            GameSession.Instance.InterruptRenderedEncounter(Session);
            ShowInterruptionBackdrop();
            ready();
        }
    }

    internal bool PresentInterruption(CampusEncounterInterruption interruption, ClassData details, CampusScreen campus, Action<CampusEncounterInterruptionResult> finished)
    {
        if (_encounterInterruptionOverlay is not null || !Session.TryPresentInterruption())
            return false;

        StopEncounterAudio();
        _endButton.Hide();
        _refreshEncounterControls?.Invoke();
        GameSession.Instance.InterruptRenderedEncounter(Session);
        ShowInterruptionBackdrop();
        _background.GetNode<CanvasItem>("BackgroundTopBar").Hide();
        _background.GetNode<CanvasItem>("BackgroundBottomBar").Hide();
        _background.GetNode<CanvasItem>("BackgroundDim").Hide();

        StopForDialogue();

        var conversation = new CampusConversation
        {
            Name = "EncounterInterruption",
            InterruptionBackdrop = _roomBackdrop,
            RoomId = Session.Request.EncounterRoom,
            Period = campus.Period,
            PreviousEncounterAppearance = interruption.ActionId == (int)CampusAction.ContestEncounter ? PartnerAppearanceForDialogue() : null,
            PreparedPartner = PartnerModelsForDialogue()
        };

        conversation.Configure(details, GameSession.Instance.Social, interruption.ObserverSeat);

        conversation.ConfigureEncounterInterruption(interruption, Session.Request, interruptionResult =>
        {
            if (_encounterInterruptionOverlay != conversation)
                return;

            _encounterInterruptionOverlay = null;
            Session.CompleteInterruption();
            StopEncounterAudio();

            if (interruptionResult.Restart)
                campus.StoreConversationPartner(conversation.TakeRestartPartner(interruptionResult));

            conversation.Hide();
            conversation.QueueFree();
            finished(interruptionResult);
        });

        conversation.CueRequested += _ => SelectCueRequested?.Invoke();
        conversation.ThreeCharacterEncounterStarted += encounter => ThreeCharacterEncounterStarted?.Invoke(encounter);
        _encounterInterruptionOverlay = conversation;
        AddChild(conversation);
        conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return true;
    }

    private void ShowInterruptionBackdrop()
    {
        if (_background.GetParent() is not SubViewport backdrop)
            return;

        backdrop.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _background.Reparent(this, false);
        MoveChild(_background, 0);
        GetNode<CanvasItem>("Models").Hide();
        _preferenceHeartLayer?.Hide();

        // Character draw ordering runs on FramePreDraw even when node processing is paused.
        SubViewport viewport = GetNode<SubViewport>("EncounterViewport");
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        viewport.ProcessMode = ProcessModeEnum.Disabled;
    }
}