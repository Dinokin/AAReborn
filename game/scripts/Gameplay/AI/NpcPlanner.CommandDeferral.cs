using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int MeetingRoomGenderExemptionTrait = 28;

    internal int? SelectFollowResponseRoom(int currentRoom, int gender, bool allowPrivate, Func<int, int> occupants)
    {
        var choices = new List<int>();

        for (var room = 0; room < CampusRoomId.PublicRoomCount; room++)
        {
            if (room == currentRoom || (CampusRoom)room is CampusRoom.Infirmary or CampusRoom.CampusRoute or CampusRoom.Station || occupants(room) != 0)
                continue;

            bool privateRoom = (CampusRoom)room is >= CampusRoom.MaleLockerRoom and <= CampusRoom.FemaleShower or CampusRoom.MaleRestroom or CampusRoom.FemaleRestroom;

            if (privateRoom && (!allowPrivate || CampusRoomRules.WrongGenderRoom(room, gender)))
                continue;

            const int privateRoomWeight = 5;
            int copies = privateRoom ? privateRoomWeight : 1;

            for (var copy = 0; copy < copies; copy++)
                choices.Add(room);
        }

        // 4452D0 takes the front of 595FC0's forward shuffle.

        return choices.Count > 0 ? choices[CampusRandom.FirstShuffledIndex(choices.Count, draw)] : null;
    }

    internal NpcPlan CheckOrdinaryContact(NpcPlan plan, int actor, ContactEnvironment environment, ref byte deferralCount)
    {
        if (plan.OrdinaryGroup is not { } group || plan.TargetSeat is not { } target || _contactChecks.Length == 0 || Factor(_contactChecks, environment.CheckRow, group) != 0)
            return plan;

        // 4E64A0 applies the defer marker before the action-specific multiplier.
        int actionRow = (CampusAction)plan.Action switch
        {
            CampusAction.Apologize => 20,
            CampusAction.Fight => 21,
            CampusAction.ForceEncounter => 22,
            CampusAction.RecruitToClub => 23,
            CampusAction.InviteOnDate => 24,
            CampusAction.Confess => 25,
            CampusAction.AskToBeLovers => 26,
            CampusAction.BreakUp => 27,
            CampusAction.Hug => 28,
            CampusAction.Kiss => 29,
            CampusAction.Touch => 30,
            CampusAction.InviteToEncounter => 31,
            CampusAction.RequestKiss => 32,
            CampusAction.RequestHug => 33,
            CampusAction.ShowUnderwear => 34,
            CampusAction.TogetherForever => 35,
            CampusAction.Murder => 36,
            CampusAction.PublicSlap => 37,
            CampusAction.GoodMorningKiss => 38,
            CampusAction.GoodbyeKiss => 39,
            CampusAction.UnpromptedKiss => 40,
            CampusAction.ForcedBreakUp => 41,
            CampusAction.RevealPregnancy => 42,
            CampusAction.AskToKeepSecret => 43,
            CampusAction.MurderNotice => 44,
            CampusAction.UnpromptedEncounter => 45,
            CampusAction.SpecialDoorEncounter => 46,
            _ => -1
        };

        bool multiplyDeferral = deferralCount != 0;
        int sociability = Math.Clamp(environment.Social.Sociability(actor), 0, PlannerMaximumSociability);
        IEnumerable<ChoiceWeight> choices = Enum.GetValues<DeferralChoice>().Select(WeightChoice);
        var choice = (DeferralChoice)Pick(choices, drawWhenEmpty: true, fallback: (int)DeferralChoice.MeetLater);
        var command = new CampusDeferredCommand(plan.Action, plan.AboutSeat, group);

        if (choice == DeferralChoice.FollowMe)
        {
            deferralCount = unchecked((byte)(deferralCount + 1));

            return plan with
            {
                Action = (int)CampusAction.FollowMe,
                AboutSeat = null,
                DisplacedCommand = command
            };
        }

        deferralCount = 0;
        int room = choice == DeferralChoice.MeetLater ? SelectMeetingRoom(command, actor, target, environment) : -1;

        return room >= 0
            ? plan with
            {
                Action = (int)CampusAction.MeetLater,
                AboutSeat = null,
                DisplacedCommand = command,
                OrderRoom = room
            }
            : plan with
            {
                Action = (int)CampusAction.NeverMind,
                AboutSeat = null
            };

        ChoiceWeight WeightChoice(DeferralChoice candidate)
        {
            var column = (int)candidate;
            double weight = (double)Factor(_deferralWeights, 0, column) * Factor(_deferralWeights, group + 1, column) * Factor(_deferralWeights, 14 + sociability, column);

            if (multiplyDeferral)
                weight *= Factor(_deferralWeights, 19, column);

            if (actionRow >= 0)
                weight *= Factor(_deferralWeights, actionRow, column);

            return new ChoiceWeight(column, CampusAiMath.RoundWeight(weight));
        }
    }

    private int SelectMeetingRoom(CampusDeferredCommand command, int actor, int target, ContactEnvironment environment)
    {
        RosterMember member = environment.Class.Roster[actor];
        bool teacher = actor == GameSession.TeacherSeat;
        int genderRow = 1 + member.Gender * 2 + environment.Class.Roster[target].Gender;
        int clubCategory = (uint)member.Club < environment.Class.Clubs.Count ? environment.Class.Clubs[member.Club].Category : 0;

        int actionRow = (CampusAction)command.Action switch
        {
            >= CampusAction.HaveFun and <= CampusAction.GoToKaraoke => 19,
            CampusAction.StudyTogether => 20,
            CampusAction.DoSports => 21,
            CampusAction.DoClubActivity => 22 + clubCategory,
            CampusAction.RecruitToClub => 30 + clubCategory,
            CampusAction.SpecialDoorEncounter => teacher ? 38 : 39,
            _ => -1
        };

        bool applyGender = !environment.Social.HasTrait(actor, MeetingRoomGenderExemptionTrait);
        bool applyPeriod = environment.Period is CampusPeriod.BeforeClass or CampusPeriod.Lunch;

        return Pick(Enumerable.Range(0, PlannerPublicRoomCount).Select(WeightRoom));

        ChoiceWeight WeightRoom(int room)
        {
            double weight = Factor(_meetingRoomWeights, 0, room);

            if (applyGender)
                weight *= Factor(_meetingRoomWeights, genderRow, room);

            if (teacher)
                weight *= Factor(_meetingRoomWeights, 5, room);

            weight *= Factor(_meetingRoomWeights, command.Group + 6, room);

            if (actionRow >= 0)
                weight *= Factor(_meetingRoomWeights, actionRow, room);

            if (applyPeriod)
                weight *= Factor(_meetingRoomWeights, 40, room);

            return new ChoiceWeight(room, CampusAiMath.RoundWeight(weight));
        }
    }

    private NpcPlan? RestoreMeetingCommand(NpcPlan meeting, TargetedAttempt attempt, PlanningInputs inputs)
    {
        ((int actorSeat, int actorRoom), _, ClassData details, CampusSocialState social) = inputs;
        int recipient = meeting.TargetSeat!.Value;

        if (social.ActiveMeetingCommand(actorSeat, recipient) is not { } saved)
            return null;

        // 57AAA0 rejects individual active factors, without another draw.
        bool canResume = CanResume();

        return meeting with
        {
            Action = canResume ? saved.Action : (int)CampusAction.NeverMind,
            AboutSeat = canResume ? saved.AboutSeat : null,
            OrdinaryGroup = saved.Group
        };

        bool CanResume()
        {
            if (!_restorationColumns.TryGetValue(saved.Action, out OriginalActionColumns columns))
                return false;

            CoefficientRows coefficientRows = ActionCoefficientRows(saved.Action, attempt, inputs, social.OrdinaryHasEligibleTriad(actorSeat, details.CycleDay));

            if (!Allows(_actionFactors, columns.ActionFactorColumn, coefficientRows) || !AllowsTarget(new NpcCandidate(recipient, meeting.Room), columns.Recipient, null))
                return false;

            if (saved.AboutSeat is not { } about)
                return true;

            if (columns.About is not { } aboutColumn)
                return false;

            if (about == actorSeat)
                return AllowsTarget(new NpcCandidate(actorSeat, actorRoom), aboutColumn, recipient);

            foreach (NpcCandidate candidate in attempt.Subjects)
            {
                if (candidate.Seat == about && AllowsTarget(candidate, aboutColumn, recipient))
                    return true;
            }

            return false;
        }

        bool AllowsTarget(NpcCandidate candidate, int column, int? conversationRecipient)
        {
            if (!MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details))
                return false;

            var evaluation = new RecipientEvaluation(saved.Action, candidate, conversationRecipient, column);

            return Allows(_targetFactors, column, RecipientCoefficientRows(evaluation, inputs, attempt));
        }
    }

    private static bool Allows(float[][] table, int column, CoefficientRows coefficientRows)
    {
        foreach (int row in coefficientRows)
        {
            if ((uint)row < table.Length && (uint)column < table[row].Length && !(table[row][column] > 0))
                return false;
        }

        return true;
    }

    private enum DeferralChoice
    {
        MeetLater,
        NeverMind,
        FollowMe
    }

    internal readonly record struct ContactEnvironment(int CheckRow, CampusPeriod Period, ClassData Class, CampusSocialState Social);
}