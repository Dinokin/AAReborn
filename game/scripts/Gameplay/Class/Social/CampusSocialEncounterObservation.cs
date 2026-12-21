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
        Actor actor = _actors[observer];
        bool lovesFirst = actor.HasLover(firstObservedSeat);
        bool lovesSecond = actor.HasLover(secondObservedSeat);

        if (lovesFirst == lovesSecond || !actor.HasOpinion(firstObservedSeat) || !actor.HasOpinion(secondObservedSeat))
            return;

        Dictionary<(int OwnerSeat, int OtherSeat), CampusSocialRelation> relationships = _relationships;
        (int observer, int firstObservedSeat) firstKey = (observer, firstObservedSeat);

        if (!relationships.TryGetValue(firstKey, out CampusSocialRelation? firstRelation))
            return;

        relationships = _relationships;
        (int observer, int secondObservedSeat) secondKey = (observer, secondObservedSeat);

        if (!relationships.TryGetValue(secondKey, out CampusSocialRelation? secondRelation))
            return;

        int lover = lovesFirst ? firstObservedSeat : secondObservedSeat;
        int nonLoverSeat = lovesFirst ? secondObservedSeat : firstObservedSeat;
        CampusSocialRelation loverRelation = lovesFirst ? firstRelation : secondRelation;
        CampusSocialRelation otherRelation = lovesFirst ? secondRelation : firstRelation;
        actor.SetOpinion(lover, ObservedLoverOpinion, true);
        bool loverNotStronglyLoved = loverRelation.Levels[0] != 0;
        actor.SetOpinion(lover, ObservedLoverLoveOpinion, loverNotStronglyLoved);
        actor.SetOpinion(nonLoverSeat, ObservedOtherOpinion, true);
        bool neutralTowardNonLover = otherRelation.Levels[0] == 2 && otherRelation.Levels[1] == 2;
        actor.SetOpinion(nonLoverSeat, ObservedOtherNeutralOpinion, neutralTowardNonLover);
        actor.RecordEncounterConcern(lover);
        bool evil = actor.HasTrait(EvilTrait);
        RefreshObservedOpinion(firstObservedSeat, lovesFirst);
        RefreshObservedOpinion(secondObservedSeat, lovesSecond);

        void RefreshObservedOpinion(int observedSeat, bool lover)
        {
            bool loverConcern = evil && lover && actor.Opinion(observedSeat, ObservedLoverOpinion) && actor.Opinion(observedSeat, ObservedLoverLoveOpinion);
            bool otherConcern = evil && actor.Opinion(observedSeat, ObservedOtherOpinion) && actor.Opinion(observedSeat, ObservedOtherNeutralOpinion);
            actor.SetOpinion(observedSeat, LoverEvilOpinion, loverConcern);
            actor.SetOpinion(observedSeat, OtherEvilOpinion, otherConcern);
            actor.RefreshGrievance(observedSeat);
        }
    }

    internal void RecordEncounterWitness(int observer, int visible, int partner)
    {
        _actors[observer].Status.RecordEvent(EncounterWitnessEvent, 0, visible, partner);
    }

    internal void ObserveSoloEncounterWitnesses(int observer, IReadOnlyList<int> perceived)
    {
        CampusAiActivity activity = AiActivity(observer);

        // 552FF0 excludes both task-4 observer modes through the reaction-active byte.
        if (activity.AiState == (int)CampusAiState.Executing || activity.IsEncounterActive || activity.ObservationMode != CampusObservationMode.None)
            return;

        foreach (int visible in perceived)
        {
            CampusAiActivity visibleActivity = AiActivity(visible);

            if (visibleActivity.GestureId != (int)CampusGesture.SoloEncounter)
                continue;

            if (visibleActivity.ControllerTargetSeat is { } target && target != visible)
                _actors[observer].Status.RecordEvent(SoloEncounterWitnessEvent, 0, visible, target);
            else
                _actors[observer].Status.RecordEvent(SoloEncounterWitnessEvent, 0, visible);
        }
    }

    internal void RecordEncounterObserverSummons(int observerSeat)
    {
        const int summonsEvent = 55;
        _actors[observerSeat].Status.RecordEvent(summonsEvent, 0);
    }

    internal void ApplyEncounterObservation(int reactionToken, int observer, int firstTargetSeat, int otherTarget, Func<int> draw, int reactionCategory = (int)NpcReactionCategory.Encounter)
    {
        if (!_actors.TryGetValue(observer, out Actor? actor) || GetRules() is not { } rules)
            return;

        _actors.TryGetValue(firstTargetSeat, out Actor? firstTargetActor);
        _actors.TryGetValue(otherTarget, out Actor? secondTargetActor);

        LoadReactionEffects();

        if (_reactionRelationships is null || _reactionMoods is null || _reactionMoodTraits is null)
            return;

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
                (int)NpcReactionToken.None
                    or (int)NpcReactionToken.NoneAlternate
                    or (int)NpcReactionToken.Escape
                    or (int)NpcReactionToken.ContestEncounter
                    or (int)NpcReactionToken.StopEncounter
                    or (int)NpcReactionToken.FightIntervention
                    or (int)NpcReactionToken.ContestConversation
                    or (int)NpcReactionToken.ConversationIntervention
                    or (int)NpcReactionToken.SummonTeacher
                    or (int)NpcReactionToken.GoAway
                    or (int)NpcReactionToken.Insult
                    or (int)NpcReactionToken.Fight
                    or (int)NpcReactionToken.PublicSlap
                    or (int)NpcReactionToken.JoinThreeCharacter
                    or (int)NpcReactionToken.EncounterGroup => EncounterOtherRelationshipRow,
                _ => EncounterOtherRelationshipRow
            },
            encounterContinuationCategory => reactionToken switch
            {
                (int)NpcReactionToken.Observe => continuationWatchRelationshipRow,
                (int)NpcReactionToken.ObserveAlternate => continuationReactRelationshipRow,
                (int)NpcReactionToken.None
                    or (int)NpcReactionToken.NoneAlternate
                    or (int)NpcReactionToken.Escape
                    or (int)NpcReactionToken.ContestEncounter
                    or (int)NpcReactionToken.StopEncounter
                    or (int)NpcReactionToken.FightIntervention
                    or (int)NpcReactionToken.ContestConversation
                    or (int)NpcReactionToken.ConversationIntervention
                    or (int)NpcReactionToken.SummonTeacher
                    or (int)NpcReactionToken.GoAway
                    or (int)NpcReactionToken.Insult
                    or (int)NpcReactionToken.Fight
                    or (int)NpcReactionToken.PublicSlap
                    or (int)NpcReactionToken.JoinThreeCharacter
                    or (int)NpcReactionToken.EncounterGroup
                    or (int)NpcReactionToken.AlternatePartner
                    or (int)NpcReactionToken.Gather
                    or (int)NpcReactionToken.OutgoingSummons
                    or (int)NpcReactionToken.IncomingSummons
                    or EncounterRememberToken => continuationOtherRelationshipRow,
                _ => continuationOtherRelationshipRow
            },
            (int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.Fight or (int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection or (int)NpcReactionCategory.WrongRoom => throw new ArgumentOutOfRangeException(nameof(reactionCategory)),
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory))
        };

        Span<int> points = stackalloc int[ReactionRelationshipColumns];

        if (ReadRelationshipPoints(_reactionRelationships[observationRelationshipRow], points))
            foreach (Actor? observedTargetActor in new[]
            {
                firstTargetActor, secondTargetActor
            })
            {
                if (observedTargetActor is null)
                    continue;

                CampusSocialRelation relation = _relationships[(observer, observedTargetActor.Seat)];
                rules.ApplyRelationshipValues(points, actor, observedTargetActor, relation, draw, requireTransformedSum: false);
                actor.RefreshContactHistory(observedTargetActor.Seat);
                actor.RefreshGrievance(observedTargetActor.Seat);
            }

        int moodRow = observationRelationshipRow + moodRowOffset;
        int[] moods = CampusEncounterInterruptionEffects.MoodPoints(_reactionMoods[moodRow], _reactionMoodTraits, actor.HasTrait);

        if (moods.Sum() != 0)
        {
            actor.Mood.Apply(moods, draw);

            if (firstTargetActor is not null)
                actor.RecordMoodSources(firstTargetActor, moods);

            if (secondTargetActor is not null)
                actor.RecordMoodSources(secondTargetActor, moods);
        }
    }

    internal sealed partial class Actor
    {
        internal void RecordEncounterConcern(int observedLoverSeat)
        {
            if (!Opinion(observedLoverSeat, ObservedLoverConcernOpinion))
            {
                SetOpinion(observedLoverSeat, ObservedLoverConcernOpinion, true);
                ResetConcernDays(observedLoverSeat);
            }

            RefreshRomanticConcern(observedLoverSeat);
        }
    }
}