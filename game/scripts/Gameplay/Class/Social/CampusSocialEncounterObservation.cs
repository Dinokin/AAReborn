using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterWitnessEvent = 7;
    private const int SoloEncounterWitnessEvent = 8;
    private const int EncounterRememberToken = (int)NpcReactionToken.Remember;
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

    internal void ObserveEncounterPair(int observer, int firstObservedSeat, int secondObservedSeat)
    {
        var actor = _actors[observer];
        bool lovesFirst = actor.HasLover(firstObservedSeat);
        bool lovesSecond = actor.HasLover(secondObservedSeat);
        if (lovesFirst == lovesSecond || !actor.HasOpinion(firstObservedSeat) || !actor.HasOpinion(secondObservedSeat))
        {
            return;
        }

        var relationships = _relationships;
        var firstKey = (observer, firstObservedSeat);
        if (!relationships.TryGetValue(firstKey, out var firstRelation))
        {
            return;
        }

        relationships = _relationships;
        var secondKey = (observer, secondObservedSeat);
        if (!relationships.TryGetValue(secondKey, out var secondRelation))
        {
            return;
        }

        int lover = lovesFirst ? firstObservedSeat : secondObservedSeat;
        int nonLoverSeat = lovesFirst ? secondObservedSeat : firstObservedSeat;
        var loverRelation = lovesFirst ? firstRelation : secondRelation;
        var otherRelation = lovesFirst ? secondRelation : firstRelation;
        actor.SetOpinion(lover, ObservedLoverOpinion, true);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor loverOpinionOwner = actor;
        int observedLoverSeat = lover;
        bool loverNotStronglyLoved = loverRelation.Levels[0] != 0;
        loverOpinionOwner.SetOpinion(observedLoverSeat, ObservedLoverLoveOpinion, loverNotStronglyLoved);
        actor.SetOpinion(nonLoverSeat, ObservedOtherOpinion, true);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor nonLoverOpinionOwner = actor;
        int observedNonLoverSeat = nonLoverSeat;
        bool neutralTowardNonLover = otherRelation.Levels[0] == 2 && otherRelation.Levels[1] == 2;
        nonLoverOpinionOwner.SetOpinion(observedNonLoverSeat, ObservedOtherNeutralOpinion, neutralTowardNonLover);
        actor.RecordEncounterConcern(lover);
        foreach (int observedSeat in new[]
        {
            firstObservedSeat,
            secondObservedSeat
        })
        {
            bool loverConcern = actor.HasTrait(EvilTrait) && actor.HasLover(observedSeat) &&
                actor.Opinion(observedSeat, ObservedLoverOpinion) && actor.Opinion(observedSeat, ObservedLoverLoveOpinion);
            bool otherConcern = actor.HasTrait(EvilTrait) && actor.Opinion(observedSeat, ObservedOtherOpinion) &&
                actor.Opinion(observedSeat, ObservedOtherNeutralOpinion);
            actor.SetOpinion(observedSeat, LoverEvilOpinion, loverConcern);
            actor.SetOpinion(observedSeat, OtherEvilOpinion, otherConcern);
            actor.RefreshGrievance(observedSeat);
        }
    }

    internal sealed partial class Actor
    {
        internal void RecordEncounterConcern(int observedLoverSeat)
        {
            const int concernTimerOffset = 0x55;
            const int concernDays = 2;
            if (!Opinion(observedLoverSeat, ObservedLoverConcernOpinion))
            {
                SetOpinion(observedLoverSeat, ObservedLoverConcernOpinion, true);
                var timer = EditOpinion(observedLoverSeat).AsSpan(concernTimerOffset);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(timer, concernDays);
            }

            RefreshRomanticConcern(observedLoverSeat);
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
        if (activity.AiState == (int)CampusAiState.Executing || activity.IsEncounterActive)
        {
            return;
        }

        foreach (int visible in perceived)
        {
            var visibleActivity = AiActivity(visible);
            if (visibleActivity.GestureId != (int)CampusGesture.SoloEncounter)
            {
                continue;
            }

            if (visibleActivity.PartnerSeat is { } partner && partner != visible)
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

    internal void RecordEncounterObserverSummons(int observerSeat)
    {
        const int summonsEvent = 55;
        _actors[observerSeat].RecordEvent(summonsEvent, 0);
    }

    internal bool ApplyEncounterObservation(
        int reactionToken,
        int observer,
        int firstTargetSeat,
        int otherTarget,
        Func<int> draw,
        int reactionCategory = (int)NpcReactionCategory.Encounter)
    {
        if (!_actors.TryGetValue(observer, out var actor) || GetRules() is not { } rules)
        {
            return false;
        }

        _actors.TryGetValue(firstTargetSeat, out var firstTargetActor);
        _actors.TryGetValue(otherTarget, out var secondTargetActor);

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

        const int encounterContinuationCategory = (int)NpcReactionCategory.EncounterContinuation;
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
        int observationRelationshipRow = reactionCategory switch
        {
            (int)NpcReactionCategory.Encounter => reactionToken switch
            {
                (int)NpcReactionToken.AlternatePartner => normalRelationshipRow,
                (int)NpcReactionToken.Observe => watchRelationshipRow,
                (int)NpcReactionToken.ObserveAlternate => reactRelationshipRow,
                (int)NpcReactionToken.Gather => gatherRelationshipRow,
                (int)NpcReactionToken.OutgoingSummons => summonOutgoingRelationshipRow,
                (int)NpcReactionToken.IncomingSummons => summonIncomingRelationshipRow,
                EncounterRememberToken => EncounterIgnoredRelationshipRow,
                (int)NpcReactionToken.None or (int)NpcReactionToken.NoneAlternate or (int)NpcReactionToken.Escape or (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.FightIntervention or (int)NpcReactionToken.ContestConversation or (int)NpcReactionToken.ConversationIntervention or (int)NpcReactionToken.SummonTeacher or (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.Fight or (int)NpcReactionToken.PublicSlap or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.EncounterGroup => EncounterOtherRelationshipRow,
                _ => EncounterOtherRelationshipRow,
            },
            encounterContinuationCategory => reactionToken switch
            {
                (int)NpcReactionToken.Observe => continuationWatchRelationshipRow,
                (int)NpcReactionToken.ObserveAlternate => continuationReactRelationshipRow,
                (int)NpcReactionToken.None or (int)NpcReactionToken.NoneAlternate or (int)NpcReactionToken.Escape or (int)NpcReactionToken.ContestEncounter or (int)NpcReactionToken.StopEncounter or (int)NpcReactionToken.FightIntervention or (int)NpcReactionToken.ContestConversation or (int)NpcReactionToken.ConversationIntervention or (int)NpcReactionToken.SummonTeacher or (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.Fight or (int)NpcReactionToken.PublicSlap or (int)NpcReactionToken.JoinThreeCharacter or (int)NpcReactionToken.EncounterGroup or (int)NpcReactionToken.AlternatePartner or (int)NpcReactionToken.Gather or (int)NpcReactionToken.OutgoingSummons or (int)NpcReactionToken.IncomingSummons or EncounterRememberToken => continuationOtherRelationshipRow,
                _ => continuationOtherRelationshipRow,
            },
            (int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.Fight or (int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection or (int)NpcReactionCategory.WrongRoom => throw new ArgumentOutOfRangeException(nameof(reactionCategory)),
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory)),
        };
        int[] points = _reactionRelationships[observationRelationshipRow].Select(
            relationshipPoint => (int)relationshipPoint).ToArray();
        if (points.Sum() != 0)
        {
            foreach (var observedTargetActor in new[]
            {
                firstTargetActor,
                secondTargetActor
            })
            {
                if (observedTargetActor is null)
                {
                    continue;
                }

                var relation = _relationships[(observer, observedTargetActor.Seat)];
                rules.ApplyRelationshipValues(
                    points,
                    actor,
                    observedTargetActor,
                    relation,
                    draw,
                    requireTransformedSum: false);
                actor.RefreshContactHistory(observedTargetActor.Seat);
                actor.RefreshGrievance(observedTargetActor.Seat);
            }
        }

        int moodRow = observationRelationshipRow + moodRowOffset;
        var moods = CampusEncounterInterruptionEffects.MoodPoints(
            _reactionMoods[moodRow],
            _reactionMoodTraits,
            actor.HasTrait);
        if (moods.Sum() != 0)
        {
            actor.Mood.Apply(
                moods,
                draw);
            if (firstTargetActor is not null)
            {
                actor.RecordMoodSources(firstTargetActor, moods);
            }
            if (secondTargetActor is not null)
            {
                actor.RecordMoodSources(secondTargetActor, moods);
            }
        }

        return true;
    }
}
