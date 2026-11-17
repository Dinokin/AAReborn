using System.Buffers.Binary;

internal sealed partial class CampusSocialState
{
    private const int LoveRelationshipAxis = 0;
    private const int LikeRelationshipAxis = 1;
    private const int DislikeRelationshipAxis = 2;
    private const int HateRelationshipAxis = 3;
    private const int StrongOpinionLevel = 0;
    private const int UnknownPopularityTier = -1;
    private const int IntrusionHistoryType = 17;
    private const int NativeOpinionRoomCount = 40;
    private int _highestPopularityTier = UnknownPopularityTier;
    private readonly HashSet<int> _mostPopularSeats = [];
    private const int NeutralOpinionLevel = 2;
    private const int ModerateOpinionLevel = 1;
    private const int AngelPopularityMinimum = 4;
    private const int FullHateTokenCount = 30;
    private const int OpinionPartnerThreshold = 5;
    private const int OpinionCompatibilityMinimum = 700;
    private const int FormerLoverHistory = 6;
    private const int FamiliarOpinionTokenMinimum = 16;

    private enum OpinionField
    {
        TogetherForever = 0x04,
        Revenge = 0x05,
        ReceivedPositiveCommand = 0x08,
        ReceivedNegativeCommand = 0x09,
        SentPositiveCommand = 0x0a,
        SentNegativeCommand = 0x0b,
        Unfamiliar = 0x0d,
        StrongDislike = 0x0e,
        ModerateDislike = 0x0f,
        Curious = 0x10,
        FormerLoverLove = 0x11,
        FormerLoverLike = 0x12,
        HighestLoveLover = 0x13,
        LovingLover = 0x14,
        NeutralLover = 0x15,
        NegativeLover = 0x16,
        HighestLove = 0x17,
        Angel = 0x18,
        UnreciprocatedLove = 0x19,
        OneSidedLove = 0x1a,
        OtherStrongLove = 0x1b,
        ModerateLove = 0x1c,
        Shameless = 0x1d,
        HateButLove = 0x1e,
        HighestLike = 0x1f,
        OtherStrongLike = 0x20,
        SharedPartner = 0x21,
        ModerateLike = 0x22,
        EncounterInterest = 0x23,
        InexperiencedInterest = 0x24,
        JealousOfLovers = 0x25,
        LoveRivals = 0x26,
        Classmate = 0x27,
        HighestHate = 0x28,
        SameGenderEnemy = 0x29,
        MaliciousHate = 0x2a,
        IntruderHate = 0x2b,
        LoveButHate = 0x2c,
        DifferentGenderEnemy = 0x2d,
        StrongHate = 0x2e,
        ModerateHate = 0x2f,
        OrdinaryTeacher = 0x30,
        HatedTeacher = 0x31,
        LikedTeacher = 0x32,
        LovedTeacher = 0x33,
        OrdinaryStudent = 0x34,
        HatedStudent = 0x35,
        LikedStudent = 0x36,
        LovedStudent = 0x37,
        TeacherEncounter = 0x38,
        TeacherLover = 0x39,
        ManyPartners = 0x3e,
        GoodChemistry = 0x40
    }

    private static readonly OpinionField[] RelationshipOpinionFields =
    [
        OpinionField.TogetherForever, OpinionField.Revenge,
        OpinionField.ReceivedPositiveCommand, OpinionField.ReceivedNegativeCommand, OpinionField.SentPositiveCommand, OpinionField.SentNegativeCommand,
        OpinionField.Unfamiliar, OpinionField.StrongDislike, OpinionField.ModerateDislike,
        OpinionField.Curious, OpinionField.FormerLoverLove, OpinionField.FormerLoverLike, OpinionField.HighestLoveLover,
        OpinionField.LovingLover, OpinionField.NeutralLover, OpinionField.NegativeLover, OpinionField.HighestLove,
        OpinionField.Angel, OpinionField.UnreciprocatedLove, OpinionField.OneSidedLove, OpinionField.OtherStrongLove,
        OpinionField.ModerateLove, OpinionField.Shameless, OpinionField.HateButLove, OpinionField.HighestLike,
        OpinionField.OtherStrongLike, OpinionField.SharedPartner, OpinionField.ModerateLike, OpinionField.EncounterInterest,
        OpinionField.InexperiencedInterest, OpinionField.JealousOfLovers, OpinionField.LoveRivals, OpinionField.Classmate,
        OpinionField.HighestHate, OpinionField.SameGenderEnemy, OpinionField.MaliciousHate, OpinionField.IntruderHate,
        OpinionField.LoveButHate, OpinionField.DifferentGenderEnemy, OpinionField.StrongHate, OpinionField.ModerateHate,
        OpinionField.OrdinaryTeacher, OpinionField.HatedTeacher, OpinionField.LikedTeacher, OpinionField.LovedTeacher,
        OpinionField.OrdinaryStudent, OpinionField.HatedStudent, OpinionField.LikedStudent, OpinionField.LovedStudent
    ];

