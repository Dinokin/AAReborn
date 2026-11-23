using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PublicConversationOpeningResponse = 0;
    private const int ObserverWinsContestResult = 0;
    private const int SelectedWinsContestResult = 1;
    private const double PublicConversationTailSeconds = 1;

    private enum PublicConversationRole
    {
        Opening = 0,
        Passive = 1,
        Answer = 2,
        Reaction = 3,
        Contest = 4,
    }
    private sealed class PublicConversationReaction(CampusConversationInterruptionOutcome outcome)
    {
        internal readonly CampusConversationInterruptionOutcome Outcome = outcome;
        internal bool VoiceFinished;
        internal bool WaitingAfterVoice;
    }

    private readonly Dictionary<Routine, PublicConversationReaction> _publicConversationReactions = [];

    private bool BeginPublicConversationReactionApproach(
        int observerSeat,
        int observerRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        if (choice is { OtherSeat: { } manualOther, Action: >= FirstNativeInterruptionAction and <= (int)CampusAction.FightIntervention } &&
            IsManualInterventionPair(
                choice.Action.Value,
                observerSeat,
                choice.TargetSeat,
                manualOther))
        {
            var manualPlan = new NpcPlan(
                choice.Action.Value,
                choice.TargetSeat,
                observerRoom,
                manualOther);
            var manual = new Routine(observerSeat, manualPlan, running: true);
            if (!PrepareLeg(manual))
            {
                return BlockPublicReaction(choice, "manual intervention approach unavailable");
            }

            _routines[observerSeat] = manual;
            int[] manualParticipants = [observerSeat, choice.TargetSeat, manualOther];
            busy.UnionWith(manualParticipants);

            return true;
        }
        if (choice.OtherSeat is not { } otherParticipantSeat || choice.Action is not { } interventionAction ||
            IsManualPlayer(observerSeat) || IsManualPlayer(choice.TargetSeat) || IsManualPlayer(otherParticipantSeat))
        {
            return BlockPublicReaction(choice, "native manual-PC three-person intervention stream");
        }

        if (ActiveConversation(choice.TargetSeat) is not { } original ||
            !(original.Seat == choice.TargetSeat && original.Plan.TargetSeat == otherParticipantSeat ||
              original.Seat == otherParticipantSeat && original.Plan.TargetSeat == choice.TargetSeat) ||
            !(interventionAction == (int)CampusAction.FightIntervention ? original.Plan.Action == (int)CampusAction.Fight && _publicFights.ContainsKey(original) &&
                _social.CanResolveFightInterruption(observerSeat, choice.TargetSeat, otherParticipantSeat) :
                _social.CanResolveConversationInterruption(
                    interventionAction,
                    observerSeat,
                    choice.TargetSeat,
                    otherParticipantSeat)))
        {
            return BlockPublicReaction(choice, "native conversation triple or original coefficients unavailable");
        }

        var plan = new NpcPlan(
            interventionAction,
            choice.TargetSeat,
            observerRoom,
            otherParticipantSeat);
        var routine = new Routine(observerSeat, plan, running: true);
        if (!PrepareLeg(routine))
        {
            return BlockPublicReaction(choice, "conversation intervention approach unavailable");
        }

        _routines[observerSeat] = routine;
        int[] participants = [observerSeat, choice.TargetSeat, otherParticipantSeat];
        busy.UnionWith(participants);

        return true;
    }

    private bool BeginPublicConversationReaction(Routine routine)
    {
        if (routine.Plan.Action is not (FirstNativeInterruptionAction or (int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention or (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter) || routine.Plan.TargetSeat is not { } selectedSeat ||
            routine.Plan.AboutSeat is not { } otherParticipantSeat || _world.Location(routine.Seat) is not { } actor ||
            !TryTargetLocation(selectedSeat, out var partner) || !TryTargetLocation(otherParticipantSeat, out var otherLocation))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(selectedSeat) || IsManualPlayer(otherParticipantSeat))
        {
            return otherLocation.Room == actor.Room && BeginManualInterventionPrompt(routine, selectedSeat, otherParticipantSeat);
        }

        var original = _routines.Values.FirstOrDefault(
            candidate => candidate != routine && candidate.Stage == RoutineStage.Acting &&
            (candidate.Seat == selectedSeat && candidate.Plan.TargetSeat == otherParticipantSeat || candidate.Seat == otherParticipantSeat && candidate.Plan.TargetSeat == selectedSeat));
        if (original is null || otherLocation.Room != actor.Room)
        {
            return false;
        }

        if (routine.Plan.Action == (int)CampusAction.FightIntervention && (original.Plan.Action != (int)CampusAction.Fight || !_publicFights.ContainsKey(original)))
        {
            return false;
        }

        CampusEncounterRequest? interrupted = null;
        if (routine.Plan.Action is (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter)
        {
            if (!_npcEncounters.TryGetValue(original, out var encounter) || !_social.CanResolveConversationInterruption(
                routine.Plan.Action,
                routine.Seat,
                selectedSeat,
                otherParticipantSeat))
            {
                return false;
            }

            interrupted = encounter.Session.Request;
            foreach (int participant in new[]
            {
                routine.Seat,
                selectedSeat,
                otherParticipantSeat
            })
            {
                var activity = ReadAiActivity(participant);
                _encounterRoleFlags[participant] = new(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            }

            CancelNpcEncounter(original);
            _social.CompletePublicMeetingContact(
                routine.Seat,
                selectedSeat,
                actor.Room,
                Draw);
        }

        CampusConversationInterruptionOutcome? resolved;
        if (routine.Plan.Action == (int)CampusAction.FightIntervention)
        {
            resolved = _social.ResolveFightInterruption(
                routine.Seat,
                selectedSeat,
                otherParticipantSeat,
                Draw);
        }
        else if (interrupted is not null)
        {
            var social = _social;
            var interruption = new CampusEncounterInterruption(
                routine.Seat,
                routine.Plan.Action,
                selectedSeat,
                otherParticipantSeat);
            resolved = social.ResolveNpcEncounterInterruption(
                interruption,
                interrupted,
                Draw);
        }
        else
        {
            resolved = _social.ResolveConversationInterruption(
                routine.Plan.Action,
                routine.Seat,
                selectedSeat,
                otherParticipantSeat,
                Draw);
        }
        if (resolved is not { } outcome)
        {
            return false;
        }
        //4397E0/43DBF0 reuses the old controller. No idle timer or replacement
        //ordinary conversation is created between its destruction and the triple.
        RestoreNpcTouch(original);
        ForgetPublicAffection(original);
        if (_publicFights.Remove(original, out var stopped))
        {
            _social.CancelPublicFight(stopped.Outcome.Conversation);
        }

        _routines.Remove(original.Seat);
        _publicConversationReactions[routine] = new(outcome);
        routine.Stage = RoutineStage.Acting;
        foreach (int participant in new[]
        {
            routine.Seat,
            selectedSeat,
            otherParticipantSeat
        })
        {
            _encounterReactionActors.Remove(participant);
            int participantSeat = participant;
            int interventionAction = routine.Plan.Action;
            int participantPartnerSeat = participant == selectedSeat ? routine.Seat : selectedSeat;
            _world.SetMotion(participantSeat, new(false)
            {
                Action = interventionAction,
                Partner = participantPartnerSeat
            });
        }

        QueuePhase(
            PublicConversationRole.Opening,
            PublicConversationOpeningResponse,
            routine.Seat,
            selectedSeat,
            otherParticipantSeat);
        if (routine.Plan.Action is (int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter)
        {
            QueuePhase(
                PublicConversationRole.Passive,
                outcome.SelectedResponse,
                selectedSeat,
                routine.Seat,
                otherParticipantSeat);
            QueuePhase(
                PublicConversationRole.Passive,
                outcome.OtherResponse,
                otherParticipantSeat,
                routine.Seat,
                selectedSeat);
        }
        else
        {
            QueuePhase(
                PublicConversationRole.Answer,
                outcome.ChallengeResponse,
                selectedSeat,
                otherParticipantSeat,
                routine.Seat);
            QueuePhase(
                PublicConversationRole.Reaction,
                outcome.ChallengeResponse,
                routine.Seat,
                otherParticipantSeat,
                selectedSeat);
            if (outcome.ChallengeResponse == (int)CampusResponse.Accepted)
            {
                QueuePhase(
                    PublicConversationRole.Contest,
                    outcome.ContestResult,
                    otherParticipantSeat,
                    routine.Seat,
                    selectedSeat);
                int observerPassiveResult = outcome.ContestResult switch
                {
                    ObserverWinsContestResult => SelectedWinsContestResult,
                    SelectedWinsContestResult => ObserverWinsContestResult,
                    _ => outcome.ContestResult,
                };
                QueuePhase(
                    PublicConversationRole.Passive,
                    observerPassiveResult,
                    routine.Seat,
                    otherParticipantSeat,
                    selectedSeat);
                QueuePhase(
                    PublicConversationRole.Passive,
                    outcome.ContestResult,
                    selectedSeat,
                    otherParticipantSeat,
                    routine.Seat);
            }
        }
        routine.Until = _clock;
        AdvancePublicConversationSpeech(routine);

        return true;

        void QueuePhase(
            PublicConversationRole phase,
            int dialogueSelector,
            int speaker,
            int listener,
            int about)
        {
            var lowTalk = _lowTalk;
            string role = phase switch
            {
                PublicConversationRole.Opening => "Act",
                PublicConversationRole.Passive => "Psv",
                PublicConversationRole.Answer => "Ans",
                PublicConversationRole.Reaction => "Re",
                PublicConversationRole.Contest => "Contest",
                _ => throw new ArgumentOutOfRangeException(nameof(phase)),
            };
            if (lowTalk.ReactionPhase(
                routine.Plan.Action,
                role,
                dialogueSelector,
                speaker,
                listener,
                about,
                _class,
                _social) is { } line)
            {
                routine.Speech.Enqueue(line);
            }
        }
    }

    private void AdvancePublicConversationSpeech(Routine routine)
    {
        var conversationController = _publicConversationReactions[routine];
        conversationController.WaitingAfterVoice = false;
        conversationController.VoiceFinished = false;
        if (routine.Speech.TryPeek(out var line))
        {
            var voiceLine = line;
            int variant = routine.VoiceVariant++;
            if (voiceLine.Load(variant) is { } stream && stream.GetLength() > 0)
            {
                routine.Until = _clock + stream.GetLength();
                if (_world.Location(line.SpeakerSeat) is { } speaker)
                {
                    SpeechStarted?.Invoke(line.SpeakerSeat, speaker.Room, stream);
                }

                return;
            }
            //43E2A0 starts exactly one phase, even when its first file is absent.
            conversationController.VoiceFinished = true;
            routine.Until = _clock;

            return;
        }
        //441B60 intervention64 ends immediately;441E10 contest63 waits1s
        //after its final voice, independently of generic43EBE0's delay.
        routine.Until = _clock + (routine.Plan.Action is FirstNativeInterruptionAction or (int)CampusAction.ContestEncounter ? PublicConversationTailSeconds : 0);
        conversationController.WaitingAfterVoice = true;
    }

    private bool UpdatePublicConversationReaction(Routine routine)
    {
        if (!_publicConversationReactions.TryGetValue(routine, out var conversationController))
        {
            return false;
        }

        if (_clock < routine.Until)
        {
            return true;
        }

        if (!conversationController.WaitingAfterVoice && routine.Speech.Count != 0)
        {
            if (!conversationController.VoiceFinished)
            {
                //43E390 tries the next variant of the CURRENT phase first.
                AdvancePublicConversationSpeech(routine);
                if (!conversationController.VoiceFinished)
                {
                    return true;
                }
            }
            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
            AdvancePublicConversationSpeech(routine);
            //441B60/441E10 advance at most one phase in each update.64 can
            //complete this frame after its last phase;63 keeps its1s tail.
            if (!conversationController.WaitingAfterVoice || _clock < routine.Until)
            {
                return true;
            }
        }
        var completed = conversationController.Outcome;
        if (completed is { ActionId: (int)CampusAction.ContestEncounter, Winner: { } winner } outcome)
        {
            int loser = winner == outcome.Observer ? outcome.Selected : outcome.Observer;
            _encounterContinuations[loser] = new(winner, outcome.OtherSeat);
        }

        if (completed.ActionId is (int)CampusAction.ContestEncounter or StopEncounterAction && EncounterTerminalAllowed?.Invoke() != false &&
            _social.CompleteTeacherDismissal(
                completed.ActionId,
                completed.Observer,
                completed.Selected,
                completed.OtherSeat) is { } removal)
        {
            TryCancelPublicConversationReaction(routine);
            SpecialNoticeRemovalRequested?.Invoke(removal);

            return true;
        }

        TryCancelPublicConversationReaction(routine);

        return true;
    }

    // Active triple cancellation owns all three participants. A pending
    // approach has not replaced the original pair and remains normally owned.
    private bool TryCancelPublicConversationReaction(Routine routine)
    {
        if (!_publicConversationReactions.Remove(routine, out var conversationController))
        {
            return false;
        }

        var outcome = conversationController.Outcome;
        routine.Speech.Clear();
        foreach (int participantSeat in new[]
        {
            outcome.Observer,
            outcome.Selected,
            outcome.OtherSeat
        })
        {
            // 438D10 passes the opposite actor for the first two slots and no partner for the third.
            int partner = participantSeat == outcome.Observer ? outcome.Selected : participantSeat == outcome.Selected ? outcome.Observer : NoActivitySeat;
            _social.Modules?.EndConversationParticipant(participantSeat, partner, outcome.ActionId, Draw);
            if (outcome.ActionId != (int)CampusAction.ContestEncounter)
            {
                _encounterRoleFlags.Remove(participantSeat);
            }

            _encounterReactionActors.Remove(participantSeat);
            _world.SetMotion(participantSeat, new(false));
            _ready[participantSeat] = _clock + IdleDelay(participantSeat, suppressTurn: true);
        }
        _routines.Remove(routine.Seat);

        return true;
    }
}
