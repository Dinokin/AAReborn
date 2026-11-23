using Godot;

public partial class CampusScreen
{
    private sealed record EncounterWorldPose(Transform3D Player, int Partner, CampusActorLocation Location);

    private CampusEncounterRequest? _worldEncounter;
    private EncounterWorldPose? _encounterWorldPose;
    private readonly List<(Node3D Actor, bool Visible)> _encounterBackgroundActors = [];

    internal bool HasActiveEncounter
    {
        get
        {
            return _worldEncounter is not null;
        }
    }

    internal CampusPeriod EncounterPeriod
    {
        get
        {
            return _period;
        }
    }

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;

    internal bool BeginNpcEncounter(CampusEncounterRequest request, IReadOnlyList<EncounterStyle> styles)
    {
        return _autonomy?.BeginNpcEncounter(request, styles) == true;
    }

    internal void BeginThreeCharacterEncounter(CampusThreeCharacterEncounter encounter)
    {
        _autonomy?.BeginThreeCharacterEncounter(encounter);
    }

    private bool CanCommitEncounterTerminal()
    {
        return !_encounterTerminalActive && !_terminalRequestPending && RoomAvailable && !HasActiveEncounter && _conversation is null &&
            _periodTransition is null && _fight is null && _incomingGroup is null && _groupSubject is null && !_goingHome;
    }

    internal void CompleteEncounterInterruption()
    {
        _autonomy?.CompleteEncounterInterruption();
    }

    internal void CompleteEncounterInterruptionResult(CampusEncounterInterruptionResult interruptionResult)
    {
        _autonomy?.CompletePlayerEncounterInterruption(interruptionResult);
    }

    internal void FinalizePendingEncounters()
    {
        _autonomy?.FinalizePendingEncounters();
    }

    internal void EnableEncounterInterruptions(Func<bool>? ready = null)
    {
        if (_worldEncounter is { } request)
        {
            if (_autonomy is not null)
            {
                _autonomy.EncounterObservationAllowed = ready;
            }

            _autonomy?.ObserveEncounter(request);
        }
    }

    internal void UpdateEncounterStyle(EncounterStyle style, bool initiatorIsPrimary)
    {
        if (_worldEncounter is { } request)
        {
            _autonomy?.UpdateEncounterStyle(request, style, initiatorIsPrimary);
        }
    }

    internal void ApplyEncounterStyleCost(EncounterStyle style, CampusEncounterSession session)
    {
        const float compatibilityCostReduction = 0.25f;
        const int exemptRouteFlags = 0x6000;
        const int paidRouteFlag = 0x8000;
        if (TimedPeriod || PeriodStamina <= 0 || (session.RouteFlags & exemptRouteFlags) != 0 && (session.RouteFlags & paidRouteFlag) == 0)
        {
            return;
        }

        // 478E00 charges each position entry; 511380 suppresses this in timed mode.
        int cost = (int)(style.StaminaCost * (1 - session.CompatibilityBand * compatibilityCostReduction));
        int remainingStamina = PeriodStamina - cost;
        PeriodStamina = Math.Clamp(remainingStamina, -1, MaximumPeriodStamina);
    }

    internal bool PublicReactionStopsEncounter(CampusEncounterSession session, double delta)
    {
        return _worldEncounter == session.Request && _autonomy?.PublicReactionStopsEncounter(session, delta) == true;
    }

    internal void UpdateEncounterIntro(bool initiatorIsPrimary)
    {
        if (_worldEncounter is { } request)
        {
            _autonomy?.UpdateEncounterIntro(request, initiatorIsPrimary);
        }
    }

    internal bool BeginEncounterWorld(CampusEncounterRequest request)
    {
        if (_worldEncounter is not null || _autonomy is null ||
            request.InitiatorSeat != _details.PlayerSeat && request.RecipientSeat != _details.PlayerSeat)
        {
            return false;
        }

        _worldEncounter = request;
        _route.Clear();
        _waypoints.Clear();
        _crossing = null;
        _arriving = false;
        _approachingClassmate = false;
        _statueArrival = null;
        _pursuitTargetSeat = null;
        _queuedPursuitSeat = null;
        _hud.SetTarget("");
        _avatar?.SetWalking(false);
        _autonomy.ReserveEncounter(request.InitiatorSeat, request.RecipientSeat);
        int partner = request.InitiatorSeat == _details.PlayerSeat ? request.RecipientSeat : request.InitiatorSeat;
        if (_population.TryGetLocation(partner, out var location) && location.Room == _currentRoom)
        {
            const float pairMidpointWeight = 0.5f;
            _encounterWorldPose = new(_actor.Transform, partner, location);
            var facing = request.RecipientSeat == _details.PlayerSeat ? _actor.Basis : location.Pose.Basis;
            var midpoint = _actor.Position.Lerp(location.Pose.Origin, pairMidpointWeight);
            var pose = new Transform3D(facing, midpoint);
            _actor.Transform = pose;
            _population.Move(partner, _currentRoom, pose);
        }

        _autonomy.EncounterInterruptionRequested += ForwardEncounterInterruption;
        _playerActivity = true;
        StopNpcVoice();
        RefreshEncounterBackground();
        RefreshHud();

        return true;
    }

