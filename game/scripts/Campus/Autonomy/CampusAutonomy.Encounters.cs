using Godot;

internal sealed partial class CampusAutonomy
{
    private const int NpcEncounterMinimumMilliseconds = 10000;
    private const int NpcEncounterDelayChoices = 5001;
    private const double EncounterMillisecondsPerSecond = 1000;
    private const double ParticipantReactionDelayMilliseconds = 60000;
    private const int EncounterEndingAction = 999;
    private const int MaleEncounterResultOffset = 49;
    private const int NoNpcEncounterVoiceSelector = -1;
    private const int NoNpcEncounterVoiceGroup = -1;
    private const int EncounterStyleSelectorColumn = 34;
    private const float NpcEncounterAlignmentWeight = 0.5f;
    private const int MaleEncounterGender = 0;
    private const int MinimumParticipantReactionWitnesses = 1;
    private const int FirstInitialEncounterVoiceSelector = 15;
    private const int LastInitialEncounterVoiceSelector = 19;
    private const int FirstSharedEncounterVoiceSelector = 20;
    private const int LastSharedEncounterVoiceSelector = 22;
    private const int NativeEncounterVoiceSelector23 = 23;
    private const int NativeEncounterVoiceSelector24 = 24;
    private const int NativeEncounterVoiceSelector25 = 25;
    private const int ArousedEncounterMood = 6;
    private const int PrivateEncounterOccupants = 2;
    private static readonly string[][] NpcEncounterVoiceStems =
    [
        ["h0_000_04_00", "h0_000_05_00", "h0_000_06_00"],
        ["h0_002_00_00", "h0_002_01_00", "h0_002_02_00"],
        ["h0_005_03_00", "h0_005_04_00", "h0_005_05_00"],
        ["h0_005_00_00", "h0_005_01_00", "h0_005_02_00"],
    ];
    private sealed class NpcEncounterState(CampusEncounterSession session, IReadOnlyList<EncounterStyle> styles)
    {
        internal readonly CampusEncounterSession Session = session;
        internal readonly IReadOnlyList<EncounterStyle> Styles = styles;
        internal EncounterStyle? Style;
        internal bool Ending;
        internal int VoiceSelector = NoNpcEncounterVoiceSelector;
        internal readonly Dictionary<int, double> VoiceUntil = [];
    }

    private readonly Dictionary<Routine, NpcEncounterState> _npcEncounters = [];
    private readonly Dictionary<int, double> _encounterParticipantElapsed = [];

    private void ObserveEncounterWitnesses(int observer, IReadOnlyList<int> perceived)
    {
        var owner = ReadAiActivity(observer);
        if (owner.State == (int)CampusAiState.Executing || owner.F79)
        {
            return;
        }

        foreach (int visible in perceived)
        {
            var first = ReadAiActivity(visible);
            if (!first.F79 || first.PartnerSeat is not { } partner || partner == observer ||
                first.Motion is not (>= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimary19 or >= (int)CampusGesture.EncounterSecondary20 and <= (int)CampusGesture.EncounterPrimary25))
            {
                continue;
            }

            var second = ReadAiActivity(partner);
            if (second.F79 && second.PartnerSeat == visible && second.Action == first.Action)
            {
                _social.RecordEncounterWitness(observer, visible, partner);
                if (!first.Flag32 && !second.Flag32)
                {
                    _social.ObserveEncounterPair(observer, visible, partner);
                }
            }
        }
    }

