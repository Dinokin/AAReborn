internal sealed partial class CampusAutonomy
{
    private const int PublicConversationOpeningResponse = 0;
    private const int NativeContestResult0 = 0;
    private const int NativeContestResult1 = 1;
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
        int seat,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        if (choice is { OtherSeat: { } manualOther, Action: (int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention } &&
            IsManualInterventionPair(
                choice.Action.Value,
                seat,
                choice.TargetSeat,
                manualOther))
        {
            var manualPlan = new NpcPlan(
                choice.Action.Value,
                choice.TargetSeat,
                room,
                manualOther);
            var manual = new Routine(seat, manualPlan, running: true);
            if (!PrepareLeg(manual))
            {
                return BlockPublicReaction(choice, "manual intervention approach unavailable");
            }

            _routines[seat] = manual;
            int[] manualParticipants = [seat, choice.TargetSeat, manualOther];
            busy.UnionWith(manualParticipants);

            return true;
        }
        if (choice.OtherSeat is not { } other || choice.Action is not { } action ||
            IsManualPlayer(seat) || IsManualPlayer(choice.TargetSeat) || IsManualPlayer(other))
        {
            return BlockPublicReaction(choice, "native manual-PC three-person intervention stream");
        }

        if (ActiveConversation(choice.TargetSeat) is not { } original ||
            !(original.Seat == choice.TargetSeat && original.Plan.TargetSeat == other ||
              original.Seat == other && original.Plan.TargetSeat == choice.TargetSeat) ||
            !(action == (int)CampusAction.FightIntervention ? original.Plan.Action == (int)CampusAction.Fight && _publicFights.ContainsKey(original) &&
                _social.CanResolveFightInterruption(seat, choice.TargetSeat, other) :
                _social.CanResolveConversationInterruption(
                    action,
                    seat,
                    choice.TargetSeat,
                    other)))
        {
            return BlockPublicReaction(choice, "native conversation triple or original coefficients unavailable");
        }

        var plan = new NpcPlan(
            action,
            choice.TargetSeat,
            room,
            other);
        var routine = new Routine(seat, plan, running: true);
        if (!PrepareLeg(routine))
        {
            return BlockPublicReaction(choice, "conversation intervention approach unavailable");
        }

        _routines[seat] = routine;
        int[] participants = [seat, choice.TargetSeat, other];
        busy.UnionWith(participants);

        return true;
    }

    private bool BeginPublicConversationReaction(Routine routine)
    {
        if (routine.Plan.Action is not (FirstNativeInterruptionAction or (int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention or (int)CampusAction.ContestEncounter or NativeEncounterInterruption67 or (int)CampusAction.JoinThreeCharacterEncounter) || routine.Plan.TargetSeat is not { } target ||
            routine.Plan.AboutSeat is not { } other || !_actors.TryGetLocation(routine.Seat, out var actor) ||
            !TryTargetLocation(target, out var partner) || !TryTargetLocation(other, out var third))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance)
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(target) || IsManualPlayer(other))
        {
            return third.Room == actor.Room && BeginManualInterventionPrompt(routine, target, other);
        }

        var original = _routines.Values.FirstOrDefault(
            candidate => candidate != routine && candidate.Stage == Stage.Acting &&
            (candidate.Seat == target && candidate.Plan.TargetSeat == other || candidate.Seat == other && candidate.Plan.TargetSeat == target));
        if (original is null || third.Room != actor.Room)
        {
            return false;
        }

        if (routine.Plan.Action == (int)CampusAction.FightIntervention && (original.Plan.Action != (int)CampusAction.Fight || !_publicFights.ContainsKey(original)))
        {
            return false;
        }

        CampusEncounterRequest? interrupted = null;
        if (routine.Plan.Action is (int)CampusAction.ContestEncounter or NativeEncounterInterruption67 or (int)CampusAction.JoinThreeCharacterEncounter)
        {
            if (!_npcEncounters.TryGetValue(original, out var encounter) || !_social.CanResolveConversationInterruption(
                routine.Plan.Action,
                routine.Seat,
                target,
                other))
            {
                return false;
            }

            interrupted = encounter.Session.Request;
            foreach (int participant in new[]
            {
                routine.Seat,
                target,
                other
            })
            {
                var activity = ReadAiActivity(participant);
                _encounterRoleFlags[participant] = new(activity.Flag2D, activity.Flag2E);
            }

            CancelNpcEncounter(original);
            _social.CompletePublicMeetingContact(
                routine.Seat,
                target,
                actor.Room,
                Draw);
        }

        CampusConversationInterruptionOutcome? resolved;
        if (routine.Plan.Action == (int)CampusAction.FightIntervention)
        {
            resolved = _social.ResolveFightInterruption(
                routine.Seat,
                target,
                other,
                Draw);
        }
        else if (interrupted is not null)
        {
            var social = _social;
            var interruption = new CampusEncounterInterruption(
                routine.Seat,
                routine.Plan.Action,
                target,
                other);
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
                target,
                other,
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
        routine.Stage = Stage.Acting;
        foreach (int participant in new[]
        {
            routine.Seat,
            target,
            other
        })
        {
            _encounterReactionActors.Remove(participant);
            global::CampusPopulation receiverActors = _actors;
            int computedSeat = participant;
            int computedAction = routine.Plan.Action;
            int computedPartner = participant == target ? routine.Seat : target;
            receiverActors.SetMotion(
                computedSeat,
                false,
                action: computedAction,
                partner: computedPartner);
        }

        QueuePhase(
            PublicConversationRole.Opening,
            PublicConversationOpeningResponse,
            routine.Seat,
            target,
            other);
        if (routine.Plan.Action is (int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention or NativeEncounterInterruption67 or (int)CampusAction.JoinThreeCharacterEncounter)
        {
            QueuePhase(
                PublicConversationRole.Passive,
                outcome.SelectedResponse,
                target,
                routine.Seat,
                other);
            QueuePhase(
                PublicConversationRole.Passive,
                outcome.OtherResponse,
                other,
                routine.Seat,
                target);
        }
        else
        {
            QueuePhase(
                PublicConversationRole.Answer,
                outcome.ChallengeResponse,
                target,
                other,
                routine.Seat);
            QueuePhase(
                PublicConversationRole.Reaction,
                outcome.ChallengeResponse,
                routine.Seat,
                other,
                target);
            if (outcome.ChallengeResponse == (int)CampusResponse.Accepted)
            {
                QueuePhase(
                    PublicConversationRole.Contest,
                    outcome.Result,
                    other,
                    routine.Seat,
                    target);
                int computedResponse = outcome.Result switch
                {
                    NativeContestResult0 => NativeContestResult1,
                    NativeContestResult1 => NativeContestResult0,
                    _ => outcome.Result,
                };
                QueuePhase(
                    PublicConversationRole.Passive,
                    computedResponse,
                    routine.Seat,
                    other,
                    target);
                QueuePhase(
                    PublicConversationRole.Passive,
                    outcome.Result,
                    target,
                    other,
                    routine.Seat);
            }
        }
        routine.Until = _clock;
        AdvancePublicConversationSpeech(routine);

        return true;

        void QueuePhase(
            PublicConversationRole phase,
            int response,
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
                response,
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
        var state = _publicConversationReactions[routine];
        state.WaitingAfterVoice = false;
        state.VoiceFinished = false;
        if (routine.Speech.TryPeek(out var line))
        {
            var voiceLine = line;
            int variant = routine.VoiceVariant++;
            if (voiceLine.Load(variant) is { } stream && stream.GetLength() > 0)
            {
                routine.Until = _clock + stream.GetLength();
                if (_actors.TryGetLocation(line.Seat, out var speaker))
                {
                    SpeechStarted?.Invoke(line.Seat, speaker.Room, stream);
                }

                return;
            }
            //43E2A0 starts exactly one phase, even when its first file is absent.
            state.VoiceFinished = true;
            routine.Until = _clock;

            return;
        }
        //441B60 intervention64 ends immediately;441E10 contest63 waits1s
        //after its final voice, independently of generic43EBE0's delay.
        routine.Until = _clock + (routine.Plan.Action is FirstNativeInterruptionAction or (int)CampusAction.ContestEncounter ? PublicConversationTailSeconds : 0);
        state.WaitingAfterVoice = true;
    }

    private bool UpdatePublicConversationReaction(Routine routine)
    {
        if (!_publicConversationReactions.TryGetValue(routine, out var state))
        {
            return false;
        }

        if (_clock < routine.Until)
        {
            return true;
        }

        if (!state.WaitingAfterVoice && routine.Speech.Count != 0)
        {
            if (!state.VoiceFinished)
            {
                //43E390 tries the next variant of the CURRENT phase first.
                AdvancePublicConversationSpeech(routine);
                if (!state.VoiceFinished)
                {
                    return true;
                }
            }
            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
            AdvancePublicConversationSpeech(routine);
            //441B60/441E10 advance at most one phase in each update.64 can
            //complete this frame after its last phase;63 keeps its1s tail.
            if (!state.WaitingAfterVoice || _clock < routine.Until)
            {
                return true;
            }
        }
        var completed = state.Outcome;
        if (completed is { Action: (int)CampusAction.ContestEncounter, Winner: { } winner } outcome)
        {
            int loser = winner == outcome.Observer ? outcome.Selected : outcome.Observer;
            _encounterContinuations[loser] = new(winner, outcome.Other);
        }

        if (completed.Action is (int)CampusAction.ContestEncounter or NativeEncounterInterruption67 && EncounterTerminalAllowed?.Invoke() != false &&
            _social.CompleteTeacherDismissal(
                completed.Action,
                completed.Observer,
                completed.Selected,
                completed.Other) is { } removal)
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
        if (!_publicConversationReactions.Remove(routine, out var state))
        {
            return false;
        }

        var outcome = state.Outcome;
        _routines.Remove(routine.Seat);
        routine.Speech.Clear();
        foreach (int seat in new[]
        {
            outcome.Observer,
            outcome.Selected,
            outcome.Other
        })
        {
            if (outcome.Action != (int)CampusAction.ContestEncounter)
            {
                _encounterRoleFlags.Remove(seat);
            }

            _encounterReactionActors.Remove(seat);
            _actors.SetMotion(seat, false);
            _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
        }

        return true;
    }
}
