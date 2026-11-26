using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private CampusConversation? _encounterInterruptionOverlay;

    internal bool PrepareForInterruption()
    {
        if (_encounterInterruptionOverlay is not null || !Session.TryPrepareInterruption())
        {
            return false;
        }

        _encounterAi = null;
        StopEncounterAudio();
        GameSession.Instance.InterruptRenderedEncounter(Session);
        ShowInterruptionBackdrop();
        GetNode<CanvasItem>("Models").Hide();
        _preferenceHeartLayer?.Hide();
        GetNode<SubViewport>("EncounterViewport").ProcessMode = ProcessModeEnum.Disabled;

        return true;
    }

    internal bool PresentInterruption(
        CampusEncounterInterruption interruption,
        ClassData details,
        CampusPeriod period,
        Action<CampusEncounterInterruptionResult> finished)
    {
        if (_encounterInterruptionOverlay is not null || !Session.TryPresentInterruption())
        {
            return false;
        }

        StopEncounterAudio();
        _endButton.Hide();
        Session.InterruptionControlsPresented();
        _refreshEncounterControls?.Invoke();
        GameSession.Instance.InterruptRenderedEncounter(Session);
        ShowInterruptionBackdrop();
        GetNodeOrNull<CanvasItem>("Models")?.Hide();
        _background.GetNode<CanvasItem>("BackgroundTopBar").Hide();
        _background.GetNode<CanvasItem>("BackgroundBottomBar").Hide();
        _background.GetNode<CanvasItem>("BackgroundDim").Hide();
        _preferenceHeartLayer?.Hide();
        if (GetNodeOrNull<SubViewport>("EncounterViewport") is { } viewport)
        {
            viewport.ProcessMode = ProcessModeEnum.Disabled;
        }

        var conversation = new CampusConversation
        {
            Name = "EncounterInterruption",
            RoomId = _request.EncounterRoom,
            Period = period,
            PreviousEncounterAppearance = interruption.ActionId == (int)CampusAction.ContestEncounter ? PartnerAppearanceForDialogue() : null
        };
        conversation.Configure(details, GameSession.Instance.Social, interruption.ObserverSeat);
        conversation.ConfigureEncounterInterruption(
            interruption,
            _request,
            interruptionResult =>
        {
            if (_encounterInterruptionOverlay != conversation)
            {
                return;
            }

            _encounterInterruptionOverlay = null;
            Session.CompleteInterruption();
            StopEncounterAudio();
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
        if (_background.GetParent() != this)
        {
            _background.Reparent(this, keepGlobalTransform: false);
            MoveChild(_background, 0);
            Resized += ResizeInterruptionBackdrop;
            ResizeInterruptionBackdrop();
        }
    }

    private void ResizeInterruptionBackdrop()
    {
        float scaleX = Size.X / FrameSize.X;
        float scaleY = Size.Y / FrameSize.Y;
        _background.Scale = new Vector2(scaleX, scaleY);
    }

    // Leave GUI events available to the overlaid original conversation controls,
    // but withhold them from the underlying scene's wheel/camera/playback handlers.
    private bool HandleInterruptionInput(InputEvent inputEvent)
    {
        return Session.InterruptionPending || _encounterInterruptionOverlay is not null;
    }

    // The overlay owns speech, poses and timing through CampusConversation._Process.
    // Returning early only suspends this scene's progression; campus NPCs keep running.
    private bool ProcessInterruption(double delta)
    {
        return Session.InterruptionPending || _encounterInterruptionOverlay is not null;
    }
}
