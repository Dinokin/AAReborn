using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private readonly Dictionary<Node3D, bool> _encounterBackgroundActors = [];

    private CampusEncounterRequest? _worldEncounter;

    internal bool HasActiveEncounter => _worldEncounter is not null;

    internal CampusAutonomy? Autonomy => _autonomy;

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;

    internal void BeginThreeCharacterEncounter(CampusThreeCharacterEncounter encounter)
    {
        _autonomy?.BeginThreeCharacterEncounter(encounter);
    }

    private bool CanCommitEncounterTerminal() => !_encounterTerminalActive && !_terminalRequestPending && RoomAvailable && !HasActiveEncounter && _conversation is null && _periodTransition is null && ActiveFight is null && _activities.IncomingGroup is null && _groupSubject is null && !_goingHome;

    internal void EnableEncounterInterruptions(Func<bool>? ready = null)
    {
        if (_worldEncounter is { } request)
        {
            if (_autonomy is not null)
                _autonomy.EncounterObservationAllowed = ready;

            _autonomy?.ObserveEncounter(request);
        }
    }

    internal void UpdateEncounterStyle(EncounterStyle style, bool initiatorPlaysFirstClip)
    {
        if (_worldEncounter is { } request)
            _autonomy?.UpdateEncounterStyle(request, style, initiatorPlaysFirstClip);
    }

    internal void ApplyEncounterStyleCost(EncounterStyle style, CampusEncounterSession session)
    {
        _periodClock.ChargeEncounterStyle(style, session, TimedPeriod);
    }

    internal bool PublicReactionStopsEncounter(CampusEncounterSession session, double delta) => _worldEncounter == session.Request && _autonomy?.PublicReactionStopsEncounter(session, delta) == true;

    internal void UpdateEncounterIntro(bool initiatorPlaysFirstClip)
    {
        if (_worldEncounter is { } request)
            _autonomy?.UpdateEncounterIntro(request, initiatorPlaysFirstClip);
    }

    internal EncounterAppearances? BeginEncounterWorld(CampusEncounterRequest request)
    {
        if (_worldEncounter is not null || _autonomy is null || (!request.ModuleStarted && !request.Includes(_details.PlayerSeat)))
            return null;

        CancelConversationPartner();
        var appearances = new EncounterAppearances(_world.SchoolDay.Appearance(request.InitiatorSeat), _world.SchoolDay.Appearance(request.RecipientSeat));
        _worldEncounter = request;

        if (!request.ModuleStarted)
        {
            Travel.Stop();
            _statueArrival = null;
            _hud.SetTarget("");
            StopPlayerRunning();
        }

        _autonomy.StageRenderedEncounter(request);
        _actor.Transform = _world.PlayerLocation.Pose;

        _autonomy.EncounterInterruptionRequested += ForwardEncounterInterruption;
        _playerActivity = true;

        if (request.EncounterRoom == _room.PresentedRoom)
        {
            _pendingGroupVoice = null;
            StopNpcLine(request.InitiatorSeat);
            StopNpcLine(request.RecipientSeat);
        }
        else
        {
            StopNpcVoice();
        }

        RefreshEncounterBackground();
        RefreshHud();

        return appearances;
    }

    private void ApplyEncounterBackgroundSettings(string group, string settingKey)
    {
        if (group == "system" && settingKey == "show_background_characters" && _worldEncounter is not null)
        {
            foreach ((Node3D actor, bool visible) in _encounterBackgroundActors)
            {
                if (IsInstanceValid(actor))
                    actor.Visible = visible;
            }

            _encounterBackgroundActors.Clear();
            RefreshEncounterBackground();
        }
    }

    private void RefreshEncounterBackground()
    {
        if (_worldEncounter is null)
            return;

        if (GameSettings.Instance.GetValue("system", "show_background_characters").AsBool() || _room.ActorRoot is not { } root)
            return;

        int count = root.GetChildCount();

        for (var index = 0; index < count; index++)
        {
            if (root.GetChild(index) is not Node3D actor)
                continue;

            if (!_encounterBackgroundActors.ContainsKey(actor))
            {
                if (actor != _actor && actor.GetMeta("seat", -1).AsInt32() < 0)
                    continue;

                _encounterBackgroundActors.Add(actor, actor.Visible);
            }

            if (actor.Visible)
                actor.Hide();
        }
    }

    internal void EndEncounterWorld(CampusEncounterRequest request)
    {
        if (_worldEncounter != request)
            return;

        if (request.EncounterRoom != _currentRoom)
            StopNpcVoice();

        _worldEncounter = null;
        _autonomy?.ReleaseEncounter();

        if (_autonomy is not null)
            _autonomy.EncounterInterruptionRequested -= ForwardEncounterInterruption;

        foreach ((Node3D actor, bool visible) in _encounterBackgroundActors)
        {
            if (IsInstanceValid(actor))
                actor.Visible = visible;
        }

        _encounterBackgroundActors.Clear();
        _autonomy?.RestoreRenderedEncounterPose();
        _actor.Transform = _world.PlayerLocation.Pose;

        // Movement may have reparented these actors while the overlay was open.
        // Room membership, rather than their old visibility, owns the final state.
        if (_room.ActorRoot is { } actorRoot)
            _population.ShowRoom(_currentRoom, actorRoot);

        _playerActivity = false;
        MoveSpeechBubbles(this);
        RefreshHud();
    }

    internal void ShowEncounterEnding(CampusEncounterSession session, CampusConversation.ParticipantAppearance? appearance = null, CharacterModel.PreparedEncounterModels? models = null)
    {
        GameSession game = GameSession.Instance;

        if (!game.Social.IsCurrentEncounter(session))
        {
            game.Modules?.CompleteModuleEncounter(session);

            return;
        }

        CampusEncounterRequest request = session.Request;
        var showsEnding = false;

        if (request.Includes(_details.PlayerSeat))
        {
            _activities.RememberHomeEncounter(request);
            CampusEncounterEnding ending = session.EndingForPlayer(_details.PlayerSeat);
            showsEnding = ending.Result is { } endingResult && OpenConversation(ending.Partner, encounterEnding: new CampusConversation.EncounterEnding(endingResult, appearance, models));
        }

        game.Modules?.CompleteModuleEncounter(session, showsEnding);

        if (session.RetreatingCompanionSeat is not { } retreatingCompanion)
            return;

        if (showsEnding)
            _conversation!.Closed += Retreat;
        else
            Retreat();

        void Retreat()
        {
            _autonomy?.BeginEncounterCompanionRetreat(retreatingCompanion);
        }
    }

    private void ForwardEncounterInterruption(CampusEncounterInterruption interruption)
    {
        EncounterInterruptionRequested?.Invoke(interruption);
    }

    private void TickEncounterWorld(double delta)
    {
        if (!double.IsFinite(delta) || delta <= 0 || _worldEncounter is null)
            return;

        // 448AC0's idle stamina drain requires PC.F79 == 0 and is not run here.
        // The timed period keeps elapsed time, with its transition deferred
        // until control returns to the normal campus controller.
        _periodClock.AdvanceDuringEncounter(delta, TimedPeriod);

        RefreshEncounterBackground();
    }

    internal sealed record EncounterAppearances(CharacterAppearanceState Initiator, CharacterAppearanceState Recipient);
}