using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialRules
{
    private const int RecipientVisitedClassroomFactorRow = 83;
    private const int DefaultAmbienceRow = 13;
    private const int MaximumRefusalFactor = 3;
    private const int ManualAttemptFactorThreshold = 3;
    private const int MaximumOrdinalTrait = 4;
    private const int TopRankCount = 3;
    private const int CycleWeekDays = 14;
    private const int MediumCompatibilityMinimum = 400;
    private const int HighCompatibilityMinimum = 700;
    private const int CompatibilityMaximumExclusive = 1000;
    private const float NativeRandomMaximum = 32767f;
    private const int ProbabilityPercent = 100;

    private static readonly int[] MoodRows =
    [
        14,
        15,
        16,
        18,
        17,
        19,
        20,
        21,
        22
    ];

    internal static bool Supports(int action) => action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter;

    internal int Score(int action, Actor initiator, Actor recipient, CampusSocialRelation relation, int refusals, int initiatorPopularityTier, Func<int, bool> acceptedTalk, int pendingInvitationRow, bool hadLunch, bool hadBreak, int? aboutSeat, CampusSocialRelation? aboutRelation, CampusPeriod period, DayOfWeek weekday, int cycleDay, int priorAttempts, CampusSchoolDay? schoolDay, bool highestLove)
    {
        // Response families 589290, 589500 and 589A70 share the same first 27 rows.
        float[][] responseTable = action <= (int)CampusAction.Apologize ? _reassurance : action <= (int)CampusAction.Reprimand ? _suggestions : action <= (int)CampusAction.AskAboutLove ? _about : action <= (int)CampusAction.ChatLewdTopics ? _talk : _invitations;
        int actionColumn = action <= (int)CampusAction.Apologize ? action : action <= (int)CampusAction.Reprimand ? action - (int)CampusAction.EncourageStudy : action <= (int)CampusAction.AskAboutLove ? action - (int)CampusAction.SpreadGoodRumor : action <= (int)CampusAction.ChatLewdTopics ? action - (int)CampusAction.ChatDailyLife : action - (int)CampusAction.StudyTogether;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 : relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        // Absent world state selects row13; the base table value is integer-valued.
        float common = (int)ResponseFactor(baseRow) * ResponseFactor(DefaultAmbienceRow);
        bool forceMood = AdditionalFlag("everyone_in_mood");
        float commonBeforeRecipientMood = common;
        int recipientMoodFactorRow = MoodRows[forceMood ? 6 : recipient.Mood.Mode];
        float recipientMoodFactor = ResponseFactor(recipientMoodFactorRow);
        common = commonBeforeRecipientMood * recipientMoodFactor;

        if (refusals > 0)
        {
            float commonBeforeRefusals = common;
            int refusalFactorRow = 22 + Math.Min(MaximumRefusalFactor, refusals);
            float refusalFactor = ResponseFactor(refusalFactorRow);
            common = commonBeforeRefusals * refusalFactor;
        }

        bool autoPc = GameSession.EffectiveAutoPlayer;

        // 5891D0 is shared by every ordinary response family: its fourth-attempt row
        // depends on total attempts (including accepted/ignored), only for the manual PC.
        if (priorAttempts >= ManualAttemptFactorThreshold && initiator.IsPlayer && !autoPc)
            common *= ResponseFactor(26);

        bool opinion = recipient.Opinion(initiator.Seat, 6);
        float score = common;

        if (opinion)
            score *= ResponseFactor(27);

        if (action <= (int)CampusAction.Apologize)
        {
            float scoreBeforeInitiatorMood = score;
            int initiatorMoodFactorRow = MoodRows[forceMood ? 6 : initiator.Mood.Mode] + 14;
            float initiatorMoodFactor = ResponseFactor(initiatorMoodFactorRow);
            score = scoreBeforeInitiatorMood * initiatorMoodFactor;

            if (recipient.HasTrait(0))
                score *= ResponseFactor(37);

            if (!initiator.IsPlayer || autoPc)
                score *= ResponseFactor(38);

            if (!opinion && recipient.HasOpinion(initiator.Seat) && !recipient.HasEvent(22, null, null, initiator.Seat))
                score *= ResponseFactor(39);
        }
        else if (action <= (int)CampusAction.Reprimand)
        {
            if ((uint)recipient.Virtue <= MaximumOrdinalTrait)
            {
                float scoreBeforeVirtue = score;
                int virtueFactorRow = 28 + recipient.Virtue;
                float virtueFactor = ResponseFactor(virtueFactorRow);
                score = scoreBeforeVirtue * virtueFactor;
            }

            if (initiator.Seat == GameSession.TeacherSeat)
                score *= ResponseFactor(33);

            if (initiatorPopularityTier > TopRankCount)
                score *= ResponseFactor(34);

            if (initiator.HasTrait(21))
                score *= ResponseFactor(35);

            if (initiator.Club != recipient.Club)
                score *= ResponseFactor(38);
            else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
                score *= ResponseFactor(36);
            else if (recipient.AbilityValues[2] > initiator.AbilityValues[2])
                score *= ResponseFactor(37);

            if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
                score *= ResponseFactor(39);

            if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
                score *= ResponseFactor(40);
        }
        else if (action <= (int)CampusAction.AskAboutLove)
        {
            // 589760 checks the respondent's history and their directional relationship to the subject.
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float scoreBeforeAboutSociability = score;
                int aboutSociabilityFactorRow = 28 + recipient.Sociability;
                float aboutSociabilityFactor = ResponseFactor(aboutSociabilityFactorRow);
                score = scoreBeforeAboutSociability * aboutSociabilityFactor;
            }

            if (aboutSeat is { } subject)
            {
                if (recipient.HasEvent(59, null, null, -1, recipient.Seat, subject))
                    score *= ResponseFactor(33);

                if (recipient.HasEvent(60, null, null, -1, recipient.Seat, subject))
                    score *= ResponseFactor(34);

                if (aboutRelation is not null)
                {
                    if (aboutRelation.Dominates(0) || aboutRelation.Dominates(1))
                        score *= ResponseFactor(35);

                    if (aboutRelation.Levels[3] != 2)
                        score *= ResponseFactor(36);
                }
            }
        }
        else if (action <= (int)CampusAction.ChatLewdTopics)
        {
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float scoreBeforeTalkSociability = score;
                int talkSociabilityFactorRow = 28 + recipient.Sociability;
                float talkSociabilityFactor = ResponseFactor(talkSociabilityFactorRow);
                score = scoreBeforeTalkSociability * talkSociabilityFactor;
            }

            if (recipient.HasTrait(22))
                score *= ResponseFactor(33);

            if (recipient.HasTrait(23))
                score *= ResponseFactor(34);

            if (recipient.HasTrait(24))
                score *= ResponseFactor(35);

            if (recipient.HasTrait(14))
                score *= ResponseFactor(36);

            if (recipient.HasTrait(13))
                score *= ResponseFactor(37);

            for (var talkAction = (int)CampusAction.ChatDailyLife; talkAction <= (int)CampusAction.ChatLove; talkAction++)
            {
                if (acceptedTalk(talkAction))
                {
                    float scoreBeforeAcceptedTalk = score;
                    int acceptedTalkFactorRow = 38 + talkAction - (int)CampusAction.ChatDailyLife;
                    float acceptedTalkFactor = ResponseFactor(acceptedTalkFactorRow);
                    score = scoreBeforeAcceptedTalk * acceptedTalkFactor;
                }
            }

            score = acceptedTalk((int)CampusAction.ChatLewdTopics) ? score * ResponseFactor(42) : score;

            if (recipient.HasEvent(62, 1, null, -1, recipient.Seat, initiator.Seat))
                score *= ResponseFactor(43);
        }
        else
        {
            // 589DD0 applies calendar and outfit factors around the common invitation multipliers.
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float scoreBeforeInvitationSociability = score;
                int invitationSociabilityFactorRow = 28 + recipient.Sociability;
                float invitationSociabilityFactor = ResponseFactor(invitationSociabilityFactorRow);
                score = scoreBeforeInvitationSociability * invitationSociabilityFactor;
            }

            bool campusTime = weekday != DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs && !(period == CampusPeriod.BeforeClass && weekday == DayOfWeek.Saturday && cycleDay % CycleWeekDays == 0);

            if (campusTime)
            {
                score *= ResponseFactor(33);

                if (recipient.HasTrait(14))
                    score *= ResponseFactor(34);

                if (recipient.HasTrait(21))
                    score *= ResponseFactor(35);

                if (recipient.Seat == GameSession.TeacherSeat)
                    score *= ResponseFactor(36);

                if (initiator.Seat == GameSession.TeacherSeat && (!initiator.IsPlayer || autoPc))
                    score *= ResponseFactor(37);
            }

            if (pendingInvitationRow >= 0)
                score *= ResponseFactor(pendingInvitationRow);

            if (initiator.Seat == GameSession.TeacherSeat)
            {
                score *= ResponseFactor(40);

                if (initiator.Club == recipient.Club)
                    score *= ResponseFactor(41);
            }

            if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
                score *= ResponseFactor(42);

            if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
                score *= ResponseFactor(43);

            if (initiator.Club != recipient.Club)
                score *= ResponseFactor(45);
            else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
                score *= ResponseFactor(44);

            if (schoolDay?.Ready(recipient.Seat) == false)
                score *= ResponseFactor(46);

            if (recipient.HasTrait(23))
                score *= ResponseFactor(47);
            else if (hadLunch)
                score *= ResponseFactor(48);

            if (recipient.HasTrait(22))
                score *= ResponseFactor(49);

            if (hadBreak)
                score *= ResponseFactor(50);

            if (relation.Counts[0] == 0)
                score *= ResponseFactor(51);

            score = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter ? HomeStudyScore(score, initiator, recipient, relation, highestLove, ResponseFactor) : score;

            if (recipient.Seat == GameSession.TeacherSeat && recipient.Virtue > 2)
                score *= ResponseFactor(70);

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
            {
                int compatibility = recipient.CompatibilityWith(initiator.Seat);

                if (compatibility is >= MediumCompatibilityMinimum and < HighCompatibilityMinimum)
                    score *= ResponseFactor(71);

                if (compatibility is >= HighCompatibilityMinimum and < CompatibilityMaximumExclusive)
                    score *= ResponseFactor(72);

                if (recipient.Virtue > 2 && recipient.Gender == 1 && recipient.CycleRisk(cycleDay) == 2)
                    score *= ResponseFactor(73);
            }

            if (period == CampusPeriod.BeforeClass)
                score *= ResponseFactor(74);

            int recipientOutfit = schoolDay?.Outfit(recipient.Seat) ?? (int)WardrobeSlot.Uniform;

            if (recipientOutfit == (int)WardrobeSlot.Uniform)
                score *= ResponseFactor(75);

            if (campusTime && recipient.HasTrait(30))
                score *= ResponseFactor(76);

            bool isHomeStudy = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter;
            bool lovesInitiator = recipient.HasLover(initiator.Seat);

            if (isHomeStudy && !lovesInitiator)
            {
                if (recipient.Virtue > 2 && Enumerable.Range(0, GameSession.SeatCount).Any(recipient.HasLover))
                    score *= ResponseFactor(77);

                if (recipient.Virtue == 4 && Enumerable.Range(0, GameSession.SeatCount).Any(initiator.HasLover))
                    score *= ResponseFactor(78);
            }

            if (recipient.HasTrait(25) && !lovesInitiator)
                score *= ResponseFactor(79);

            if (recipientOutfit != (int)WardrobeSlot.Uniform)
                score *= ResponseFactor(80);

            if (lovesInitiator)
                score *= ResponseFactor(81);

            bool sameGender = initiator.Gender == recipient.Gender;

            if (isHomeStudy && recipient.Orientation == (sameGender ? 0 : 4))
                score *= ResponseFactor(82);

            // 58A820 reads the recipient's classroom visit, independent of the visible backpack.
            if (period == CampusPeriod.BeforeClass && schoolDay?.HasVisitedClassroom(recipient.Seat) == true)
                score *= ResponseFactor(RecipientVisitedClassroomFactorRow);

            if (isHomeStudy)
            {
                if (sameGender && recipient.Orientation == 1)
                    score *= ResponseFactor(84);

                if (!sameGender && recipient.Orientation == 3)
                    score *= ResponseFactor(85);
            }

            if (campusTime && recipient.IsPlayer && autoPc)
                score *= ResponseFactor(86);
        }

        return CampusAiMath.RoundWeight(score);

        float ResponseFactor(int factorRow) => responseTable[factorRow][actionColumn];
    }

    private static float HomeStudyScore(float score, Actor initiator, Actor recipient, CampusSocialRelation relation, bool highestLove, Func<int, float> responseFactor)
    {
        // 589DD0 uses recipient status, then the initiator's matching conversation history.
        int initiatorSeat = initiator.Seat;
        bool loves = relation.Levels[0] == 0;

        if (!loves && recipient.Status.Events(66).Any(encounterHistoryEvent => encounterHistoryEvent.Payload > 0 && encounterHistoryEvent.Matches(initiatorSeat, recipient.Seat)))
            score *= responseFactor(53);

        int virtue = recipient.Virtue;

        if (virtue == 0)
            score *= responseFactor(65);

        if (virtue is >= 2 and <= MaximumOrdinalTrait && recipient.DaysLovers(initiatorSeat) < (virtue == 4 ? 5 : virtue - 1) && recipient.Status.PairEncounterCount(initiatorSeat) == 0)
        {
            int virtueRow = 65 + virtue;
            score *= responseFactor(virtueRow);
        }

        int virtueGate = virtue switch
        {
            0 when relation.Dominates(3) => 54,
            1 when relation.Dominates(2) || relation.Dominates(3) => 55,
            2 when relation.Levels[0] == 2 && relation.Levels[1] == 2 => 56,
            3 when !recipient.HasLover(initiatorSeat) || !loves => 57,
            4 when !recipient.HasLover(initiatorSeat) || !loves || !highestLove => 58,
            _ => -1
        };

        if (virtueGate >= 0)
            score *= responseFactor(virtueGate);

        if (virtue == 4 &&
            !initiator.Status.Events(5).Any(historyEvent =>
            {
                var recipientSeat = (byte)recipient.Seat;

                return historyEvent.Seats.Contains(recipientSeat);
            }))
            score *= responseFactor(59);

        if (initiator.HasEvent(49, null, 2, -1, recipient.Seat))
            score *= responseFactor(60);

        if (recipient.Status.EncounterAgreement(1, initiatorSeat) is { } outgoingAgreementEarnedFlag)
        {
            int agreementRow = outgoingAgreementEarnedFlag == 0 ? 61 : 62;
            score *= responseFactor(agreementRow);
        }

        if (recipient.Status.EncounterAgreement(0, initiatorSeat) is { } incomingAgreementEarnedFlag)
        {
            int agreementRow = incomingAgreementEarnedFlag == 0 ? 63 : 64;

            return score * responseFactor(agreementRow);
        }

        return score;
    }

    internal bool SupportsActiveCoefficients(int action)
    {
        return action < (int)CampusAction.StudyTogether || Enumerable.Range(27, 60).All(factorRow => factorRow is >= 27 and <= 51 or 70 or >= 74 and <= 76 or >= 79 and <= 81 or 83 or 86 || (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && factorRow is >= 53 and <= 65 or >= 67 and <= 69 or >= 71 and <= 73 or 77 or 78 or 82 or 84 or 85) || _invitations[factorRow][action - (int)CampusAction.StudyTogether] == 1);
    }

    internal bool Ignores(int action, int draw)
    {
        const int contestRow = 52;
        const int firstRequestRow = 53;
        const int specialDoorRow = 65;

        int row = (CampusAction)action switch
        {
            >= CampusAction.Encourage and <= CampusAction.MeetLater => action,
            CampusAction.ContestConversation => contestRow,
            >= CampusAction.RequestMassage and <= CampusAction.LewdReward => firstRequestRow + action - (int)CampusAction.RequestMassage,
            CampusAction.SpecialDoorEncounter => specialDoorRow,
            _ => -1
        };

        if (row < 0)
            return false;

        var ignoreWeight = (int)_deaf[row][0];

        // 6315D0 includes the upper bound of the first candidate's interval.
        return draw * (1f / NativeRandomMaximum) * ProbabilityPercent > ProbabilityPercent - ignoreWeight && ignoreWeight > 0;
    }
}