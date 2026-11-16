using Godot;

internal sealed partial class CampusAutonomy
{
    private const double AffectionPostVoiceSeconds = 1;
    private const double AffectionFinalWaitMilliseconds = 1000;
    private const float AffectionSpacingTolerance = .01f;
    private const float AffectionAlignmentWeight = .5f;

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
        if (routine.Plan.Action is not (>= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug) || routine.Plan.TargetSeat is not { } target)
        {
            return false;
        }

        if (IsManualPlayer(target))
        {
            return BeginOrdinaryActivity(routine);
        }

        if (!_actors.TryGetLocation(routine.Seat, out var actor) ||
            !TryTargetLocation(target, out var partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + AffectionSpacingTolerance)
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
        global::CampusSocialState receiverSocial = _social;
        int computedAction = routine.Plan.Action;
        int computedInitiator = routine.Seat;
        int computedRecipient = target;
        global::System.Func<int> computedDraw = Draw;
        int computedRoom = actor.Room;
        int computedCycleDay = _class.CycleDay;
        int computedRoomOccupants = RoomOccupants(actor.Room);
        var outcome = receiverSocial.ResolvePublicAffection(
            computedAction,
            computedInitiator,
            computedRecipient,
            computedDraw,
            computedRoom,
            computedCycleDay,
            computedRoomOccupants,
            result =>
            {
                //43E600 selects Act/Ans/Re before455760 commits first-kiss history.
                foreach (var line in _lowTalk.Select(result, _class, _social))
                {
                    routine.Speech.Enqueue(line);
                }
            },
            _class,
            _period);
        if (outcome is null)
        {
            return false;
        }

        routine.Stage = Stage.Acting;
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        global::CampusPopulation receiverActors = _actors;
        int computedSeat = routine.Seat;
        int computedRoom2 = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, partner.Pose.Origin);
        receiverActors.Move(computedSeat, computedRoom2, computedPose);
        global::CampusPopulation receiverActors2 = _actors;
        int computedSeat2 = target;
        int computedRoom3 = partner.Room;
        global::Godot.Transform3D computedPose2 = Face(partner.Pose, actor.Pose.Origin);
        receiverActors2.Move(computedSeat2, computedRoom3, computedPose2);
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
            state.VoiceFinished = true;
            routine.Until = _clock;

            return;
        }
        state.WaitingAfterVoice = true;
        routine.Until = _clock + AffectionPostVoiceSeconds;
    }

    private bool UpdatePublicAffection(Routine routine)
    {
        if (!_publicAffections.TryGetValue(routine, out var state))
        {
            return false;
        }

        double computedVal2 = (_clock - state.LastClock) * ReactionMillisecondsPerSecond;
        double milliseconds = Math.Max(0, computedVal2);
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
        if (!state.WaitingAfterVoice)
        {
            return true;
        }
        //43EBE0 adds the current frame only when no voice phase remains.
        state.FinalWaitMilliseconds += milliseconds;
        double finalWaitStartedAt = _clock;
        double remainingWait = AffectionFinalWaitMilliseconds - state.FinalWaitMilliseconds;
        double finalWait = Math.Max(0, remainingWait) / ReactionMillisecondsPerSecond;
        routine.Until = finalWaitStartedAt + finalWait;
        if (state.FinalWaitMilliseconds < AffectionFinalWaitMilliseconds)
        {
            return true;
        }

        CompletePublicAffection(routine);

        return true;
    }

    private void BeginPublicAffectionGesture(Routine routine, int response)
    {
        if (response == (int)CampusResponse.Pardon || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner))
        {
            return;
        }

        CampusAffectionGestures gestures;
        if (response == (int)CampusResponse.Refused)
        {
            gestures = new(CampusGesture.RefusalFirst, CampusGesture.RefusalSecond);
        }
        else
        {
            int action = routine.Plan.Action;
            var initiator = _class.Roster[routine.Seat];
            int initiatorHeight = CampusMotion.HeightCategory(initiator);
            var recipient = _class.Roster[target];
            int recipientHeight = CampusMotion.HeightCategory(recipient);
            int heightDifference = initiatorHeight - recipientHeight;
            int recipientGender = _class.Roster[target].Gender;
            gestures = CampusMotion.Affection(action, heightDifference, recipientGender);
        }
        routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
        var facing = response == (int)CampusResponse.Refused ? partner.Pose.Basis : CampusMotion.AffectionFacing(routine.Plan.Action, actor.Pose.Basis, partner.Pose.Basis);
        global::Godot.Basis computedBasis = facing;
        global::Godot.Vector3 computedOrigin = actor.Pose.Origin.Lerp(partner.Pose.Origin, AffectionAlignmentWeight);
        var aligned = new Transform3D(computedBasis, computedOrigin);
        _actors.Move(routine.Seat, actor.Room, aligned);
        _actors.Move(target, partner.Room, aligned);
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target,
            gesture: gestures.Initiator);
        _actors.SetMotion(
            target,
            false,
            action: routine.Plan.Action,
            partner: routine.Seat,
            gesture: gestures.Recipient);
    }

    private void ForgetPublicAffection(Routine routine)
    {
        _publicAffections.Remove(routine);
    }
}
