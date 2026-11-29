using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int MaximumHeightDifference = 2;
    private const int PairedGestureStride = 2;
    internal static bool HasRefusal(int action)
    {
        return action is >= (int)CampusAction.Apologize and <= (int)CampusAction.Reprimand or
            >= (int)CampusAction.GetAlongWithSomeone and <= (int)CampusAction.SpreadBadRumor or
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.MeetLater or
            >= (int)CampusAction.RequestMassage and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.ShowUnderwear or
            >= (int)CampusAction.ExchangeItems and <= (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter;
    }

    internal static CampusAffectionGestures Affection(int action, int heightDifference,
        int recipientGender = 0)
    {
        // 56D010 supplies the paired slots; 56CCB0 adjusts the kiss for both figures.
        switch (action)
        {
            case (int)CampusAction.Caress:
                return new(CampusGesture.HeadPatGive, CampusGesture.HeadPatReceive) { RecipientEyes = CampusEyeExpression.Closed };
            case (int)CampusAction.Hug:
            case (int)CampusAction.RequestHug:
                return new(CampusGesture.HugGive, CampusGesture.HugReceive) { InitiatorEyes = CampusEyeExpression.Closed, RecipientEyes = CampusEyeExpression.Closed };
            case (int)CampusAction.RequestKiss:
                // 56CCB0 measures the height difference from the character performing the kiss.
                var kiss = KissGestures(-heightDifference);

                return new(kiss.Recipient, kiss.Initiator) { InitiatorEyes = kiss.RecipientEyes, RecipientEyes = kiss.InitiatorEyes };
            case (int)CampusAction.Touch:
                // 56D010 mode 15 selects both Touch slots using the recipient's gender.
                return recipientGender == 0
                    ? new(CampusGesture.TouchMaleGive, CampusGesture.TouchMaleReceive) { RecipientEyes = CampusEyeExpression.Closed }
                    : new(CampusGesture.TouchFemaleGive, CampusGesture.TouchFemaleReceive) { RecipientEyes = CampusEyeExpression.Closed };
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

        return new(initiator, recipient) { InitiatorEyes = CampusEyeExpression.Closed, RecipientEyes = CampusEyeExpression.Closed };
    }

    private const double AffectionPostVoiceSeconds = 1;
    private const double AffectionFinalWaitMilliseconds = 1000;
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
        if (routine.Plan.Action is not (>= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug) || routine.Plan.TargetSeat is not { } targetSeat)
        {
            return false;
        }

        if (IsManualPlayer(targetSeat))
        {
            return BeginOrdinaryActivity(routine);
        }

        if (_world.Location(routine.Seat) is not { } actor ||
            !TryTargetLocation(targetSeat, out var partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (!_social.CanResolvePublicAffection(routine.Plan.Action, routine.Seat, targetSeat) || !TryDetachContactTarget(targetSeat))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            targetSeat,
            actor.Room,
            Draw);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState affectionSocialState = _social;
        int affectionActionId = routine.Plan.Action;
        int initiatorSeat = routine.Seat;
        int recipientSeat = targetSeat;
        global::System.Func<int> affectionDraw = Draw;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupantCount = RoomOccupants(actor.Room);
        var outcome = affectionSocialState.ResolvePublicAffection(
            affectionActionId,
            initiatorSeat,
            recipientSeat,
            affectionDraw,
            conversationRoom,
            cycleDay,
            roomOccupantCount,
            provisionalOutcome =>
            {
                //43E600 selects Act/Ans/Re before455760 commits first-kiss history.
                foreach (var line in _lowTalk.Select(provisionalOutcome, _class, _social))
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

        routine.Stage = RoutineStage.Acting;
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        int initiatorSeatToFace = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorSeatToFace, initiatorRoom, initiatorFacingPose);
        int recipientSeatToFace = targetSeat;
        int recipientRoom = partner.Room;
        global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(recipientSeatToFace, recipientRoom, recipientFacingPose);
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });
        _world.SetMotion(targetSeat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });
        _publicAffections[routine] = new(outcome, _clock);
        AdvancePublicAffectionVoice(routine);

        return true;
    }

    private void AdvancePublicAffectionVoice(Routine routine)
    {
        var affectionState = _publicAffections[routine];
        affectionState.VoiceFinished = false;
        if (routine.Speech.TryPeek(out var line))
        {
            if (TryStartTimedSpeech(routine, line))
            {
                return;
            }
            affectionState.VoiceFinished = true;
            routine.Until = _clock;

            return;
        }
        affectionState.WaitingAfterVoice = true;
        routine.Until = _clock + AffectionPostVoiceSeconds;
    }

    private bool UpdatePublicAffection(Routine routine)
    {
        if (!_publicAffections.TryGetValue(routine, out var affectionState))
        {
            return false;
        }

        double frameElapsedMilliseconds = (_clock - affectionState.LastClock) * ReactionMillisecondsPerSecond;
        double milliseconds = Math.Max(0, frameElapsedMilliseconds);
        affectionState.LastClock = _clock;
        if (_clock < routine.Until)
        {
            return true;
        }

        if (affectionState.WaitingAfterVoice)
        {
            CompletePublicAffection(routine);

            return true;
        }
        if (!affectionState.VoiceFinished)
        {
            AdvancePublicAffectionVoice(routine);
            if (!affectionState.VoiceFinished && !affectionState.WaitingAfterVoice)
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
        {
            return true;
        }
        //43EBE0 adds the current frame only when no voice phase remains.
        affectionState.FinalWaitMilliseconds += milliseconds;
        double finalWaitStartedAt = _clock;
        double remainingWait = AffectionFinalWaitMilliseconds - affectionState.FinalWaitMilliseconds;
        double finalWait = Math.Max(0, remainingWait) / ReactionMillisecondsPerSecond;
        routine.Until = finalWaitStartedAt + finalWait;
        if (affectionState.FinalWaitMilliseconds < AffectionFinalWaitMilliseconds)
        {
            return true;
        }

        CompletePublicAffection(routine);

        return true;

        void StartGesture()
        {
            BeginPublicAffectionGesture(routine, affectionState.Outcome.Response);
        }
    }

    private void BeginPublicAffectionGesture(Routine routine, int responseCode)
    {
        if (responseCode == (int)CampusResponse.Pardon || routine.Plan.TargetSeat is not { } targetSeat ||
            _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out var partner))
        {
            return;
        }

        CampusAffectionGestures gestures;
        if (responseCode == (int)CampusResponse.Refused)
        {
            gestures = new(CampusGesture.RefusalFirst, CampusGesture.RefusalSecond);
        }
        else
        {
            int affectionActionId = routine.Plan.Action;
            var initiator = _class.Roster[routine.Seat];
            int initiatorHeight = RosterCard.ReadCampusHeightCategory(initiator.NativeCard);
            var recipient = _class.Roster[targetSeat];
            int recipientHeight = RosterCard.ReadCampusHeightCategory(recipient.NativeCard);
            int heightDifference = initiatorHeight - recipientHeight;
            int recipientGender = _class.Roster[targetSeat].Gender;
            gestures = Affection(affectionActionId, heightDifference, recipientGender);
        }
        routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
        var alignedFacingBasis = responseCode == (int)CampusResponse.Refused ? partner.Pose.Basis : CampusWorld.AffectionFacing(routine.Plan.Action, actor.Pose.Basis, partner.Pose.Basis);
        global::Godot.Basis alignmentBasis = alignedFacingBasis;
        global::Godot.Vector3 alignmentOrigin = actor.Pose.Origin.Lerp(partner.Pose.Origin, AffectionAlignmentWeight);
        var aligned = new Transform3D(alignmentBasis, alignmentOrigin);
        _world.Move(routine.Seat, actor.Room, aligned);
        _world.Move(targetSeat, partner.Room, aligned);
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat,
            Gesture = gestures.Initiator,
            EyeExpression = gestures.InitiatorEyes,
        });
        _world.SetMotion(targetSeat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat,
            Gesture = gestures.Recipient,
            EyeExpression = gestures.RecipientEyes,
        });
    }

    private void ForgetPublicAffection(Routine routine)
    {
        _publicAffections.Remove(routine);
    }
}
