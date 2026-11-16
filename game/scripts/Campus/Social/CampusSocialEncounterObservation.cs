internal sealed partial class CampusSocialState
{
    private const int EncounterWitnessEvent = 7;
    private const int SoloEncounterWitnessEvent = 8;
    private const int EncounterIgnoreToken = (int)NpcReactionToken.Remember;
    private const int EncounterIgnoredRelationshipRow = 6;
    private const int EncounterOtherRelationshipRow = 7;
    private const int ObservedLoverOpinion = 0x41;
    private const int ObservedLoverLoveOpinion = 0x42;
    private const int ObservedOtherOpinion = 0x43;
    private const int ObservedOtherNeutralOpinion = 0x44;
    private const int ObservedLoverConcernOpinion = 0x50;
    private const int EvilTrait = 33;
    private const int LoverEvilOpinion = 4;
    private const int OtherEvilOpinion = 5;

    internal void ObserveEncounterPair(int observer, int first, int second)
    {
        var actor = _actors[observer];
        bool lovesFirst = actor.HasLover(first);
        bool lovesSecond = actor.HasLover(second);
        if (lovesFirst == lovesSecond || !actor.HasOpinion(first) || !actor.HasOpinion(second))
        {
            return;
        }

        var relationships = _relationships;
        var firstKey = (observer, first);
        if (!relationships.TryGetValue(firstKey, out var firstRelation))
        {
            return;
        }

        relationships = _relationships;
        var secondKey = (observer, second);
        if (!relationships.TryGetValue(secondKey, out var secondRelation))
        {
            return;
        }

        int lover = lovesFirst ? first : second;
        int other = lovesFirst ? second : first;
        var loverRelation = lovesFirst ? firstRelation : secondRelation;
        var otherRelation = lovesFirst ? secondRelation : firstRelation;
        actor.SetOpinion(lover, ObservedLoverOpinion, true);
        global::CampusSocialState.Actor receiverActor = actor;
        int computedTarget = lover;
        bool computedValue = loverRelation.Levels[0] != 0;
        receiverActor.SetOpinion(computedTarget, ObservedLoverLoveOpinion, computedValue);
        actor.SetOpinion(other, ObservedOtherOpinion, true);
        global::CampusSocialState.Actor receiverActor2 = actor;
        int computedTarget2 = other;
        bool computedValue2 = otherRelation.Levels[0] == 2 && otherRelation.Levels[1] == 2;
        receiverActor2.SetOpinion(computedTarget2, ObservedOtherNeutralOpinion, computedValue2);
        actor.RecordEncounterConcern(lover);
        foreach (int target in new[]
        {
            first,
            second
        })
        {
            bool loverConcern = actor.HasTrait(EvilTrait) && actor.HasLover(target) &&
                actor.Opinion(target, ObservedLoverOpinion) && actor.Opinion(target, ObservedLoverLoveOpinion);
            bool otherConcern = actor.HasTrait(EvilTrait) && actor.Opinion(target, ObservedOtherOpinion) &&
                actor.Opinion(target, ObservedOtherNeutralOpinion);
            actor.SetOpinion(target, LoverEvilOpinion, loverConcern);
            actor.SetOpinion(target, OtherEvilOpinion, otherConcern);
            actor.RefreshGrievance(target);
        }
    }

    internal sealed partial class Actor
    {
        internal void RecordEncounterConcern(int target)
        {
            const int concernTimerOffset = 0x55;
            const int concernDays = 2;
            const int concernFirstOpinion = 0x50;
            const int concernOpinionCount = 6;
            const int concernOpinion = 7;
            const int concernMirrorOpinion = 0x49;
            if (!Opinion(target, ObservedLoverConcernOpinion))
            {
                SetOpinion(target, ObservedLoverConcernOpinion, true);
                var timer = EditOpinion(target).AsSpan(concernTimerOffset);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(timer, concernDays);
            }

            bool concerned = HasLover(target) && Enumerable.Range(concernFirstOpinion, concernOpinionCount).Any(
                field => Opinion(target, field));
            SetOpinion(target, concernOpinion, concerned);
            SetOpinion(target, concernMirrorOpinion, concerned);
            RefreshGrievance(target);
        }
    }

    internal void RecordEncounterWitness(int observer, int visible, int partner)
    {
        _actors[observer].RecordEvent(
            EncounterWitnessEvent,
            0,
            visible,
            partner);
    }

    internal void ObserveSoloEncounterWitnesses(int observer, IReadOnlyList<int> perceived)
    {
        var activity = AiActivity(observer);
        if (activity.State == (int)CampusAiState.Executing || activity.F79)
        {
            return;
        }

        foreach (int visible in perceived)
        {
            var target = AiActivity(visible);
            if (target.Motion != (int)CampusGesture.SoloEncounter)
            {
                continue;
            }

            if (target.PartnerSeat is { } partner && partner != visible)
            {
                _actors[observer].RecordEvent(
                    SoloEncounterWitnessEvent,
                    0,
                    visible,
                    partner);
            }
            else
            {
                _actors[observer].RecordEvent(SoloEncounterWitnessEvent, 0, visible);
            }
        }
    }

    internal void RecordEncounterObserverSummons(int seat)
    {
        const int summonsEvent = 55;
        _actors[seat].RecordEvent(summonsEvent, 0);
    }

    internal bool ApplyEncounterObservation(
        int token,
        int observer,
        int target,
        int otherTarget,
        Func<int> draw,
        int category = (int)NpcReactionCategory.Encounter)
    {
        if (!_actors.TryGetValue(observer, out var actor) || GetRules() is not { } rules)
        {
            return false;
        }

        _actors.TryGetValue(target, out var first);
        _actors.TryGetValue(otherTarget, out var second);

        const int relationshipRows = 25;
        const int relationshipColumns = 4;
        const int moodRows = 28;
        const int moodColumns = 9;
        const int moodTraitRows = 40;
        const int moodTraitColumns = 2;
        if (!_loadedReactionEffects)
        {
            _loadedReactionEffects = true;
            _reactionRelationships = ReadActivityTable("jg2_01_02_08.lst", relationshipRows, relationshipColumns);
            _reactionMoods = ReadActivityTable("jg2_01_01_07.lst", moodRows, moodColumns);
            _reactionMoodTraits = ReadActivityTable("jg2_00_00_04.lst", moodTraitRows, moodTraitColumns);
        }
        if (_reactionRelationships is null || _reactionMoods is null || _reactionMoodTraits is null)
        {
            return false;
        }

        const int continuationCategory = (int)NpcReactionCategory.EncounterContinuation;
        const int normalRelationshipRow = 0;
        const int watchRelationshipRow = 1;
        const int reactRelationshipRow = 2;
        const int gatherRelationshipRow = 3;
        const int summonOutgoingRelationshipRow = 4;
        const int summonIncomingRelationshipRow = 5;
        const int continuationWatchRelationshipRow = 8;
        const int continuationReactRelationshipRow = 9;
        const int continuationOtherRelationshipRow = 10;
        const int moodRowOffset = 3;
        int relationshipRow = category switch
        {
            (int)NpcReactionCategory.Encounter => token switch
            {
                (int)NpcReactionToken.AlternatePartner => normalRelationshipRow,
                (int)NpcReactionToken.Observe => watchRelationshipRow,
                (int)NpcReactionToken.ObserveAlternate => reactRelationshipRow,
                (int)NpcReactionToken.Gather => gatherRelationshipRow,
                (int)NpcReactionToken.OutgoingSummons => summonOutgoingRelationshipRow,
                (int)NpcReactionToken.IncomingSummons => summonIncomingRelationshipRow,
                EncounterIgnoreToken => EncounterIgnoredRelationshipRow,
                (int)NpcReactionToken.None or (int)NpcReactionToken.NoneAlternate or (int)NpcReactionToken.Escape or (int)NpcReactionToken.Action66 or (int)NpcReactionToken.Action67 or (int)NpcReactionToken.Action65 or (int)NpcReactionToken.Action63 or (int)NpcReactionToken.Action64 or (int)NpcReactionToken.SummonTeacher or (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.Fight or (int)NpcReactionToken.PublicSlap or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.EncounterGroup => EncounterOtherRelationshipRow,
                _ => EncounterOtherRelationshipRow,
            },
            continuationCategory => token switch
            {
                (int)NpcReactionToken.Observe => continuationWatchRelationshipRow,
                (int)NpcReactionToken.ObserveAlternate => continuationReactRelationshipRow,
                (int)NpcReactionToken.None or (int)NpcReactionToken.NoneAlternate or (int)NpcReactionToken.Escape or (int)NpcReactionToken.Action66 or (int)NpcReactionToken.Action67 or (int)NpcReactionToken.Action65 or (int)NpcReactionToken.Action63 or (int)NpcReactionToken.Action64 or (int)NpcReactionToken.SummonTeacher or (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.Fight or (int)NpcReactionToken.PublicSlap or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.Gather or (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or EncounterIgnoreToken => continuationOtherRelationshipRow,
                _ => continuationOtherRelationshipRow,
            },
            (int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.Fight or (int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection or (int)NpcReactionCategory.WrongRoom => throw new ArgumentOutOfRangeException(nameof(category)),
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };
        int[] points = _reactionRelationships[relationshipRow].Select(
            value => (int)value).ToArray();
        if (points.Sum() != 0)
        {
            foreach (var other in new[]
            {
                first,
                second
            })
            {
                if (other is null)
                {
                    continue;
                }

                var relation = _relationships[(observer, other.Seat)];
                rules.ApplyRelationshipValues(
                    points,
                    actor,
                    other,
                    relation,
                    draw,
                    requireTransformedSum: false);
                actor.RefreshContactHistory(other.Seat);
                actor.RefreshGrievance(other.Seat);
            }
        }

        int moodRow = relationshipRow + moodRowOffset;
        var moods = CampusEncounterInterruptionEffects.MoodPoints(
            _reactionMoods[moodRow],
            _reactionMoodTraits,
            actor.HasTrait);
        if (moods.Sum() != 0)
        {
            actor.Mood.Apply(
                moods,
                draw);
            if (first is not null)
            {
                actor.RecordMoodSources(first, moods);
            }
            if (second is not null)
            {
                actor.RecordMoodSources(second, moods);
            }
        }

        return true;
    }
}
