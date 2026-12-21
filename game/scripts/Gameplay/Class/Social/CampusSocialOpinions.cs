using System.Numerics;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int LoveRelationshipAxis = 0;
    private const int LikeRelationshipAxis = 1;
    private const int DislikeRelationshipAxis = 2;
    private const int HateRelationshipAxis = 3;
    private const int StrongOpinionLevel = 0;
    private const int UnknownPopularityTier = -1;
    internal const int IntrusionHistoryType = 17;
    private const int NativeOpinionRoomCount = 40;
    private const int NeutralOpinionLevel = 2;
    private const int ModerateOpinionLevel = 1;
    private const int AngelPopularityMinimum = 4;
    private const int FullHateTokenCount = 30;
    private const int OpinionCompatibilityMinimum = 700;
    private const int FormerLoverHistory = 6;
    private const int FamiliarOpinionTokenMinimum = 16;

    private static readonly OpinionField[] RelationshipOpinionFields =
    [
        OpinionField.TogetherForever,
        OpinionField.Revenge,
        OpinionField.ReceivedPositiveCommand,
        OpinionField.ReceivedNegativeCommand,
        OpinionField.SentPositiveCommand,
        OpinionField.SentNegativeCommand,
        OpinionField.Unfamiliar,
        OpinionField.StrongDislike,
        OpinionField.ModerateDislike,
        OpinionField.Curious,
        OpinionField.FormerLoverLove,
        OpinionField.FormerLoverLike,
        OpinionField.HighestLoveLover,
        OpinionField.LovingLover,
        OpinionField.NeutralLover,
        OpinionField.NegativeLover,
        OpinionField.HighestLove,
        OpinionField.Angel,
        OpinionField.UnreciprocatedLove,
        OpinionField.OneSidedLove,
        OpinionField.OtherStrongLove,
        OpinionField.ModerateLove,
        OpinionField.Shameless,
        OpinionField.HateButLove,
        OpinionField.HighestLike,
        OpinionField.OtherStrongLike,
        OpinionField.SharedPartner,
        OpinionField.ModerateLike,
        OpinionField.EncounterInterest,
        OpinionField.InexperiencedInterest,
        OpinionField.JealousOfLovers,
        OpinionField.LoveRivals,
        OpinionField.Classmate,
        OpinionField.HighestHate,
        OpinionField.SameGenderEnemy,
        OpinionField.MaliciousHate,
        OpinionField.IntruderHate,
        OpinionField.LoveButHate,
        OpinionField.DifferentGenderEnemy,
        OpinionField.StrongHate,
        OpinionField.ModerateHate,
        OpinionField.OrdinaryTeacher,
        OpinionField.HatedTeacher,
        OpinionField.LikedTeacher,
        OpinionField.LovedTeacher,
        OpinionField.OrdinaryStudent,
        OpinionField.HatedStudent,
        OpinionField.LikedStudent,
        OpinionField.LovedStudent
    ];

    private static readonly OpinionField[] ActivityOpinionFields = [OpinionField.TeacherEncounter, OpinionField.TeacherLover, OpinionField.ManyPartners, OpinionField.GoodChemistry, OpinionField.Shameless, OpinionField.IntruderHate];

    private static readonly OpinionField[] RomanceOpinionFields =
    [
        OpinionField.Curious,
        OpinionField.FormerLoverLove,
        OpinionField.FormerLoverLike,
        OpinionField.HighestLoveLover,
        OpinionField.LovingLover,
        OpinionField.NeutralLover,
        OpinionField.NegativeLover,
        OpinionField.HighestLove,
        OpinionField.Angel,
        OpinionField.UnreciprocatedLove,
        OpinionField.OneSidedLove,
        OpinionField.OtherStrongLove,
        OpinionField.ModerateLove,
        OpinionField.HighestLike,
        OpinionField.OtherStrongLike,
        OpinionField.SharedPartner,
        OpinionField.ModerateLike,
        OpinionField.EncounterInterest,
        OpinionField.InexperiencedInterest,
        OpinionField.JealousOfLovers,
        OpinionField.LoveRivals,
        OpinionField.Classmate,
        OpinionField.OrdinaryTeacher,
        OpinionField.HatedTeacher,
        OpinionField.LikedTeacher,
        OpinionField.LovedTeacher,
        OpinionField.OrdinaryStudent,
        OpinionField.HatedStudent,
        OpinionField.LikedStudent,
        OpinionField.LovedStudent,
        OpinionField.TeacherEncounter,
        OpinionField.TeacherLover
    ];

    private readonly HashSet<int> _mostPopularSeats = [];
    private int _highestPopularityTier = UnknownPopularityTier;
    private bool _popularityDirty = true;

    private int[]? _popularityTiers;

    private CampusSocialRelation? OpinionRelationship(Actor owner, int targetSeat)
    {
        (int Seat, int targetSeat) relationshipKey = (owner.Seat, targetSeat);
        CampusSocialRelation? saved = owner.OrdinarySavedRelationship(targetSeat);

        if (_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
        {
            bool bothHaveSavedSocialState = owner.HasSavedSocialState && _actors[targetSeat].HasSavedSocialState;

            return !bothHaveSavedSocialState || relation.Changed || saved is not null ? relation : null;
        }

        return saved;
    }

    private void RefreshRelationshipOpinions(Actor owner, Actor subject)
    {
        if (!owner.HasOpinion(subject.Seat) || OpinionRelationship(owner, subject.Seat) is not { } relation)
            return;

        bool observedLove = relation.Levels[LoveRelationshipAxis] != StrongOpinionLevel;
        owner.SetOpinion(subject.Seat, ObservedLoverLoveOpinion, observedLove);

        if (owner.Opinion(subject.Seat, ObservedOtherOpinion))
        {
            bool neutral = relation.Levels[LoveRelationshipAxis] == NeutralOpinionLevel && relation.Levels[LikeRelationshipAxis] == NeutralOpinionLevel;
            owner.SetOpinion(subject.Seat, ObservedOtherNeutralOpinion, neutral);
        }

        RefreshOpinions(owner, subject.Seat, RelationshipOpinionFields);
    }

    internal void RefreshActivityOpinions(int ownerSeat)
    {
        Actor owner = _actors[ownerSeat];
        uint targets = owner.TakeActivityOpinionTargets();

        while (targets != 0)
        {
            int targetSeat = BitOperations.TrailingZeroCount(targets);
            targets &= targets - 1;

            if (targetSeat == ownerSeat && !owner.HasSavedOpinionSlot(targetSeat))
                continue;

            RefreshOpinions(owner, targetSeat, ActivityOpinionFields);
        }
    }

    private void RefreshBreakupOpinions(Actor owner, Actor subject)
    {
        owner.ClearRomanticConcerns(subject.Seat);
        RefreshJoinedLoverOpinions(owner, subject);
    }

    private void RefreshJoinedLoverOpinions(Actor owner, Actor subject)
    {
        RefreshOpinions(owner, subject.Seat, RomanceOpinionFields);
    }

    private void RefreshRomanceOpinionOutcome(CampusSocialOutcome outcome)
    {
        if (outcome.Response != (int)CampusResponse.Accepted)
            return;

        Actor initiator = _actors[outcome.InitiatorSeat];
        Actor recipient = _actors[outcome.RecipientSeat];

        switch (outcome.Action)
        {
            case (int)CampusAction.AskToBeLovers:
                RefreshJoinedLoverOpinions(initiator, recipient);
                RefreshJoinedLoverOpinions(recipient, initiator);

                break;
            case (int)CampusAction.BreakUp:
            case (int)CampusAction.ForcedBreakUp:
                RefreshBreakupOpinions(initiator, recipient);
                RefreshBreakupOpinions(recipient, initiator);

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
        RefreshOpinions(owner, subject.Seat, [OpinionField.EncounterInterest, OpinionField.InexperiencedInterest]);
    }

    private void RefreshOpinions(Actor owner, int targetSeat, ReadOnlySpan<OpinionField> fields)
    {
        if (!owner.HasOpinion(targetSeat))
            return;

        CampusSocialRelation? relation = OpinionRelationship(owner, targetSeat);
        Actor? subject = _actors.GetValueOrDefault(targetSeat);
        bool lover = owner.OrdinaryLoverFlag(targetSeat) != 0;
        bool? receivedHostile = null;
        bool? sentHostile = null;
        bool? formerLover = null;
        bool? highestLove = null;
        bool? highestLike = null;
        bool? dominatesLove = null;
        bool? dominatesLike = null;
        bool? dominatesDislike = null;
        bool? dominatesHate = null;
        int? encounters = null;
        CampusSocialRelation? reverseRelation = null;
        var checkedReverse = false;

        foreach (OpinionField field in fields)
        {
            if (relation is null && field is >= OpinionField.ReceivedPositiveCommand and <= OpinionField.LovedStudent)
            {
                owner.SetOpinion(targetSeat, (int)field, false);

                continue;
            }

            bool opinionEnabled = field switch
            {
                OpinionField.TogetherForever => owner.HasTrait(EvilTrait) && lover && owner.Opinion(targetSeat, ObservedLoverOpinion) && owner.Opinion(targetSeat, ObservedLoverLoveOpinion),
                OpinionField.Revenge => owner.HasTrait(EvilTrait) && owner.Opinion(targetSeat, ObservedOtherOpinion) && owner.Opinion(targetSeat, ObservedOtherNeutralOpinion),
                OpinionField.ReceivedPositiveCommand => (receivedHostile ??= HasAcceptedHostileCommand(owner, targetSeat, false)) && relation!.Levels[LoveRelationshipAxis] != StrongOpinionLevel && ((dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)) || (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis))),
                OpinionField.ReceivedNegativeCommand => (receivedHostile ??= HasAcceptedHostileCommand(owner, targetSeat, false)) && ((dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)) || (dominatesHate ??= relation!.Dominates(HateRelationshipAxis))),
                OpinionField.SentPositiveCommand => (sentHostile ??= HasAcceptedHostileCommand(owner, targetSeat, true)) && relation!.Levels[LoveRelationshipAxis] != StrongOpinionLevel && ((dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)) || (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis))),
                OpinionField.SentNegativeCommand => (sentHostile ??= HasAcceptedHostileCommand(owner, targetSeat, true)) && ((dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)) || (dominatesHate ??= relation!.Dominates(HateRelationshipAxis))),
                OpinionField.Unfamiliar => relation!.TokenCount < FamiliarOpinionTokenMinimum,
                OpinionField.StrongDislike => relation!.Levels[DislikeRelationshipAxis] == StrongOpinionLevel,
                OpinionField.ModerateDislike => relation!.Levels[DislikeRelationshipAxis] == ModerateOpinionLevel && (dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)),
                OpinionField.Curious => !lover && relation!.Counts[DislikeRelationshipAxis] == 0 && relation.Counts[HateRelationshipAxis] == 0,
                OpinionField.FormerLoverLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && (formerLover ??= HasOpinionHistory(owner, targetSeat, FormerLoverHistory)),
                OpinionField.FormerLoverLike => !lover && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)) && (formerLover ??= HasOpinionHistory(owner, targetSeat, FormerLoverHistory)),
                OpinionField.HighestLoveLover => lover && (highestLove ??= IsHighestRelationship(owner.Seat, targetSeat, LoveRelationshipAxis)),
                OpinionField.LovingLover => lover && relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && (dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)),
                OpinionField.NeutralLover => lover && relation!.Levels[LoveRelationshipAxis] == NeutralOpinionLevel && relation.Levels[DislikeRelationshipAxis] == NeutralOpinionLevel && relation.Levels[HateRelationshipAxis] == NeutralOpinionLevel,
                OpinionField.NegativeLover => lover && (relation!.Levels[DislikeRelationshipAxis] != NeutralOpinionLevel || relation.Levels[HateRelationshipAxis] != NeutralOpinionLevel) && ((dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)) || (dominatesHate ??= relation!.Dominates(HateRelationshipAxis))),
                OpinionField.HighestLove => !lover && (highestLove ??= IsHighestRelationship(owner.Seat, targetSeat, LoveRelationshipAxis)),
                OpinionField.Angel => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && _highestPopularityTier >= AngelPopularityMinimum && _mostPopularSeats.Contains(targetSeat),
                OpinionField.UnreciprocatedLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && subject is not null && ReverseRelation()?.Levels[LoveRelationshipAxis] == NeutralOpinionLevel,
                OpinionField.OneSidedLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && subject is not null && ReverseRelation() is { } reverse && !reverse.Dominates(LoveRelationshipAxis),
                OpinionField.OtherStrongLove => !lover && relation!.Levels[LoveRelationshipAxis] == StrongOpinionLevel && !(highestLove ??= IsHighestRelationship(owner.Seat, targetSeat, LoveRelationshipAxis)),
                OpinionField.ModerateLove => !lover && relation!.Levels[LoveRelationshipAxis] == ModerateOpinionLevel && (dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)),
                OpinionField.Shameless => relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && HasOpinionHistory(owner, targetSeat, IntrusionHistoryType, DayHistoryClass),
                OpinionField.HateButLove => relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && (dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)) && ((dominatesHate ??= relation!.Dominates(HateRelationshipAxis)) || IsPositiveOpinionComparison(relation, HateRelationshipAxis)),
                OpinionField.HighestLike => !lover && (highestLike ??= IsHighestRelationship(owner.Seat, targetSeat, LikeRelationshipAxis)),
                OpinionField.OtherStrongLike => !lover && relation!.Levels[LikeRelationshipAxis] == StrongOpinionLevel && !(highestLike ??= IsHighestRelationship(owner.Seat, targetSeat, LikeRelationshipAxis)),
                OpinionField.SharedPartner => !lover && relation!.Levels[LikeRelationshipAxis] != NeutralOpinionLevel && subject is not null && HasSharedEncounterPartner(owner, subject),
                OpinionField.ModerateLike => !lover && relation!.Levels[LikeRelationshipAxis] == ModerateOpinionLevel && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)),
                OpinionField.EncounterInterest => !lover && (encounters ??= owner.Status.PairEncounterCount(targetSeat)) != 0 && (relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel || relation.Levels[LikeRelationshipAxis] != NeutralOpinionLevel),
                OpinionField.InexperiencedInterest => !lover && (encounters ??= owner.Status.PairEncounterCount(targetSeat)) == 0 && relation!.Levels[LoveRelationshipAxis] != NeutralOpinionLevel && relation.Levels[LikeRelationshipAxis] != NeutralOpinionLevel && relation.Counts[LoveRelationshipAxis] <= relation.Counts[LikeRelationshipAxis],
                OpinionField.JealousOfLovers => (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)) && !HasOpinionLover(owner) && subject is not null && HasOpinionLover(subject),
                OpinionField.LoveRivals => !lover && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)) && subject is not null && HasSharedStrongLove(owner.Seat, targetSeat),
                OpinionField.Classmate => !lover && owner.Seat != GameSession.TeacherSeat && targetSeat != GameSession.TeacherSeat && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)),
                OpinionField.HighestHate => IsHighestRelationship(owner.Seat, targetSeat, HateRelationshipAxis),
                OpinionField.SameGenderEnemy => relation!.Counts[HateRelationshipAxis] == FullHateTokenCount && subject is not null && owner.Gender == subject.Gender,
                OpinionField.MaliciousHate => (dominatesHate ??= relation!.Dominates(HateRelationshipAxis)) && owner.HasTrait(EvilTrait),
                OpinionField.IntruderHate => (dominatesHate ??= relation!.Dominates(HateRelationshipAxis)) && HasOpinionHistory(owner, targetSeat, IntrusionHistoryType),
                OpinionField.LoveButHate => relation!.Levels[HateRelationshipAxis] != NeutralOpinionLevel && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)) && ((dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)) || IsPositiveOpinionComparison(relation, LoveRelationshipAxis)),
                OpinionField.DifferentGenderEnemy => relation!.Counts[HateRelationshipAxis] == FullHateTokenCount && subject is not null && owner.Gender != subject.Gender,
                OpinionField.StrongHate => relation!.Levels[HateRelationshipAxis] == StrongOpinionLevel,
                OpinionField.ModerateHate => relation!.Levels[HateRelationshipAxis] == ModerateOpinionLevel && (dominatesHate ??= relation!.Dominates(HateRelationshipAxis)),
                OpinionField.OrdinaryTeacher => !lover && targetSeat == GameSession.TeacherSeat && (dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)),
                OpinionField.HatedTeacher => !lover && targetSeat == GameSession.TeacherSeat && (dominatesHate ??= relation!.Dominates(HateRelationshipAxis)),
                OpinionField.LikedTeacher => !lover && targetSeat == GameSession.TeacherSeat && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)),
                OpinionField.LovedTeacher => !lover && targetSeat == GameSession.TeacherSeat && (dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)),
                OpinionField.OrdinaryStudent => !lover && owner.Seat == GameSession.TeacherSeat && (dominatesDislike ??= relation!.Dominates(DislikeRelationshipAxis)),
                OpinionField.HatedStudent => !lover && owner.Seat == GameSession.TeacherSeat && (dominatesHate ??= relation!.Dominates(HateRelationshipAxis)),
                OpinionField.LikedStudent => !lover && owner.Seat == GameSession.TeacherSeat && (dominatesLike ??= relation!.Dominates(LikeRelationshipAxis)),
                OpinionField.LovedStudent => !lover && owner.Seat == GameSession.TeacherSeat && (dominatesLove ??= relation!.Dominates(LoveRelationshipAxis)),
                OpinionField.TeacherEncounter => !lover && (owner.Seat == GameSession.TeacherSeat || targetSeat == GameSession.TeacherSeat) && (encounters ??= owner.Status.PairEncounterCount(targetSeat)) != 0,
                OpinionField.TeacherLover => lover && (owner.Seat == GameSession.TeacherSeat || targetSeat == GameSession.TeacherSeat),
                OpinionField.ManyPartners => (encounters ??= owner.Status.PairEncounterCount(targetSeat)) != 0 && subject is not null && subject.Status.HasManyOpinionPartners(),
                OpinionField.GoodChemistry => !lover && subject is not null && owner.CompatibilityWith(targetSeat) >= OpinionCompatibilityMinimum,
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };

            owner.SetOpinion(targetSeat, (int)field, opinionEnabled);
        }

        CampusSocialRelation? ReverseRelation()
        {
            if (!checkedReverse)
            {
                reverseRelation = OpinionRelationship(subject!, owner.Seat);
                checkedReverse = true;
            }

            return reverseRelation;
        }
    }

    private static bool HasOpinionHistory(Actor owner, int target, int historyType, int? beforeClass = null)
    {
        foreach (CampusSocialEvent entry in owner.Status.Events(historyType))
        {
            if ((beforeClass is null || entry.Class < beforeClass) && entry.Seats.Contains((byte)target))
                return true;
        }

        return false;
    }

    private static bool HasAcceptedHostileCommand(Actor owner, int target, bool sent)
    {
        for (var action = (int)CampusAction.AskToIgnore; action <= (int)CampusAction.ForceEncounter; action++)
        {
            if (owner.Status.ActionHistory(target, action, sent).Acceptances != 0)
                return true;
        }

        return false;
    }

    private static bool IsPositiveOpinionComparison(CampusSocialRelation relation, int axis)
    {
        int count = relation.Counts[axis];

        return count > 0 && count >= relation.Counts[LikeRelationshipAxis] && count >= relation.Counts[DislikeRelationshipAxis];
    }

    private static bool HasSharedEncounterPartner(Actor first, Actor second)
    {
        return Enumerable.Range(0, GameSession.SeatCount).Any(seat => first.Status.PairEncounterCount(seat) != 0 && second.Status.PairEncounterCount(seat) != 0);
    }

    private static bool HasOpinionLover(Actor owner)
    {
        return Enumerable.Range(0, GameSession.SeatCount).Any(seat => owner.OrdinaryLoverFlag(seat) == 1);
    }

    private bool HasSharedStrongLove(int ownerSeat, int targetSeat)
    {
        return Enumerable.Range(0, GameSession.SeatCount).Any(seat => OrdinaryMatrixLevel(ownerSeat, seat, LoveRelationshipAxis) == StrongOpinionLevel && OrdinaryMatrixLevel(targetSeat, seat, LoveRelationshipAxis) == StrongOpinionLevel);
    }

    internal void InvalidateRelationships()
    {
        _popularityDirty = true;
        _planningRelationships = null;
        _bottomThree = null;
    }

    internal void UpdatePopularityCache()
    {
        if (!_popularityDirty)
            return;


        _popularityTiers ??= new int[ClassData.SeatCount];
        Array.Clear(_popularityTiers);
        int highestScore = UnknownPopularityTier;
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();

        Span<long> scores = stackalloc long[ClassData.SeatCount];
        scores.Clear();
        uint signedContributions = 0;

        foreach (((int OwnerSeat, int OtherSeat) pair, CampusSocialRelation relation) in _relationships)
        {
            if (pair.OwnerSeat == pair.OtherSeat)
                continue;

            int contribution = PopularityContribution(relation);
            scores[pair.OtherSeat] += contribution;

            if (contribution < 0)
                signedContributions |= 1u << pair.OtherSeat;
        }

        foreach (int seat in _actors.Keys)
        {
            // Signed counts from an imported save can make checked addition sensitive to owner order.
            int score = (signedContributions & (1u << seat)) != 0 ? Popularity(seat) : checked((int)scores[seat]);

            _popularityTiers[seat] = PopularityTierFromScore(score);

            if (score > highestScore)
            {
                highestScore = score;
                _highestPopularityTier = PopularityTierFromScore(score);
                _mostPopularSeats.Clear();
                _mostPopularSeats.Add(seat);
            }
            else if (score == highestScore)
            {
                _mostPopularSeats.Add(seat);
            }
        }

        _popularityDirty = false;
    }

    internal bool IsHighestRelationship(int ownerSeat, int targetSeat, int axis)
    {
        Actor actor = _actors[ownerSeat];

        if (OpinionRelationship(actor, targetSeat) is not { } relation || relation.Levels[axis] != StrongOpinionLevel)
            return false;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            CampusSocialRelation? candidate = _relationships.GetValueOrDefault((ownerSeat, seat)) ?? actor.OrdinarySavedRelationship(seat);

            if (candidate is not null && candidate.Levels[axis] == StrongOpinionLevel && candidate.Counts[axis] > relation.Counts[axis])
                return false;
        }

        return true;
    }

    internal void ObservePrivateRoomIntrusions(int observer, ReadOnlySpan<int> perceived, int room)
    {
        if (perceived.IsEmpty || AiActivitySource is null || AiActivity(observer).AiState == (int)CampusAiState.Executing || room is < 0 or >= NativeOpinionRoomCount)
            return;

        foreach (int subject in perceived)
        {
            if (CampusIntrusionReactionRules.WrongGenderRoom(room, _actors[subject].Gender))
                _actors[observer].Status.RecordEvent(IntrusionHistoryType, 0, subject);
        }
    }

    internal void ObserveAffectionPair(int observer, int first, int second)
    {
        Actor actor = _actors[observer];
        bool lovesFirst = actor.HasLover(first);
        bool lovesSecond = actor.HasLover(second);

        if (lovesFirst == lovesSecond)
            return;

        int lover = lovesFirst ? first : second;

        if (actor.HasOpinion(lover))
            actor.RecordEncounterConcern(lover);
    }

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

    internal sealed partial class Actor
    {
        private const uint AllActivityOpinionTargets = (1u << GameSession.SeatCount) - 1;

        private const int ConcernOpinion = 7;
        private const int ConcernMirrorOpinion = 0x49;
        private const int LoverConversationConcern = 0x52;
        private const int OtherConversationConcern = 0x53;
        private const int ReportedConcern = 0x54;
        private const int RetainedReportConcern = 0x55;
        private uint _activityOpinionTargets = AllActivityOpinionTargets;
        internal CampusSocialState? ActivityOpinionState { get; init; }

        internal uint TakeActivityOpinionTargets()
        {
            uint targets = _activityOpinionTargets;
            _activityOpinionTargets = 0;

            return targets;
        }

        internal void InvalidateActivityOpinion(int seat)
        {
            _activityOpinionTargets |= 1u << seat;
        }

        internal void InvalidateActivityOpinionTargets(uint targets = AllActivityOpinionTargets)
        {
            _activityOpinionTargets |= targets;
        }

        internal void InvalidatePartnerCountOpinions()
        {
            if (ActivityOpinionState is not { } social)
                return;

            foreach (Actor observer in social._actors.Values)
            {
                if (observer.Status.PairEncounterCount(Seat) != 0)
                    observer.InvalidateActivityOpinion(Seat);
            }
        }

        internal void RecordReportedConcern(int targetSeat, bool retainedSource)
        {
            if (!HasOpinion(targetSeat) || !HasLover(targetSeat))
                return;

            int nativeConcernOffset = retainedSource ? RetainedReportConcern : ReportedConcern;
            bool writeSource = retainedSource ? Opinion(targetSeat, nativeConcernOffset) : !Opinion(targetSeat, nativeConcernOffset);

            if (writeSource)
            {
                SetOpinion(targetSeat, nativeConcernOffset, true);
                ResetConcernDays(targetSeat);
            }

            RefreshRomanticConcern(targetSeat);
        }

        internal void RecordConversationConcern(int targetSeat, int? about)
        {
            if (!HasOpinion(targetSeat))
                return;

            int nativeConcernOffset = HasLover(targetSeat) ? LoverConversationConcern : about is { } subject && HasLover(subject) ? OtherConversationConcern : -1;

            if (nativeConcernOffset < 0)
                return;

            if (!Opinion(targetSeat, nativeConcernOffset))
            {
                SetOpinion(targetSeat, nativeConcernOffset, true);
                ResetConcernDays(targetSeat);
            }

            RefreshRomanticConcern(targetSeat);
        }

        internal void RefreshRomanticConcern(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            bool concern = HasLover(targetSeat) && Enumerable.Range(ActorConcernFlagsOffset, ActorConcernFlagCount).Any(nativeConcernOffset => Opinion(targetSeat, nativeConcernOffset));
            SetOpinion(targetSeat, ConcernOpinion, concern);
            SetOpinion(targetSeat, ConcernMirrorOpinion, concern);
            RefreshGrievance(targetSeat);
        }

        internal void ClearRomanticConcerns(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            for (int nativeConcernOffset = ActorConcernFlagsOffset; nativeConcernOffset < ActorConcernFlagsOffset + ActorConcernFlagCount; nativeConcernOffset++)
                SetOpinion(targetSeat, nativeConcernOffset, false);

            ResetConcernDays(targetSeat);
            RefreshRomanticConcern(targetSeat);
        }

        internal void AgeRomanticConcern(int targetSeat)
        {
            if (!Opinion(targetSeat, ConcernOpinion))
                return;

            OpinionProgress opinion = EditOpinion(targetSeat);
            opinion.ConcernDays = unchecked(opinion.ConcernDays - 1);

            if (opinion.ConcernDays == 0)
                ClearRomanticConcerns(targetSeat);
        }

        private void ResetConcernDays(int targetSeat)
        {
            EditOpinion(targetSeat).ConcernDays = OpinionProgress.InitialConcernDays;
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int OpinionPartnerThreshold = 5;
    private readonly CampusSocialState.Actor? _activityOpinionOwner;
    private uint _intrusionOpinionSeats;
    private uint _recentIntrusionOpinionSeats;

    internal bool HasManyOpinionPartners()
    {
        var partners = 0;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (PairEncounterCount(seat) != 0 && ++partners == OpinionPartnerThreshold)
                return true;
        }

        return false;
    }

    private void InvalidateChangedIntrusionOpinions()
    {
        if (_activityOpinionOwner is null)
            return;

        uint seats = 0;
        uint recent = 0;

        if (_events.TryGetValue(CampusSocialState.IntrusionHistoryType, out List<CampusSocialEvent>? entries))
            foreach (CampusSocialEvent entry in entries)
            {
                uint participants = 0;

                foreach (byte seat in entry.Seats)
                {
                    if (seat < GameSession.SeatCount)
                        participants |= 1u << seat;
                }

                seats |= participants;

                if (entry.Class < CampusSocialState.DayHistoryClass)
                    recent |= participants;
            }

        _activityOpinionOwner.InvalidateActivityOpinionTargets((_intrusionOpinionSeats ^ seats) | (_recentIntrusionOpinionSeats ^ recent));
        _intrusionOpinionSeats = seats;
        _recentIntrusionOpinionSeats = recent;
    }
}