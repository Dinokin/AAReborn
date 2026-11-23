using System.Globalization;
using System.Text;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialRules
{
    private const string Pack = "jg2p00_00_00";
    private const int MoodAxisCount = 9;
    private const int ReassuranceRows = 40;
    private const int SuggestionRows = 41;
    private const int AboutResponseRows = 37;
    private const int TalkResponseRows = 44;
    private const int OrdinaryResponseColumns = 5;
    private const int InvitationRows = 87;
    private const int InvitationColumns = 13;
    private const int RecipientVisitedClassroomFactorRow = 83;
    private const int DeafResponseRows = 66;
    private const int RelationshipRows = 186;
    private const int AboutRelationshipRows = 139;
    private const int ManualPlayerAboutRelationshipOffset = 7;
    private const int RelationshipColumns = 8;
    private const int OrdinaryMoodRows = 191;
    private const int OrdinaryMoodColumns = 18;
    private const int AboutMoodRows = 134;
    private const int ManualPlayerAboutMoodOffset = 8;
    private const int SexPartnerQuestionRelationshipAcceptedRow = 93;
    private const int SexPartnerQuestionRelationshipRefusedRow = 102;
    private const int SexPartnerQuestionMoodAcceptedRow = 88;
    private const int SexPartnerQuestionMoodRefusedRow = 97;
    private const int SexPartnerQuestionNonloverGroup = 3;
    private const int SexPartnerQuestionNeutralGroup = 6;
    private const int SpecialMoodRows = 27;
    private const int TrainingMoodRows = 62;
    private const int TraitRows = 40;
    private const int TraitColumns = 2;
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
    private const int PardonEffectRow = 184;
    private const int RepeatedEffectRow = 185;
    private const float RelationshipShareDenominator = 21f;
    private const float RelationshipTransfer = 0.8f;
    private const int BacklogTokenMinimum = 21;
    private const int AutomaticBacklogScale = 10;
    private const int ManualBacklogScale = 2;
    private const int BestTrainingOutcome = 3;
    private const float TrainingMinimumAverage = 0.1f;
    private const float TrainingMaximumAverage = 37.1f;
    private const float TrainingFirstAverageBoundary = 10f;
    private const float TrainingSecondAverageBoundary = 26.1f;
    private const float TrainingThirdAverageBoundary = 30.1f;
    private const int TrainingTicketCount = 100;
    private const int RelationshipMoodThreshold = 30;
    private const int LoveThresholdMoodRow = 13;
    private const int LikeThresholdMoodRow = 14;
    private const int HateThresholdMoodRow = 15;
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private static readonly int[] MoodTraits = [9, 10, 11, 18, 12, 17, 13, 14, 15];
    private static readonly int[] MoodTraitRows = [10, 11, 12, 19, 13, 18, 14, 15, 16];
    private static readonly int[] TrainingMoodWeights = [35, 20, 25, 10, 5, 0, 15, 40, 30];
    private static readonly int[] TrainingGain = [-4, 2, 4, 6];
    private static readonly int[] MixedClubGain = [-1, 0, 1, 2];

    private readonly float[][] _reassurance;
    private readonly float[][] _suggestions;
    private readonly float[][] _about;
    private readonly float[][] _talk;
    private readonly float[][] _invitations;
    private readonly float[][] _deaf;
    private readonly float[][] _relationship;
    private readonly float[][] _aboutInitiatorRelationship;
    private readonly float[][] _aboutRecipientRelationship;
    private readonly float[][] _mood;
    private readonly float[][] _aboutInitiatorMood;
    private readonly float[][] _aboutRecipientMood;
    private readonly float[][] _specialMood;
    private readonly float[][] _trainingMood;
    private readonly float[][] _traits;
    private readonly Action<Actor, Actor> _refreshRelationshipOpinions;
    private readonly Func<AauModuleRuntime?> _getModules;

    private CampusSocialRules(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions, Func<AauModuleRuntime?> getModules)
    {
        _refreshRelationshipOpinions = refreshRelationshipOpinions;
        _getModules = getModules;
        _reassurance = ReadTable(
            read,
            "jg2_01_00_00.lst",
            ReassuranceRows,
            OrdinaryResponseColumns,
            skipIndex: true);
        _suggestions = ReadTable(
            read,
            "jg2_01_00_01.lst",
            SuggestionRows,
            OrdinaryResponseColumns,
            skipIndex: true);
        _about = ReadTable(
            read,
            "jg2_01_00_02.lst",
            AboutResponseRows,
            OrdinaryResponseColumns,
            skipIndex: true);
        _talk = ReadTable(
            read,
            "jg2_01_00_03.lst",
            TalkResponseRows,
            OrdinaryResponseColumns,
            skipIndex: true);
        _invitations = ReadTable(
            read,
            "jg2_01_00_04.lst",
            InvitationRows,
            InvitationColumns,
            skipIndex: true);
        _deaf = ReadTable(
            read,
            "jg2_01_00_13.lst",
            DeafResponseRows,
            1,
            skipIndex: true);
        _relationship = ReadTable(
            read,
            "jg2_01_02_00.lst",
            RelationshipRows,
            RelationshipColumns);
        _aboutInitiatorRelationship = ReadTable(
            read,
            "jg2_01_02_02.lst",
            AboutRelationshipRows,
            RelationshipColumns);
        _aboutRecipientRelationship = ReadTable(
            read,
            "jg2_01_02_01.lst",
            AboutRelationshipRows,
            RelationshipColumns);
        _mood = ReadTable(
            read,
            "jg2_01_01_00.lst",
            OrdinaryMoodRows,
            OrdinaryMoodColumns);
        _aboutInitiatorMood = ReadTable(
            read,
            "jg2_01_01_02.lst",
            AboutMoodRows,
            MoodAxisCount);
        _aboutRecipientMood = ReadTable(
            read,
            "jg2_01_01_01.lst",
            AboutMoodRows,
            MoodAxisCount);
        _specialMood = ReadTable(
            read,
            "jg2_01_01_06.lst",
            SpecialMoodRows,
            MoodAxisCount);
        _trainingMood = ReadTable(
            read,
            "jg2_01_01_03.lst",
            TrainingMoodRows,
            MoodAxisCount);
        _traits = ReadTable(
            read,
            "jg2_00_00_04.lst",
            TraitRows,
            TraitColumns);
    }

    internal static bool Supports(int action)
    {
        return action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter;
    }

    internal static CampusSocialRules? Load(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions, Func<AauModuleRuntime?> getModules)
    {
        try
        {
            return new(
                read,
                refreshRelationshipOpinions,
                getModules);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string loadWarning = $"Could not load the original campus social tables. {error.Message}";
            Godot.GD.PushWarning(loadWarning);

            return null;
        }
    }

    internal int Score(
        int action,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        int refusals,
        int initiatorPopularityTier,
        Func<int, bool> acceptedTalk,
        int pendingInvitationRow,
        bool hadLunch,
        bool hadBreak,
        int? aboutSeat,
        CampusSocialRelation? aboutRelation,
        CampusPeriod period = CampusPeriod.Home,
        DayOfWeek weekday = DayOfWeek.Monday,
        int cycleDay = 1,
        int priorAttempts = 0,
        CampusSchoolDay? schoolDay = null,
        bool highestLove = false)
    {
        // Response families 589290, 589500 and 589A70 share the same first 27 rows.
        var responseTable = action <= (int)CampusAction.Apologize ? _reassurance : action <= (int)CampusAction.Reprimand ? _suggestions : action <= (int)CampusAction.AskAboutLove ? _about :
            action <= (int)CampusAction.ChatLewdTopics ? _talk : _invitations;
        int actionColumn = action <= (int)CampusAction.Apologize ? action : action <= (int)CampusAction.Reprimand ? action - (int)CampusAction.EncourageStudy : action <= (int)CampusAction.AskAboutLove ? action - (int)CampusAction.SpreadGoodRumor :
            action <= (int)CampusAction.ChatLewdTopics ? action - (int)CampusAction.ChatDailyLife : action - (int)CampusAction.StudyTogether;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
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
        {
            common *= ResponseFactor(26);
        }

        bool opinion = recipient.Opinion(initiator.Seat, 6);
        float score = common;
        if (opinion)
        {
            score *= ResponseFactor(27);
        }

        if (action <= (int)CampusAction.Apologize)
        {
            float scoreBeforeInitiatorMood = score;
            int initiatorMoodFactorRow = MoodRows[forceMood ? 6 : initiator.Mood.Mode] + 14;
            float initiatorMoodFactor = ResponseFactor(initiatorMoodFactorRow);
            score = scoreBeforeInitiatorMood * initiatorMoodFactor;
            if (recipient.HasTrait(0))
            {
                score *= ResponseFactor(37);
            }

            if (!initiator.IsPlayer || autoPc)
            {
                score *= ResponseFactor(38);
            }

            if (!opinion && recipient.HasOpinion(initiator.Seat) && !recipient.HasEvent(
                22,
                null,
                null,
                initiator.Seat))
            {
                score *= ResponseFactor(39);
            }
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
            {
                score *= ResponseFactor(33);
            }

            if (initiatorPopularityTier > TopRankCount)
            {
                score *= ResponseFactor(34);
            }

            if (initiator.HasTrait(21))
            {
                score *= ResponseFactor(35);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= ResponseFactor(38);
            }
            else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
            {
                score *= ResponseFactor(36);
            }
            else if (recipient.AbilityValues[2] > initiator.AbilityValues[2])
            {
                score *= ResponseFactor(37);
            }

            if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
            {
                score *= ResponseFactor(39);
            }

            if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
            {
                score *= ResponseFactor(40);
            }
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
                if (recipient.HasEvent(
                    59,
                    null,
                    null,
                    -1,
                    recipient.Seat,
                    subject))
                {
                    score *= ResponseFactor(33);
                }

                if (recipient.HasEvent(
                    60,
                    null,
                    null,
                    -1,
                    recipient.Seat,
                    subject))
                {
                    score *= ResponseFactor(34);
                }

                if (aboutRelation is not null)
                {
                    if (aboutRelation.Dominates(0) || aboutRelation.Dominates(1))
                    {
                        score *= ResponseFactor(35);
                    }

                    if (aboutRelation.Levels[3] != 2)
                    {
                        score *= ResponseFactor(36);
                    }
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
            {
                score *= ResponseFactor(33);
            }

            if (recipient.HasTrait(23))
            {
                score *= ResponseFactor(34);
            }

            if (recipient.HasTrait(24))
            {
                score *= ResponseFactor(35);
            }

            if (recipient.HasTrait(14))
            {
                score *= ResponseFactor(36);
            }

            if (recipient.HasTrait(13))
            {
                score *= ResponseFactor(37);
            }

            for (int talkAction = (int)CampusAction.ChatDailyLife; talkAction <= (int)CampusAction.ChatLove; talkAction++)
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
            if (recipient.HasEvent(
                62,
                1,
                null,
                -1,
                recipient.Seat,
                initiator.Seat))
            {
                score *= ResponseFactor(43);
            }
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

            bool campusTime = weekday != DayOfWeek.Sunday &&
                period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                !(period == CampusPeriod.BeforeClass && weekday == DayOfWeek.Saturday && cycleDay % CycleWeekDays == 0);
            if (campusTime)
            {
                score *= ResponseFactor(33);
                if (recipient.HasTrait(14))
                {
                    score *= ResponseFactor(34);
                }

                if (recipient.HasTrait(21))
                {
                    score *= ResponseFactor(35);
                }

                if (recipient.Seat == GameSession.TeacherSeat)
                {
                    score *= ResponseFactor(36);
                }

                if (initiator.Seat == GameSession.TeacherSeat && (!initiator.IsPlayer || autoPc))
                {
                    score *= ResponseFactor(37);
                }
            }
            if (pendingInvitationRow >= 0)
            {
                score *= ResponseFactor(pendingInvitationRow);
            }

            if (initiator.Seat == GameSession.TeacherSeat)
            {
                score *= ResponseFactor(40);
                if (initiator.Club == recipient.Club)
                {
                    score *= ResponseFactor(41);
                }
            }
            if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
            {
                score *= ResponseFactor(42);
            }

            if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
            {
                score *= ResponseFactor(43);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= ResponseFactor(45);
            }
            else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
            {
                score *= ResponseFactor(44);
            }

            if (schoolDay?.Ready(recipient.Seat) == false)
            {
                score *= ResponseFactor(46);
            }

            if (recipient.HasTrait(23))
            {
                score *= ResponseFactor(47);
            }
            else if (hadLunch)
            {
                score *= ResponseFactor(48);
            }

            if (recipient.HasTrait(22))
            {
                score *= ResponseFactor(49);
            }

            if (hadBreak)
            {
                score *= ResponseFactor(50);
            }

            if (relation.Counts[0] == 0)
            {
                score *= ResponseFactor(51);
            }

            score = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter ? HomeStudyScore(
                score,
                initiator,
                recipient,
                relation,
                highestLove,
                ResponseFactor) : score;
            if (recipient.Seat == GameSession.TeacherSeat && recipient.Virtue > 2)
            {
                score *= ResponseFactor(70);
            }

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
            {
                int compatibility = recipient.CompatibilityWith(initiator.Seat);
                if (compatibility is >= MediumCompatibilityMinimum and < HighCompatibilityMinimum)
                {
                    score *= ResponseFactor(71);
                }

                if (compatibility is >= HighCompatibilityMinimum and < CompatibilityMaximumExclusive)
                {
                    score *= ResponseFactor(72);
                }

                if (recipient.Virtue > 2 && recipient.Gender == 1 && recipient.CycleRisk(cycleDay) == 2)
                {
                    score *= ResponseFactor(73);
                }
            }
            if (period == CampusPeriod.BeforeClass)
            {
                score *= ResponseFactor(74);
            }

            int recipientOutfit = schoolDay?.Outfit(recipient.Seat) ?? (int)WardrobeSlot.Uniform;
            if (recipientOutfit == (int)WardrobeSlot.Uniform)
            {
                score *= ResponseFactor(75);
            }

            if (campusTime && recipient.HasTrait(30))
            {
                score *= ResponseFactor(76);
            }

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && !recipient.HasLover(initiator.Seat))
            {
                if (recipient.Virtue > 2 && Enumerable.Range(0, GameSession.SeatCount).Any(
                    recipient.HasLover))
                {
                    score *= ResponseFactor(77);
                }

                if (recipient.Virtue == 4 && Enumerable.Range(0, GameSession.SeatCount).Any(
                    initiator.HasLover))
                {
                    score *= ResponseFactor(78);
                }
            }
            if (recipient.HasTrait(25) && !recipient.HasLover(initiator.Seat))
            {
                score *= ResponseFactor(79);
            }

            if (recipientOutfit != (int)WardrobeSlot.Uniform)
            {
                score *= ResponseFactor(80);
            }

            if (recipient.HasLover(initiator.Seat))
            {
                score *= ResponseFactor(81);
            }

            bool isHomeStudy = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter;
            bool sameGender = initiator.Gender == recipient.Gender;
            if (isHomeStudy && recipient.Orientation == (sameGender ? 0 : 4))
                score *= ResponseFactor(82);

            // 58A820 reads the recipient's classroom visit, independent of the visible backpack.
            if (period == CampusPeriod.BeforeClass && schoolDay?.HasVisitedClassroom(recipient.Seat) == true)
                score *= ResponseFactor(RecipientVisitedClassroomFactorRow);

            if (isHomeStudy)
            {
                if (sameGender && recipient.Orientation == 1)
                {
                    score *= ResponseFactor(84);
                }

                if (!sameGender && recipient.Orientation == 3)
                {
                    score *= ResponseFactor(85);
                }
            }
            if (campusTime && recipient.IsPlayer && autoPc)
            {
                score *= ResponseFactor(86);
            }
        }

        return CampusAiMath.RoundWeight(score);

        float ResponseFactor(int factorRow)
        {
            return responseTable[factorRow][actionColumn];
        }
    }

    private static float HomeStudyScore(
        float score,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        bool highestLove,
        Func<int, float> responseFactor)
    {
        // 589DD0 uses recipient status, then the initiator's matching conversation history.
        int initiatorSeat = initiator.Seat;
        bool loves = relation.Levels[0] == 0;
        if (!loves && recipient.Events(66).Any(
            encounterHistoryEvent => encounterHistoryEvent.Payload > 0 && encounterHistoryEvent.Matches(initiatorSeat, recipient.Seat)))
        {
            score *= responseFactor(53);
        }

        int virtue = recipient.Virtue;
        if (virtue == 0)
        {
            score *= responseFactor(65);
        }

        if (virtue is >= 2 and <= MaximumOrdinalTrait && recipient.DaysLovers(initiatorSeat) < (virtue == 4 ? 5 : virtue - 1) &&
            recipient.Status.PairEncounterCount(initiatorSeat) == 0)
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
            _ => -1,
        };
        if (virtueGate >= 0)
        {
            score *= responseFactor(virtueGate);
        }

        if (virtue == 4 && !initiator.Events(5).Any(
            historyEvent =>
            {
                byte recipientSeat = (byte)recipient.Seat;

                return historyEvent.Seats.Contains(recipientSeat);
            }))
        {
            score *= responseFactor(59);
        }

        if (initiator.HasEvent(
            49,
            null,
            2,
            -1,
            recipient.Seat))
        {
            score *= responseFactor(60);
        }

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
        return action < (int)CampusAction.StudyTogether ||
        Enumerable.Range(27, 60).All(
            factorRow =>
            factorRow is >= 27 and <= 51 or 70 or >= 74 and <= 76 or >= 79 and <= 81 or 83 or 86 ||
            action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && factorRow is >= 53 and <= 65 or >= 67 and <= 69 or >= 71 and <= 73 or 77 or 78 or 82 or 84 or 85 ||
            _invitations[factorRow][action - (int)CampusAction.StudyTogether] == 1);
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

        int ignoreWeight = (int)_deaf[row][0];

        // 6315D0 includes the upper bound of the first candidate's interval.
        return draw * (1f / NativeRandomMaximum) * ProbabilityPercent > ProbabilityPercent - ignoreWeight && ignoreWeight > 0;
    }

    internal static int EffectRow(
        int action,
        int response,
        bool repeatedRefusal,
        CampusSocialRelation relation,
        bool hadLunch = false,
        bool campusTime = false)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return PardonEffectRow;
        }

        if (repeatedRefusal)
        {
            return RepeatedEffectRow;
        }

        bool neutral = relation.Levels[0] == 2 && relation.Levels[1] == 2;

        return action switch
        {
            (int)CampusAction.Encourage or (int)CampusAction.Calm => response == (int)CampusResponse.Accepted ? 0 : 1,
            (int)CampusAction.Praise => response == (int)CampusResponse.Accepted ? 2 : 3,
            (int)CampusAction.Grumble => response == (int)CampusResponse.Accepted ? 4 : 5,
            (int)CampusAction.Apologize => response == (int)CampusResponse.Accepted ? 6 : 7,
            >= (int)CampusAction.EncourageStudy and <= (int)CampusAction.Reprimand => response == (int)CampusResponse.Accepted ? 8 : neutral ? 9 : 10,
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => response == (int)CampusResponse.Accepted ? -1 : neutral ? 11 : 12,
            (int)CampusAction.StudyTogether or (int)CampusAction.DoSports or (int)CampusAction.DoClubActivity or (int)CampusAction.Massage or (int)CampusAction.TakeRest => response == (int)CampusResponse.Accepted ? -1 : neutral ? 13 : 14,
            (int)CampusAction.GoToClass or (int)CampusAction.GoHome => response == (int)CampusResponse.Accepted ? relation.Levels[0] == 0 ? 19 : 18 : neutral ? 20 : 21,
            (int)CampusAction.HaveLunch => response == (int)CampusResponse.Accepted ? -1 : neutral ? 15 : hadLunch ? 17 : 16,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke => response == (int)CampusResponse.Accepted ? -1 : neutral ? 22 : campusTime ? 24 : 23,
            (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter => response == (int)CampusResponse.Accepted ? -1 : neutral ? 25 : relation.Levels[0] == 0 ? 26 : 27,
            _ => -1,
        };
    }

    internal void ApplyAboutRelationship(
        int action,
        int response,
        bool initiatorOwns,
        bool aboutIsInitiator,
        Actor relationshipOwner,
        Actor relationshipTarget,
        Actor subject,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return;
        }

        int relationshipEffectRow;
        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
            {
                return;
            }
            int questionRelationOffset = SexPartnerQuestionAboutOffset(
                initiatorOwns,
                relationshipOwner,
                relationshipTarget,
                relation,
                toSubject);
            relationshipEffectRow = (response == (int)CampusResponse.Refused ? SexPartnerQuestionRelationshipRefusedRow : SexPartnerQuestionRelationshipAcceptedRow) + questionRelationOffset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            relationshipEffectRow = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * AboutRelationshipCategory(relation) + AboutRelationshipCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            relationshipEffectRow = aboutIsInitiator ? (IsNeutral(relation) ? 84 : 85) : (IsNeutral(relation) ? 77 : 78);
        }
        else if (aboutIsInitiator)
        {
            relationshipEffectRow = relation.Levels[0] == 0 ? (toSubject is null ? 82 : 79) : 83;
        }
        else
        {
            relationshipEffectRow = relation.Levels[0] == 0 ? RelationshipAboutBand(toSubject) : 76;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator &&
            (initiatorOwns ? relationshipTarget.IsPlayer : relationshipOwner.IsPlayer) && !GameSession.EffectiveAutoPlayer;
        if (manualPlayerSelfQuestion)
        {
            relationshipEffectRow += ManualPlayerAboutRelationshipOffset;
        }

        // 544A40 switches both the table and its directed owner by activity byte 19.
        var relationshipEffects = (initiatorOwns ? _aboutInitiatorRelationship : _aboutRecipientRelationship)[relationshipEffectRow];
        ApplyBlock(
            0,
            relationshipTarget,
            relation,
            backlog: true);
        if (!aboutIsInitiator && toSubject is not null)
        {
            ApplyBlock(
                4,
                subject,
                toSubject,
                backlog: false);
        }

        void ApplyBlock(
            int blockColumn,
            Actor contact,
            CampusSocialRelation targetRelation,
            bool backlog)
        {
            int[] points = [(int)relationshipEffects[blockColumn], (int)relationshipEffects[blockColumn + 1], (int)relationshipEffects[blockColumn + 2], (int)relationshipEffects[blockColumn + 3]];
            if (points.Sum() != 0)
            {
                ApplyRelationshipValues(
                    points,
                    relationshipOwner,
                    contact,
                    targetRelation,
                    draw,
                    backlog,
                    thresholdMood: false,
                    requireTransformedSum: false);
            }
        }
    }

    internal void ApplyAboutMood(
        int action,
        int response,
        bool initiatorOwns,
        bool aboutIsInitiator,
        Actor moodOwner,
        Actor sourceActor,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return;
        }

        int moodEffectRow;
        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
            {
                return;
            }
            int questionRelationOffset = SexPartnerQuestionAboutOffset(
                initiatorOwns,
                moodOwner,
                sourceActor,
                relation,
                toSubject);
            moodEffectRow = (response == (int)CampusResponse.Refused ? SexPartnerQuestionMoodRefusedRow : SexPartnerQuestionMoodAcceptedRow) + questionRelationOffset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            moodEffectRow = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * AboutRelationshipCategory(relation) + AboutRelationshipCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            moodEffectRow = IsNeutral(relation) ? 78 : 79;
        }
        else if (relation.Levels[0] != 0)
        {
            moodEffectRow = 77;
        }
        else if (aboutIsInitiator)
        {
            moodEffectRow = moodOwner.HasLover(sourceActor.Seat) ? 73 : 72;
        }
        else
        {
            moodEffectRow = toSubject?.Levels[0] == 0 ? 73 : !IsNeutral(toSubject) ? 74 : toSubject?.Levels[3] == 2 ? 76 : 75;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator &&
            (initiatorOwns ? sourceActor.IsPlayer : moodOwner.IsPlayer) && !GameSession.EffectiveAutoPlayer;
        if (manualPlayerSelfQuestion)
        {
            moodEffectRow += ManualPlayerAboutMoodOffset;
        }

        float[][] table = _aboutRecipientMood;
        if (initiatorOwns)
        {
            table = _aboutInitiatorMood;
        }

        ApplyMood(
            table[moodEffectRow],
            0,
            moodOwner,
            draw,
            sourceActor);
    }

    private static int SexPartnerQuestionAboutOffset(
        bool initiatorOwns,
        Actor relationshipOwner,
        Actor relationshipTarget,
        CampusSocialRelation relation,
        CampusSocialRelation toSubject)
    {
        bool recipientLover = initiatorOwns ? relationshipTarget.HasLover(relationshipOwner.Seat) : relationshipOwner.HasLover(relationshipTarget.Seat);
        int group = recipientLover ? 0 : relation.Levels[0] == 2 ? SexPartnerQuestionNeutralGroup : SexPartnerQuestionNonloverGroup;

        return group + toSubject.Levels[0];
    }

    private static int AboutRelationshipCategory(CampusSocialRelation? relation)
    {
        return relation?.Levels[0] == 0 ? 0 :
        IsNeutral(relation) ? 2 : 1;
    }

    private static int RelationshipAboutBand(CampusSocialRelation? relation)
    {
        return relation is null ? 75 :
        relation.Levels[0] == 0 ? 72 : !IsNeutral(relation) ? 73 : relation.Levels[3] != 2 ? 74 : 75;
    }

    private static bool IsNeutral(CampusSocialRelation? relation)
    {
        return relation is null ||
        relation.Levels[0] == 2 && relation.Levels[1] == 2;
    }

    internal bool ApplyRelationship(
        int relationshipEffectRow,
        int block,
        Actor relationshipOwner,
        Actor relationshipTarget,
        CampusSocialRelation relation,
        Func<int> draw)
    {
        var relationshipEffects = _relationship[relationshipEffectRow];

        ReadOnlySpan<int> points = [(int)relationshipEffects[block], (int)relationshipEffects[block + 1], (int)relationshipEffects[block + 2], (int)relationshipEffects[block + 3]];

        return ApplyRelationshipValues(
            points,
            relationshipOwner,
            relationshipTarget,
            relation,
            draw);
    }

    internal bool ApplyRelationshipValues(
        ReadOnlySpan<int> points,
        Actor relationshipOwner,
        Actor relationshipTarget,
        CampusSocialRelation relation,
        Func<int> draw,
        bool backlog = true,
        bool thresholdMood = true,
        bool requireTransformedSum = true)
    {
        int love = points[0];
        int like = points[1];
        int dislike = points[2];
        int hate = points[3];
        bool sameGender = relationshipOwner.Gender == relationshipTarget.Gender;
        if (relationshipOwner.HasTrait(0) && relation.Dominates(0))
        {
            love = Multiply(love, _traits[1][0]);
        }

        if (relationshipOwner.HasTrait(1) && relation.Dominates(1))
        {
            like = Multiply(like, _traits[2][0]);
        }

        int badWith = relationshipTarget.Gender == 0 ? 2 : 3;
        if (relationshipOwner.HasTrait(badWith))
        {
            int loveBeforeGenderTrait = love;
            float loveGenderTraitScale = _traits[badWith + 1][1];
            love = Multiply(loveBeforeGenderTrait, loveGenderTraitScale);
            int likeBeforeGenderTrait = like;
            float likeGenderTraitScale = _traits[badWith + 1][1];
            like = Multiply(likeBeforeGenderTrait, likeGenderTraitScale);
            int dislikeBeforeGenderTrait = dislike;
            float dislikeGenderTraitScale = _traits[badWith + 1][0];
            dislike = Multiply(dislikeBeforeGenderTrait, dislikeGenderTraitScale);
            int hateBeforeGenderTrait = hate;
            float hateGenderTraitScale = _traits[badWith + 1][0];
            hate = Multiply(hateBeforeGenderTrait, hateGenderTraitScale);
        }
        if (relationshipTarget.HasTrait(4))
        {
            if (sameGender)
            {
                dislike = Multiply(dislike, _traits[5][1]);
                hate = Multiply(hate, _traits[5][1]);
            }
            else
            {
                love = Multiply(love, _traits[5][0]);
                like = Multiply(like, _traits[5][0]);
            }
        }
        if (relationshipOwner.HasTrait(5))
        {
            float unclampedLoveShare = relation.Counts[0] * (1f / RelationshipShareDenominator);
            float loveShare = Math.Clamp(unclampedLoveShare, 0, 1);
            float unclampedHateShare = relation.Counts[3] * (1f / RelationshipShareDenominator);
            float hateShare = Math.Clamp(unclampedHateShare, 0, 1);
            float loveTransfer = hateShare * RelationshipTransfer;
            float hateTransfer = loveShare * -RelationshipTransfer + RelationshipTransfer;
            int oldLove = love;
            love += Multiply(hate, loveTransfer);
            hate += Multiply(oldLove, hateTransfer);
        }
        if (sameGender && relationshipTarget.HasTrait(6))
        {
            love = Multiply(love, _traits[7][0]);
            like = Multiply(like, _traits[7][0]);
        }
        if (relationshipOwner.HasTrait(7))
        {
            love = Multiply(love, _traits[8][0]);
            like = Multiply(like, _traits[8][0]);
            dislike = Multiply(dislike, _traits[8][0]);
            hate = Multiply(hate, _traits[8][0]);
        }
        if (relationshipOwner.HasTrait(17))
        {
            dislike = Multiply(dislike, _traits[18][1]);
            hate = Multiply(hate, _traits[18][1]);
        }
        // 546020 checks the literal card byte 0x6F1, independently of community trait names.
        if (relationshipTarget.HasTrait(38))
        {
            love = Multiply(love, _traits[39][0]);
            like = Multiply(like, _traits[39][0]);
        }

        string ratePrefix = relationshipOwner.IsPlayer ? "pc_to_npc" : relationshipTarget.IsPlayer ? "npc_to_pc" : "npc_to_npc";
        string positiveRelationshipRateKey = ratePrefix + "_love";
        int? positiveRate = AdditionalRate(positiveRelationshipRateKey);
        string negativeRelationshipRateKey = ratePrefix + "_hate";
        int? negativeRate = AdditionalRate(negativeRelationshipRateKey);
        love *= positiveRate ?? 1;
        like *= positiveRate ?? 1;
        dislike *= negativeRate ?? 1;
        hate *= negativeRate ?? 1;

        (love, like) = (relationshipOwner.Orientation, sameGender) switch
        {
            (0, true) or (4, false) => (0, like),
            (0, false) or (4, true) => (love, 0),
            (1, true) or (3, false) => (love >> 1, like),
            (1, false) or (3, true) => (love, like >> 1),
            _ => (love, like),
        };
        if (backlog && relation.TokenCount < BacklogTokenMinimum)
        {
            int scale = !relationshipOwner.IsPlayer && !relationshipTarget.IsPlayer || GameSession.EffectiveAutoPlayer ? AutomaticBacklogScale : ManualBacklogScale;
            if (!positiveRate.HasValue)
            {
                love *= scale;
                like *= scale;
            }
            if (!negativeRate.HasValue)
            {
                dislike *= scale / 2;
                hate *= scale / 2;
            }
        }
        if (requireTransformedSum && love + like + dislike + hate == 0)
        {
            return false;
        }

        if (thresholdMood)
        {
            if (love >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    LoveThresholdMoodRow,
                    relationshipOwner,
                    draw,
                    relationshipTarget);
            }

            if (like >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    LikeThresholdMoodRow,
                    relationshipOwner,
                    draw,
                    relationshipTarget);
            }

            if (hate >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    HateThresholdMoodRow,
                    relationshipOwner,
                    draw,
                    relationshipTarget);
            }
        }

        Span<int> transformedPoints = [love, like, dislike, hate];
        if (_getModules() is { } modules && modules.HasSubscribers(AauEventId.RelationshipPointsChanged))
        {
            var change = new AauRelationshipChange(relationshipTarget.Seat, transformedPoints.ToArray());
            modules.Dispatch(new(AauEventId.RelationshipPointsChanged, relationshipOwner.Seat)
            {
                Relationship = change,
                Draw = draw
            });
            change.Points.CopyTo(transformedPoints);
        }

        relation.Apply(
            transformedPoints,
            draw,
            () => relationshipOwner.RecordEvent(70, 0, relationshipTarget.Seat));
        _refreshRelationshipOpinions(relationshipOwner, relationshipTarget);

        return true;
    }

    internal bool ApplyMood(
        int moodEffectRow,
        int block,
        Actor moodOwner,
        Func<int> draw,
        Actor? sourceActor = null)
    {
        float[] moodEffects = _mood[moodEffectRow];

        return ApplyMood(
            moodEffects,
            block,
            moodOwner,
            draw,
            sourceActor);
    }

    internal void ApplySpecialMood(
        int specialMoodRow,
        Actor moodOwner,
        Func<int> draw,
        Actor? sourceActor = null)
    {
        float[] moodEffects = _specialMood[specialMoodRow];
        ApplyMood(
            moodEffects,
            0,
            moodOwner,
            draw,
            sourceActor);
    }

    internal void ApplyTrainingMood(int activityMoodRow, Actor moodOwner, Func<int> draw)
    {
        ApplyMood(
            _trainingMood[activityMoodRow],
            0,
            moodOwner,
            draw);
    }

    internal int CompleteTraining(
        int trainingKind,
        int clubCategory,
        Actor actor,
        Func<int> draw)
    {
        // 569370 reads current mood tokens, runs 56A680's outcome lottery, then dispatches 56A880.
        float average = actor.Mood.CurrentAverage(TrainingMoodWeights);
        int outcomeTier = actor.IsPlayer && AdditionalFlag("max_training_bonus") ? BestTrainingOutcome : PickActivityOutcomeTier(
            average,
            draw);
        ApplyTrainingGains(
            trainingKind,
            clubCategory,
            outcomeTier,
            actor);
        int trainingMoodRow = 58 + outcomeTier;
        ApplyTrainingMood(
            trainingMoodRow,
            actor,
            draw);

        return outcomeTier;
    }

    internal static void ApplyTrainingGains(
        int trainingKind,
        int clubCategory,
        int outcomeTier,
        Actor actor)
    {
        int gain = TrainingGain[outcomeTier];
        var (intelligence, strength) = (trainingKind, clubCategory) switch
        {
            (0, _) or (2, 5 or 6) => (gain, -2),
            (1, _) or (2, < 5) => (-2, gain),
            _ => (MixedClubGain[outcomeTier], MixedClubGain[outcomeTier]),
        };
        actor.Train(intelligence, strength, clubCategory);
    }

    internal static int PickActivityOutcomeTier(float average, Func<int> draw)
    {
        if (average < TrainingMinimumAverage || average >= TrainingMaximumAverage)
        {
            return average >= TrainingMaximumAverage ? BestTrainingOutcome : 0;
        }

        var (high, highCount) = average switch
        {
            < TrainingFirstAverageBoundary => (1, 50),
            < TrainingSecondAverageBoundary => (2, 30),
            < TrainingThirdAverageBoundary => (2, 70),
            _ => (3, 50),
        };
        int[] tickets = new int[TrainingTicketCount];
        Array.Fill(
            tickets,
            high,
            0,
            highCount);
        int[] outcomeTickets = tickets;
        int lowerOutcomeTier = high - 1;
        int lowerTicketStart = highCount;
        int lowerTicketCount = tickets.Length - highCount;
        Array.Fill(
            outcomeTickets,
            lowerOutcomeTier,
            lowerTicketStart,
            lowerTicketCount);
        CampusRandom.Shuffle(
            tickets,
            draw);

        return tickets[draw() % tickets.Length];
    }

    internal bool ApplyMood(
        float[] moodEffects,
        int block,
        Actor moodOwner,
        Func<int> draw,
        Actor? sourceActor = null)
    {
        Span<int> points = stackalloc int[MoodAxisCount];
        int total = 0;
        for (int axis = 0; axis < points.Length; axis++)
        {
            int moodPoints = (int)moodEffects[axis + block];
            // 53F800 uses the absolute column, so only the first block gets the per-axis trait multipliers.
            if (moodOwner.HasTrait(16))
            {
                moodPoints = Multiply(moodPoints, _traits[17][0]);
            }
            else if (block == 0)
            {
                int moodTraitIndex = MoodTraits[axis];
                if (moodOwner.HasTrait(moodTraitIndex))
                {
                    float scale = _traits[MoodTraitRows[axis]][0];
                    moodPoints = Multiply(moodPoints, scale);
                }

                if (axis == 6 && moodOwner.HasTrait(19))
                {
                    moodPoints = Multiply(moodPoints, _traits[20][0]);
                }
            }

            points[axis] = moodPoints;
            total += moodPoints;
        }

        if (total == 0)
        {
            return false;
        }

        moodOwner.Mood.Apply(
            points,
            draw);
        if (sourceActor is not null)
        {
            moodOwner.RecordMoodSources(sourceActor, points);
        }

        return true;
    }

    private static int Multiply(int points, float scale)
    {
        return (int)(points * scale);
    }

    internal static bool AdditionalFlag(string settingKey)
    {
        return GameSettings.Instance?.GetValue("additional", settingKey).AsBool() ?? false;
    }

    private static int? AdditionalRate(string settingKey)
    {
        string enabledKey = settingKey + "_enabled";

        return AdditionalFlag(enabledKey)
        ? GameSettings.Instance.GetValue("additional", settingKey).AsInt32() : null;
    }

    internal static float[][] ReadTable(
        Func<string, string, byte[]?> read,
        string name,
        int rowCount,
        int columns,
        bool skipIndex = false)
    {
        var tableBytes = read(Pack, name);
        if (tableBytes is null)
        {
            string missingMessage = $"Missing {name}.";
            throw new InvalidDataException(missingMessage);
        }
        var lines = Encoding.ASCII.GetString(tableBytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != rowCount)
        {
            string invalidRowCountMessage = $"Invalid row count in {name}.";
            throw new InvalidDataException(invalidRowCountMessage);
        }

        var tableData = new float[rowCount][];
        int firstCoefficientField = skipIndex ? 1 : 0;
        for (int row = 0; row < rowCount; row++)
        {
            var rowFields = lines[row].Split('\t');
            if (rowFields.Length != columns + firstCoefficientField)
            {
                string invalidColumnCountMessage = $"Invalid column count in {name} at row {row}.";
                throw new InvalidDataException(invalidColumnCountMessage);
            }

            tableData[row] = new float[columns];
            for (int column = 0; column < columns; column++)
            {
                if (!float.TryParse(
                    rowFields[column + firstCoefficientField],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float coefficient) ||
                    !float.IsFinite(coefficient))
                {
                    string invalidCoefficientMessage = $"Invalid coefficient in {name} at row {row}.";
                    throw new InvalidDataException(invalidCoefficientMessage);
                }

                tableData[row][column] = coefficient;
            }
        }

        return tableData;
    }
}
