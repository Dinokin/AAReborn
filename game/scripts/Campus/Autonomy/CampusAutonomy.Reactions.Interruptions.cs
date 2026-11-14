internal sealed partial class CampusAutonomy
{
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
        if (choice is { OtherSeat: { } manualOther, Action: 64 or 65 } &&
            IsManualInterventionPair(
                choice.Action.Value,
                seat,
                choice.TargetSeat,
                manualOther))
        {
            var manual = new Routine(seat, new NpcPlan(
                choice.Action.Value,
                choice.TargetSeat,
                room,
                manualOther), running: true);
            if (!PrepareLeg(manual))
            {
                return BlockPublicReaction(choice, "manual intervention approach unavailable");
            }

            _routines[seat] = manual;
            busy.UnionWith([seat, choice.TargetSeat, manualOther]);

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
            !(action == 65 ? original.Plan.Action == 34 && _publicFights.ContainsKey(original) &&
                _social.CanResolveFightInterruption(seat, choice.TargetSeat, other) :
                _social.CanResolveConversationInterruption(
                    action,
                    seat,
                    choice.TargetSeat,
                    other)))
        {
            return BlockPublicReaction(choice, "native conversation triple or original coefficients unavailable");
        }

        var routine = new Routine(seat, new NpcPlan(
            action,
            choice.TargetSeat,
            room,
            other), running: true);
        if (!PrepareLeg(routine))
        {
            return BlockPublicReaction(choice, "conversation intervention approach unavailable");
        }

        _routines[seat] = routine;
        busy.UnionWith([seat, choice.TargetSeat, other]);

        return true;
    }

    private bool BeginPublicConversationReaction(Routine routine)
    {
        if (routine.Plan.Action is not (63 or 64 or 65) || routine.Plan.TargetSeat is not { } target ||
            routine.Plan.AboutSeat is not { } other || !_actors.TryGetLocation(routine.Seat, out var actor) ||
            !TryTargetLocation(target, out var partner) || !TryTargetLocation(other, out var third))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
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

        if (routine.Plan.Action == 65 && (original.Plan.Action != 34 || !_publicFights.ContainsKey(original)))
        {
            return false;
        }

        var resolved = routine.Plan.Action == 65 ? _social.ResolveFightInterruption(
            routine.Seat,
            target,
            other,
            Draw) :
            _social.ResolveConversationInterruption(
                routine.Plan.Action,
                routine.Seat,
                target,
                other,
                Draw);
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
            _actors.SetMotion(
                participant,
                false,
                action: routine.Plan.Action,
                partner: participant == target ? routine.Seat : target);
        }

        QueuePhase(
            "Act",
            0,
            routine.Seat,
            target,
            other);
        if (routine.Plan.Action is 64 or 65)
        {
            QueuePhase(
                "Psv",
                outcome.SelectedResponse,
                target,
                routine.Seat,
                other);
            QueuePhase(
                "Psv",
                outcome.OtherResponse,
                other,
                routine.Seat,
                target);
        }
        else
        {
            QueuePhase(
                "Ans",
                outcome.ChallengeResponse,
                target,
                other,
                routine.Seat);
            QueuePhase(
                "Re",
                outcome.ChallengeResponse,
                routine.Seat,
                other,
                target);
            if (outcome.ChallengeResponse == 1)
            {
                QueuePhase(
                    "Contest",
                    outcome.Result,
                    other,
                    routine.Seat,
                    target);
                QueuePhase(
                    "Psv",
                    outcome.Result == 0 ? 1 : outcome.Result == 1 ? 0 : outcome.Result,
                    routine.Seat,
                    other,
                    target);
                QueuePhase(
                    "Psv",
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
            string phase,
            int response,
            int speaker,
            int listener,
            int about)
        {
            if (_lowTalk.ReactionPhase(
                routine.Plan.Action,
                phase,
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
            if (line.Load(routine.VoiceVariant++) is { } stream && stream.GetLength() > 0)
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
        routine.Until = _clock + (routine.Plan.Action == 63 ? 1 : 0);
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
            _actors.SetMotion(seat, false);
            _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
        }

        return true;
    }
}