    internal bool BeginNpcEncounter(CampusEncounterRequest request, IReadOnlyList<EncounterStyle> styles)
    {
        if (IsManualPlayer(request.InitiatorSeat) || IsManualPlayer(request.RecipientSeat) ||
            !_actors.TryGetLocation(request.InitiatorSeat, out var first) ||
            !_actors.TryGetLocation(request.RecipientSeat, out var second) || first.Room != second.Room)
        {
            return false;
        }

        if (request.GroupAction == EncounterGroupAction)
        {
            _social.BeginNpcGroupEncounterEntry(request);
        }

        var session = _social.BeginEncounter(request, _class.CycleDay);
        if (session is null)
        {
            return false;
        }

        if (request.GroupAction == EncounterGroupAction)
        {
            _social.CompleteNpcGroupEncounterEntry(request);
        }

        Routine routine;
        if (_routines.TryGetValue(request.InitiatorSeat, out var existing) &&
            existing.Plan.TargetSeat == request.RecipientSeat && existing.Stage == Stage.Acting)
        {
            routine = existing;
        }
        else
        {
            InterruptForPlayer(request.InitiatorSeat);
            InterruptForPlayer(request.RecipientSeat);
            var plan = new NpcPlan(request.Action, request.RecipientSeat, first.Room);
            routine = new Routine(request.InitiatorSeat, plan, running: false)
            {
                Stage = Stage.Acting
            };
            _routines[request.InitiatorSeat] = routine;
        }

        var encounter = new NpcEncounterState(session, styles);
        _encounterRoleFlags.Remove(request.InitiatorSeat);
        _encounterRoleFlags.Remove(request.RecipientSeat);
        _encounterContinuations.Remove(request.InitiatorSeat);
        _encounterContinuations.Remove(request.RecipientSeat);
        _npcEncounters.Add(routine, encounter);
        PrepareNpcEncounterClothing(request, first.Room);
        var midpoint = first.Pose.Origin.Lerp(second.Pose.Origin, NpcEncounterAlignmentWeight);
        var aligned = new Transform3D(second.Pose.Basis, midpoint);
        _actors.Move(request.InitiatorSeat, first.Room, aligned);
        _actors.Move(request.RecipientSeat, second.Room, aligned);
        AdvanceNpcEncounter(routine, encounter, starting: true);

        return true;
    }

    private bool UpdateNpcEncounter(Routine routine)
    {
        if (!_npcEncounters.TryGetValue(routine, out var encounter))
        {
            return false;
        }

        if (encounter.Ending)
        {
            if (_clock >= routine.Until)
            {
                if (routine.Speech.Count > 0)
                {
                    PlayNpcEncounterEndingLine(routine);
                }
                else
                {
                    _npcEncounters.Remove(routine);
                    Finish(routine);
                }
            }

            return true;
        }

        if (_clock >= routine.Until)
        {
            AdvanceNpcEncounter(routine, encounter, starting: false);
        }

        if (_npcEncounters.ContainsKey(routine) && !encounter.Ending)
        {
            PlayNpcEncounterVoices(encounter);
            UpdateEncounterParticipantReactions(routine, encounter);
        }

        return true;
    }

    private void PlayNpcEncounterVoices(NpcEncounterState encounter)
    {
        var request = encounter.Session.Request;
        int first = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int second = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        string computedS = encounter.Style!.Fields[EncounterStyleSelectorColumn];
        int selector = int.Parse(computedS, System.Globalization.CultureInfo.InvariantCulture);
        bool changed = selector != encounter.VoiceSelector;
        encounter.VoiceSelector = selector;
        foreach (int seat in new[]
        {
            first,
            second
        })
        {
            var member = _class.Roster[seat];
            if (member.Gender != FemaleEncounterGender || !changed && _clock < encounter.VoiceUntil.GetValueOrDefault(seat))
            {
                continue;
            }

            int group = selector switch
            {
                >= FirstInitialEncounterVoiceSelector and <= LastInitialEncounterVoiceSelector => seat == first ? 0 : 1,
                >= FirstSharedEncounterVoiceSelector and <= LastSharedEncounterVoiceSelector or NativeEncounterVoiceSelector24 => 1,
                NativeEncounterVoiceSelector23 => seat == first ? 0 : 2,
                NativeEncounterVoiceSelector25 => seat == first ? 3 : 1,
                _ => NoNpcEncounterVoiceGroup,
            };
            if (group < 0)
            {
                continue;
            }

            var stems = NpcEncounterVoiceStems[group];
            string stem = stems[Draw() % stems.Length];
            string suffix = "_" + stem;
            if (CampusLowTalk.VoiceCode(member.Personality) is not { } voice ||
                Assets.Instance.Voice(voice, suffix) is not { } stream ||
                !_actors.TryGetLocation(seat, out var actor))
            {
                continue;
            }

            encounter.VoiceUntil[seat] = _clock + stream.GetLength();
            SpeechStarted?.Invoke(seat, actor.Room, stream);
        }
    }

