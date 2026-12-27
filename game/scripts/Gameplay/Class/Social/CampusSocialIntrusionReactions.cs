using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int IntrusionReactionColumns = 6;
    private const int WrongRoomReactionColumns = 2;
    private const int IntrusionTraitCount = 39;
    private const int IntrusionMoodCount = 9;
    private const int IntrusionVirtueCount = 5;
    private const int IntrusionSociabilityCount = 5;

    internal int[] IntrusionReactionWeights(int reactionCategory, int observer, int observedTargetSeat, int sameRoomOthers, int observerNativeClothingState = 1, int targetNativeClothingState = 1, bool mutuallyLinkedPartners = false)
    {
        int reactionColumnCount = reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => IntrusionReactionColumns,
            (int)NpcReactionCategory.WrongRoom => WrongRoomReactionColumns,
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory))
        };

        if (!_reactionTables.TryGetValue(reactionCategory, out float[][]? table))
        {
            var reactionTableFileName = $"jg2_01_06_{reactionCategory:D2}.lst";
            table = ReadActivityTable(reactionTableFileName, ReactionCoefficientRows, reactionColumnCount);
            _reactionTables[reactionCategory] = table;
        }

        (int observer, int observedTargetSeat) relationshipKey = (observer, observedTargetSeat);

        if (table is null || observer == observedTargetSeat || !_actors.TryGetValue(observer, out Actor? actor) || !_actors.TryGetValue(observedTargetSeat, out Actor? observedTargetActor) || !_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
            return new int[reactionColumnCount];

        Span<bool> rows = stackalloc bool[ReactionCoefficientRows];
        rows.Clear();

        for (var traitId = 0; traitId < IntrusionTraitCount; traitId++)
            rows[1 + traitId] = actor.HasTrait(traitId) && (traitId != 18 || actor.Gender == 1);

        int observerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;

        if ((uint)observerMood < IntrusionMoodCount)
            rows[40 + observerMood] = true;

        if ((uint)actor.Virtue < IntrusionVirtueCount)
            rows[49 + actor.Virtue] = true;

        if (reactionCategory == (int)NpcReactionCategory.Intrusion && (uint)actor.Sociability < IntrusionSociabilityCount)
            rows[54 + actor.Sociability] = true;

        rows[59] = observer == GameSession.TeacherSeat;
        rows[61] = actor.Gender == 0;
        rows[62] = actor.Gender == 1;
        rows[67] = reactionCategory == (int)NpcReactionCategory.Intrusion && actor.HasLover(observedTargetSeat);
        rows[relation.Levels[0] == 0 ? 77 : 78] = true;
        rows[103] = observerNativeClothingState == 3;
        rows[104] = observerNativeClothingState == 0;
        rows[sameRoomOthers < 2 ? 105 : 106] = true;
        int sentiment = relation.Levels[0] == 0 ? 113 : relation.Levels[1] == 0 ? 114 : relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 115 : relation.Levels[2] != 2 ? 116 : relation.Levels[3] != 2 ? 117 : -1;

        if (sentiment >= 0)
            rows[sentiment] = true;

        if (reactionCategory == (int)NpcReactionCategory.WrongRoom)
        {
            rows[120] = targetNativeClothingState == 3;
            rows[121] = targetNativeClothingState == 0;
        }
        else
        {
            rows[122] = AcceptedFriendlinessAdviceThisPeriod(observer);
            rows[128] = mutuallyLinkedPartners;
            rows[129] = actor.HasTrait(2) && observedTargetActor.Gender == 0;
            rows[130] = actor.HasTrait(3) && observedTargetActor.Gender == 1;
            rows[131] = actor.HasAcceptedIgnoreRequest(observedTargetSeat);
        }

        return CampusIntrusionReactionRules.Evaluate(reactionCategory, table, rows);
    }

    internal void RecordIntrusionReaction(int reactionCategory, int reactionToken, int observer, int observedTargetSeat, int observerNativeClothingState = 1)
    {
        // 592D80: only the category3/token18 branch emits event58. Its value
        // tests native byte42!=1; the tuple contains the observed target alone.
        if (reactionCategory == (int)NpcReactionCategory.Intrusion && reactionToken == (int)NpcReactionToken.Remember && _actors.TryGetValue(observer, out Actor? actor))
        {
            int observerClothingMarker = observerNativeClothingState == 1 ? 0 : 1;
            actor.Status.RecordEvent(58, observerClothingMarker, observedTargetSeat);
        }
    }

    internal bool ApplyIntrusionReaction(int reactionCategory, int reactionToken, int observer, int observedTargetSeat, Func<int> draw)
    {
        (int observer, int observedTargetSeat) relationshipKey = (observer, observedTargetSeat);

        if ((NpcReactionCategory)reactionCategory is not (NpcReactionCategory.Intrusion or NpcReactionCategory.WrongRoom) || !_actors.TryGetValue(observer, out Actor? actor) || !_actors.TryGetValue(observedTargetSeat, out Actor? observedTargetActor) || !_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
            return false;

        LoadReactionEffects();

        if (_reactionRelationships is null || _reactionMoods is null || _reactionMoodTraits is null || GetRules() is not { } rules)
            return false;

        // 592D80's common tail applies543740 before53E5A0, including token0.
        // Categories3/7 have only one target, so the copied second block has no
        // recipient. The zero BASE sum suppresses the relationship pipeline.
        int relationshipRow = CampusIntrusionReactionEffects.RelationshipRow(reactionCategory, reactionToken);
        Span<int> points = stackalloc int[ReactionRelationshipColumns];

        if (ReadRelationshipPoints(_reactionRelationships[relationshipRow], points))
        {
            rules.ApplyRelationshipValues(points, actor, observedTargetActor, relation, draw, requireTransformedSum: false);
            actor.RefreshContactHistory(observedTargetSeat);
            actor.RefreshGrievance(observedTargetSeat);
        }

        int moodRow = CampusIntrusionReactionEffects.MoodRow(reactionCategory, reactionToken);
        int[] moods = ReactionMoodPoints(_reactionMoods[moodRow], _reactionMoodTraits, actor.HasTrait);

        if (moods.Sum() == 0)
            return true;

        actor.Mood.Apply(moods, draw);
        // 53E5A0->53F480 attributes every transformed axis>=30 to the
        // observed target, followed by the same3A/3B/3C/3D refresh as interruptions.
        actor.RecordMoodSources(observedTargetActor, moods);

        return true;
    }
}