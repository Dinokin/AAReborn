internal enum CampusEncounterReaction
{
    Continue = 0,
    Stop = 1,
    StopAlternate = 2,
}

internal sealed partial class CampusSocialState
{
    private const int EncounterParticipantColumns = 3;
    private float[][]? _encounterParticipantFactors;
    private bool _loadedEncounterParticipantFactors;

    internal CampusEncounterReaction? SelectEncounterParticipantReaction(
        int participantSeat,
        CampusEncounterRequest request,
        IReadOnlyList<int> perceived,
        IReadOnlyList<int> nearby,
        Func<int> draw)
    {
        const int traitCount = 39;
        const int femaleOnlyViolentTrait = 18;
        const int arousedMood = 6;
        const int firstMoodRow = 40;
        const int firstVirtueRow = 49;
        const int teacherRow = 59;
        const int perceivedTeacherRow = 60;
        const int perceivedLoverRow = 66;
        const int perceivedLoveRow = 68;
        const int perceivedModerateLoveRow = 69;
        const int forcedInitiatorNpcRow = 85;
        const int forcedRecipientNpcRow = 86;
        const int forcedInitiatorPlayerRow = 87;
        const int forcedRecipientPlayerRow = 88;
        const int sameGenderRow = 92;
        const int crowdRow = 107;
        const int crowdFlagRow = 118;
        const int specialActivityRow = 119;
        const int groupActionRow = 133;
        const int groupEncounterAction = 117;
        const int crowdSize = 3;
        const int nativeRandomUnitBits = 0x38000100;
        const int relationshipEffectRows = 25;
        const int relationshipEffectColumns = 4;
        const int moodEffectRows = 28;
        const int moodEffectColumns = 9;
        const int moodTraitRows = 40;
        const int moodTraitColumns = 2;
        if (!_loadedEncounterParticipantFactors)
        {
            _loadedEncounterParticipantFactors = true;
            _encounterParticipantFactors = ReadActivityTable("jg2_01_06_00.lst", ReactionCoefficientRows, EncounterParticipantColumns);
        }
        if (_encounterParticipantFactors is null)
        {
            return null;
        }

        var actor = _actors[participantSeat];
        bool initiator = participantSeat == request.InitiatorSeat;
        int partner = initiator ? request.RecipientSeat : request.InitiatorSeat;
        var rows = new bool[ReactionCoefficientRows];
        for (int traitId = 0; traitId < traitCount; traitId++)
        {
            rows[1 + traitId] = actor.HasTrait(traitId) && (traitId != femaleOnlyViolentTrait || actor.Gender == 1);
        }

        int participantMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? arousedMood : actor.Mood.Mode;
        rows[firstMoodRow + participantMood] = true;
        rows[firstVirtueRow + actor.Virtue] = true;
        rows[teacherRow] = participantSeat == GameSession.TeacherSeat;
        rows[perceivedTeacherRow] = perceived.Contains(GameSession.TeacherSeat);
        rows[perceivedLoverRow] = perceived.Any(
            actor.HasLover);
        rows[perceivedLoveRow] = perceived.Any(
            perceivedSeat => RelationshipLevel(participantSeat, perceivedSeat, 0) == 0);
        rows[perceivedModerateLoveRow] = perceived.Any(
            perceivedSeat => RelationshipLevel(participantSeat, perceivedSeat, 0) == 1);
        if (request.ActionId == (int)CampusAction.ForceEncounter)
        {
            int forcedRow = _actors[partner].IsPlayer ? initiator ? forcedInitiatorPlayerRow : forcedRecipientPlayerRow : initiator ? forcedInitiatorNpcRow : forcedRecipientNpcRow;
            rows[forcedRow] = true;
        }

        rows[sameGenderRow] = actor.Gender == _actors[partner].Gender;
        rows[crowdRow] = nearby.Count >= crowdSize;
        rows[crowdFlagRow] = nearby.Count(
            nearbySeat => AiActivity(nearbySeat).IsEncounterActive) >= crowdSize;
        rows[specialActivityRow] = nearby.Any(
            nearbySeat => AiActivity(nearbySeat).ObservationMode != CampusObservationMode.None);
        rows[groupActionRow] = request.GroupActionId == groupEncounterAction;
        var weights = new int[EncounterParticipantColumns];
        int total = 0;
        for (int reactionColumn = 0; reactionColumn < weights.Length; reactionColumn++)
        {
            float reactionWeight = _encounterParticipantFactors[0][reactionColumn];
            for (int coefficientRow = 1; coefficientRow < rows.Length; coefficientRow++)
            {
                if (rows[coefficientRow])
                {
                    reactionWeight *= _encounterParticipantFactors[coefficientRow][reactionColumn];
                }
            }

            weights[reactionColumn] = CampusAiMath.RoundWeight(reactionWeight);
            total = unchecked(total + weights[reactionColumn]);
        }
        if (total == 0)
        {
            return null;
        }

        float randomUnit = BitConverter.Int32BitsToSingle(nativeRandomUnitBits);
        float roll = draw() * randomUnit * total;
        float intervalEnd = 0;
        var selected = CampusEncounterReaction.Continue;
        for (int reactionColumn = 0; reactionColumn < weights.Length; reactionColumn++)
        {
            if (weights[reactionColumn] == 0)
            {
                continue;
            }

            float intervalStart = intervalEnd;
            intervalEnd += weights[reactionColumn];
            if (intervalStart <= roll && roll <= intervalEnd)
            {
                selected = (CampusEncounterReaction)reactionColumn;
                break;
            }
        }

        if (!_loadedReactionEffects)
        {
            _loadedReactionEffects = true;
            _reactionRelationships = ReadActivityTable("jg2_01_02_08.lst", relationshipEffectRows, relationshipEffectColumns);
            _reactionMoods = ReadActivityTable("jg2_01_01_07.lst", moodEffectRows, moodEffectColumns);
            _reactionMoodTraits = ReadActivityTable("jg2_00_00_04.lst", moodTraitRows, moodTraitColumns);
        }
        if (_reactionMoods is not null && GetRules() is { } rules)
        {
            int reactionMoodRow = (int)selected;
            rules.ApplyMood(
                _reactionMoods[reactionMoodRow],
                0,
                actor,
                draw);
        }

        return selected;
    }
}
