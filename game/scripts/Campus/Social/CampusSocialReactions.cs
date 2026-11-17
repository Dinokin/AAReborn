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
        int category,
        int observer,
        int target,
        int sameRoomOthers,
        int observerClothingState = 1,
        int targetClothingState = 1,
        bool mutualNative68 = false)
    {
        int columns = category switch
        {
            (int)NpcReactionCategory.Intrusion => IntrusionReactionColumns,
            (int)NpcReactionCategory.WrongRoom => WrongRoomReactionColumns,
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
        if (!_intrusionReactionTables.TryGetValue(category, out var table))
        {
            string computedFile5 = $"jg2_01_06_{category:D2}.lst";
            table = ReadActivityTable(computedFile5, ReactionCoefficientRows, columns);
            _intrusionReactionTables[category] = table;
        }
        var relationshipKey = (observer, target);
        if (table is null || observer == target || !_actors.TryGetValue(observer, out var actor) ||
            !_actors.TryGetValue(target, out var other) ||
            !_relationships.TryGetValue(relationshipKey, out var relation))
        {
            return new int[columns];
        }

        var rows = new bool[ReactionCoefficientRows];
        for (int trait = 0; trait < IntrusionTraitCount; trait++)
        {
            rows[1 + trait] = actor.HasTrait(trait) && (trait != 18 || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)mood < IntrusionMoodCount)
        {
            rows[40 + mood] = true;
        }

        if ((uint)actor.Virtue < IntrusionVirtueCount)
        {
            rows[49 + actor.Virtue] = true;
        }

        if (category == (int)NpcReactionCategory.Intrusion && (uint)actor.Sociability < IntrusionSociabilityCount)
        {
            rows[54 + actor.Sociability] = true;
        }
        rows[59] = observer == ClassSaves.TeacherSeat;
        rows[61] = actor.Gender == 0;
        rows[62] = actor.Gender == 1;
        rows[67] = category == (int)NpcReactionCategory.Intrusion && actor.HasLover(target);
        rows[relation.Levels[0] == 0 ? 77 : 78] = true;
        rows[103] = observerClothingState == 3;
        rows[104] = observerClothingState == 0;
        rows[sameRoomOthers < 2 ? 105 : 106] = true;
        int sentiment = relation.Levels[0] == 0 ? 113 : relation.Levels[1] == 0 ? 114 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 115 : relation.Levels[2] != 2 ? 116 :
            relation.Levels[3] != 2 ? 117 : -1;
        if (sentiment >= 0)
        {
            rows[sentiment] = true;
        }

        if (category == (int)NpcReactionCategory.WrongRoom)
        {
            rows[120] = targetClothingState == 3;
            rows[121] = targetClothingState == 0;
        }
        else
        {
            rows[122] = _recent.Any(
                entry => entry.Key.Recipient == observer && entry.Key.Action == (int)CampusAction.EncourageFriendliness &&
                entry.Value.Acceptances != 0);
            rows[128] = mutualNative68;
            rows[129] = actor.HasTrait(2) && other.Gender == 0;
            rows[130] = actor.HasTrait(3) && other.Gender == 1;
            rows[131] = actor.Events(65).Any(
                entry => entry.Class < 3 && entry.Value == 1 &&
                entry.Matches(-1, observer, target));
        }

        return CampusIntrusionReactionRules.Evaluate(category, table, rows);
    }

    internal void RecordIntrusionReaction(
        int category,
        int token,
        int observer,
        int target,
        int clothingState = 1)
    {
        // 592D80: only the category3/token18 branch emits event58. Its value
        // tests native byte42!=1; the tuple contains the observed target alone.
        if (category == (int)NpcReactionCategory.Intrusion && token == (int)NpcReactionToken.Remember && _actors.TryGetValue(observer, out var actor))
        {
            int value = clothingState == 1 ? 0 : 1;
            actor.RecordEvent(58, value, target);
        }
    }

    internal bool ApplyIntrusionReaction(
        int category,
        int token,
        int observer,
        int target,
        Func<int> draw)
    {
        var relationshipKey = (observer, target);
        if ((NpcReactionCategory)category is not (NpcReactionCategory.Intrusion or NpcReactionCategory.WrongRoom) ||
            !_actors.TryGetValue(observer, out var actor) ||
            !_actors.TryGetValue(target, out var other) ||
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
        int relationshipRow = CampusIntrusionReactionRules.RelationshipRow(category, token);
        int[] points = _reactionRelationships[relationshipRow].Select(
            value => (int)value).ToArray();
        if (points.Sum() != 0)
        {
            rules.ApplyRelationshipValues(
                points,
                actor,
                other,
                relation,
                draw,
                requireTransformedSum: false);
            actor.RefreshContactHistory(target);
            actor.RefreshGrievance(target);
        }

        int moodRow = CampusIntrusionReactionRules.MoodRow(category, token);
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
        actor.RecordMoodSources(other, moods);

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
            entry => entry.Class < 3 && entry.Value == 1 &&
            entry.Matches(-1, recipient, initiator));
    }

    internal CampusSocialOutcome? ResolvePublicSlap(int initiator, int recipient, Func<int> draw)
    {
        if (!CanResolvePublicSlap(initiator, recipient))
        {
            return null;
        }

        var actor = _actors[initiator];
        var other = _actors[recipient];
        var rules = _rules!;
        // 43C610 calls455610 before the forced-response effect stage.
        Contact();
        int actorRow = other.HasTrait(31) ? 172 : 171;
        int otherRow = actor.HasTrait(31) ? 172 : 171;
        // 43C827..43C84A: initiator-owned relation first, then recipient-owned.
        rules.ApplyRelationship(
            actorRow,
            0,
            actor,
            other,
            _relationships[(initiator, recipient)],
            draw);
        rules.ApplyRelationship(
            otherRow,
            4,
            other,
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
        if (other.HasTrait(31))
        {
            otherMoodRow = 177;
        }

        rules.ApplyMood(
            actorMoodRow,
            0,
            actor,
            draw,
            other);
        rules.ApplyMood(
            otherMoodRow,
            9,
            other,
            draw,
            actor);
        // 43DC30 performs a second455610, then4561F0 emits28 to both owners.
        Contact();
        actor.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        other.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        actor.Status.RecordAction(
            recipient,
            (int)CampusAction.PublicSlap,
            1,
            sent: true);
        other.Status.RecordAction(
            initiator,
            (int)CampusAction.PublicSlap,
            1,
            sent: false);
        var key = (initiator, recipient, (int)CampusAction.PublicSlap);
        _recent[key] = _recent.GetValueOrDefault(key).Add(1);
        _daily[key] = _daily.GetValueOrDefault(key).Add(1);
        // 521560 writes the victim's4E opinion toward the initiating actor.
        other.SetOpinion(initiator, 0x4e, true);
        actor.RefreshContactHistory(recipient);
        other.RefreshContactHistory(initiator);
        other.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(actor, other, (int)CampusResponse.Accepted);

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
            actor.RecordEvent(0, 1, recipient);
            other.RecordEvent(0, 1, initiator);
            actor.RecordEvent(1, 1, recipient);
            other.RecordEvent(1, 1, initiator);
        }
    }
}
