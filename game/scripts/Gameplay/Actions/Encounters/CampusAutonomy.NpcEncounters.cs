using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NpcEncounterMinimumMilliseconds = 10000;
    private const int NpcEncounterDelayChoices = 5001;
    private const double EncounterMillisecondsPerSecond = 1000;
    private const int EncounterEndingAction = 999;
    private const int MaleEncounterResultOffset = 49;
    private const float NpcEncounterAlignmentWeight = 0.5f;
    private const int MaleEncounterGender = 0;
    private const int ArousedEncounterMood = 6;
    private const int PrivateEncounterOccupants = 2;
    private readonly Dictionary<Routine, NpcEncounterState> _npcEncounters = [];

    internal bool BeginNpcEncounter(CampusEncounterRequest request, IReadOnlyList<EncounterStyle> styles)
    {
        if (IsManualPlayer(request.InitiatorSeat) || IsManualPlayer(request.RecipientSeat) || _world.Location(request.InitiatorSeat) is not { } initiatorLocation || _world.Location(request.RecipientSeat) is not { } recipientLocation || initiatorLocation.Room != recipientLocation.Room)
            return false;

        if (request.GroupActionId == (int)CampusAction.GroupEncounter)
            _social.BeginNpcGroupEncounterEntry(request);

        CampusEncounterSession? session = _social.BeginEncounter(request, _class.CycleDay);

        if (session is null)
            return false;

        if (request.GroupActionId == (int)CampusAction.GroupEncounter)
            _social.CompleteNpcGroupEncounterEntry(request);

        Routine routine;

        if (_routines.TryGetValue(request.InitiatorSeat, out Routine? existing) && existing.Plan.TargetSeat == request.RecipientSeat && existing.Stage == RoutineStage.Acting)
        {
            routine = existing;
        }
        else
        {
            InterruptForPlayer(request.InitiatorSeat);
            InterruptForPlayer(request.RecipientSeat);
            var plan = new NpcPlan(request.ActionId, request.RecipientSeat, initiatorLocation.Room);

            routine = new Routine(request.InitiatorSeat, plan, false)
            {
                Stage = RoutineStage.Acting
            };

            _routines[request.InitiatorSeat] = routine;
        }

        var encounter = new NpcEncounterState(session, styles);
        _encounterRoleFlags.Remove(request.InitiatorSeat);
        _encounterRoleFlags.Remove(request.RecipientSeat);
        _encounterContinuations.Remove(request.InitiatorSeat);
        _encounterContinuations.Remove(request.RecipientSeat);
        _npcEncounters.Add(routine, encounter);
        PrepareNpcEncounterClothing(request, initiatorLocation.Room);
        Vector3 midpoint = initiatorLocation.Pose.Origin.Lerp(recipientLocation.Pose.Origin, NpcEncounterAlignmentWeight);
        var aligned = new Transform3D(recipientLocation.Pose.Basis, midpoint);
        _world.Move(request.InitiatorSeat, initiatorLocation.Room, aligned);
        _world.Move(request.RecipientSeat, recipientLocation.Room, aligned);
        AdvanceNpcEncounter(routine, encounter, true);

        return true;
    }

    private bool UpdateNpcEncounter(Routine routine)
    {
        if (!_npcEncounters.TryGetValue(routine, out NpcEncounterState? encounter))
            return false;

        if (encounter.Ending)
        {
            if (Clock >= routine.Until)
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

        if (Clock >= routine.Until)
            AdvanceNpcEncounter(routine, encounter, false);

        if (_npcEncounters.ContainsKey(routine) && !encounter.Ending)
        {
            PlayNpcEncounterVoices(encounter);
            UpdateEncounterParticipantReactions(routine, encounter);
        }

        return true;
    }

    private void CompleteNpcEncounter(Routine routine, NpcEncounterState encounter)
    {
        CampusEncounterRequest request = encounter.Session.Request;
        _social.RecordEncounterExit(request, encounter.Session, _draw);
        RestoreNpcEncounterClothing(request);
        encounter.Ending = true;
        encounter.Style = null;
        SpeechStopped?.Invoke(request.InitiatorSeat);
        SpeechStopped?.Invoke(request.RecipientSeat);
        _world.SetMotion(request.InitiatorSeat, new CampusActorMotion(false));
        _world.SetMotion(request.RecipientSeat, new CampusActorMotion(false));
        routine.Speech.Clear();

        if (encounter.Session.Recipient.EndingResultCode is { } endingResultCode)
        {
            int endingDialogueRow = endingResultCode + (_class.Roster[request.RecipientSeat].Gender == MaleEncounterGender ? MaleEncounterResultOffset : 0);
            var outcome = new CampusSocialOutcome(EncounterEndingAction, request.RecipientSeat, request.InitiatorSeat, endingDialogueRow, 0, endingDialogueRow);

            QueuePublicSpeech(routine, outcome);
        }

        routine.VoiceVariant = 0;
        PlayNpcEncounterEndingLine(routine);
    }

    private void AdvanceNpcEncounter(Routine routine, NpcEncounterState encounter, bool starting)
    {
        encounter.Style = encounter.Session.AdvanceSimulation(encounter.Styles, _draw);

        // 43FA10 consumes the next deadline even on the final failed selection.
        if (!starting || encounter.Style is not null)
            routine.Until = Clock + (NpcEncounterMinimumMilliseconds + _draw() % NpcEncounterDelayChoices) / EncounterMillisecondsPerSecond;

        if (encounter.Style is null)
        {
            CompleteNpcEncounter(routine, encounter);

            return;
        }

        CampusEncounterRequest request = encounter.Session.Request;
        bool initiatorFirst = encounter.Session.InitiatorIsFirst;
        bool recipientFirst = !initiatorFirst;
        SetNpcEncounterMotion(request.InitiatorSeat, request.RecipientSeat, encounter, initiatorFirst);
        SetNpcEncounterMotion(request.RecipientSeat, request.InitiatorSeat, encounter, recipientFirst);
    }

    private void SetNpcEncounterMotion(int participantSeat, int partner, NpcEncounterState encounter, bool isOriginalFirstParticipant)
    {
        CampusEncounterRequest request = encounter.Session.Request;
        int originalSecondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        int selector = encounter.Style!.MotionVoiceSelector;
        int secondGender = _class.Roster[originalSecondSeat].Gender;
        CampusGesture? gesture = EncounterGesture(selector, isOriginalFirstParticipant, secondGender);

        _world.SetMotion(participantSeat, new CampusActorMotion(false)
        {
            Action = request.ActionId,
            Partner = partner,
            Gesture = gesture,
            EyeExpression = EncounterEyes(selector, isOriginalFirstParticipant)
        });
    }

    private void CancelNpcEncounter(Routine routine)
    {
        if (_npcEncounters.Remove(routine, out NpcEncounterState? encounter))
        {
            SpeechStopped?.Invoke(encounter.Session.Request.InitiatorSeat);
            SpeechStopped?.Invoke(encounter.Session.Request.RecipientSeat);
            _social.RecordInterruptedEncounterExit(encounter.Session);
            RestoreNpcEncounterClothing(encounter.Session.Request);
        }
    }

    private void PrepareNpcEncounterClothing(CampusEncounterRequest request, int encounterRoom)
    {
        bool aroused = CampusSocialRules.AdditionalFlag("everyone_in_mood") || (_social.MoodAxis(request.InitiatorSeat) == ArousedEncounterMood && _social.MoodAxis(request.RecipientSeat) == ArousedEncounterMood);

        if (aroused && RoomOccupants(encounterRoom) == PrivateEncounterOccupants)
        {
            _world.SchoolDay.SetClothingState(request.InitiatorSeat, ClothingPreviewState.Naked);
            _world.SchoolDay.SetClothingState(request.RecipientSeat, ClothingPreviewState.Naked);
        }
    }

    private void RestoreNpcEncounterClothing(CampusEncounterRequest request)
    {
        _world.SchoolDay.RestoreRoomClothing(request.InitiatorSeat);
        _world.SchoolDay.RestoreRoomClothing(request.RecipientSeat);
    }

    internal void FinalizePendingEncounters()
    {
        ResetEncounterGroupApproaches();

        foreach (Routine routine in _npcEncounters.Keys.ToArray())
            CancelNpcEncounter(routine);
    }

    private bool FinishNpcEncounterConversation(Routine routine)
    {
        if (routine.EncounterOutcome is not { Response: (int)CampusResponse.Accepted } outcome || _world.Location(outcome.InitiatorSeat) is not { } initiator || _world.Location(outcome.RecipientSeat) is not { } recipient || initiator.Room != recipient.Room)
            return false;

        routine.EncounterOutcome = null;

        if (_social.GetEncounterRequest(outcome, initiator.Room) is { } encounter)
        {
            if (EncountersReady is { } ready)
            {
                CampusEncounterRequest[] requests = [encounter];
                ready(requests);
            }

            if (_npcEncounters.ContainsKey(routine) || _routines.GetValueOrDefault(routine.Seat) != routine)
                return true;
        }

        if (outcome.Action != (int)CampusAction.Touch)
            return false;

        int recipientGender = _class.Roster[outcome.RecipientSeat].Gender;
        (CampusGesture give, CampusGesture receive) = Affection((int)CampusAction.Touch, 0, recipientGender);
        double initiatorGestureSeconds = _callbacks.GestureDuration(outcome.InitiatorSeat, give);
        double recipientGestureSeconds = _callbacks.GestureDuration(outcome.RecipientSeat, receive);
        double duration = Math.Max(initiatorGestureSeconds, recipientGestureSeconds);

        if (duration <= 0)
            return false;

        routine.TouchPoses = (initiator.Room, initiator.Pose, recipient.Pose);
        Basis touchAlignmentBasis = recipient.Pose.Basis;
        Vector3 touchAlignmentOrigin = initiator.Pose.Origin.Lerp(recipient.Pose.Origin, NpcEncounterAlignmentWeight);
        var aligned = new Transform3D(touchAlignmentBasis, touchAlignmentOrigin);
        _world.Move(outcome.InitiatorSeat, initiator.Room, aligned);
        _world.Move(outcome.RecipientSeat, recipient.Room, aligned);

        _world.SetMotion(outcome.InitiatorSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Touch,
            Partner = outcome.RecipientSeat,
            Gesture = give
        });

        _world.SetMotion(outcome.RecipientSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Touch,
            Partner = outcome.InitiatorSeat,
            Gesture = receive,
            EyeExpression = CampusEyeExpression.Closed
        });

        routine.Until = Clock + duration;

        return true;
    }

    private sealed class NpcEncounterState(CampusEncounterSession session, IReadOnlyList<EncounterStyle> styles)
    {
        internal readonly Dictionary<int, CampusVoicePlayback> PendingVoices = [];
        internal readonly CampusEncounterSession Session = session;
        internal readonly IReadOnlyList<EncounterStyle> Styles = styles;
        internal readonly Dictionary<int, double> VoiceUntil = [];
        internal bool Ending;
        internal EncounterStyle? Style;
        internal int VoiceSelector = NoNpcEncounterVoiceSelector;
    }
}