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
        int seat,
        CampusEncounterRequest request,
        IReadOnlyList<int> perceived,
        IReadOnlyList<int> nearby,
        Func<int> draw)
    {
        const int traitCount = 39;
        const int femaleOnlyTrait = 18;
        const int everyoneMood = 6;
        const int firstMoodRow = 40;
        const int firstVirtueRow = 49;
        const int teacherRow = 59;
        const int perceivedTeacherRow = 60;
        const int perceivedLoverRow = 66;
        const int perceivedLoveRow = 68;
        const int perceivedLikeRow = 69;
        const int forcedInitiatorNpcRow = 85;
        const int forcedRecipientNpcRow = 86;
        const int forcedInitiatorPlayerRow = 87;
        const int forcedRecipientPlayerRow = 88;
        const int sameGenderRow = 92;
        const int crowdRow = 107;
        const int crowdFlagRow = 118;
        const int specialActivityRow = 119;
        const int groupActionRow = 133;
        const int groupAction = 117;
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

        var actor = _actors[seat];
        bool initiator = seat == request.InitiatorSeat;
        int partner = initiator ? request.RecipientSeat : request.InitiatorSeat;
        var rows = new bool[ReactionCoefficientRows];
        for (int trait = 0; trait < traitCount; trait++)
        {
            rows[1 + trait] = actor.HasTrait(trait) && (trait != femaleOnlyTrait || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? everyoneMood : actor.Mood.Mode;
        rows[firstMoodRow + mood] = true;
        rows[firstVirtueRow + actor.Virtue] = true;
        rows[teacherRow] = seat == ClassSaves.TeacherSeat;
        rows[perceivedTeacherRow] = perceived.Contains(ClassSaves.TeacherSeat);
        rows[perceivedLoverRow] = perceived.Any(
            actor.HasLover);
        rows[perceivedLoveRow] = perceived.Any(
            other => RelationshipLevel(seat, other, 0) == 0);
        rows[perceivedLikeRow] = perceived.Any(
            other => RelationshipLevel(seat, other, 0) == 1);
        if (request.Action == (int)CampusAction.ForceEncounter)
        {
            int forcedRow = _actors[partner].IsPlayer ? initiator ? forcedInitiatorPlayerRow : forcedRecipientPlayerRow : initiator ? forcedInitiatorNpcRow : forcedRecipientNpcRow;
            rows[forcedRow] = true;
        }

        rows[sameGenderRow] = actor.Gender == _actors[partner].Gender;
        rows[crowdRow] = nearby.Count >= crowdSize;
        rows[crowdFlagRow] = nearby.Count(
            other => AiActivity(other).F79) >= crowdSize;
        rows[specialActivityRow] = nearby.Any(
            other => AiActivity(other).Activity64 != -1);
        rows[groupActionRow] = request.GroupAction == groupAction;
        var weights = new int[EncounterParticipantColumns];
        int total = 0;
        for (int column = 0; column < weights.Length; column++)
        {
            float value = _encounterParticipantFactors[0][column];
            for (int row = 1; row < rows.Length; row++)
            {
                if (rows[row])
                {
                    value *= _encounterParticipantFactors[row][column];
                }
            }

            weights[column] = CampusAiMath.RoundWeight(value);
            total = unchecked(total + weights[column]);
        }
        if (total == 0)
        {
            return null;
        }

        float randomUnit = BitConverter.Int32BitsToSingle(nativeRandomUnitBits);
        float roll = draw() * randomUnit * total;
        float end = 0;
        var selected = CampusEncounterReaction.Continue;
        for (int column = 0; column < weights.Length; column++)
        {
            if (weights[column] == 0)
            {
                continue;
            }

            float start = end;
            end += weights[column];
            if (start <= roll && roll <= end)
            {
                selected = (CampusEncounterReaction)column;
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
            int row = (int)selected;
            rules.ApplyMood(
                _reactionMoods[row],
                0,
                actor,
                draw);
        }

        return selected;
    }
}
