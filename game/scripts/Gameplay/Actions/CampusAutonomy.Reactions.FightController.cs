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
    private const int AllOutFightStyle = 0;
    private const int OneBlowFightStyle = 1;
    private const int ExoticFightStyle = 2;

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
        if (routine.Plan.TargetSeat is not { } recipientSeat ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(recipientSeat, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(recipientSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }
        if (!_social.CanResolveConflict((int)CampusAction.Fight, routine.Seat, recipientSeat))
            return false;

        if (IsManualPlayer(recipientSeat))
        {
            // 570DA0 takes a manual recipient through stream 1 and its Fight/Avoid prompt.
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
                return false;

            routine.Stage = RoutineStage.PlayerPrompt;
            _actors.SetMotion(routine.Seat, false, actionId: routine.Plan.Action, partner: recipientSeat);

            return true;
        }

        //572A40 takes over an eligible solo physical1 recipient at contact,
        //before response selection; refusal/Pardon also own the resulting pair.
        if (!TryDetachContactTarget(recipientSeat))
        {
            return false;
        }
        _social.CompletePublicMeetingContact(
            routine.Seat,
            recipientSeat,
            actor.Room,
            Draw);
        var social = _social;
        int initiator = routine.Seat;
        int recipient = recipientSeat;
        Func<int> draw = Draw;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupants = RoomOccupants(actor.Room);
        bool witnessedFight = _fightReactionViews.TryGetValue(recipientSeat, out var observed) && observed.Length != 0;
        if (social.ResolvePublicFight(
            initiator,
            recipient,
            draw,
            conversationRoom,
            cycleDay,
            roomOccupants,
            witnessedFight)
            is not { } outcome)
        {
            return false;
        }

        if (outcome.Conversation.Action == (int)CampusAction.Fight && social.Modules?.HasSubscribers(AauEventId.ConversationEnded) == true)
            routine.ActiveAauConversation = new((int)CampusAction.Fight, recipient);

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = outcome.Conversation.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Conversation is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Refused };
        global::CampusPopulation initiatorPopulation = _actors;
        int initiatorFacingSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        initiatorPopulation.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
        global::CampusPopulation recipientPopulation = _actors;
        int recipientFacingSeat = recipientSeat;
        int recipientRoom = partner.Room;
        global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        recipientPopulation.Move(recipientFacingSeat, recipientRoom, recipientFacingPose);
        if (outcome.Winner is null)
        {
            foreach (var line in _lowTalk.Select(outcome.Conversation, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            _actors.SetMotion(
                routine.Seat,
                false,
                actionId: (int)CampusAction.Fight,
                partner: recipientSeat);
            _actors.SetMotion(
                recipientSeat,
                false,
                actionId: (int)CampusAction.Fight,
                partner: routine.Seat);
            PlayNextLine(routine);

            return true;
        }
        _publicFights[routine] = new(outcome, _clock);
        FightMotion(routine.Seat, recipientSeat, PublicFightMotionSelector.Stance);
        FightMotion(recipientSeat, routine.Seat, PublicFightMotionSelector.Stance);
        StartFightVoice(
            routine,
            PublicFightVoicePhase.Opening,
            routine.Seat,
            recipientSeat);

        return true;
    }

    private void FightMotion(
        int actor,
        int partner,
        PublicFightMotionSelector selector,
        float animationRate = 1)
    {
        var fightGesture = selector switch
        {
            PublicFightMotionSelector.Fall => CampusGesture.FightFall,
            PublicFightMotionSelector.Receive => (CampusGesture)((int)CampusGesture.FightReceive0 + PublicFightStyleStride * _social.FightStyle(actor)),
            PublicFightMotionSelector.Stance => (CampusGesture)((int)CampusGesture.FightStance0 + PublicFightStyleStride * _social.FightStyle(actor)),
            _ => (CampusGesture)((int)CampusGesture.FightStance0 + PublicFightStyleStride * _social.FightStyle(actor)),
        };
        _actors.SetMotion(
            actor,
            false,
            actionId: (int)CampusAction.Fight,
            partner: partner,
            gesture: fightGesture,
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
        int voiceResponseSelector = phase == PublicFightVoicePhase.Reply ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        if (lowTalk.ReactionPhase(
            (int)CampusAction.Fight,
            role,
            voiceResponseSelector,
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
        var fightController = _publicFights[routine];
        if (routine.Speech.TryPeek(out var line))
        {
            var voiceLine = line;
            int variant = routine.VoiceVariant++;
            if (voiceLine.Load(variant) is { } stream && stream.GetLength() > 0)
            {
                routine.Until = _clock + stream.GetLength();
                if (_actors.TryGetLocation(line.SpeakerSeat, out var speaker))
                {
                    SpeechStarted?.Invoke(line.SpeakerSeat, speaker.Room, stream);
                }

                return;
            }
        }
        fightController.VoiceFinished = true;
        routine.Until = _clock;
    }

    private bool UpdatePublicFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out var fightController))
        {
            return false;
        }

        int recipientSeat = fightController.Outcome.Conversation.RecipientSeat;
        if (!_actors.TryGetLocation(routine.Seat, out _) || !TryTargetLocation(recipientSeat, out _))
        {
            TryCancelPublicFight(routine);

            return true;
        }
        double rawFrameMilliseconds = (_clock - fightController.LastClock) * ReactionMillisecondsPerSecond;
        double deltaMs = Math.Max(0, rawFrameMilliseconds);
        fightController.LastClock = _clock;
        //43F200 processes each style's periodic motion BEFORE adding this
        //frame's delta; it never catches up multiple missed motion intervals.
        if (fightController.Phase == PublicFightPhase.Fighting)
        {
            for (int participantIndex = 0; participantIndex < PublicFightParticipantCount; participantIndex++)
            {
                if (fightController.NextMotionMs[participantIndex] > fightController.ElapsedMs)
                {
                    continue;
                }

                int participantSeat = participantIndex == 0 ? routine.Seat : recipientSeat;
                int style = _social.FightStyle(participantSeat);
                PublicFightMotionSelector selector = style == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive;
                if (style == AllOutFightStyle && Draw() % PublicFightDefensiveSelectorChoices == 0)
                {
                    selector = PublicFightMotionSelector.Stance;
                }
                //6010F0 multiplies clip frame advance by model+1C390. The
                //43F200 style2 writer uses0.9f + rand*38000100h*2.1f.
                float rate = style == ExoticFightStyle ? CampusRandom.ToUnit(Draw()) * PublicFightAnimationRateRange + PublicFightMinimumAnimationRate : 1;
                int movingParticipantSeat = participantSeat;
                int opponentSeat = participantIndex == 0 ? recipientSeat : routine.Seat;
                FightMotion(
                    movingParticipantSeat,
                    opponentSeat,
                    selector,
                    rate);
                int interval = Draw() % PublicFightMotionDelayChoices + PublicFightMotionMinimumMilliseconds;
                fightController.NextMotionMs[participantIndex] += style == AllOutFightStyle ? interval >> 1 : interval;
            }
        }

        fightController.ElapsedMs += deltaMs;
        if (!fightController.VoiceFinished && _clock >= routine.Until)
        {
            AdvanceFightVoice(routine);
        }

        int duration = fightController.Phase switch
        {
            PublicFightPhase.Fighting => fightController.Outcome.DurationMs,
            PublicFightPhase.Fall => PublicFightFallPhaseMilliseconds,
            PublicFightPhase.Opening or PublicFightPhase.Reply or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => PublicFightDefaultPhaseMilliseconds,
            _ => PublicFightDefaultPhaseMilliseconds
        };
        if (!fightController.VoiceFinished || fightController.ElapsedMs < duration)
        {
            return true;
        }
        //At most one of the six controller phases advances per update.
        PublicFightMotionSelector selectorFirst = fightController.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(routine.Seat) == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => fightController.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => fightController.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
        };
        PublicFightMotionSelector selectorSecond = fightController.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(recipientSeat) == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => fightController.Outcome.Winner == recipientSeat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => fightController.Outcome.Winner == recipientSeat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
        };
        FightMotion(routine.Seat, recipientSeat, selectorFirst);
        FightMotion(recipientSeat, routine.Seat, selectorSecond);
        fightController.Phase++;
        fightController.ElapsedMs = 0;
        if (fightController.Phase == PublicFightPhase.Reply)
        {
            StartFightVoice(
                routine,
                PublicFightVoicePhase.Reply,
                recipientSeat,
                routine.Seat);
        }

        if (fightController.Phase == PublicFightPhase.LoserVoice)
        {
            global::CampusAutonomy.Routine loserVoiceRoutine = routine;
            int loserSpeakerSeat = fightController.Outcome.Winner == routine.Seat ? recipientSeat : routine.Seat;
            int winnerListenerSeat = fightController.Outcome.Winner!.Value;
            StartFightVoice(
                loserVoiceRoutine,
                PublicFightVoicePhase.Loser,
                loserSpeakerSeat,
                winnerListenerSeat);
        }

        if (fightController.Phase == PublicFightPhase.WinnerVoice)
        {
            global::CampusAutonomy.Routine winnerVoiceRoutine = routine;
            int winnerSpeakerSeat = fightController.Outcome.Winner!.Value;
            int loserListenerSeat = fightController.Outcome.Winner == routine.Seat ? recipientSeat : routine.Seat;
            StartFightVoice(
                winnerVoiceRoutine,
                PublicFightVoicePhase.Winner,
                winnerSpeakerSeat,
                loserListenerSeat);
        }

        if (fightController.Phase < PublicFightPhase.Complete)
        {
            return true;
        }

        _social.CompleteFight(
            fightController.Outcome.Conversation,
            Draw,
            fightController.Outcome.Winner);
        EndPublicFight(routine, fightController.Outcome.Winner);

        return true;
    }

    private bool TryCancelPublicFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out var fightController))
        {
            return false;
        }

        _social.CancelPublicFight(fightController.Outcome.Conversation);
        EndPublicFight(routine, null);

        return true;
    }

    private void EndPublicFight(Routine routine, int? winner)
    {
        var fightController = _publicFights[routine];
        _publicFights.Remove(routine);
        EndOrdinaryAauConversation(routine);
        _routines.Remove(routine.Seat);
        routine.Speech.Clear();
        foreach (int participantSeat in new[]
        {
            routine.Seat,
            fightController.Outcome.Conversation.RecipientSeat
        })
        {
            bool fallen = winner.HasValue && participantSeat != winner;
            double until = _clock + IdleDelay(participantSeat, fallen: fallen, suppressTurn: !fallen);
            _ready[participantSeat] = until;
            if (fallen && _actors.TryGetLocation(participantSeat, out var location))
            {
                var fallenRecoveryPlan = new NpcPlan((int)CampusAction.PublicSlap, null, location.Room);
                var idle = new Routine(participantSeat, fallenRecoveryPlan, running: false)
                {
                    Stage = RoutineStage.Acting,
                    Until = until
                };
                _routines[participantSeat] = idle;
                _publicSlapRecovery[participantSeat] = (idle, until);
            }
            else
            {
                _actors.SetMotion(participantSeat, false);
            }
        }
    }
}
