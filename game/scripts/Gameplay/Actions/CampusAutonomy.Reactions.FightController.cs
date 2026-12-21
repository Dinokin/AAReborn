using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int FightStyleStride = 2;

    private const int PublicFightDefaultPhaseMilliseconds = 1000;
    private const int PublicFightFallPhaseMilliseconds = 1500;
    private const int PublicFightMotionMinimumMilliseconds = 500;
    private const int PublicFightMotionDelayChoices = 1001;
    private const int PublicFightDefensiveSelectorChoices = 4;
    private const float PublicFightMinimumAnimationRate = 0.9f;
    private const float PublicFightAnimationRateRange = 2.1f;
    private const int PublicFightParticipantCount = 2;
    private const int AllOutFightStyle = 0;
    private const int OneBlowFightStyle = 1;
    private const int ExoticFightStyle = 2;

    private readonly Dictionary<Routine, PublicFight> _publicFights = [];

    internal static CampusGesture FightStance(int style) => (CampusGesture)((int)CampusGesture.FightStance0 + FightStyleStride * style);

    internal static CampusGesture FightReceive(int style) => (CampusGesture)((int)CampusGesture.FightReceive0 + FightStyleStride * style);

    private bool BeginPublicFight(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } recipientSeat || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(recipientSeat, out CampusActorLocation partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(recipientSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (!_social.CanResolveConflict((int)CampusAction.Fight, routine.Seat, recipientSeat))
            return false;

        if (IsManualPlayer(recipientSeat))
        {
            // 570DA0 takes a manual recipient through stream 1 and its Fight/Avoid prompt.
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
                return false;

            routine.Stage = RoutineStage.PlayerPrompt;

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = routine.Plan.Action,
                Partner = recipientSeat,
                Gesture = FightStance(_social.FightStyle(routine.Seat))
            });

            return true;
        }

        //572A40 takes over an eligible solo physical1 recipient at contact,
        //before response selection; refusal/Pardon also own the resulting pair.
        if (!TryDetachContactTarget(recipientSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, recipientSeat, actor.Room, _draw);
        int initiator = routine.Seat;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupants = RoomOccupants(actor.Room);
        bool witnessedFight = _fightReactionViews.TryGetValue(recipientSeat, out (int FirstSeat, int SecondSeat)[]? observed) && observed.Length != 0;

        if (_social.ResolvePublicFight(initiator, recipientSeat, _draw, conversationRoom, cycleDay, roomOccupants, witnessedFight) is not { } outcome)
            return false;

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = outcome.Conversation.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Conversation is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Refused };
        int initiatorFacingSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
        int recipientRoom = partner.Room;
        Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(recipientSeat, recipientRoom, recipientFacingPose);

        if (outcome.Winner is null)
        {
            foreach (CampusSpeechLine line in _lowTalk.Select(outcome.Conversation, _class, _social))
                routine.Speech.Enqueue(line);

            _world.SetMotion(recipientSeat, new CampusActorMotion(false)
            {
                Action = (int)CampusAction.Fight,
                Partner = routine.Seat
            });

            if (routine.RefusalGesture)
            {
                FightMotion(routine.Seat, recipientSeat, PublicFightMotionSelector.Stance);

                // 43E600 leaves the opening stance until the first 43EBE0 update, even if the voice is missing.
                if (!routine.Speech.TryPeek(out CampusSpeechLine opening) || !TryStartTimedSpeech(routine, opening))
                {
                    routine.VoiceVariant = 0;
                    routine.Until = Clock;
                }
            }
            else
            {
                _world.SetMotion(routine.Seat, new CampusActorMotion(false)
                {
                    Action = (int)CampusAction.Fight,
                    Partner = recipientSeat
                });

                PlayNextLine(routine);
            }

            return true;
        }

        _publicFights[routine] = new PublicFight(outcome, Clock);
        FightMotion(routine.Seat, recipientSeat, PublicFightMotionSelector.Stance);

        _world.SetMotion(recipientSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = routine.Seat
        });

        StartFightVoice(routine, PublicFightVoicePhase.Opening, routine.Seat, recipientSeat);

        return true;
    }

    private void FightMotion(int actor, int partner, PublicFightMotionSelector selector, float animationRate = 1)
    {
        CampusGesture fightGesture = selector switch
        {
            PublicFightMotionSelector.Fall => CampusGesture.FightFall,
            PublicFightMotionSelector.Receive => FightReceive(_social.FightStyle(actor)),
            PublicFightMotionSelector.Stance => FightStance(_social.FightStyle(actor)),
            _ => FightStance(_social.FightStyle(actor))
        };

        _world.SetMotion(actor, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = partner,
            Gesture = fightGesture,
            Rate = animationRate
        }, true);
    }

    private void StartFightVoice(Routine routine, PublicFightVoicePhase phase, int speaker, int listener)
    {
        routine.Speech.Clear();
        routine.VoiceVariant = 0;

        string role = phase switch
        {
            PublicFightVoicePhase.Opening => "Act",
            PublicFightVoicePhase.Reply => "Ans",
            PublicFightVoicePhase.Loser => "Lose",
            PublicFightVoicePhase.Winner => "Win",
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };

        int voiceResponseSelector = phase == PublicFightVoicePhase.Reply ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;

        if (_lowTalk.ReactionPhase((int)CampusAction.Fight, role, voiceResponseSelector, speaker, listener, NoActivitySeat, _class, _social) is { } line)
            routine.Speech.Enqueue(line);

        _publicFights[routine].VoiceFinished = false;
        AdvanceFightVoice(routine);
    }

    private void AdvanceFightVoice(Routine routine)
    {
        PublicFight fightController = _publicFights[routine];

        if (routine.Speech.TryPeek(out CampusSpeechLine line))
            if (TryStartTimedSpeech(routine, line))
                return;

        fightController.VoiceFinished = true;
        routine.Until = Clock;
    }

    private bool UpdatePublicFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out PublicFight? fightController))
            return false;

        int recipientSeat = fightController.Outcome.Conversation.RecipientSeat;

        if (_world.Location(routine.Seat) is null || !TryTargetLocation(recipientSeat, out _))
        {
            TryCancelPendingFight(routine);

            return true;
        }

        double rawFrameMilliseconds = (Clock - fightController.LastClock) * ReactionMillisecondsPerSecond;
        double deltaMs = Math.Max(0, rawFrameMilliseconds);
        fightController.LastClock = Clock;

        //43F200 processes each style's periodic motion BEFORE adding this
        //frame's delta; it never catches up multiple missed motion intervals.
        if (fightController.Phase == PublicFightPhase.Fighting)
            for (var participantIndex = 0; participantIndex < PublicFightParticipantCount; participantIndex++)
            {
                if (fightController.NextMotionMs[participantIndex] > fightController.ElapsedMs)
                    continue;

                int participantSeat = participantIndex == 0 ? routine.Seat : recipientSeat;
                int style = _social.FightStyle(participantSeat);
                PublicFightMotionSelector selector = style == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive;

                if (style == AllOutFightStyle && _draw() % PublicFightDefensiveSelectorChoices == 0)
                    selector = PublicFightMotionSelector.Stance;

                //6010F0 multiplies clip frame advance by model+1C390. The
                //43F200 style2 writer uses0.9f + rand*38000100h*2.1f.
                float rate = style == ExoticFightStyle ? CampusRandom.ToUnit(_draw()) * PublicFightAnimationRateRange + PublicFightMinimumAnimationRate : 1;
                int opponentSeat = participantIndex == 0 ? recipientSeat : routine.Seat;
                FightMotion(participantSeat, opponentSeat, selector, rate);
                int interval = _draw() % PublicFightMotionDelayChoices + PublicFightMotionMinimumMilliseconds;
                fightController.NextMotionMs[participantIndex] += style == AllOutFightStyle ? interval >> 1 : interval;
            }

        fightController.ElapsedMs += deltaMs;

        if (!fightController.VoiceFinished && Clock >= routine.Until)
            AdvanceFightVoice(routine);

        int duration = fightController.Phase switch
        {
            PublicFightPhase.Fighting => fightController.Outcome.DurationMs,
            PublicFightPhase.Fall => PublicFightFallPhaseMilliseconds,
            PublicFightPhase.Opening or PublicFightPhase.Reply or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => PublicFightDefaultPhaseMilliseconds,
            _ => PublicFightDefaultPhaseMilliseconds
        };

        if (!fightController.VoiceFinished || fightController.ElapsedMs < duration)
            return true;

        //At most one of the six controller phases advances per update.
        PublicFightMotionSelector selectorFirst = fightController.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(routine.Seat) == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => fightController.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => fightController.Outcome.Winner == routine.Seat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall
        };

        PublicFightMotionSelector selectorSecond = fightController.Phase switch
        {
            PublicFightPhase.Opening => PublicFightMotionSelector.Stance,
            PublicFightPhase.Reply => _social.FightStyle(recipientSeat) == OneBlowFightStyle ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Receive,
            PublicFightPhase.Fighting => PublicFightMotionSelector.Receive,
            PublicFightPhase.Fall or PublicFightPhase.LoserVoice or PublicFightPhase.WinnerVoice or PublicFightPhase.Complete => fightController.Outcome.Winner == recipientSeat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall,
            _ => fightController.Outcome.Winner == recipientSeat ? PublicFightMotionSelector.Stance : PublicFightMotionSelector.Fall
        };

        FightMotion(routine.Seat, recipientSeat, selectorFirst);
        FightMotion(recipientSeat, routine.Seat, selectorSecond);
        fightController.Phase++;
        fightController.ElapsedMs = 0;

        if (fightController.Phase == PublicFightPhase.Reply)
            StartFightVoice(routine, PublicFightVoicePhase.Reply, recipientSeat, routine.Seat);

        if (fightController.Phase == PublicFightPhase.LoserVoice)
        {
            int loserSpeakerSeat = fightController.Outcome.Winner == routine.Seat ? recipientSeat : routine.Seat;
            int winnerListenerSeat = fightController.Outcome.Winner!.Value;
            StartFightVoice(routine, PublicFightVoicePhase.Loser, loserSpeakerSeat, winnerListenerSeat);
        }

        if (fightController.Phase == PublicFightPhase.WinnerVoice)
        {
            int winnerSpeakerSeat = fightController.Outcome.Winner!.Value;
            int loserListenerSeat = fightController.Outcome.Winner == routine.Seat ? recipientSeat : routine.Seat;
            StartFightVoice(routine, PublicFightVoicePhase.Winner, winnerSpeakerSeat, loserListenerSeat);
        }

        if (fightController.Phase < PublicFightPhase.Complete)
            return true;

        _social.CompleteFight(fightController.Outcome.Conversation, _draw, fightController.Outcome.Winner);
        EndPublicFight(routine, fightController.Outcome.Winner);

        return true;
    }

    private bool TryCancelPendingFight(Routine routine)
    {
        if (!_publicFights.TryGetValue(routine, out PublicFight? fightController))
            return false;

        _social.CancelPendingFight(fightController.Outcome.Conversation);
        EndPublicFight(routine, null);

        return true;
    }

    private void EndPublicFight(Routine routine, int? winner)
    {
        PublicFight fightController = _publicFights[routine];
        _publicFights.Remove(routine);
        EndModuleConversation(routine);
        _routines.Remove(routine.Seat);
        routine.Speech.Clear();

        foreach (int participantSeat in new[]
        {
            routine.Seat, fightController.Outcome.Conversation.RecipientSeat
        })
        {
            bool fallen = winner.HasValue && participantSeat != winner;
            double until = Clock + IdleDelay(participantSeat, fallen, !fallen);
            _ready[participantSeat] = until;

            if (fallen && _world.Location(participantSeat) is { } location)
            {
                var fallenRecoveryPlan = new NpcPlan((int)CampusAction.PublicSlap, null, location.Room);

                var idle = new Routine(participantSeat, fallenRecoveryPlan, false)
                {
                    Stage = RoutineStage.Acting,
                    Until = until
                };

                _routines[participantSeat] = idle;
                _publicSlapRecovery[participantSeat] = (idle, until);
            }
            else
            {
                _world.SetMotion(participantSeat, new CampusActorMotion(false));
            }
        }
    }

    private enum PublicFightMotionSelector
    {
        Fall = 7,
        Stance = 9,
        Receive = 10
    }

    private enum PublicFightVoicePhase
    {
        Opening = 0,
        Reply = 1,
        Loser = 2,
        Winner = 3
    }

    private enum PublicFightPhase
    {
        Opening = 0,
        Reply = 1,
        Fighting = 2,
        Fall = 3,
        LoserVoice = 4,
        WinnerVoice = 5,
        Complete = 6
    }

    private sealed class PublicFight(CampusPublicFightOutcome outcome, double clock)
    {
        internal readonly int[] NextMotionMs = [0, 0];
        internal readonly CampusPublicFightOutcome Outcome = outcome;
        internal double ElapsedMs;
        internal double LastClock = clock;
        internal PublicFightPhase Phase;
        internal bool VoiceFinished;
    }
}