    private static readonly OpinionField[] ActivityOpinionFields =
    [OpinionField.TeacherEncounter, OpinionField.TeacherLover, OpinionField.ManyPartners, OpinionField.GoodChemistry, OpinionField.Shameless, OpinionField.IntruderHate];

    private static readonly OpinionField[] RomanceOpinionFields =
    [
        OpinionField.Curious, OpinionField.FormerLoverLove, OpinionField.FormerLoverLike, OpinionField.HighestLoveLover,
        OpinionField.LovingLover, OpinionField.NeutralLover, OpinionField.NegativeLover, OpinionField.HighestLove,
        OpinionField.Angel, OpinionField.UnreciprocatedLove, OpinionField.OneSidedLove, OpinionField.OtherStrongLove, OpinionField.ModerateLove,
        OpinionField.HighestLike, OpinionField.OtherStrongLike, OpinionField.SharedPartner, OpinionField.ModerateLike,
        OpinionField.EncounterInterest, OpinionField.InexperiencedInterest, OpinionField.JealousOfLovers, OpinionField.LoveRivals, OpinionField.Classmate,
        OpinionField.OrdinaryTeacher, OpinionField.HatedTeacher, OpinionField.LikedTeacher, OpinionField.LovedTeacher,
        OpinionField.OrdinaryStudent, OpinionField.HatedStudent, OpinionField.LikedStudent, OpinionField.LovedStudent,
        OpinionField.TeacherEncounter, OpinionField.TeacherLover
    ];

    private CampusSocialRelation? OpinionRelationship(Actor owner, int other)
    {
        var key = (owner.Seat, other);
        var saved = owner.OrdinarySavedRelationship(other);
        if (_relationships.TryGetValue(key, out var relation))
        {
            bool existingNativePair = owner.HasSavedSocialState && _actors[other].HasSavedSocialState;

            return !existingNativePair || relation.Changed || saved is not null ? relation : null;
        }

        return saved;
    }

    private void RefreshRelationshipOpinions(Actor owner, Actor subject)
    {
        if (!owner.HasOpinion(subject.Seat) || OpinionRelationship(owner, subject.Seat) is not { } relation)
        {
            return;
        }

        bool observedLove = relation.Levels[LoveRelationshipAxis] != StrongOpinionLevel;
        owner.SetOpinion(subject.Seat, ObservedLoverLoveOpinion, observedLove);
        if (owner.Opinion(subject.Seat, ObservedOtherOpinion))
        {
            bool neutral = relation.Levels[LoveRelationshipAxis] == NeutralOpinionLevel && relation.Levels[LikeRelationshipAxis] == NeutralOpinionLevel;
            owner.SetOpinion(subject.Seat, ObservedOtherNeutralOpinion, neutral);
        }
        foreach (var field in RelationshipOpinionFields)
        {
            RefreshOpinion(owner, subject.Seat, field);
        }
    }

    internal void RefreshActivityOpinions(int ownerSeat)
    {
        var owner = _actors[ownerSeat];
        for (int target = 0; target < ClassSaves.SeatCount; target++)
        {
            if (target == ownerSeat && !owner.HasSavedOpinionSlot(target))
            {
                continue;
            }
            foreach (var field in ActivityOpinionFields)
            {
                RefreshOpinion(owner, target, field);
            }
        }
    }

    private void RefreshBreakupOpinions(Actor owner, Actor subject)
    {
        owner.ClearRomanticConcerns(subject.Seat);
        RefreshJoinedLoverOpinions(owner, subject);
    }

    private void RefreshJoinedLoverOpinions(Actor owner, Actor subject)
    {
        foreach (var field in RomanceOpinionFields)
        {
            RefreshOpinion(owner, subject.Seat, field);
        }
    }

    private void RefreshRomanceOpinionOutcome(CampusSocialOutcome outcome)
    {
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            return;
        }

