using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int ReactionCoefficientRows = 136;
    private const int IntrusionReactionColumns = 6;
    private const int WrongRoomReactionColumns = 2;
    private const int IntrusionTraitCount = 39;
    private const int IntrusionMoodCount = 9;
    private const int IntrusionVirtueCount = 5;
    private const int IntrusionSociabilityCount = 5;
    private const int ReactionRelationshipRows = 25;
    private const int ReactionRelationshipColumns = 4;
    private const int ReactionMoodRows = 28;
    private const int ReactionMoodColumns = 9;
    private const int ReactionMoodTraitRows = 40;
    private const int ReactionMoodTraitColumns = 2;
    private readonly Dictionary<int, float[][]?> _intrusionReactionTables = [];
    private float[][]? _reactionRelationships;
    private float[][]? _reactionMoods;
    private float[][]? _reactionMoodTraits;
    private bool _loadedReactionEffects;

    internal int[] IntrusionReactionWeights(
        int reactionCategory,
        int observer,
        int observedTargetSeat,
        int sameRoomOthers,
        int observerNativeClothingState = 1,
        int targetNativeClothingState = 1,
        bool mutuallyLinkedPartners = false)
    {
        int reactionColumnCount = reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => IntrusionReactionColumns,
            (int)NpcReactionCategory.WrongRoom => WrongRoomReactionColumns,
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory))
        };
        if (!_intrusionReactionTables.TryGetValue(reactionCategory, out var table))
        {
            string reactionTableFileName = $"jg2_01_06_{reactionCategory:D2}.lst";
            table = ReadActivityTable(reactionTableFileName, ReactionCoefficientRows, reactionColumnCount);
            _intrusionReactionTables[reactionCategory] = table;
        }
        var relationshipKey = (observer, observedTargetSeat);
        if (table is null || observer == observedTargetSeat || !_actors.TryGetValue(observer, out var actor) ||
            !_actors.TryGetValue(observedTargetSeat, out var observedTargetActor) ||
            !_relationships.TryGetValue(relationshipKey, out var relation))
        {
            return new int[reactionColumnCount];
        }

        var rows = new bool[ReactionCoefficientRows];
        for (int traitId = 0; traitId < IntrusionTraitCount; traitId++)
        {
            rows[1 + traitId] = actor.HasTrait(traitId) && (traitId != 18 || actor.Gender == 1);
        }

        int observerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)observerMood < IntrusionMoodCount)
        {
            rows[40 + observerMood] = true;
        }

        if ((uint)actor.Virtue < IntrusionVirtueCount)
        {
            rows[49 + actor.Virtue] = true;
        }

        if (reactionCategory == (int)NpcReactionCategory.Intrusion && (uint)actor.Sociability < IntrusionSociabilityCount)
        {
            rows[54 + actor.Sociability] = true;
        }
        rows[59] = observer == GameSession.TeacherSeat;
        rows[61] = actor.Gender == 0;
        rows[62] = actor.Gender == 1;
        rows[67] = reactionCategory == (int)NpcReactionCategory.Intrusion && actor.HasLover(observedTargetSeat);
        rows[relation.Levels[0] == 0 ? 77 : 78] = true;
        rows[103] = observerNativeClothingState == 3;
        rows[104] = observerNativeClothingState == 0;
        rows[sameRoomOthers < 2 ? 105 : 106] = true;
        int sentiment = relation.Levels[0] == 0 ? 113 : relation.Levels[1] == 0 ? 114 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 115 : relation.Levels[2] != 2 ? 116 :
            relation.Levels[3] != 2 ? 117 : -1;
        if (sentiment >= 0)
        {
            rows[sentiment] = true;
        }

        if (reactionCategory == (int)NpcReactionCategory.WrongRoom)
        {
            rows[120] = targetNativeClothingState == 3;
            rows[121] = targetNativeClothingState == 0;
        }
        else
        {
            rows[122] = _recent.Any(
                recentActionEntry => recentActionEntry.Key.Recipient == observer && recentActionEntry.Key.Action == (int)CampusAction.EncourageFriendliness &&
                recentActionEntry.Value.Acceptances != 0);
            rows[128] = mutuallyLinkedPartners;
            rows[129] = actor.HasTrait(2) && observedTargetActor.Gender == 0;
            rows[130] = actor.HasTrait(3) && observedTargetActor.Gender == 1;
            rows[131] = actor.Events(65).Any(
                ignoreRequestEvent => ignoreRequestEvent.Class < 3 && ignoreRequestEvent.Payload == 1 &&
                ignoreRequestEvent.Matches(-1, observer, observedTargetSeat));
        }

        return CampusIntrusionReactionRules.Evaluate(reactionCategory, table, rows);
    }

    internal void RecordIntrusionReaction(
        int reactionCategory,
        int reactionToken,
        int observer,
        int observedTargetSeat,
        int observerNativeClothingState = 1)
    {
        // 592D80: only the category3/token18 branch emits event58. Its value
        // tests native byte42!=1; the tuple contains the observed target alone.
        if (reactionCategory == (int)NpcReactionCategory.Intrusion && reactionToken == (int)NpcReactionToken.Remember && _actors.TryGetValue(observer, out var actor))
        {
            int observerClothingMarker = observerNativeClothingState == 1 ? 0 : 1;
            actor.Status.RecordEvent(58, observerClothingMarker, observedTargetSeat);
        }
    }

    internal bool ApplyIntrusionReaction(
        int reactionCategory,
        int reactionToken,
        int observer,
        int observedTargetSeat,
        Func<int> draw)
    {
        var relationshipKey = (observer, observedTargetSeat);
        if ((NpcReactionCategory)reactionCategory is not (NpcReactionCategory.Intrusion or NpcReactionCategory.WrongRoom) ||
            !_actors.TryGetValue(observer, out var actor) ||
            !_actors.TryGetValue(observedTargetSeat, out var observedTargetActor) ||
            !_relationships.TryGetValue(relationshipKey, out var relation))
        {
            return false;
        }

        if (!_loadedReactionEffects)
        {
            _loadedReactionEffects = true;
            _reactionRelationships = ReadActivityTable("jg2_01_02_08.lst", ReactionRelationshipRows, ReactionRelationshipColumns);
            _reactionMoods = ReadActivityTable("jg2_01_01_07.lst", ReactionMoodRows, ReactionMoodColumns);
            _reactionMoodTraits = ReadActivityTable("jg2_00_00_04.lst", ReactionMoodTraitRows, ReactionMoodTraitColumns);
        }
        if (_reactionRelationships is null || _reactionMoods is null || _reactionMoodTraits is null ||
            GetRules() is not { } rules)
        {
            return false;
        }

        // 592D80's common tail applies543740 before53E5A0, including token0.
        // Categories3/7 have only one target, so the copied second block has no
        // recipient. The zero BASE sum suppresses the relationship pipeline.
        int relationshipRow = CampusIntrusionReactionRules.RelationshipRow(reactionCategory, reactionToken);
        int[] points = _reactionRelationships[relationshipRow].Select(
            relationshipPoint => (int)relationshipPoint).ToArray();
        if (points.Sum() != 0)
        {
            rules.ApplyRelationshipValues(
                points,
                actor,
                observedTargetActor,
                relation,
                draw,
                requireTransformedSum: false);
            actor.RefreshContactHistory(observedTargetSeat);
            actor.RefreshGrievance(observedTargetSeat);
        }

        int moodRow = CampusIntrusionReactionRules.MoodRow(reactionCategory, reactionToken);
        int[] moods = CampusEncounterInterruptionEffects.MoodPoints(
            _reactionMoods[moodRow],
            _reactionMoodTraits,
            actor.HasTrait);
        if (moods.Sum() == 0)
        {
            return true;
        }

        actor.Mood.Apply(
            moods,
            draw);
        // 53E5A0->53F480 attributes every transformed axis>=30 to the
        // observed target, followed by the same3A/3B/3C/3D refresh as interruptions.
        actor.RecordMoodSources(observedTargetActor, moods);

        return true;
    }

    internal bool CanResolvePublicSlap(int initiator, int recipient)
    {
        return initiator != recipient &&
        _actors.ContainsKey(initiator) && _actors.TryGetValue(recipient, out var responder) &&
        !CampusSocialRules.AdditionalFlag("disable_violence") && GetRules() is not null &&
        // 43C610's matching Ignore history takes a separate888 continuation.
        // That branch must not be converted into an automatically completed slap.
        !responder.Events(65).Any(
            ignoreRequestEvent => ignoreRequestEvent.Class < 3 && ignoreRequestEvent.Payload == 1 &&
            ignoreRequestEvent.Matches(-1, recipient, initiator));
    }

    internal CampusSocialOutcome? ResolvePublicSlap(int initiator, int recipient, Func<int> draw)
    {
        if (!CanResolvePublicSlap(initiator, recipient))
        {
            return null;
        }

        var actor = _actors[initiator];
        var recipientActor = _actors[recipient];
        var rules = _rules!;
        // 43C610 calls455610 before the forced-response effect stage.
        Contact();
        int actorRow = recipientActor.HasTrait(31) ? 172 : 171;
        int otherRow = actor.HasTrait(31) ? 172 : 171;
        // 43C827..43C84A: initiator-owned relation first, then recipient-owned.
        rules.ApplyRelationship(
            actorRow,
            0,
            actor,
            recipientActor,
            _relationships[(initiator, recipient)],
            draw);
        rules.ApplyRelationship(
            otherRow,
            4,
            recipientActor,
            actor,
            _relationships[(recipient, initiator)],
            draw);
        // 53C7A0 tests the mood OWNER's Masochist flag, independently per role.
        int actorMoodRow = 176;
        if (actor.HasTrait(31))
        {
            actorMoodRow = 177;
        }

        int otherMoodRow = 176;
        if (recipientActor.HasTrait(31))
        {
            otherMoodRow = 177;
        }

        rules.ApplyMood(
            actorMoodRow,
            0,
            actor,
            draw,
            recipientActor);
        rules.ApplyMood(
            otherMoodRow,
            9,
            recipientActor,
            draw,
            actor);
        // 43DC30 performs a second455610, then4561F0 emits28 to both owners.
        Contact();
        actor.Status.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        recipientActor.Status.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        actor.Status.RecordAction(
            recipient,
            (int)CampusAction.PublicSlap,
            1,
            sent: true);
        recipientActor.Status.RecordAction(
            initiator,
            (int)CampusAction.PublicSlap,
            1,
            sent: false);
        var slapHistoryKey = (initiator, recipient, (int)CampusAction.PublicSlap);
        _recent[slapHistoryKey] = _recent.GetValueOrDefault(slapHistoryKey).Add(1);
        _daily[slapHistoryKey] = _daily.GetValueOrDefault(slapHistoryKey).Add(1);
        // 521560 writes the victim's4E opinion toward the initiating actor.
        recipientActor.SetOpinion(initiator, 0x4e, true);
        actor.RefreshContactHistory(recipient);
        recipientActor.RefreshContactHistory(initiator);
        recipientActor.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(actor, recipientActor, (int)CampusResponse.Accepted);

        // 43C610 bypasses587C00 for83: no response or ignore lottery.
        return new(
            (int)CampusAction.PublicSlap,
            initiator,
            recipient,
            1,
            100,
            actorRow);

        void Contact()
        {
            actor.Status.RecordEvent(0, 1, recipient);
            recipientActor.Status.RecordEvent(0, 1, initiator);
            actor.Status.RecordEvent(1, 1, recipient);
            recipientActor.Status.RecordEvent(1, 1, initiator);
        }
    }
}
