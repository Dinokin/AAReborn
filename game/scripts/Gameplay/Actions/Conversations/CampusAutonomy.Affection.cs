using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int MaximumHeightDifference = 2;
    private const int PairedGestureStride = 2;
    private const double AffectionPostVoiceSeconds = 1;
    private const double AffectionFinalWaitMilliseconds = 1000;
    private const float AffectionAlignmentWeight = .5f;
    private readonly Dictionary<Routine, PublicAffection> _publicAffections = [];

    internal static CampusAffectionGestures Affection(int action, int heightDifference, int recipientGender = 0)
    {
        // 56D010 supplies the paired slots; 56CCB0 adjusts the kiss for both figures.
        switch (action)
        {
            case (int)CampusAction.Caress:
                return new CampusAffectionGestures(CampusGesture.HeadPatGive, CampusGesture.HeadPatReceive)
                {
                    RecipientEyes = CampusEyeExpression.Closed
                };
            case (int)CampusAction.Hug:
            case (int)CampusAction.RequestHug:
                return new CampusAffectionGestures(CampusGesture.HugGive, CampusGesture.HugReceive)
                {
                    InitiatorEyes = CampusEyeExpression.Closed,
                    RecipientEyes = CampusEyeExpression.Closed
                };
            case (int)CampusAction.RequestKiss:
                // 56CCB0 measures the height difference from the character performing the kiss.
                CampusAffectionGestures kiss = KissGestures(-heightDifference);

                return new CampusAffectionGestures(kiss.Recipient, kiss.Initiator)
                {
                    InitiatorEyes = kiss.RecipientEyes,
                    RecipientEyes = kiss.InitiatorEyes
                };
            case (int)CampusAction.Touch:
                // 56D010 mode 15 selects both Touch slots using the recipient's gender.
                return recipientGender == 0
                    ? new CampusAffectionGestures(CampusGesture.TouchMaleGive, CampusGesture.TouchMaleReceive)
                    {
                        RecipientEyes = CampusEyeExpression.Closed
                    }
                    : new CampusAffectionGestures(CampusGesture.TouchFemaleGive, CampusGesture.TouchFemaleReceive)
                    {
                        RecipientEyes = CampusEyeExpression.Closed
                    };
            case (int)CampusAction.Kiss:
            default:
                return KissGestures(heightDifference);
        }
    }

    private static CampusAffectionGestures KissGestures(int heightDifference)
    {
        int difference = Math.Clamp(heightDifference, -MaximumHeightDifference, MaximumHeightDifference);
        int heightPairIndex = difference < 0 ? MaximumHeightDifference - difference : difference;

        var initiator = (CampusGesture)((int)CampusGesture.KissGiveEqual + PairedGestureStride * heightPairIndex);
        var recipient = (CampusGesture)((int)CampusGesture.KissReceiveEqual + PairedGestureStride * heightPairIndex);

        return new CampusAffectionGestures(initiator, recipient)
        {
            InitiatorEyes = CampusEyeExpression.Closed,
            RecipientEyes = CampusEyeExpression.Closed
        };
    }

    private bool BeginPublicAffection(Routine routine)
    {
        if (routine.Plan.Action is not (>= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug) || routine.Plan.TargetSeat is not { } targetSeat)
            return false;

        if (IsManualPlayer(targetSeat))
            return BeginOrdinaryActivity(routine);

        if (_world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (!_social.CanResolvePublicAffection(routine.Plan.Action, routine.Seat, targetSeat) || !TryDetachContactTarget(targetSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);
        int affectionActionId = routine.Plan.Action;
        int initiatorSeat = routine.Seat;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupantCount = RoomOccupants(actor.Room);

        CampusSocialOutcome? outcome = _social.ResolvePublicAffection(affectionActionId, initiatorSeat, targetSeat, _draw, conversationRoom, cycleDay, roomOccupantCount, provisionalOutcome =>
        {
            //43E600 selects Act/Ans/Re before455760 commits first-kiss history.
            QueuePublicSpeech(routine, provisionalOutcome);
        }, _class, _period);

        if (outcome is null)
            return false;

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        FacePublicPair(routine, targetSeat, actor, partner);
        _publicAffections[routine] = new PublicAffection(outcome, Clock);
        AdvancePublicAffectionVoice(routine);

        return true;
    }

    private void AdvancePublicAffectionVoice(Routine routine)
    {
        PublicAffection affectionState = _publicAffections[routine];
        affectionState.VoiceFinished = false;

        if (routine.Speech.TryPeek(out CampusSpeechLine line))
        {
            if (TryStartTimedSpeech(routine, line))
                return;

            affectionState.VoiceFinished = true;
            routine.Until = Clock;

            return;
        }

        affectionState.WaitingAfterVoice = true;
        routine.Until = Clock + AffectionPostVoiceSeconds;
    }

    private bool UpdatePublicAffection(Routine routine)
    {
        if (!_publicAffections.TryGetValue(routine, out PublicAffection? affectionState))
            return false;

        double frameElapsedMilliseconds = (Clock - affectionState.LastClock) * ReactionMillisecondsPerSecond;
        double milliseconds = Math.Max(0, frameElapsedMilliseconds);
        affectionState.LastClock = Clock;

        if (Clock < routine.Until)
            return true;

        if (affectionState.WaitingAfterVoice)
        {
            CompletePublicAffection(routine);

            return true;
        }

        if (!affectionState.VoiceFinished)
        {
            AdvancePublicAffectionVoice(routine);

            if (!affectionState.VoiceFinished && !affectionState.WaitingAfterVoice)
                return true;
        }

        if (routine.Speech.Count != 0)
            routine.Speech.Dequeue();

        routine.VoiceVariant = 0;
        AdvancePublicAffectionVoice(routine);

        if (!affectionState.GestureProcessed)
        {
            //43EBE0→43EC40 runs once, on the first completed voice phase,
            //after advancing the next phase. No animation-duration lottery.
            affectionState.GestureProcessed = true;

            if (routine.PendingVoice is { } pending)
                pending.Playback.WhenStarted(StartGesture);
            else
                StartGesture();
        }

        if (!affectionState.WaitingAfterVoice)
            return true;

        //43EBE0 adds the current frame only when no voice phase remains.
        affectionState.FinalWaitMilliseconds += milliseconds;
        double finalWaitStartedAt = Clock;
        double remainingWait = AffectionFinalWaitMilliseconds - affectionState.FinalWaitMilliseconds;
        double finalWait = Math.Max(0, remainingWait) / ReactionMillisecondsPerSecond;
        routine.Until = finalWaitStartedAt + finalWait;

        if (affectionState.FinalWaitMilliseconds < AffectionFinalWaitMilliseconds)
            return true;

        CompletePublicAffection(routine);

        return true;

        void StartGesture()
        {
            BeginPublicAffectionGesture(routine, affectionState.Outcome.Response);
        }
    }

    private void BeginPublicAffectionGesture(Routine routine, int responseCode)
    {
        if (responseCode == (int)CampusResponse.Pardon || routine.Plan.TargetSeat is not { } targetSeat || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner))
            return;

        CampusAffectionGestures gestures = responseCode == (int)CampusResponse.Refused ? new CampusAffectionGestures(CampusGesture.RefusalFirst, CampusGesture.RefusalSecond) : SelectAffectionGestures(routine.Seat, targetSeat, routine.Plan.Action);
        routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
        Basis facing = responseCode == (int)CampusResponse.Refused ? partner.Pose.Basis : CampusWorld.AffectionFacing(routine.Plan.Action, actor.Pose.Basis, partner.Pose.Basis);
        ApplyAffectionGestures(routine, new GestureTarget(targetSeat, partner.Room), gestures, facing);
    }

    private CampusAffectionGestures SelectAffectionGestures(int initiatorSeat, int recipientSeat, int action)
    {
        int initiatorHeight = RosterCard.ReadCampusHeightCategory(_class.Roster[initiatorSeat].NativeCard);
        RosterMember recipient = _class.Roster[recipientSeat];
        int recipientHeight = RosterCard.ReadCampusHeightCategory(recipient.NativeCard);

        return Affection(action, initiatorHeight - recipientHeight, recipient.Gender);
    }

    private void ApplyAffectionGestures(Routine routine, GestureTarget target, CampusAffectionGestures gestures, Basis facing)
    {
        //56DAD0 copies the second model's basis and averages the positions.
        (int OriginalRoom, Transform3D Initiator, Transform3D Recipient) poses = routine.TouchPoses!.Value;
        Vector3 midpoint = poses.Initiator.Origin.Lerp(poses.Recipient.Origin, AffectionAlignmentWeight);
        var aligned = new Transform3D(facing, midpoint);
        _world.Move(routine.Seat, poses.OriginalRoom, aligned);
        _world.Move(target.Seat, target.Room, aligned);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = target.Seat,
            Gesture = gestures.Initiator,
            EyeExpression = gestures.InitiatorEyes
        });

        _world.SetMotion(target.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat,
            Gesture = gestures.Recipient,
            EyeExpression = gestures.RecipientEyes
        });
    }

    private void ForgetPublicAffection(Routine routine)
    {
        _publicAffections.Remove(routine);
    }

    private void CompletePublicAffection(Routine routine)
    {
        EndModuleConversation(routine);
        ForgetPublicAffection(routine);

        if (routine.Plan.Action == (int)CampusAction.PromisedDate && StartPairedActivity(routine))
            return;

        if (routine.Plan.Action != (int)CampusAction.GoodbyeKiss || routine.Plan.TargetSeat is not { } recipient)
        {
            Finish(routine);

            return;
        }

        //438D10 restores both matrices and retains85's sender role for439510.
        //The sender requests walking task2 directly, consuming no idle RNG.
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _social.RecordAutomaticParting(routine.Seat, recipient);

        int destination = (int)CampusRoom.MaleHome + _class.Roster[routine.Seat].Gender;
        var departurePlan = new NpcPlan((int)CampusAction.None, null, destination);

        var departure = new Routine(routine.Seat, departurePlan, false)
        {
            AutomaticPartingDeparture = true
        };

        _routines[routine.Seat] = departure;

        if (!IsManualPlayer(recipient))
        {
            _world.SetMotion(recipient, new CampusActorMotion(false));
            _ready[recipient] = Clock + IdleDelay(recipient, suppressTurn: true);
        }

        if (!PrepareLeg(departure))
        {
            departure.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(departure.Seat, new CampusActorMotion(false));
        }
    }

    private void RestoreNpcTouch(Routine routine)
    {
        if (routine.TouchPoses is not { } pose || routine.Plan.TargetSeat is not { } targetSeat)
            return;

        _world.Move(routine.Seat, pose.OriginalRoom, pose.Initiator);
        _world.Move(targetSeat, pose.OriginalRoom, pose.Recipient);
        routine.TouchPoses = null;
    }

    private readonly record struct GestureTarget(int Seat, int Room);

    private sealed class PublicAffection(CampusSocialOutcome outcome, double clock)
    {
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal double FinalWaitMilliseconds;
        internal bool GestureProcessed;
        internal double LastClock = clock;
        internal bool VoiceFinished;
        internal bool WaitingAfterVoice;
    }
}