    private void UpdateEncounterParticipantReactions(Routine routine, NpcEncounterState encounter)
    {
        var request = encounter.Session.Request;
        int first = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int second = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        CampusEncounterReaction? reaction = null;
        foreach (int seat in new[]
        {
            first,
            second
        })
        {
            if (!_actors.TryGetLocation(seat, out var actor) || actor.Room is < 0 or >= PublicActivityRoomLimit)
            {
                continue;
            }

            var nearby = _class.Roster.Keys.Where(
                other => other != seat && TryTargetLocation(other, out var location) && location.Room == actor.Room).ToArray();
            var perceived = nearby.Where(
                other => TryTargetLocation(other, out var location) && CanObserveEncounter(actor.Pose, location.Pose)).ToArray();
            if (perceived.Length <= MinimumParticipantReactionWitnesses)
            {
                continue;
            }

            double accumulated = _encounterParticipantElapsed.GetValueOrDefault(seat) + _publicContactFrameMilliseconds;
            double elapsed = Math.Min(ParticipantReactionDelayMilliseconds, accumulated);
            _encounterParticipantElapsed[seat] = elapsed;
            if (elapsed < ParticipantReactionDelayMilliseconds)
            {
                continue;
            }

            var selected = _social.SelectEncounterParticipantReaction(
                seat,
                request,
                perceived,
                nearby,
                Draw);
            if (selected.HasValue)
            {
                _encounterParticipantElapsed[seat] = 0;
                reaction = selected;
            }
        }

        switch (reaction)
        {
            case CampusEncounterReaction.Continue:
                encounter.Session.RecordPublicReaction(stopped: false, first: true);
                encounter.Session.RecordPublicReaction(stopped: false, first: false);
                break;
            case CampusEncounterReaction.Stop:
            case CampusEncounterReaction.StopAlternate:
                // 43FAE5 finalizes both snapshots before the second role's flag is written.
                encounter.Session.RecordPublicReaction(stopped: true, first: true);
                CompleteNpcEncounter(routine, encounter);
                encounter.Session.RecordPublicReaction(stopped: true, first: false);
                break;
            case null:
                break;
            default:
                throw new InvalidOperationException("Unknown native encounter reaction.");
        }
    }

    private void CompleteNpcEncounter(Routine routine, NpcEncounterState encounter)
    {
        var request = encounter.Session.Request;
        _social.RecordEncounterExit(
            request,
            encounter.Session,
            Draw);
        RestoreNpcEncounterClothing(request);
        encounter.Ending = true;
        encounter.Style = null;
        SpeechStopped?.Invoke(request.InitiatorSeat);
        SpeechStopped?.Invoke(request.RecipientSeat);
        _actors.SetMotion(request.InitiatorSeat, false);
        _actors.SetMotion(request.RecipientSeat, false);
        routine.Speech.Clear();
        if (encounter.Session.Recipient.Result is { } result)
        {
            int row = result + (_class.Roster[request.RecipientSeat].Gender == MaleEncounterGender ? MaleEncounterResultOffset : 0);
            var outcome = new CampusSocialOutcome(
                EncounterEndingAction,
                request.RecipientSeat,
                request.InitiatorSeat,
                row,
                0,
                row);
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }
        }

