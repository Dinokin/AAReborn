internal sealed partial class CampusAutonomy
{
    private const int PublicFightDefaultPhaseMilliseconds = 1000;
    private const int PublicFightFallPhaseMilliseconds = 1500;
    private const int PublicFightMotionMinimumMilliseconds = 500;
    private const int PublicFightMotionDelayChoices = 1001;
    private const int PublicFightDefensiveSelectorChoices = 4;
    private const float PublicFightMinimumAnimationRate = 0.9f;
    private const float PublicFightAnimationRateRange = 2.1f;
    private const int PublicFightParticipantCount = 2;
    private const int PublicFightStyleStride = 2;
    private const int NativeFightStyle0 = 0;
    private const int NativeFightStyle1 = 1;
    private const int NativeFightStyle2 = 2;

    private enum PublicFightMotionSelector
    {
        Fall = 7,
        Stance = 9,
        Receive = 10,
    }

    private enum PublicFightVoicePhase
    {
        Opening = 0,
        Reply = 1,
        Loser = 2,
        Winner = 3,
    }

    private enum PublicFightPhase
    {
        Opening = 0,
        Reply = 1,
        Fighting = 2,
        Fall = 3,
        LoserVoice = 4,
        WinnerVoice = 5,
        Complete = 6,
    }

    private sealed class PublicFight(CampusPublicFightOutcome outcome, double clock)
    {
        internal readonly CampusPublicFightOutcome Outcome = outcome;
        internal double LastClock = clock;
        internal double ElapsedMs;
        internal readonly int[] NextMotionMs = [0, 0];
        internal PublicFightPhase Phase;
        internal bool VoiceFinished;
    }

    private readonly Dictionary<Routine, PublicFight> _publicFights = [];

    private bool BeginPublicFight(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } target || IsManualPlayer(target) ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance)
        {
            return PrepareLeg(routine);
        }
        //572A40 takes over an eligible solo physical1 recipient at contact,
        //before response selection; refusal/Pardon also own the resulting pair.
        if (!_social.CanResolvePublicFight(routine.Seat, target) || !TryDetachContactTarget(target))
        {
            return false;
        }
        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        var social = _social;
        int initiator = routine.Seat;
        int recipient = target;
        Func<int> draw = Draw;
        int room = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupants = RoomOccupants(actor.Room);
        bool witnessedFight = _fightReactionViews.TryGetValue(target, out var observed) && observed.Length != 0;
        if (social.ResolvePublicFight(
            initiator,
            recipient,
            draw,
            room,
            cycleDay,
            roomOccupants,
            witnessedFight)
            is not { } outcome)
        {
            return false;
        }

        routine.Stage = Stage.Acting;
        routine.Accepted = outcome.Conversation.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Conversation.Response == (int)CampusResponse.Refused;
        global::CampusPopulation receiverActors = _actors;
        int computedSeat = routine.Seat;
        int computedRoom = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, partner.Pose.Origin);
        receiverActors.Move(computedSeat, computedRoom, computedPose);
        global::CampusPopulation receiverActors2 = _actors;
        int computedSeat2 = target;
        int computedRoom2 = partner.Room;
        global::Godot.Transform3D computedPose2 = Face(partner.Pose, actor.Pose.Origin);
        receiverActors2.Move(computedSeat2, computedRoom2, computedPose2);
        if (outcome.Winner is null)
        {
            foreach (var line in _lowTalk.Select(outcome.Conversation, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            _actors.SetMotion(
                routine.Seat,
                false,
                action: (int)CampusAction.Fight,
                partner: target);
            _actors.SetMotion(
                target,
                false,
                action: (int)CampusAction.Fight,
                partner: routine.Seat);
            PlayNextLine(routine);

            return true;
        }
        _publicFights[routine] = new(outcome, _clock);
        FightMotion(routine.Seat, target, PublicFightMotionSelector.Stance);
        FightMotion(target, routine.Seat, PublicFightMotionSelector.Stance);
        StartFightVoice(
            routine,
            PublicFightVoicePhase.Opening,
            routine.Seat,
            target);

        return true;
    }

    private void FightMotion(
        int actor,
        int partner,
        PublicFightMotionSelector selector,
        float animationRate = 1)
    {
        var gesture = selector switch
        {
            PublicFightMotionSelector.Fall => CampusGesture.FightFall,
            PublicFightMotionSelector.Receive => (CampusGesture)((int)CampusGesture.FightReceive0 + PublicFightStyleStride * _social.FightStyle(actor)),
            PublicFightMotionSelector.Stance => (CampusGesture)((int)CampusGesture.FightStance0 + PublicFightStyleStride * _social.FightStyle(actor)),
            _ => (CampusGesture)((int)CampusGesture.FightStance0 + PublicFightStyleStride * _social.FightStyle(actor)),
        };
        _actors.SetMotion(
            actor,
            false,
            action: (int)CampusAction.Fight,
            partner: partner,
            gesture: gesture,
            animationRate: animationRate);
    }

    private void StartFightVoice(
        Routine routine,
        PublicFightVoicePhase phase,
        int speaker,
        int listener)
    {
        routine.Speech.Clear();
        routine.VoiceVariant = 0;
        var lowTalk = _lowTalk;
        string role = phase switch
        {
            PublicFightVoicePhase.Opening => "Act",
            PublicFightVoicePhase.Reply => "Ans",
            PublicFightVoicePhase.Loser => "Lose",
            PublicFightVoicePhase.Winner => "Win",
            _ => throw new ArgumentOutOfRangeException(nameof(phase)),
        };
        int response = phase == PublicFightVoicePhase.Reply ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        if (lowTalk.ReactionPhase(
            (int)CampusAction.Fight,
            role,
            response,
            speaker,
            listener,
            NoActivitySeat,
            _class,
            _social) is { } line)
        {
            routine.Speech.Enqueue(line);
        }

        _publicFights[routine].VoiceFinished = false;
        AdvanceFightVoice(routine);
    }

    private void AdvanceFightVoice(Routine routine)
    {
        var state = _publicFights[routine];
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
        }
        state.VoiceFinished = true;
        routine.Until = _clock;
    }

    private bool UpdatePublicFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out var state))
        {
            return false;
        }

        int target = state.Outcome.Conversation.RecipientSeat;
        if (!_actors.TryGetLocation(routine.Seat, out _) || !TryTargetLocation(target, out _))
        {
            TryCancelPublicFight(routine);

            return true;
        }
        double computedVal2 = (_clock - state.LastClock) * ReactionMillisecondsPerSecond;
        double deltaMs = Math.Max(0, computedVal2);
        state.LastClock = _clock;
        //43F200 processes each style's periodic motion BEFORE adding this
        //frame's delta; it never catches up multiple missed motion intervals.
        if (state.Phase == PublicFightPhase.Fighting)
        {
            for (int role = 0; role < PublicFightParticipantCount; role++)
            {
                if (state.NextMotionMs[role] > state.ElapsedMs)
                {
                    continue;
                }

                int seat = role == 0 ? routine.Seat : target;
                int style = _social.FightStyle(seat);
                PublicFightMotionSelector selector = style == NativeFightStyle1 ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive;
                if (style == NativeFightStyle0 && Draw() % PublicFightDefensiveSelectorChoices == 0)
                {
                    selector = PublicFightMotionSelector.Stance;
                }
                //6010F0 multiplies clip frame advance by model+1C390. The
                //43F200 style2 writer uses0.9f + rand*38000100h*2.1f.
                float rate = style == NativeFightStyle2 ? Draw() * EncounterRandomUnit * PublicFightAnimationRateRange + PublicFightMinimumAnimationRate : 1;
                int computedActor = seat;
                int computedPartner = role == 0 ? target : routine.Seat;
                FightMotion(
                    computedActor,
                    computedPartner,
                    selector,
                    rate);
                int interval = Draw() % PublicFightMotionDelayChoices + PublicFightMotionMinimumMilliseconds;
                state.NextMotionMs[role] += style == NativeFightStyle0 ? interval >> 1 : interval;
            }
        }

        state.ElapsedMs += deltaMs;
        if (!state.VoiceFinished && _clock >= routine.Until)
        {
            AdvanceFightVoice(routine);
        }

        int duration = state.Phase switch
        {
            PublicFightPhase.Fighting => state.Outcome.DurationMs,
            PublicFightPhase.Fall => PublicFightFallPhaseMilliseconds,
            PublicFightPhase.Opening or PublicFightPhase.Reply or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => PublicFightDefaultPhaseMilliseconds,
            _ => PublicFightDefaultPhaseMilliseconds
        };
        if (!state.VoiceFinished || state.ElapsedMs < duration)
        {
            return true;
        }
        //At most one of the six controller phases advances per update.
        PublicFightMotionSelector selectorFirst = state.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(routine.Seat) == NativeFightStyle1 ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => state.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => state.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
        };
        PublicFightMotionSelector selectorSecond = state.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(target) == NativeFightStyle1 ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => state.Outcome.Winner == target ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => state.Outcome.Winner == target ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
        };
        FightMotion(routine.Seat, target, selectorFirst);
        FightMotion(target, routine.Seat, selectorSecond);
        state.Phase++;
        state.ElapsedMs = 0;
        if (state.Phase == PublicFightPhase.Reply)
        {
            StartFightVoice(
                routine,
                PublicFightVoicePhase.Reply,
                target,
                routine.Seat);
        }

        if (state.Phase == PublicFightPhase.LoserVoice)
        {
            global::CampusAutonomy.Routine computedRoutine = routine;
            int computedSpeaker = state.Outcome.Winner == routine.Seat ? target : routine.Seat;
            int computedListener = state.Outcome.Winner!.Value;
            StartFightVoice(
                computedRoutine,
                PublicFightVoicePhase.Loser,
                computedSpeaker,
                computedListener);
        }

        if (state.Phase == PublicFightPhase.WinnerVoice)
        {
            global::CampusAutonomy.Routine computedRoutine2 = routine;
            int computedSpeaker2 = state.Outcome.Winner!.Value;
            int computedListener2 = state.Outcome.Winner == routine.Seat ? target : routine.Seat;
            StartFightVoice(
                computedRoutine2,
                PublicFightVoicePhase.Winner,
                computedSpeaker2,
                computedListener2);
        }

        if (state.Phase < PublicFightPhase.Complete)
        {
            return true;
        }

        _social.CompleteFight(
            state.Outcome.Conversation,
            Draw,
            state.Outcome.Winner);
        EndPublicFight(routine, state.Outcome.Winner);

        return true;
    }

    private bool TryCancelPublicFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out var state))
        {
            return false;
        }

        _social.CancelPublicFight(state.Outcome.Conversation);
        EndPublicFight(routine, null);

        return true;
    }

    private void EndPublicFight(Routine routine, int? winner)
    {
        var state = _publicFights[routine];
        _publicFights.Remove(routine);
        _routines.Remove(routine.Seat);
        routine.Speech.Clear();
        foreach (int seat in new[]
        {
            routine.Seat,
            state.Outcome.Conversation.RecipientSeat
        })
        {
            bool fallen = winner.HasValue && seat != winner;
            double until = _clock + IdleDelay(seat, fallen: fallen, suppressTurn: !fallen);
            _ready[seat] = until;
            if (fallen && _actors.TryGetLocation(seat, out var location))
            {
                var plan = new NpcPlan((int)CampusAction.PublicSlap, null, location.Room);
                var idle = new Routine(seat, plan, running: false)
                {
                    Stage = Stage.Acting,
                    Until = until
                };
                _routines[seat] = idle;
                _publicSlapRecovery[seat] = (idle, until);
            }
            else
            {
                _actors.SetMotion(seat, false);
            }
        }
    }
}
