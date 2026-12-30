using AAReborn.Characters;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private static readonly string[] PlanningFlags =
    [
        "disable_npc_to_pc_action",
        "disable_npc_to_npc_action",
        "disable_auto_pc_action",
        "disable_everyone_actions",
        "disable_intimate_actions",
        "disable_insults_and_rumors",
        "disable_violence",
        "disable_commands",
        "disable_club_invitations",
        "disable_ask_to_be_lover",
        "disable_breakup",
        "disable_close_contact",
        "prevent_npc_going_home",
        "disable_sexual_acts_outside_scenes",
        "disable_training_study_and_clubs",
        "everyone_in_mood"
    ];

    internal static ReadOnlySpan<string> PlanningFlagNames => PlanningFlags;

    private bool AutoPlayer => _preferences?.AutoPlayer ?? GameSession.EffectiveAutoPlayer;

    internal PlanningWork BeginPlanning(PlanningInputs live)
    {
        ClassData details = live.Details with
        {
            Roster = live.Details.Roster.ToDictionary(entry => entry.Key, CaptureMember),
            Clubs = [.. live.Details.Clubs],
            Progress = null,
            RemovedMembers = []
        };

        CampusSchoolDay? day = schoolDay?.CaptureForPlanning(details);

        PlanningInputs inputs = live with
        {
            Details = details,
            Social = live.Social.CapturePlanningState(day)
        };

        var preferences = new PlanningPreferences(AutoPlayer, []);

        foreach (string flag in PlanningFlags)
        {
            if (Setting(flag))
                preferences.Enabled.Add(flag);
        }

        var draws = new PlanningDraws(draw);
        var copy = new NpcPlanner(this, day, preferences, draws.Next);
        copy.RestorePlanningRetry(live.Actor.Seat, _pendingRetries.TryGetValue(live.Actor.Seat, out byte retry) ? retry : null);

        var work = new PlanningWork(copy, inputs, PrepareEligibility, draws);
        work.Advance();

        return work;

        Eligibility PrepareEligibility(NpcCandidate[] targets, NpcCandidate[] available)
        {
            if (AutoPlayer != preferences.AutoPlayer || Setting("disable_npc_to_pc_action") != preferences.Enabled.Contains("disable_npc_to_pc_action") || Setting("disable_npc_to_npc_action") != preferences.Enabled.Contains("disable_npc_to_npc_action") || Setting("disable_auto_pc_action") != preferences.Enabled.Contains("disable_auto_pc_action"))
            {
                targets = OrdinaryTargets(live);
                available = FilterPursuitTargets(targets);
            }

            return CaptureEligibility(live, targets, available);
        }

        static RosterMember CaptureMember(KeyValuePair<int, RosterMember> entry)
        {
            RosterMember member = entry.Value;

            return new RosterMember(member.Family, member.Given, member.Gender, member.Club, "")
            {
                PortraitImage = member.PortraitImage,
                CharacterId = member.CharacterId
            };
        }
    }

    private void RestorePlanningRetry(int seat, byte? retry)
    {
        if (retry is { } initial)
            _pendingRetries.Add(seat, initial);
    }

    internal sealed record PlanningInputs(NpcCandidate Actor, CampusPeriod Period, ClassData Details, CampusSocialState Social)
    {
        internal required IReadOnlyList<NpcCandidate> Candidates { get; init; }
        internal IReadOnlyList<NpcCandidate>? Subjects { get; init; }
    }

    internal sealed record PlanningPreferences(bool AutoPlayer, HashSet<string> Enabled);

    internal sealed class PlanningWork
    {
        private readonly NpcPlanner _copy;
        private readonly PlanningDraws _draws;
        private readonly byte? _initialRetry;
        private readonly CampusSocialStatus _initialStatus;
        private readonly IEnumerator<Action> _steps;
        private Dictionary<int, ChoiceWeight[]>? _actionWeights;
        private bool _aged;
        private Func<NpcCandidate[], NpcCandidate[], Eligibility>? _prepareEligibility;
        private HashSet<int>? _readMeetings;
        private Dictionary<int, ChoiceWeight[]>? _recipientWeights;
        private int _scoreSteps;
        private Dictionary<(int Action, int Recipient), ChoiceWeight[]>? _topicWeights;

        internal PlanningWork(NpcPlanner copy, PlanningInputs inputs, Func<NpcCandidate[], NpcCandidate[], Eligibility> prepareEligibility, PlanningDraws draws)
        {
            _copy = copy;
            Inputs = inputs;
            _prepareEligibility = prepareEligibility;
            _draws = draws;
            _initialStatus = inputs.Social.PlanningStatus(inputs.Actor.Seat);
            _initialRetry = copy._pendingRetries.TryGetValue(inputs.Actor.Seat, out byte retry) ? retry : null;
            _steps = copy.Select(this).GetEnumerator();
        }

        internal PlanningInputs Inputs { get; }
        internal ChoiceWeight[]? GroupWeights { get; set; }
        internal ChoiceWeight[]? PassiveWeights { get; set; }
        internal Task? OutstandingScore { get; private set; }

        internal Dictionary<int, ChoiceWeight[]> BranchWeights { get; } = [];
        internal bool? HasEligibleTriad { get; set; }
        internal Dictionary<int, ChoiceWeight[]> ActionWeights => _actionWeights ??= [];
        internal Dictionary<int, ChoiceWeight[]> RecipientWeights => _recipientWeights ??= [];
        internal Dictionary<(int Action, int Recipient), ChoiceWeight[]> TopicWeights => _topicWeights ??= [];
        internal int? RestoredMeeting { get; set; }
        internal bool Completed { get; private set; }

        internal NpcPlan? Result { get; set; }

        internal void PrepareEligibility(NpcCandidate[] targets, NpcCandidate[] available)
        {
            if (_prepareEligibility is { } prepare)
                _copy._eligibility = prepare(targets, available);

            _prepareEligibility = null;
        }

        internal PlanningCheckpoint Capture(CampusSocialState liveSocial)
        {
            var input = new PlanningInputsCheckpoint(Inputs.Actor, Inputs.Period, Inputs.Candidates.ToArray(), Inputs.Subjects?.ToArray());
            CampusPlanningSocialCheckpoint world = Inputs.Social.CapturePlanning(Inputs.Details, Inputs.Actor.Seat, _initialStatus, liveSocial);
            var progress = new PlanningProgress(_scoreSteps, _draws.Capture(), _initialRetry, _copy._eligibility!);

            return new PlanningCheckpoint(input, world, _copy._preferences!, progress);
        }

        internal void Replay(PlanningProgress progress, bool startWorker)
        {
            _draws.BeginReplay(progress.Draws);

            for (; _scoreSteps < progress.ScoreSteps; _scoreSteps++)
            {
                if (!_steps.MoveNext())
                    throw new InvalidDataException("The saved NPC planning phase is past its completed result.");

                if (startWorker && _scoreSteps + 1 == progress.ScoreSteps)
                    OutstandingScore = Task.Run(_steps.Current);
                else
                    _steps.Current();
            }

            _draws.EndReplay();
        }

        internal bool Advance()
        {
            // The next eligible physics tick owns the next transition, independent of worker completion time.
            OutstandingScore?.GetAwaiter().GetResult();

            if (!_steps.MoveNext())
            {
                Completed = true;

                return true;
            }

            // Only the coefficient pass runs on a worker. The next draw comes from the physics tick.
            OutstandingScore = Task.Run(_steps.Current);
            _scoreSteps++;

            return false;
        }

        internal bool PreferencesMatch(NpcPlanner live)
        {
            PlanningPreferences preferences = _copy._preferences!;

            if (preferences.AutoPlayer != live.AutoPlayer)
                return false;

            foreach (string key in PlanningFlags)
            {
                if (preferences.Enabled.Contains(key) != live.Setting(key))
                    return false;
            }

            return true;
        }

        internal bool StillEligible(NpcPlanner live, PlanningInputs current, NpcPlan plan)
        {
            if (RestoredMeeting is { } meeting)
                return current.Social.PlannedMeetingIsCurrent(current.Actor.Seat, meeting, Inputs.Social);

            if (plan.TargetSeat is not { } seat)
                return true;

            foreach (NpcCandidate candidate in current.Subjects!)
            {
                if (candidate.Seat != seat)
                    continue;

                if (!live.MaySelectOrdinaryCandidate(current.Actor.Seat, seat, current.Details) || !live.CanTarget(plan.Action, candidate, current))
                    return false;

                return plan.AboutSeat is not { } about || CanSelectAbout(plan.Action, seat, about, current);
            }

            return false;
        }

        internal void Commit(NpcPlanner live, CampusSocialState social)
        {
            int seat = Inputs.Actor.Seat;

            if (_copy._pendingRetries.TryGetValue(seat, out byte retry))
                live._pendingRetries[seat] = retry;
            else
                live._pendingRetries.Remove(seat);

            social.ApplyPlannedSelectionHistory(seat, Inputs.Social);

            if (_readMeetings is not null)
                foreach (int recipient in _readMeetings)
                {
                    if (social.PlannedMeetingIsCurrent(seat, recipient, Inputs.Social))
                        social.ActiveMeetingCommand(seat, recipient);
                }
        }

        internal void AgeActionWeights()
        {
            if (_aged)
                return;

            _aged = true;
            PassiveWeights = null;
            BranchWeights.Clear();
            _actionWeights?.Clear();
            HasEligibleTriad = null;
            _recipientWeights?.Clear();
            _topicWeights?.Clear();
        }

        internal void ReadMeeting(int recipient)
        {
            (_readMeetings ??= []).Add(recipient);
        }
    }
}