        routine.VoiceVariant = 0;
        PlayNpcEncounterEndingLine(routine);
    }

    private void PlayNpcEncounterEndingLine(Routine routine)
    {
        PlayNextLine(routine);
        if (routine.Speech.Count == 0)
        {
            routine.Until = _clock;
        }
    }

    private void AdvanceNpcEncounter(Routine routine, NpcEncounterState encounter, bool starting)
    {
        encounter.Style = encounter.Session.AdvanceSimulation(
            encounter.Styles,
            Draw);
        // 43FA10 consumes the next deadline even on the final failed selection.
        if (!starting || encounter.Style is not null)
        {
            routine.Until = _clock + (NpcEncounterMinimumMilliseconds + Draw() % NpcEncounterDelayChoices) / EncounterMillisecondsPerSecond;
        }

        if (encounter.Style is null)
        {
            CompleteNpcEncounter(routine, encounter);

            return;
        }

        var request = encounter.Session.Request;
        bool initiatorFirst = encounter.Session.InitiatorIsFirst;
        bool recipientFirst = !initiatorFirst;
        SetNpcEncounterMotion(
            request.InitiatorSeat,
            request.RecipientSeat,
            encounter,
            initiatorFirst);
        SetNpcEncounterMotion(
            request.RecipientSeat,
            request.InitiatorSeat,
            encounter,
            recipientFirst);
    }

    private void SetNpcEncounterMotion(
        int seat,
        int partner,
        NpcEncounterState encounter,
        bool first)
    {
        var request = encounter.Session.Request;
        int secondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        string computedS2 = encounter.Style!.Fields[EncounterStyleSelectorColumn];
        int selector = int.Parse(computedS2, System.Globalization.CultureInfo.InvariantCulture);
        int secondGender = _class.Roster[secondSeat].Gender;
        var gesture = CampusMotion.EncounterGesture(selector, first, secondGender);
        _actors.SetMotion(
            seat,
            false,
            action: request.Action,
            partner: partner,
            gesture: gesture);
    }

    private void CancelNpcEncounter(Routine routine)
    {
        if (_npcEncounters.Remove(routine, out var encounter))
        {
            SpeechStopped?.Invoke(encounter.Session.Request.InitiatorSeat);
            SpeechStopped?.Invoke(encounter.Session.Request.RecipientSeat);
            _social.RecordInterruptedEncounterExit(
                encounter.Session.Request,
                encounter.Session,
                Draw);
            RestoreNpcEncounterClothing(encounter.Session.Request);
        }
    }

    private void PrepareNpcEncounterClothing(CampusEncounterRequest request, int room)
    {
        bool aroused = CampusSocialRules.AdditionalFlag("everyone_in_mood") ||
            _social.Mood(request.InitiatorSeat) == ArousedEncounterMood && _social.Mood(request.RecipientSeat) == ArousedEncounterMood;
        if (aroused && RoomOccupants(room) == PrivateEncounterOccupants)
        {
            _actors.SetClothingState(request.InitiatorSeat, ClothingPreviewState.Naked);
            _actors.SetClothingState(request.RecipientSeat, ClothingPreviewState.Naked);
        }
    }

    private void RestoreNpcEncounterClothing(CampusEncounterRequest request)
    {
        _actors.RestoreRoomClothing(request.InitiatorSeat);
        _actors.RestoreRoomClothing(request.RecipientSeat);
    }

    internal void FinalizePendingEncounters()
    {
        ResetEncounterGroupApproaches();
        foreach (var routine in _npcEncounters.Keys.ToArray())
        {
            CancelNpcEncounter(routine);
        }
    }

    internal int RoomOccupants(int room)
    {
        return _actors.Seats.Append(_class.PlayerSeat)
            .Distinct()
        .Count(
            seat => TryTargetLocation(seat, out var location) && location.Room == room);
    }

    private bool FinishNpcEncounterConversation(Routine routine)
    {
        if (routine.EncounterOutcome is not { Response: (int)CampusResponse.Accepted } outcome ||
            !_actors.TryGetLocation(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetLocation(outcome.RecipientSeat, out var recipient) || initiator.Room != recipient.Room)
        {
            return false;
        }

        routine.EncounterOutcome = null;
        if (_social.GetEncounterRequest(outcome, initiator.Room) is { } encounter)
        {
            if (EncountersReady is { } ready)
            {
                CampusEncounterRequest[] requests = [encounter];
                ready(requests);
            }
            if (_npcEncounters.ContainsKey(routine) || _routines.GetValueOrDefault(routine.Seat) != routine)
            {
                return true;
            }
        }

        if (outcome.Action != (int)CampusAction.Touch)
        {
            return false;
        }

        int recipientGender = _class.Roster[outcome.RecipientSeat].Gender;
        var (give, receive) = CampusMotion.Affection((int)CampusAction.Touch, 0, recipientGender);
        double computedVal1 = _actors.GestureDuration(outcome.InitiatorSeat, give);
        double computedVal2 = _actors.GestureDuration(outcome.RecipientSeat, receive);
        double duration = Math.Max(computedVal1,
            computedVal2);
        if (duration <= 0)
        {
            return false;
        }

        routine.TouchPoses = (initiator.Room, initiator.Pose, recipient.Pose);
        global::Godot.Basis computedBasis = recipient.Pose.Basis;
        global::Godot.Vector3 computedOrigin = initiator.Pose.Origin.Lerp(recipient.Pose.Origin, NpcEncounterAlignmentWeight);
        var aligned = new Transform3D(computedBasis, computedOrigin);
        _actors.Move(outcome.InitiatorSeat, initiator.Room, aligned);
        _actors.Move(outcome.RecipientSeat, recipient.Room, aligned);
        _actors.SetMotion(
            outcome.InitiatorSeat,
            false,
            action: (int)CampusAction.Touch,
            partner: outcome.RecipientSeat,
            gesture: give);
        _actors.SetMotion(
            outcome.RecipientSeat,
            false,
            action: (int)CampusAction.Touch,
            partner: outcome.InitiatorSeat,
            gesture: receive);
        routine.Until = _clock + duration;

        return true;
    }

    private void RestoreNpcTouch(Routine routine)
    {
        if (routine.TouchPoses is not { } pose || routine.Plan.TargetSeat is not { } target)
        {
            return;
        }

        _actors.Move(routine.Seat, pose.Room, pose.Initiator);
        _actors.Move(target, pose.Room, pose.Recipient);
        routine.TouchPoses = null;
    }
}
