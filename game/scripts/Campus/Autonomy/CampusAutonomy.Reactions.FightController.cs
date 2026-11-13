internal sealed partial class CampusAutonomy
{
    private sealed class PublicFight(CampusPublicFightOutcome outcome, double clock)
    {
        internal readonly CampusPublicFightOutcome Outcome = outcome;
        internal double LastClock = clock;
        internal double ElapsedMs;
        internal readonly int[] NextMotionMs = [0, 0];
        internal int Phase;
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

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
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
        if (_social.ResolvePublicFight(
            routine.Seat,
            target,
            Draw,
            actor.Room,
            _class.CycleDay,
            RoomOccupants(actor.Room),
            _fightReactionViews.TryGetValue(target, out var observed) && observed.Length != 0)
            is not { } outcome)
        {
            return false;
        }

        routine.Stage = Stage.Acting;
        routine.Accepted = outcome.Conversation.Response == 1;
        _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
        _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
        if (outcome.Winner is null)
        {
            foreach (var line in _lowTalk.Select(outcome.Conversation, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            _actors.SetMotion(
                routine.Seat,
                false,
                action: 34,
                partner: target);
            _actors.SetMotion(
                target,
                false,
                action: 34,
                partner: routine.Seat);
            PlayNextLine(routine);

            return true;
        }
        _publicFights[routine] = new(outcome, _clock);
        FightMotion(routine.Seat, target, 9);
        FightMotion(target, routine.Seat, 9);
        StartFightVoice(
            routine,
            "Act",
            routine.Seat,
            target);

        return true;
    }

    private void FightMotion(
        int actor,
        int partner,
        int selector,
        float animationRate = 1)
    {
        var gesture = selector == 7 ? CampusGesture.FightFall :
            (CampusGesture)((selector == 10 ? 44 : 43) + 2 * _social.FightStyle(actor));
        _actors.SetMotion(
            actor,
            false,
            action: 34,
            partner: partner,
            gesture: gesture,
            animationRate: animationRate);
    }

    private void StartFightVoice(
        Routine routine,
        string phase,
        int speaker,
        int listener)
    {
        routine.Speech.Clear();
        routine.VoiceVariant = 0;
        if (_lowTalk.ReactionPhase(
            34,
            phase,
            phase == "Ans" ? 1 : 0,
            speaker,
            listener,
            -1,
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
        if (routine.Speech.TryPeek(out var line) && line.Load(routine.VoiceVariant++) is { } stream && stream.GetLength() > 0)
        {
            routine.Until = _clock + stream.GetLength();
            if (_actors.TryGetLocation(line.Seat, out var speaker))
            {
                SpeechStarted?.Invoke(line.Seat, speaker.Room, stream);
            }

            return;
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
        double deltaMs = Math.Max(0, (_clock - state.LastClock) * 1000);
        state.LastClock = _clock;
        //43F200 processes each style's periodic motion BEFORE adding this
        //frame's delta; it never catches up multiple missed motion intervals.
        if (state.Phase == 2)
        {
            for (int role = 0; role < 2; role++)
            {
                if (state.NextMotionMs[role] > state.ElapsedMs)
                {
                    continue;
                }

                int seat = role == 0 ? routine.Seat : target;
                int style = _social.FightStyle(seat);
                int selector = style == 1 ? 9 : 10;
                if (style == 0 && Draw() % 4 == 0)
                {
                    selector = 9;
                }
                //6010F0 multiplies clip frame advance by model+1C390. The
                //43F200 style2 writer uses0.9f + rand*38000100h*2.1f.
                float rate = style == 2 ? Draw() * BitConverter.Int32BitsToSingle(0x38000100) * 2.1f + .9f : 1;
                FightMotion(
                    seat,
                    role == 0 ? target : routine.Seat,
                    selector,
                    rate);
                int interval = Draw() % 1001 + 500;
                state.NextMotionMs[role] += style == 0 ? interval >> 1 : interval;
            }
        }

        state.ElapsedMs += deltaMs;
        if (!state.VoiceFinished && _clock >= routine.Until)
        {
            AdvanceFightVoice(routine);
        }

        int duration = state.Phase switch
        {
            2 => state.Outcome.DurationMs,
            3 => 1500,
            _ => 1000
        };
        if (!state.VoiceFinished || state.ElapsedMs < duration)
        {
            return true;
        }
        //At most one of the six controller phases advances per update.
        int selectorFirst = state.Phase switch
        {
            0 => 9,
            1 => _social.FightStyle(routine.Seat) == 1 ? 9 : 10,
            2 => 10,
            _ => state.Outcome.Winner == routine.Seat ? 9 : 7,
        };
        int selectorSecond = state.Phase switch
        {
            0 => 9,
            1 => _social.FightStyle(target) == 1 ? 9 : 10,
            2 => 10,
            _ => state.Outcome.Winner == target ? 9 : 7,
        };
        FightMotion(routine.Seat, target, selectorFirst);
        FightMotion(target, routine.Seat, selectorSecond);
        state.Phase++;
        state.ElapsedMs = 0;
        if (state.Phase == 1)
        {
            StartFightVoice(
                routine,
                "Ans",
                target,
                routine.Seat);
        }

        if (state.Phase == 4)
        {
            StartFightVoice(
                routine,
                "Lose",
                state.Outcome.Winner == routine.Seat ? target : routine.Seat,
                state.Outcome.Winner!.Value);
        }

        if (state.Phase == 5)
        {
            StartFightVoice(
                routine,
                "Win",
                state.Outcome.Winner!.Value,
                state.Outcome.Winner == routine.Seat ? target : routine.Seat);
        }

        if (state.Phase < 6)
        {
            return true;
        }

        _social.CompleteFight(state.Outcome.Conversation, Draw, state.Outcome.Winner);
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
                var idle = new Routine(seat, new NpcPlan(83, null, location.Room), running: false)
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