        var first = _actors[outcome.InitiatorSeat];
        var second = _actors[outcome.RecipientSeat];
        switch (outcome.Action)
        {
            case (int)CampusAction.AskToBeLovers:
                RefreshJoinedLoverOpinions(first, second);
                RefreshJoinedLoverOpinions(second, first);
                break;
            case (int)CampusAction.BreakUp:
            case (int)CampusAction.ForcedBreakUp:
                RefreshBreakupOpinions(first, second);
                RefreshBreakupOpinions(second, first);
                break;
            case (int)CampusAction.RecruitToClub:
            case (int)CampusAction.InviteOnDate:
            case (int)CampusAction.Confess:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome));
        }
    }

    private void RefreshEncounterInterestOpinion(Actor owner, Actor subject)
    {
        RefreshOpinion(owner, subject.Seat, OpinionField.EncounterInterest);
        RefreshOpinion(owner, subject.Seat, OpinionField.InexperiencedInterest);
    }

    private void RefreshOpinion(Actor owner, int target, OpinionField field)
    {
        if (!owner.HasOpinion(target))
        {
            return;
        }

        var relation = OpinionRelationship(owner, target);
        var subject = _actors.GetValueOrDefault(target);
        bool lover = owner.OrdinaryLoverFlag(target) != 0;
        int offset = (int)field;
        bool requiresRelation = offset is >= (int)OpinionField.ReceivedPositiveCommand and <= (int)OpinionField.LovedStudent;
        bool value = false;
        if (!requiresRelation || relation is not null)
        {
            value = field switch
            {
                OpinionField.TogetherForever => owner.HasTrait(EvilTrait) && lover && owner.Opinion(target, ObservedLoverOpinion) && owner.Opinion(target, ObservedLoverLoveOpinion),
                OpinionField.Revenge => owner.HasTrait(EvilTrait) && owner.Opinion(target, ObservedOtherOpinion) && owner.Opinion(target, ObservedOtherNeutralOpinion),
                OpinionField.ReceivedPositiveCommand => HasAcceptedHostileCommand(owner, target, false) && relation!.Levels[LoveRelationshipAxis] != StrongOpinionLevel && (relation.Dominates(LoveRelationshipAxis) || relation.Dominates(LikeRelationshipAxis)),
                OpinionField.ReceivedNegativeCommand => HasAcceptedHostileCommand(owner, target, false) && (relation!.Dominates(DislikeRelationshipAxis) || relation.Dominates(HateRelationshipAxis)),
                OpinionField.SentPositiveCommand => HasAcceptedHostileCommand(owner, target, true) && relation!.Levels[LoveRelationshipAxis] != StrongOpinionLevel && (relation.Dominates(LoveRelationshipAxis) || relation.Dominates(LikeRelationshipAxis)),
                OpinionField.SentNegativeCommand => HasAcceptedHostileCommand(owner, target, true) && (relation!.Dominates(DislikeRelationshipAxis) || relation.Dominates(HateRelationshipAxis)),
                OpinionField.Unfamiliar => relation!.TokenCount < FamiliarOpinionTokenMinimum,
                OpinionField.StrongDislike => relation!.Levels[DislikeRelationshipAxis] == StrongOpinionLevel,
                OpinionField.ModerateDislike => relation!.Levels[DislikeRelationshipAxis] == ModerateOpinionLevel && relation.Dominates(DislikeRelationshipAxis),
                OpinionField.Curious => !lover && relation!.Counts[DislikeRelationshipAxis] == 0 && relation.Counts[HateRelationshipAxis] == 0,
                OpinionField.FormerLoverLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && HasOpinionHistory(owner, target, FormerLoverHistory),
                OpinionField.FormerLoverLike => !lover && relation!.Dominates(LikeRelationshipAxis) && HasOpinionHistory(owner, target, FormerLoverHistory),
                OpinionField.HighestLoveLover => lover && IsHighestRelationship(owner.Seat, target, LoveRelationshipAxis),
                OpinionField.LovingLover => lover && relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && relation.Dominates(LoveRelationshipAxis),
                OpinionField.NeutralLover => lover && relation!.Levels[LoveRelationshipAxis] == NeutralOpinionLevel && relation.Levels[DislikeRelationshipAxis] == NeutralOpinionLevel && relation.Levels[HateRelationshipAxis] == NeutralOpinionLevel,
                OpinionField.NegativeLover => lover && (relation!.Levels[DislikeRelationshipAxis] != NeutralOpinionLevel || relation.Levels[HateRelationshipAxis] != NeutralOpinionLevel) && (relation.Dominates(DislikeRelationshipAxis) || relation.Dominates(HateRelationshipAxis)),
                OpinionField.HighestLove => !lover && IsHighestRelationship(owner.Seat, target, LoveRelationshipAxis),
                OpinionField.Angel => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && _highestPopularityTier >= AngelPopularityMinimum && _mostPopularSeats.Contains(target),
                OpinionField.UnreciprocatedLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && subject is not null && OpinionRelationship(subject, owner.Seat)?.Levels[LoveRelationshipAxis] == NeutralOpinionLevel,
                OpinionField.OneSidedLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && subject is not null && OpinionRelationship(subject, owner.Seat) is { } reverse && !reverse.Dominates(LoveRelationshipAxis),
                OpinionField.OtherStrongLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && !IsHighestRelationship(owner.Seat, target, LoveRelationshipAxis),
                OpinionField.ModerateLove => !lover && relation!.Levels[LoveRelationshipAxis] == ModerateOpinionLevel && relation.Dominates(LoveRelationshipAxis),
                OpinionField.Shameless => relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && owner.Events(IntrusionHistoryType).Any(
                entry => entry.Class < DayHistoryClass && entry.Seats.Contains((byte)target)),
                OpinionField.HateButLove => relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && relation.Dominates(LoveRelationshipAxis) && (relation.Dominates(HateRelationshipAxis) || IsPositiveOpinionComparison(
                relation,
                HateRelationshipAxis,
                LikeRelationshipAxis,
                DislikeRelationshipAxis)),
                OpinionField.HighestLike => !lover && IsHighestRelationship(owner.Seat, target, LikeRelationshipAxis),
                OpinionField.OtherStrongLike => !lover && relation!.Levels[LikeRelationshipAxis] == StrongOpinionLevel && !IsHighestRelationship(owner.Seat, target, LikeRelationshipAxis),
                OpinionField.SharedPartner => !lover && relation!.Levels[LikeRelationshipAxis] != NeutralOpinionLevel && subject is not null && HasSharedEncounterPartner(owner, subject),
                OpinionField.ModerateLike => !lover && relation!.Levels[LikeRelationshipAxis] == ModerateOpinionLevel && relation.Dominates(LikeRelationshipAxis),
                OpinionField.EncounterInterest => !lover && owner.Status.PairEncounterCount(target) != 0 && (relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel || relation.Levels[LikeRelationshipAxis] != NeutralOpinionLevel),
                OpinionField.InexperiencedInterest => !lover && owner.Status.PairEncounterCount(target) == 0 && relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && relation.Levels[LikeRelationshipAxis] != NeutralOpinionLevel && relation.Counts[LoveRelationshipAxis] <= relation.Counts[LikeRelationshipAxis],
                OpinionField.JealousOfLovers => relation!.Dominates(LikeRelationshipAxis) && !HasOpinionLover(owner) && subject is not null && HasOpinionLover(subject),
                OpinionField.LoveRivals => !lover && relation!.Dominates(LikeRelationshipAxis) && subject is not null && HasSharedStrongLove(owner.Seat, target),
                OpinionField.Classmate => !lover && owner.Seat != ClassSaves.TeacherSeat && target != ClassSaves.TeacherSeat && relation!.Dominates(LikeRelationshipAxis),
                OpinionField.HighestHate => IsHighestRelationship(owner.Seat, target, HateRelationshipAxis),
                OpinionField.SameGenderEnemy => relation!.Counts[HateRelationshipAxis] == FullHateTokenCount && subject is not null && owner.Gender == subject.Gender,
                OpinionField.MaliciousHate => relation!.Dominates(HateRelationshipAxis) && owner.HasTrait(EvilTrait),
                OpinionField.IntruderHate => relation!.Dominates(HateRelationshipAxis) && HasOpinionHistory(owner, target, IntrusionHistoryType),
                OpinionField.LoveButHate => relation!.Levels[HateRelationshipAxis] != NeutralOpinionLevel && relation.Dominates(LikeRelationshipAxis) && (relation.Dominates(LoveRelationshipAxis) || IsPositiveOpinionComparison(
                relation,
                LoveRelationshipAxis,
                LikeRelationshipAxis,
                DislikeRelationshipAxis)),
                OpinionField.DifferentGenderEnemy => relation!.Counts[HateRelationshipAxis] == FullHateTokenCount && subject is not null && owner.Gender != subject.Gender,
                OpinionField.StrongHate => relation!.Levels[HateRelationshipAxis] == StrongOpinionLevel,
                OpinionField.ModerateHate => relation!.Levels[HateRelationshipAxis] == ModerateOpinionLevel && relation.Dominates(HateRelationshipAxis),
                OpinionField.OrdinaryTeacher => !lover && target == ClassSaves.TeacherSeat && relation!.Dominates(DislikeRelationshipAxis),
                OpinionField.HatedTeacher => !lover && target == ClassSaves.TeacherSeat && relation!.Dominates(HateRelationshipAxis),
                OpinionField.LikedTeacher => !lover && target == ClassSaves.TeacherSeat && relation!.Dominates(LikeRelationshipAxis),
                OpinionField.LovedTeacher => !lover && target == ClassSaves.TeacherSeat && relation!.Dominates(LoveRelationshipAxis),
                OpinionField.OrdinaryStudent => !lover && owner.Seat == ClassSaves.TeacherSeat && relation!.Dominates(DislikeRelationshipAxis),
                OpinionField.HatedStudent => !lover && owner.Seat == ClassSaves.TeacherSeat && relation!.Dominates(HateRelationshipAxis),
                OpinionField.LikedStudent => !lover && owner.Seat == ClassSaves.TeacherSeat && relation!.Dominates(LikeRelationshipAxis),
                OpinionField.LovedStudent => !lover && owner.Seat == ClassSaves.TeacherSeat && relation!.Dominates(LoveRelationshipAxis),
                OpinionField.TeacherEncounter => !lover && (owner.Seat == ClassSaves.TeacherSeat || target == ClassSaves.TeacherSeat) && owner.Status.PairEncounterCount(target) != 0,
                OpinionField.TeacherLover => lover && (owner.Seat == ClassSaves.TeacherSeat || target == ClassSaves.TeacherSeat),
                OpinionField.ManyPartners => owner.Status.PairEncounterCount(target) != 0 && subject is not null && CountOpinionPartners(subject) >= OpinionPartnerThreshold,
                OpinionField.GoodChemistry => !lover && subject is not null && owner.CompatibilityWith(target) >= OpinionCompatibilityMinimum,
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
        }

        owner.SetOpinion(target, offset, value);
    }

    private static bool HasOpinionHistory(Actor owner, int target, int type)
    {
        return owner.Events(type).Any(
            entry => entry.Seats.Contains((byte)target));
    }

    private static bool HasAcceptedHostileCommand(Actor owner, int target, bool sent)
    {
        for (int action = (int)CampusAction.AskToIgnore; action <= (int)CampusAction.ForceEncounter; action++)
        {
            if (owner.Status.Action(target, action, sent).Acceptances != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPositiveOpinionComparison(CampusSocialRelation relation, int axis, int firstOther, int secondOther)
    {
        int count = relation.Counts[axis];

        return count > 0 && count >= relation.Counts[firstOther] && count >= relation.Counts[secondOther];
    }

    private static bool HasSharedEncounterPartner(Actor first, Actor second)
    {
        return Enumerable.Range(0, ClassSaves.SeatCount).Any(
            seat => first.Status.PairEncounterCount(seat) != 0 && second.Status.PairEncounterCount(seat) != 0);
    }

    private static bool HasOpinionLover(Actor owner)
    {
        return Enumerable.Range(0, ClassSaves.SeatCount).Any(
            seat => owner.OrdinaryLoverFlag(seat) == 1);
    }

    private bool HasSharedStrongLove(int owner, int target)
    {
        return Enumerable.Range(0, ClassSaves.SeatCount).Any(
            seat => OrdinaryMatrixLevel(owner, seat, LoveRelationshipAxis) == StrongOpinionLevel && OrdinaryMatrixLevel(target, seat, LoveRelationshipAxis) == StrongOpinionLevel);
    }

    private static int CountOpinionPartners(Actor subject)
    {
        return Enumerable.Range(0, ClassSaves.SeatCount).Count(
            seat => subject.Status.PairEncounterCount(seat) != 0);
    }

    internal void UpdatePopularityCache()
    {
        int highestScore = UnknownPopularityTier;
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();
        foreach (int seat in _actors.Keys)
        {
            int score = Popularity(seat);
            if (score > highestScore)
            {
                highestScore = score;
                _highestPopularityTier = Rank(seat);
                _mostPopularSeats.Clear();
                _mostPopularSeats.Add(seat);
            }
            else if (score == highestScore)
            {
                _mostPopularSeats.Add(seat);
            }
        }
    }

    internal bool IsHighestRelationship(int owner, int other, int axis)
    {
        var actor = _actors[owner];
        if (OpinionRelationship(actor, other) is not { } relation || relation.Levels[axis] != StrongOpinionLevel)
        {
            return false;
        }

        for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
        {
            var candidateKey = (owner, seat);
            int count = _relationships.TryGetValue(candidateKey, out var candidate)
                ? candidate.Counts[axis] : _actors[owner].OrdinarySavedRelationshipCount(seat, axis);
            if (OrdinaryMatrixLevel(owner, seat, axis) == StrongOpinionLevel && count > relation.Counts[axis])
            {
                return false;
            }
        }

        return true;
    }

    internal void ObservePrivateRoomIntrusion(int observer, int subject, int room)
    {
        if (AiActivitySource is null || AiActivity(observer).State == (int)CampusAiState.Executing ||
            room < 0 || room >= NativeOpinionRoomCount || !CampusIntrusionReactionRules.WrongGenderRoom(room, _actors[subject].Gender))
        {
            return;
        }

        _actors[observer].Status.RecordEvent(IntrusionHistoryType, 0, subject);
    }

    internal void ObserveAffectionPair(int observer, int first, int second)
    {
        var actor = _actors[observer];
        bool lovesFirst = actor.HasLover(first);
        bool lovesSecond = actor.HasLover(second);
        if (lovesFirst == lovesSecond)
        {
            return;
        }

        int lover = lovesFirst ? first : second;
        if (actor.HasOpinion(lover))
        {
            actor.RecordEncounterConcern(lover);
        }
    }

    internal sealed partial class Actor
    {
        private const int ConcernOpinion = 7;
        private const int ConcernMirrorOpinion = 0x49;
        private const int LoverConversationConcern = 0x52;
        private const int OtherConversationConcern = 0x53;
        private const int ReportedConcern = 0x54;
        private const int RetainedReportConcern = 0x55;

        internal void RecordReportedConcern(int target, bool retainedSource)
        {
            if (!HasOpinion(target) || !HasLover(target))
            {
                return;
            }

            int field = retainedSource ? RetainedReportConcern : ReportedConcern;
            bool writeSource = retainedSource ? Opinion(target, field) : !Opinion(target, field);
            if (writeSource)
            {
                SetOpinion(target, field, true);
                var counter = EditOpinion(target).AsSpan(ActorConcernCounterOffset);
                BinaryPrimitives.WriteInt32LittleEndian(counter, ActorConcernInitialCounter);
            }
            RefreshRomanticConcern(target);
        }

        internal void RecordConversationConcern(int target, int? about)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            int field = HasLover(target) ? LoverConversationConcern
                : about is { } subject && HasLover(subject) ? OtherConversationConcern : -1;
            if (field < 0)
            {
                return;
            }
            if (!Opinion(target, field))
            {
                SetOpinion(target, field, true);
                var counter = EditOpinion(target).AsSpan(ActorConcernCounterOffset);
                BinaryPrimitives.WriteInt32LittleEndian(counter, ActorConcernInitialCounter);
            }
            RefreshRomanticConcern(target);
        }

        internal void RefreshRomanticConcern(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            bool concern = HasLover(target) && Enumerable.Range(ActorConcernFlagsOffset, ActorConcernFlagCount).Any(
                field => Opinion(target, field));
            SetOpinion(target, ConcernOpinion, concern);
            SetOpinion(target, ConcernMirrorOpinion, concern);
            RefreshGrievance(target);
        }

        internal void ClearRomanticConcerns(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            for (int field = ActorConcernFlagsOffset; field < ActorConcernFlagsOffset + ActorConcernFlagCount; field++)
            {
                SetOpinion(target, field, false);
            }
            var counter = EditOpinion(target).AsSpan(ActorConcernCounterOffset);
            BinaryPrimitives.WriteInt32LittleEndian(counter, ActorConcernInitialCounter);
            RefreshRomanticConcern(target);
        }

        internal void AgeRomanticConcern(int target)
        {
            if (!Opinion(target, ConcernOpinion))
            {
                return;
            }

            var counter = EditOpinion(target).AsSpan(ActorConcernCounterOffset);
            int remaining = unchecked(BinaryPrimitives.ReadInt32LittleEndian(counter) - 1);
            BinaryPrimitives.WriteInt32LittleEndian(counter, remaining);
            if (remaining == 0)
            {
                ClearRomanticConcerns(target);
            }
        }
    }
}