    private void ApplyEncounterBackgroundSettings(string group, string settingKey)
    {
        if (group == "system" && settingKey == "show_background_characters" && _worldEncounter is not null)
        {
            foreach (var (actor, visible) in _encounterBackgroundActors)
            {
                if (GodotObject.IsInstanceValid(actor))
                {
                    actor.Visible = visible;
                }
            }

            _encounterBackgroundActors.Clear();
            RefreshEncounterBackground();
        }
    }

    private void RefreshEncounterBackground()
    {
        if (_worldEncounter is null)
        {
            return;
        }

        bool showOthers = GameSettings.Instance.GetValue("system", "show_background_characters").AsBool();
        if (_room.ActorRoot is { } root)
        {
            foreach (var actor in root.GetChildren().OfType<Node3D>())
            {
                int actorSeat = actor == _actor ? _details.PlayerSeat : actor.GetMeta("seat", -1).AsInt32();
                if (!showOthers && actorSeat >= 0)
                {
                    if (!_encounterBackgroundActors.Any(
                        savedVisibility => savedVisibility.Actor == actor))
                    {
                        _encounterBackgroundActors.Add((actor, actor.Visible));
                    }

                    actor.Hide();
                }
            }
        }
    }

    internal void EndEncounterWorld(CampusEncounterRequest request)
    {
        if (_worldEncounter != request)
        {
            return;
        }

        _worldEncounter = null;
        _autonomy?.ReleaseEncounter();
        if (_autonomy is not null)
        {
            _autonomy.EncounterInterruptionRequested -= ForwardEncounterInterruption;
        }

        foreach (var (actor, visible) in _encounterBackgroundActors)
        {
            if (GodotObject.IsInstanceValid(actor))
            {
                actor.Visible = visible;
            }
        }

        _encounterBackgroundActors.Clear();
        if (_encounterWorldPose is { } original)
        {
            _actor.Transform = original.Player;
            _population.Move(original.Partner, original.Location.Room, original.Location.Pose);
            _encounterWorldPose = null;
        }

        // Movement may have reparented these actors while the overlay was open.
        // Room membership, rather than their old visibility, owns the final state.
        if (_room.ActorRoot is { } actorRoot)
        {
            _population.ShowRoom(_currentRoom, actorRoot);
        }

        _playerActivity = false;
        RefreshHud();
    }

    internal void ShowEncounterEnding(CampusEncounterSession session)
    {
        var request = session.Request;
        _homeEncounterReturn = request.EncounterRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? request : null;
        int partner = request.InitiatorSeat == _details.PlayerSeat ? request.RecipientSeat : request.InitiatorSeat;
        var participant = partner == request.InitiatorSeat ? session.Initiator : session.Recipient;
        bool showsEnding = participant.EndingResultCode is { } endingResult && OpenConversation(partner, encounterEndingResult: endingResult);
        if (!showsEnding)
            GameSession.Instance.Modules?.EndConversation(_details.PlayerSeat, partner, (int)CampusAction.EncounterEnding, CampusSocialState.Draw);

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
        {
            return;
        }
        // 43AC30 still calls 55BA10 during the player scene. 448AC0's idle
        // stamina drain, however, requires PC.F79 == 0 and is not run here.
        // The timed period keeps elapsed time, with its transition deferred
        // until control returns to the normal campus controller.
        ApplyModulePeriodTimer();
        if (TimedPeriod)
        {
            _timeInPeriod += delta;
            GameSession.Instance.Modules?.SetTimingPeriodElapsed(_period, _timeInPeriod);
        }

        UpdateCampusMusic(delta);
        TickPopulation(delta);
        RefreshEncounterBackground();
    }
}
