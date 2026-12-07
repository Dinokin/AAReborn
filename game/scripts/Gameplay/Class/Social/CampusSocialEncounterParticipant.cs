using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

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
        const int loveAxis = 0;
        const int strongestLoveLevel = 0;
        const int moderateLoveLevel = 1;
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
        for (int index = 0; index < perceived.Count; index++)
        {
            int perceivedSeat = perceived[index];
            rows[perceivedTeacherRow] |= perceivedSeat == GameSession.TeacherSeat;
            rows[perceivedLoverRow] = rows[perceivedLoverRow] || actor.HasLover(perceivedSeat);
            if (!rows[perceivedLoveRow] || !rows[perceivedModerateLoveRow])
            {
                int love = RelationshipLevel(participantSeat, perceivedSeat, loveAxis);
                rows[perceivedLoveRow] |= love == strongestLoveLevel;
                rows[perceivedModerateLoveRow] |= love == moderateLoveLevel;
            }
        }

        var forcedParticipants = request.GetForcedParticipants(_playerSeat);
        if (forcedParticipants.Any)
        {
            bool forcedRecipient = initiator ? forcedParticipants.Initiator : forcedParticipants.Recipient;
            int forcedRow = _actors[partner].IsPlayer ? forcedRecipient ? forcedRecipientPlayerRow : forcedInitiatorPlayerRow : forcedRecipient ? forcedRecipientNpcRow : forcedInitiatorNpcRow;
            rows[forcedRow] = true;
        }

        rows[sameGenderRow] = actor.Gender == _actors[partner].Gender;
        rows[crowdRow] = nearby.Count >= crowdSize;
        int activeEncounterCount = 0;
        for (int index = 0; index < nearby.Count; index++)
        {
            var activity = AiActivity(nearby[index]);
            if (activity.IsEncounterActive)
                activeEncounterCount++;

            rows[specialActivityRow] |= activity.ObservationMode != CampusObservationMode.None;
        }

        rows[crowdFlagRow] = activeEncounterCount >= crowdSize;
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

        float roll = CampusRandom.ToUnit(draw()) * total;
        var selected = CampusAiMath.FindWeightedIndex(weights, roll) is { } selectedColumn ? (CampusEncounterReaction)selectedColumn : CampusEncounterReaction.Continue;

        LoadReactionEffects();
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
