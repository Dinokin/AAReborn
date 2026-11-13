using Godot;

internal sealed partial class CampusAutonomy
{
    private sealed class PublicAffection(CampusSocialOutcome outcome, double clock)
    {
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal double LastClock = clock;
        internal double FinalWaitMilliseconds;
        internal bool GestureProcessed;
        internal bool VoiceFinished;
        internal bool WaitingAfterVoice;
    }

    private readonly Dictionary<Routine, PublicAffection> _publicAffections = [];

    private bool BeginPublicAffection(Routine routine)
    {
        if (routine.Plan.Action is not (>= 44 and <= 46) || routine.Plan.TargetSeat is not { } target ||
            IsManualPlayer(target) || !_actors.TryGetLocation(routine.Seat, out var actor) ||
            !TryTargetLocation(target, out var partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
        {
            return PrepareLeg(routine);
        }

        if (!_social.CanResolvePublicAffection(routine.Plan.Action, routine.Seat, target) || !TryDetachContactTarget(target))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        var outcome = _social.ResolvePublicAffection(
            routine.Plan.Action,
            routine.Seat,
            target,
            Draw,
            actor.Room,
            _class.CycleDay,
            RoomOccupants(actor.Room),
            result =>
            {
                //43E600 selects Act/Ans/Re before455760 commits first-kiss history.
                foreach (var line in _lowTalk.Select(result, _class, _social))
                {
                    routine.Speech.Enqueue(line);
                }
            });
        if (outcome is null)
        {
            return false;
        }

        routine.Stage = Stage.Acting;
        routine.Accepted = outcome.Response == 1;
        _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
        _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target);
        _actors.SetMotion(
            target,
            false,
            action: routine.Plan.Action,
            partner: routine.Seat);
        _publicAffections[routine] = new(outcome, _clock);
        AdvancePublicAffectionVoice(routine);

        return true;
    }

    private void AdvancePublicAffectionVoice(Routine routine)
    {
        var state = _publicAffections[routine];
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
            state.VoiceFinished = true;
            routine.Until = _clock;

            return;
        }
        state.WaitingAfterVoice = true;
        routine.Until = _clock + 1;
    }

    private bool UpdatePublicAffection(Routine routine)
    {
        if (!_publicAffections.TryGetValue(routine, out var state))
        {
            return false;
        }

        double milliseconds = Math.Max(0, (_clock - state.LastClock) * 1000);
        state.LastClock = _clock;
        if (_clock < routine.Until)
        {
            return true;
        }

        if (state.WaitingAfterVoice)
        {
            CompletePublicAffection(routine);

            return true;
        }
        if (!state.WaitingAfterVoice)
        {
            if (!state.VoiceFinished)
            {
                AdvancePublicAffectionVoice(routine);
                if (!state.VoiceFinished && !state.WaitingAfterVoice)
                {
                    return true;
                }
            }
            if (routine.Speech.Count != 0)
            {
                routine.Speech.Dequeue();
            }

            routine.VoiceVariant = 0;
            AdvancePublicAffectionVoice(routine);
            if (!state.GestureProcessed)
            {
                //43EBE0→43EC40 runs once, on the first completed voice phase,
                //after advancing the next phase. No animation-duration lottery.
                state.GestureProcessed = true;
                BeginPublicAffectionGesture(routine, state.Outcome.Response);
            }
        }
        if (!state.WaitingAfterVoice)
        {
            return true;
        }
        //43EBE0 adds the current frame only when no voice phase remains.
        state.FinalWaitMilliseconds += milliseconds;
        routine.Until = _clock + Math.Max(0, 1000 - state.FinalWaitMilliseconds) / 1000;
        if (state.FinalWaitMilliseconds < 1000)
        {
            return true;
        }

        CompletePublicAffection(routine);

        return true;
    }

    private void BeginPublicAffectionGesture(Routine routine, int response)
    {
        if (response == 2 || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner))
        {
            return;
        }

        var gestures = response == 0 ? (CampusGesture.RefusalFirst, CampusGesture.RefusalSecond) :
            CampusMotion.Affection(routine.Plan.Action,
                CampusMotion.HeightCategory(_class.Roster[routine.Seat]) - CampusMotion.HeightCategory(_class.Roster[target]),
                _class.Roster[target].Gender);
        routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
        var facing = response == 0 ? partner.Pose.Basis : CampusMotion.AffectionFacing(routine.Plan.Action, actor.Pose.Basis, partner.Pose.Basis);
        var aligned = new Transform3D(facing, actor.Pose.Origin.Lerp(partner.Pose.Origin, .5f));
        _actors.Move(routine.Seat, actor.Room, aligned);
        _actors.Move(target, partner.Room, aligned);
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target,
            gesture: gestures.Item1);
        _actors.SetMotion(
            target,
            false,
            action: routine.Plan.Action,
            partner: routine.Seat,
            gesture: gestures.Item2);
    }

    private void ForgetPublicAffection(Routine routine)
    {
        _publicAffections.Remove(routine);
    }
}
