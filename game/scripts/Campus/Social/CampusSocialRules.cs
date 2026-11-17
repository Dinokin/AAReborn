using System.Globalization;
using System.Text;
using Actor = CampusSocialState.Actor;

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

    private CampusSocialRules(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions)
    {
        _refreshRelationshipOpinions = refreshRelationshipOpinions;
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

    internal static CampusSocialRules? Load(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions)
    {
        try
        {
            return new(
                read,
                refreshRelationshipOpinions);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string computedMessage = $"Could not load the original campus social tables. {error.Message}";
            Godot.GD.PushWarning(computedMessage);

            return null;
        }
    }

    internal int Score(
        int action,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        int refusals,
        int initiatorRank,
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
        int recipientOutfit = 0,
        bool recipientOutfitReady = true,
        bool highestLove = false)
    {
        // Response families 589290, 589500 and 589A70 share the same first 27 rows.
        var table = action <= (int)CampusAction.Apologize ? _reassurance : action <= (int)CampusAction.Reprimand ? _suggestions : action <= (int)CampusAction.AskAboutLove ? _about :
            action <= (int)CampusAction.ChatLewdTopics ? _talk : _invitations;
        int column = action <= (int)CampusAction.Apologize ? action : action <= (int)CampusAction.Reprimand ? action - (int)CampusAction.EncourageStudy : action <= (int)CampusAction.AskAboutLove ? action - (int)CampusAction.SpreadGoodRumor :
            action <= (int)CampusAction.ChatLewdTopics ? action - (int)CampusAction.ChatDailyLife : action - (int)CampusAction.StudyTogether;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
        // Absent world state selects row13; the base table value is integer-valued.
        float common = (int)Factor(baseRow) * Factor(DefaultAmbienceRow);
        bool forceMood = AdditionalFlag("everyone_in_mood");
        float previousFactorValue1 = common;
        int factorRow1 = MoodRows[forceMood ? 6 : recipient.Mood.Mode];
        float factorValue1 = Factor(factorRow1);
        common = previousFactorValue1 * factorValue1;
        if (refusals > 0)
        {
            float previousFactorValue2 = common;
            int factorRow2 = 22 + Math.Min(MaximumRefusalFactor, refusals);
            float factorValue2 = Factor(factorRow2);
            common = previousFactorValue2 * factorValue2;
        }

        bool autoPc = AdditionalFlag("pc_auto_mode");
        // 5891D0 is shared by every ordinary response family: its fourth-attempt row
        // depends on total attempts (including accepted/ignored), only for the manual PC.
        if (priorAttempts >= ManualAttemptFactorThreshold && initiator.IsPlayer && !autoPc)
        {
            common *= Factor(26);
        }

        bool opinion = recipient.Opinion(initiator.Seat, 6);
        float score = common;
        if (opinion)
        {
            score *= Factor(27);
        }

        if (action <= (int)CampusAction.Apologize)
        {
            float previousFactorValue3 = score;
            int factorRow3 = MoodRows[forceMood ? 6 : initiator.Mood.Mode] + 14;
            float factorValue3 = Factor(factorRow3);
            score = previousFactorValue3 * factorValue3;
            if (recipient.HasTrait(0))
            {
                score *= Factor(37);
            }

            if (!initiator.IsPlayer || autoPc)
            {
                score *= Factor(38);
            }

            if (!opinion && recipient.HasOpinion(initiator.Seat) && !recipient.HasEvent(
                22,
                null,
                null,
                initiator.Seat))
            {
                score *= Factor(39);
            }
        }
        else if (action <= (int)CampusAction.Reprimand)
        {
            if ((uint)recipient.Virtue <= MaximumOrdinalTrait)
            {
                float previousFactorValue4 = score;
                int factorRow4 = 28 + recipient.Virtue;
                float factorValue4 = Factor(factorRow4);
                score = previousFactorValue4 * factorValue4;
            }

            if (initiator.Seat == ClassSaves.TeacherSeat)
            {
                score *= Factor(33);
            }

            if (initiatorRank > TopRankCount)
            {
                score *= Factor(34);
            }

            if (initiator.HasTrait(21))
            {
                score *= Factor(35);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= Factor(38);
            }
            else if (recipient.Values[2] < initiator.Values[2])
            {
                score *= Factor(36);
            }
            else if (recipient.Values[2] > initiator.Values[2])
            {
                score *= Factor(37);
            }

            if (recipient.Values[0] < initiator.Values[0])
            {
                score *= Factor(39);
            }

            if (recipient.Values[1] < initiator.Values[1])
            {
                score *= Factor(40);
            }
        }
        else if (action <= (int)CampusAction.AskAboutLove)
        {
            // 589760 checks the respondent's history and their directional relationship to the subject.
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float previousFactorValue5 = score;
                int factorRow5 = 28 + recipient.Sociability;
                float factorValue5 = Factor(factorRow5);
                score = previousFactorValue5 * factorValue5;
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
                    score *= Factor(33);
                }

                if (recipient.HasEvent(
                    60,
                    null,
                    null,
                    -1,
                    recipient.Seat,
                    subject))
                {
                    score *= Factor(34);
                }

                if (aboutRelation is not null)
                {
                    if (aboutRelation.Dominates(0) || aboutRelation.Dominates(1))
                    {
                        score *= Factor(35);
                    }

                    if (aboutRelation.Levels[3] != 2)
                    {
                        score *= Factor(36);
                    }
                }
            }
        }
        else if (action <= (int)CampusAction.ChatLewdTopics)
        {
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float previousFactorValue6 = score;
                int factorRow6 = 28 + recipient.Sociability;
                float factorValue6 = Factor(factorRow6);
                score = previousFactorValue6 * factorValue6;
            }

            if (recipient.HasTrait(22))
            {
                score *= Factor(33);
            }

            if (recipient.HasTrait(23))
            {
                score *= Factor(34);
            }

            if (recipient.HasTrait(24))
            {
                score *= Factor(35);
            }

            if (recipient.HasTrait(14))
            {
                score *= Factor(36);
            }

            if (recipient.HasTrait(13))
            {
                score *= Factor(37);
            }

            for (int talk = (int)CampusAction.ChatDailyLife; talk <= (int)CampusAction.ChatLove; talk++)
            {
                if (acceptedTalk(talk))
                {
                    float previousFactorValue7 = score;
                    int factorRow7 = 38 + talk - (int)CampusAction.ChatDailyLife;
                    float factorValue7 = Factor(factorRow7);
                    score = previousFactorValue7 * factorValue7;
                }
            }

            score = acceptedTalk((int)CampusAction.ChatLewdTopics) ? score * Factor(42) : score;
            if (recipient.HasEvent(
                62,
                1,
                null,
                -1,
                recipient.Seat,
                initiator.Seat))
            {
                score *= Factor(43);
            }
        }
        else
        {
            // 589DD0 applies calendar and outfit factors around the common invitation multipliers.
            if ((uint)recipient.Sociability <= MaximumOrdinalTrait)
            {
                float previousFactorValue8 = score;
                int factorRow8 = 28 + recipient.Sociability;
                float factorValue8 = Factor(factorRow8);
                score = previousFactorValue8 * factorValue8;
            }

            bool campusTime = weekday != DayOfWeek.Sunday &&
                period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                !(period == CampusPeriod.BeforeClass && weekday == DayOfWeek.Saturday && cycleDay % CycleWeekDays == 0);
            if (campusTime)
            {
                score *= Factor(33);
                if (recipient.HasTrait(14))
                {
                    score *= Factor(34);
                }

                if (recipient.HasTrait(21))
                {
                    score *= Factor(35);
                }

                if (recipient.Seat == ClassSaves.TeacherSeat)
                {
                    score *= Factor(36);
                }

                if (initiator.Seat == ClassSaves.TeacherSeat && (!initiator.IsPlayer || autoPc))
                {
                    score *= Factor(37);
                }
            }
            if (pendingInvitationRow >= 0)
            {
                score *= Factor(pendingInvitationRow);
            }

            if (initiator.Seat == ClassSaves.TeacherSeat)
            {
                score *= Factor(40);
                if (initiator.Club == recipient.Club)
                {
                    score *= Factor(41);
                }
            }
            if (recipient.Values[0] < initiator.Values[0])
            {
                score *= Factor(42);
            }

            if (recipient.Values[1] < initiator.Values[1])
            {
                score *= Factor(43);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= Factor(45);
            }
            else if (recipient.Values[2] < initiator.Values[2])
            {
                score *= Factor(44);
            }

            if (!recipientOutfitReady)
            {
                score *= Factor(46);
            }

            if (recipient.HasTrait(23))
            {
                score *= Factor(47);
            }
            else if (hadLunch)
            {
                score *= Factor(48);
            }

            if (recipient.HasTrait(22))
            {
                score *= Factor(49);
            }

            if (hadBreak)
            {
                score *= Factor(50);
            }

            if (relation.Counts[0] == 0)
            {
                score *= Factor(51);
            }

            score = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter ? HomeStudyScore(
                score,
                initiator,
                recipient,
                relation,
                highestLove,
                Factor) : score;
            if (recipient.Seat == ClassSaves.TeacherSeat && recipient.Virtue > 2)
            {
                score *= Factor(70);
            }

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
            {
                int compatibility = recipient.CompatibilityWith(initiator.Seat);
                if (compatibility is >= MediumCompatibilityMinimum and < HighCompatibilityMinimum)
                {
                    score *= Factor(71);
                }

                if (compatibility is >= HighCompatibilityMinimum and < CompatibilityMaximumExclusive)
                {
                    score *= Factor(72);
                }

                if (recipient.Virtue > 2 && recipient.Gender == 1 && recipient.CycleRisk(cycleDay) == 2)
                {
                    score *= Factor(73);
                }
            }
            if (period == CampusPeriod.BeforeClass)
            {
                score *= Factor(74);
            }

            if (recipientOutfit == 0)
            {
                score *= Factor(75);
            }

            if (campusTime && recipient.HasTrait(30))
            {
                score *= Factor(76);
            }

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && !recipient.HasLover(initiator.Seat))
            {
                if (recipient.Virtue > 2 && Enumerable.Range(0, ClassSaves.SeatCount).Any(
                    recipient.HasLover))
                {
                    score *= Factor(77);
                }

                if (recipient.Virtue == 4 && Enumerable.Range(0, ClassSaves.SeatCount).Any(
                    initiator.HasLover))
                {
                    score *= Factor(78);
                }
            }
            if (recipient.HasTrait(25) && !recipient.HasLover(initiator.Seat))
            {
                score *= Factor(79);
            }

            if (recipientOutfit != 0)
            {
                score *= Factor(80);
            }

            if (recipient.HasLover(initiator.Seat))
            {
                score *= Factor(81);
            }

            if (action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
            {
                bool sameGender = initiator.Gender == recipient.Gender;
                if (recipient.Orientation == (sameGender ? 0 : 4))
                {
                    score *= Factor(82);
                }

                if (sameGender && recipient.Orientation == 1)
                {
                    score *= Factor(84);
                }

                if (!sameGender && recipient.Orientation == 3)
                {
                    score *= Factor(85);
                }
            }
            if (campusTime && recipient.IsPlayer && autoPc)
            {
                score *= Factor(86);
            }
        }

        return CampusAiMath.RoundWeight(score);

        float Factor(int row)
        {
            return table[row][column];
        }
    }

    private static float HomeStudyScore(
        float score,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        bool highestLove,
        Func<int, float> factor)
    {
        // 589DD0 uses recipient status, then the initiator's matching conversation history.
        int seat = initiator.Seat;
        bool loves = relation.Levels[0] == 0;
        if (!loves && recipient.Events(66).Any(
            entry => entry.Value > 0 && entry.Matches(seat, recipient.Seat)))
        {
            score *= factor(53);
        }

        int virtue = recipient.Virtue;
        if (virtue == 0)
        {
            score *= factor(65);
        }

        if (virtue is >= 2 and <= MaximumOrdinalTrait && recipient.DaysLovers(seat) < (virtue == 4 ? 5 : virtue - 1) &&
            recipient.Status.PairEncounterCount(seat) == 0)
        {
            int virtueRow = 65 + virtue;
            score *= factor(virtueRow);
        }

        int virtueGate = virtue switch
        {
            0 when relation.Dominates(3) => 54,
            1 when relation.Dominates(2) || relation.Dominates(3) => 55,
            2 when relation.Levels[0] == 2 && relation.Levels[1] == 2 => 56,
            3 when !recipient.HasLover(seat) || !loves => 57,
            4 when !recipient.HasLover(seat) || !loves || !highestLove => 58,
            _ => -1,
        };
        if (virtueGate >= 0)
        {
            score *= factor(virtueGate);
        }

        if (virtue == 4 && !initiator.Events(5).Any(
            entry =>
            {
                byte recipientSeat = (byte)recipient.Seat;

                return entry.Seats.Contains(recipientSeat);
            }))
        {
            score *= factor(59);
        }

        if (initiator.HasEvent(
            49,
            null,
            2,
            -1,
            recipient.Seat))
        {
            score *= factor(60);
        }

        if (recipient.Status.EncounterAgreement(1, seat) is { } first)
        {
            int agreementRow = first == 0 ? 61 : 62;
            score *= factor(agreementRow);
        }

        if (recipient.Status.EncounterAgreement(0, seat) is { } second)
        {
            int agreementRow = second == 0 ? 63 : 64;

            return score * factor(agreementRow);
        }

        return score;
    }

    internal bool SupportsActiveCoefficients(int action)
    {
        return action < (int)CampusAction.StudyTogether ||
        Enumerable.Range(27, 60).All(
            row =>
            row is >= 27 and <= 51 or 70 or >= 74 and <= 76 or >= 79 and <= 81 or 83 or 86 ||
            action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && row is >= 53 and <= 65 or >= 67 and <= 69 or >= 71 and <= 73 or 77 or 78 or 82 or 84 or 85 ||
            _invitations[row][action - (int)CampusAction.StudyTogether] == 1);
    }

    internal bool Ignores(int action, int draw)
    {
        int weight = (int)_deaf[action][0];

        // 6315D0 includes the upper bound of the first candidate's interval.
        return draw * (1f / NativeRandomMaximum) * ProbabilityPercent > ProbabilityPercent - weight && weight > 0;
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
        Actor owner,
        Actor other,
        Actor subject,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return;
        }

        int row;
        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
            {
                return;
            }
            int offset = SexPartnerQuestionAboutOffset(
                initiatorOwns,
                owner,
                other,
                relation,
                toSubject);
            row = (response == (int)CampusResponse.Refused ? SexPartnerQuestionRelationshipRefusedRow : SexPartnerQuestionRelationshipAcceptedRow) + offset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            row = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * RelationCategory(relation) + RelationCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            row = aboutIsInitiator ? (IsNeutral(relation) ? 84 : 85) : (IsNeutral(relation) ? 77 : 78);
        }
        else if (aboutIsInitiator)
        {
            row = relation.Levels[0] == 0 ? (toSubject is null ? 82 : 79) : 83;
        }
        else
        {
            row = relation.Levels[0] == 0 ? RelationshipAboutBand(toSubject) : 76;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator &&
            (initiatorOwns ? other.IsPlayer : owner.IsPlayer) && !AdditionalFlag("pc_auto_mode");
        if (manualPlayerSelfQuestion)
        {
            row += ManualPlayerAboutRelationshipOffset;
        }

        // 544A40 switches both the table and its directed owner by activity byte 19.
        var source = (initiatorOwns ? _aboutInitiatorRelationship : _aboutRecipientRelationship)[row];
        ApplyBlock(
            0,
            other,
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
            int column,
            Actor contact,
            CampusSocialRelation targetRelation,
            bool backlog)
        {
            int[] points = [(int)source[column], (int)source[column + 1], (int)source[column + 2], (int)source[column + 3]];
            if (points.Sum() != 0)
            {
                ApplyRelationshipValues(
                    points,
                    owner,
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
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return;
        }

        int row;
        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
            {
                return;
            }
            int offset = SexPartnerQuestionAboutOffset(
                initiatorOwns,
                owner,
                other,
                relation,
                toSubject);
            row = (response == (int)CampusResponse.Refused ? SexPartnerQuestionMoodRefusedRow : SexPartnerQuestionMoodAcceptedRow) + offset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            row = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * RelationCategory(relation) + RelationCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            row = IsNeutral(relation) ? 78 : 79;
        }
        else if (relation.Levels[0] != 0)
        {
            row = 77;
        }
        else if (aboutIsInitiator)
        {
            row = owner.HasLover(other.Seat) ? 73 : 72;
        }
        else
        {
            row = toSubject?.Levels[0] == 0 ? 73 : !IsNeutral(toSubject) ? 74 : toSubject?.Levels[3] == 2 ? 76 : 75;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator &&
            (initiatorOwns ? other.IsPlayer : owner.IsPlayer) && !AdditionalFlag("pc_auto_mode");
        if (manualPlayerSelfQuestion)
        {
            row += ManualPlayerAboutMoodOffset;
        }

        float[][] table = _aboutRecipientMood;
        if (initiatorOwns)
        {
            table = _aboutInitiatorMood;
        }

        ApplyMood(
            table[row],
            0,
            owner,
            draw,
            other);
    }

    private static int SexPartnerQuestionAboutOffset(
        bool initiatorOwns,
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        CampusSocialRelation toSubject)
    {
        bool recipientLover = initiatorOwns ? other.HasLover(owner.Seat) : owner.HasLover(other.Seat);
        int group = recipientLover ? 0 : relation.Levels[0] == 2 ? SexPartnerQuestionNeutralGroup : SexPartnerQuestionNonloverGroup;

        return group + toSubject.Levels[0];
    }

    private static int RelationCategory(CampusSocialRelation? relation)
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
        int row,
        int block,
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        Func<int> draw)
    {
        var source = _relationship[row];

        ReadOnlySpan<int> points = [(int)source[block], (int)source[block + 1], (int)source[block + 2], (int)source[block + 3]];

        return ApplyRelationshipValues(
            points,
            owner,
            other,
            relation,
            draw);
    }

    internal bool ApplyRelationshipValues(
        ReadOnlySpan<int> points,
        Actor owner,
        Actor other,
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
        bool sameGender = owner.Gender == other.Gender;
        if (owner.HasTrait(0) && relation.Dominates(0))
        {
            love = Multiply(love, _traits[1][0]);
        }

        if (owner.HasTrait(1) && relation.Dominates(1))
        {
            like = Multiply(like, _traits[2][0]);
        }

        int badWith = other.Gender == 0 ? 2 : 3;
        if (owner.HasTrait(badWith))
        {
            int computedValue10 = love;
            float computedScale2 = _traits[badWith + 1][1];
            love = Multiply(computedValue10, computedScale2);
            int computedValue11 = like;
            float computedScale3 = _traits[badWith + 1][1];
            like = Multiply(computedValue11, computedScale3);
            int computedValue12 = dislike;
            float computedScale4 = _traits[badWith + 1][0];
            dislike = Multiply(computedValue12, computedScale4);
            int computedValue13 = hate;
            float computedScale5 = _traits[badWith + 1][0];
            hate = Multiply(computedValue13, computedScale5);
        }
        if (other.HasTrait(4))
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
        if (owner.HasTrait(5))
        {
            float computedValue = relation.Counts[0] * (1f / RelationshipShareDenominator);
            float loveShare = Math.Clamp(computedValue, 0, 1);
            float computedValue2 = relation.Counts[3] * (1f / RelationshipShareDenominator);
            float hateShare = Math.Clamp(computedValue2, 0, 1);
            float loveTransfer = hateShare * RelationshipTransfer;
            float hateTransfer = loveShare * -RelationshipTransfer + RelationshipTransfer;
            int oldLove = love;
            love += Multiply(hate, loveTransfer);
            hate += Multiply(oldLove, hateTransfer);
        }
        if (sameGender && other.HasTrait(6))
        {
            love = Multiply(love, _traits[7][0]);
            like = Multiply(like, _traits[7][0]);
        }
        if (owner.HasTrait(7))
        {
            love = Multiply(love, _traits[8][0]);
            like = Multiply(like, _traits[8][0]);
            dislike = Multiply(dislike, _traits[8][0]);
            hate = Multiply(hate, _traits[8][0]);
        }
        if (owner.HasTrait(17))
        {
            dislike = Multiply(dislike, _traits[18][1]);
            hate = Multiply(hate, _traits[18][1]);
        }
        // 546020 checks the literal card byte 0x6F1, independently of community trait names.
        if (other.HasTrait(38))
        {
            love = Multiply(love, _traits[39][0]);
            like = Multiply(like, _traits[39][0]);
        }

        string ratePrefix = owner.IsPlayer ? "pc_to_npc" : other.IsPlayer ? "npc_to_pc" : "npc_to_npc";
        string computedKey = ratePrefix + "_love";
        int? positiveRate = AdditionalRate(computedKey);
        string computedKey2 = ratePrefix + "_hate";
        int? negativeRate = AdditionalRate(computedKey2);
        love *= positiveRate ?? 1;
        like *= positiveRate ?? 1;
        dislike *= negativeRate ?? 1;
        hate *= negativeRate ?? 1;

        (love, like) = (owner.Orientation, sameGender) switch
        {
            (0, true) or (4, false) => (0, like),
            (0, false) or (4, true) => (love, 0),
            (1, true) or (3, false) => (love >> 1, like),
            (1, false) or (3, true) => (love, like >> 1),
            _ => (love, like),
        };
        if (backlog && relation.TokenCount < BacklogTokenMinimum)
        {
            int scale = !owner.IsPlayer && !other.IsPlayer || AdditionalFlag("pc_auto_mode") ? AutomaticBacklogScale : ManualBacklogScale;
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
                    owner,
                    draw,
                    other);
            }

            if (like >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    LikeThresholdMoodRow,
                    owner,
                    draw,
                    other);
            }

            if (hate >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    HateThresholdMoodRow,
                    owner,
                    draw,
                    other);
            }
        }

        ReadOnlySpan<int> transformedPoints = [love, like, dislike, hate];
        relation.Apply(
            transformedPoints,
            draw,
            () => owner.RecordEvent(70, 0, other.Seat));
        _refreshRelationshipOpinions(owner, other);

        return true;
    }

    internal bool ApplyMood(
        int row,
        int block,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        float[] source = _mood[row];

        return ApplyMood(
            source,
            block,
            owner,
            draw,
            other);
    }

    internal void ApplySpecialMood(
        int row,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        float[] source = _specialMood[row];
        ApplyMood(
            source,
            0,
            owner,
            draw,
            other);
    }

    internal void ApplyTrainingMood(int row, Actor owner, Func<int> draw)
    {
        ApplyMood(
            _trainingMood[row],
            0,
            owner,
            draw);
    }

    internal int CompleteTraining(
        int kind,
        int category,
        Actor actor,
        Func<int> draw)
    {
        // 569370 reads current mood tokens, runs 56A680's outcome lottery, then dispatches 56A880.
        float average = actor.Mood.CurrentAverage(TrainingMoodWeights);
        int outcome = actor.IsPlayer && AdditionalFlag("max_training_bonus") ? BestTrainingOutcome : PickTrainingOutcome(
            average,
            draw);
        ApplyTrainingGains(
            kind,
            category,
            outcome,
            actor);
        int computedRow = 58 + outcome;
        ApplyTrainingMood(
            computedRow,
            actor,
            draw);

        return outcome;
    }

    internal static void ApplyTrainingGains(
        int kind,
        int category,
        int outcome,
        Actor actor)
    {
        int gain = TrainingGain[outcome];
        var (intelligence, strength) = (kind, category) switch
        {
            (0, _) or (2, 5 or 6) => (gain, -2),
            (1, _) or (2, < 5) => (-2, gain),
            _ => (MixedClubGain[outcome], MixedClubGain[outcome]),
        };
        actor.Train(intelligence, strength, category);
    }

    internal static int PickTrainingOutcome(float average, Func<int> draw)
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
        int[] computedArray = tickets;
        int computedValue3 = high - 1;
        int computedStartIndex = highCount;
        int computedCount = tickets.Length - highCount;
        Array.Fill(
            computedArray,
            computedValue3,
            computedStartIndex,
            computedCount);
        CampusSocialState.Shuffle(
            tickets,
            draw);

        return tickets[draw() % tickets.Length];
    }

    internal bool ApplyMood(
        float[] source,
        int block,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        Span<int> points = stackalloc int[MoodAxisCount];
        int total = 0;
        for (int axis = 0; axis < points.Length; axis++)
        {
            int value = (int)source[axis + block];
            // 53F800 uses the absolute column, so only the first block gets the per-axis trait multipliers.
            if (owner.HasTrait(16))
            {
                value = Multiply(value, _traits[17][0]);
            }
            else if (block == 0)
            {
                int moodTrait = MoodTraits[axis];
                if (owner.HasTrait(moodTrait))
                {
                    float scale = _traits[MoodTraitRows[axis]][0];
                    value = Multiply(value, scale);
                }

                if (axis == 6 && owner.HasTrait(19))
                {
                    value = Multiply(value, _traits[20][0]);
                }
            }

            points[axis] = value;
            total += value;
        }

        if (total == 0)
        {
            return false;
        }

        owner.Mood.Apply(
            points,
            draw);
        if (other is not null)
        {
            owner.RecordMoodSources(other, points);
        }

        return true;
    }

    private static int Multiply(int value, float scale)
    {
        return (int)(value * scale);
    }

    internal static bool AdditionalFlag(string key)
    {
        return GameSettings.Instance?.GetValue("additional", key).AsBool() ?? false;
    }

    private static int? AdditionalRate(string key)
    {
        string enabledKey = key + "_enabled";

        return AdditionalFlag(enabledKey)
        ? GameSettings.Instance.GetValue("additional", key).AsInt32() : null;
    }

    internal static float[][] ReadTable(
        Func<string, string, byte[]?> read,
        string name,
        int rowCount,
        int columns,
        bool skipIndex = false)
    {
        var bytes = read(Pack, name);
        if (bytes is null)
        {
            string missingMessage = $"Missing {name}.";
            throw new InvalidDataException(missingMessage);
        }
        var lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != rowCount)
        {
            string computedMessage4 = $"Invalid row count in {name}.";
            throw new InvalidDataException(computedMessage4);
        }

        var result = new float[rowCount][];
        int first = skipIndex ? 1 : 0;
        for (int row = 0; row < rowCount; row++)
        {
            var fields = lines[row].Split('\t');
            if (fields.Length != columns + first)
            {
                string computedMessage5 = $"Invalid column count in {name} at row {row}.";
                throw new InvalidDataException(computedMessage5);
            }

            result[row] = new float[columns];
            for (int column = 0; column < columns; column++)
            {
                if (!float.TryParse(
                    fields[column + first],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) ||
                    !float.IsFinite(value))
                {
                    string computedMessage6 = $"Invalid coefficient in {name} at row {row}.";
                    throw new InvalidDataException(computedMessage6);
                }

                result[row][column] = value;
            }
        }

        return result;
    }
}
