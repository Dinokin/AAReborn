using AAReborn.Audio;
using AAReborn.Characters;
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
    private const double ParticipantReactionDelayMilliseconds = 60000;
    private const int EncounterEndingAction = 999;
    private const int MaleEncounterResultOffset = 49;
    private const int NoNpcEncounterVoiceSelector = -1;
    private const int NoNpcEncounterVoiceGroup = -1;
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

    private static readonly string[][] NpcEncounterVoiceStems = [["h0_000_04_00", "h0_000_05_00", "h0_000_06_00"], ["h0_002_00_00", "h0_002_01_00", "h0_002_02_00"], ["h0_005_03_00", "h0_005_04_00", "h0_005_05_00"], ["h0_005_00_00", "h0_005_01_00", "h0_005_02_00"]];

    private readonly Dictionary<int, double> _encounterParticipantElapsed = [];

    private readonly Dictionary<Routine, NpcEncounterState> _npcEncounters = [];

    private void ObserveEncounterWitnesses(int observer, IReadOnlyList<int> perceived)
    {
        CampusAiActivity observerActivity = ReadAiActivity(observer);

        if (observerActivity.AiState == (int)CampusAiState.Executing || observerActivity.IsEncounterActive)
            return;

        foreach (int visible in perceived)
        {
            CampusAiActivity visibleActivity = ReadAiActivity(visible);

            if (!visibleActivity.IsEncounterActive || visibleActivity.PartnerSeat is not { } partner || partner == observer || visibleActivity.GestureId is not (>= (int)CampusGesture.HugReceive and <= (int)CampusGesture.EncounterPrimarySelector19 or >= (int)CampusGesture.EncounterSecondarySelector20 and <= (int)CampusGesture.EncounterPrimarySelector25))
                continue;

            CampusAiActivity partnerActivity = ReadAiActivity(partner);

            if (partnerActivity.IsEncounterActive && partnerActivity.PartnerSeat == visible && partnerActivity.ActionId == visibleActivity.ActionId)
            {
                _social.RecordEncounterWitness(observer, visible, partner);

                if (!visibleActivity.HasGroupEncounterPairContext && !partnerActivity.HasGroupEncounterPairContext)
                    _social.ObserveEncounterPair(observer, visible, partner);
            }
        }
    }

    internal bool BeginNpcEncounter(CampusEncounterRequest request, IReadOnlyList<EncounterStyle> styles)
    {
        if (IsManualPlayer(request.InitiatorSeat) || IsManualPlayer(request.RecipientSeat) || _world.Location(request.InitiatorSeat) is not { } initiatorLocation || _world.Location(request.RecipientSeat) is not { } recipientLocation || initiatorLocation.Room != recipientLocation.Room)
            return false;

        if (request.GroupActionId == EncounterGroupAction)
            _social.BeginNpcGroupEncounterEntry(request);

        CampusEncounterSession? session = _social.BeginEncounter(request, _class.CycleDay);

        if (session is null)
            return false;

        if (request.GroupActionId == EncounterGroupAction)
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

    private void PlayNpcEncounterVoices(NpcEncounterState encounter)
    {
        CampusEncounterRequest request = encounter.Session.Request;
        int originalFirstSeat = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int originalSecondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        int selector = encounter.Style!.MotionVoiceSelector;
        bool changed = selector != encounter.VoiceSelector;
        encounter.VoiceSelector = selector;

        if (changed)
            encounter.PendingVoices.Clear();

        foreach (int speakerSeat in new[]
        {
            originalFirstSeat, originalSecondSeat
        })
        {
            RosterMember member = _class.Roster[speakerSeat];

            if (member.Gender != FemaleEncounterGender || (!changed && Clock < encounter.VoiceUntil.GetValueOrDefault(speakerSeat)))
                continue;

            if (encounter.PendingVoices.TryGetValue(speakerSeat, out CampusVoicePlayback? pending))
            {
                StartVoice(speakerSeat, pending);

                continue;
            }

            int group = selector switch
            {
                >= FirstInitialEncounterVoiceSelector and <= LastInitialEncounterVoiceSelector => speakerSeat == originalFirstSeat ? 0 : 1,
                >= FirstSharedEncounterVoiceSelector and <= LastSharedEncounterVoiceSelector or NativeEncounterVoiceSelector24 => 1,
                NativeEncounterVoiceSelector23 => speakerSeat == originalFirstSeat ? 0 : 2,
                NativeEncounterVoiceSelector25 => speakerSeat == originalFirstSeat ? 3 : 1,
                _ => NoNpcEncounterVoiceGroup
            };

            if (group < 0)
                continue;

            string[] stems = NpcEncounterVoiceStems[group];
            string stem = stems[_draw() % stems.Length];
            string suffix = "_" + stem;
            var voice = new CharacterVoiceClip(member.Personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix));

            if (_world.Location(speakerSeat) is not { } actor || _callbacks.PrepareSpeech?.Invoke(new CampusSpeechCue(speakerSeat, actor.Room, voice)) is not { } playback)
                continue;

            encounter.PendingVoices[speakerSeat] = playback;
            playback.IsPendingForOwner = IsPending;
            StartVoice(speakerSeat, playback);

            bool IsPending() => _npcEncounters.ContainsValue(encounter) && encounter.PendingVoices.GetValueOrDefault(speakerSeat) == playback;
        }

        void StartVoice(int speakerSeat, CampusVoicePlayback playback)
        {
            if (playback.Remaining(Clock) is not { } duration)
                return;

            encounter.PendingVoices.Remove(speakerSeat);
            encounter.VoiceUntil[speakerSeat] = Clock + duration;
        }
    }

    private void UpdateEncounterParticipantReactions(Routine routine, NpcEncounterState encounter)
    {
        CampusEncounterRequest request = encounter.Session.Request;

        if (request.EncounterRoom is < 0 or >= PublicActivityRoomLimit)
            return;

        int originalFirstSeat = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int originalSecondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        CampusEncounterReaction? firstReaction = SelectPublicEncounterParticipantReaction(originalFirstSeat, request, _publicContactFrameMilliseconds);
        CampusEncounterReaction? reaction = SelectPublicEncounterParticipantReaction(originalSecondSeat, request, _publicContactFrameMilliseconds) ?? firstReaction;

        switch (reaction)
        {
            case CampusEncounterReaction.Continue:
                encounter.Session.RecordPublicReaction(false, true);
                encounter.Session.RecordPublicReaction(false, false);

                break;
            case CampusEncounterReaction.Stop:
            case CampusEncounterReaction.StopAlternate:
                // 43FAE5 finalizes both snapshots before the second role's flag is written.
                encounter.Session.RecordPublicReaction(true, true);
                CompleteNpcEncounter(routine, encounter);
                encounter.Session.RecordPublicReaction(true, false);

                break;
            case null:
                break;
            default:
                throw new InvalidOperationException("Unknown native encounter reaction.");
        }
    }

    private CampusEncounterReaction? SelectEncounterParticipantReaction(int participant, CampusEncounterRequest request, double milliseconds) => request.EncounterRoom is < 0 or >= PublicActivityRoomLimit ? null : SelectPublicEncounterParticipantReaction(participant, request, milliseconds);

    private CampusEncounterReaction? SelectPublicEncounterParticipantReaction(int participant, CampusEncounterRequest request, double milliseconds)
    {
        PublicPerception perception = ReadPublicPerception(participant);

        if (perception.PerceivedSeats.Length <= MinimumParticipantReactionWitnesses)
            return null;

        double accumulated = _encounterParticipantElapsed.GetValueOrDefault(participant) + milliseconds;
        double elapsed = Math.Min(ParticipantReactionDelayMilliseconds, accumulated);
        _encounterParticipantElapsed[participant] = elapsed;

        if (elapsed < ParticipantReactionDelayMilliseconds)
            return null;

        CampusEncounterReaction? reaction = _social.SelectEncounterParticipantReaction(participant, request, perception.PerceivedSeats, perception.OtherRoomSeats, _draw);

        if (reaction.HasValue)
            _encounterParticipantElapsed[participant] = 0;

        return reaction;
    }

    internal bool PublicReactionStopsEncounter(CampusEncounterSession session, double delta)
    {
        CampusEncounterRequest request = session.Request;
        int partner = request.InitiatorSeat == request.ScenePlayerSeat(_class.PlayerSeat) ? request.RecipientSeat : request.InitiatorSeat;

        if (SelectEncounterParticipantReaction(partner, request, delta * EncounterMillisecondsPerSecond) is not { } reaction)
            return false;

        bool stopped = reaction is CampusEncounterReaction.Stop or CampusEncounterReaction.StopAlternate;
        session.RecordPublicReaction(stopped, partner == request.InitiatorSeat == session.InitiatorIsFirst);

        if (reaction == CampusEncounterReaction.StopAlternate)
            session.RetreatingCompanionSeat = partner;

        return stopped;
    }

    internal void BeginEncounterCompanionRetreat(int companionSeat)
    {
        // 439510 consumes the stop flag from 4831C0 and reads MP_tousou for campus rooms.
        if (_world.Location(companionSeat) is not { } location || location.Room is < 0 or >= PublicActivityRoomLimit)
            return;

        int destination = _world.Routes.DismissalRoom(location.Room);

        if (destination is >= 0 and < PublicActivityRoomLimit && destination != location.Room)
            QueueEscapeTravel(companionSeat, destination);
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

            foreach (CampusSpeechLine line in _lowTalk.Select(outcome, _class, _social))
                routine.Speech.Enqueue(line);
        }

        routine.VoiceVariant = 0;
        PlayNpcEncounterEndingLine(routine);
    }

    private void PlayNpcEncounterEndingLine(Routine routine)
    {
        PlayNextLine(routine);

        if (routine.Speech.Count == 0)
            routine.Until = Clock;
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

    internal int RoomOccupants(int roomId)
    {
        return _world.Locations.Keys.Append(_class.PlayerSeat).Distinct().Count(seat => TryTargetLocation(seat, out CampusActorLocation location) && location.Room == roomId);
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

    private void RestoreNpcTouch(Routine routine)
    {
        if (routine.TouchPoses is not { } pose || routine.Plan.TargetSeat is not { } targetSeat)
            return;

        _world.Move(routine.Seat, pose.OriginalRoom, pose.Initiator);
        _world.Move(targetSeat, pose.OriginalRoom, pose.Recipient);
        routine.TouchPoses = null;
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