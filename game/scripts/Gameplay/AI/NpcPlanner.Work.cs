using System.Numerics;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private static readonly string[] PlanningFlags = ["disable_npc_to_pc_action", "disable_npc_to_npc_action", "disable_auto_pc_action", "disable_everyone_actions", "disable_intimate_actions", "disable_insults_and_rumors", "disable_violence", "disable_commands", "disable_club_invitations", "disable_ask_to_be_lover", "disable_breakup", "disable_close_contact", "prevent_npc_going_home", "disable_sexual_acts_outside_scenes", "disable_training_study_and_clubs", "everyone_in_mood"];

    private bool AutoPlayer => _preferences?.AutoPlayer ?? GameSession.EffectiveAutoPlayer;

    internal static ushort PackPlanningFlags(PlanningPreferences preferences)
    {
        ushort flags = 0;

        for (var index = 0; index < PlanningFlags.Length; index++)
        {
            if (preferences.Enabled.Contains(PlanningFlags[index]))
                flags |= (ushort)(1 << index);
        }

        return flags;
    }

    internal static PlanningPreferences UnpackPlanningFlags(bool autoPlayer, ushort flags)
    {
        HashSet<string> enabled = [];

        for (var index = 0; index < PlanningFlags.Length; index++)
        {
            if ((flags & (1 << index)) != 0)
                enabled.Add(PlanningFlags[index]);
        }

        return new PlanningPreferences(autoPlayer, enabled);
    }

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

    internal static void ValidatePlanningReplay(PlanningCheckpoint checkpoint, Func<string, string, byte[]?> readMember)
    {
        var tables = new Dictionary<string, OriginalPlannerTables.Table>(StringComparer.Ordinal);
        var planner = new NpcPlanner(UnexpectedDraw, new OriginalPlannerTables(readMember, tables));

        try
        {
            planner.RestorePlanning(checkpoint, null, false);
            checkpoint.ValidatedTables = tables;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException)
        {
            throw new InvalidDataException("The saved NPC scoring phase cannot be restored with the installed planning tables.", error);
        }

        static int UnexpectedDraw() => throw new InvalidDataException("Validation cannot draw new gameplay randomness.");
    }

    internal PlanningWork RestorePlanning(PlanningCheckpoint checkpoint, CampusSocialState? liveSocial, bool startWorker)
    {
        PlanningInputsCheckpoint saved = checkpoint.Input;
        var social = CampusSocialState.RestorePlanning(checkpoint.World, saved.Actor.Seat, liveSocial);

        var inputs = new PlanningInputs(saved.Actor, saved.Period, checkpoint.World.Details, social)
        {
            Candidates = saved.Candidates,
            Subjects = saved.Subjects
        };

        var draws = new PlanningDraws(draw);
        var copy = new NpcPlanner(this, social.SchoolDay, checkpoint.Preferences, draws.Next);
        copy.RestorePlanningRetry(saved.Actor.Seat, checkpoint.Progress.InitialRetry);
        var work = new PlanningWork(copy, inputs, PrepareEligibility, draws);
        work.Replay(checkpoint.Progress, startWorker);

        return work;

        Eligibility PrepareEligibility(NpcCandidate[] targets, NpcCandidate[] available) => checkpoint.Progress.Eligibility;
    }

    private void RestorePlanningRetry(int seat, byte? retry)
    {
        if (retry is { } initial)
            _pendingRetries.Add(seat, initial);
    }

    private Eligibility CaptureEligibility(PlanningInputs inputs, NpcCandidate[] targets, NpcCandidate[] available)
    {
        NpcCandidate actor = inputs.Actor;
        var result = new Eligibility(CharacterAppearanceState.HasSkirt(inputs.Details.Roster[actor.Seat], schoolDay?.Outfit(actor.Seat) ?? 0));
        uint subjects = 0;

        foreach (NpcCandidate subject in inputs.Subjects ?? inputs.Candidates)
        {
            if (subject.Seat != actor.Seat && subject.Room is >= 0 and < PlannerPublicRoomCount && inputs.Details.Roster.ContainsKey(subject.Seat))
                subjects |= 1u << subject.Seat;
        }

        foreach ((int action, OriginalActionColumns columns) in _columns)
        {
            if (!IsEnabled(action, available, inputs))
                continue;

            result.Actions.Add(action);

            if (CampusGroupRules.Supports(action))
                continue;

            uint allowedTargets = 0;

            foreach (NpcCandidate candidate in targets)
            {
                if (!CanTarget(action, candidate, inputs))
                    continue;

                allowedTargets |= 1u << candidate.Seat;

                if (!columns.About.HasValue)
                    continue;

                // Topic admission distinguishes the speaker, the listener, and other roster members.
                uint topics = subjects & ~(1u << candidate.Seat);

                if (topics != 0 && !CanSelectAbout(action, candidate.Seat, BitOperations.TrailingZeroCount(topics), inputs))
                    topics = 0;

                if (columns.AboutSelf.HasValue && CanSelectAbout(action, candidate.Seat, actor.Seat, inputs))
                    topics |= 1u << actor.Seat;

                result.Topics.Add((action, candidate.Seat), topics);
            }

            result.Targets.Add(action, allowedTargets);
        }

        return result;
    }

    private NpcCandidate[] OrdinaryTargets(PlanningInputs inputs)
    {
        return inputs.Candidates.Where(CanSelect).OrderBy(candidate => candidate.Seat).ToArray();

        bool CanSelect(NpcCandidate candidate) => candidate.Seat != inputs.Actor.Seat && candidate.Room is >= 0 and < PlannerPublicRoomCount && MaySelectOrdinaryCandidate(inputs.Actor.Seat, candidate.Seat, inputs.Details) && inputs.Details.Roster.ContainsKey(candidate.Seat);
    }

    private static NpcCandidate[] FilterPursuitTargets(NpcCandidate[] targets)
    {
        return Array.Exists(targets, candidate => candidate.RequiresContactPursuit) ? Array.FindAll(targets, candidate => !candidate.RequiresContactPursuit) : targets;
    }

    internal sealed record PlanningInputs(NpcCandidate Actor, CampusPeriod Period, ClassData Details, CampusSocialState Social)
    {
        internal required IReadOnlyList<NpcCandidate> Candidates { get; init; }
        internal IReadOnlyList<NpcCandidate>? Subjects { get; init; }
    }

    private sealed record TargetedAttempt(NpcCandidate[] Targets, IReadOnlyList<NpcCandidate> Subjects, int MoodAxis)
    {
        internal NpcCandidate[] TargetsWithoutPursuit { get; } = FilterPursuitTargets(Targets);
        internal int RoomPeers { get; set; }
        internal int[]? Roster { get; set; }
        internal CoefficientRows? HistoryRows { get; set; }
        internal NpcCandidate[]? Topics { get; set; }
        internal NpcCandidate[]? StalkTargets { get; set; }
    }

    private readonly record struct RecipientEvaluation(int Action, NpcCandidate Target, int? Listener, int Column);
    private readonly record struct RecipientAffection(int Love, bool Lover, RelationshipAxes PrimaryAxes);

    internal sealed record PlanningPreferences(bool AutoPlayer, HashSet<string> Enabled);

    internal sealed record PlanningInputsCheckpoint(NpcCandidate Actor, CampusPeriod Period, NpcCandidate[] Candidates, NpcCandidate[]? Subjects);

    internal sealed record PlanningProgress(int ScoreSteps, int[] Draws, byte? InitialRetry, Eligibility Eligibility);

    internal sealed record PlanningCheckpoint(PlanningInputsCheckpoint Input, CampusPlanningSocialCheckpoint World, PlanningPreferences Preferences, PlanningProgress Progress)
    {
        internal Dictionary<string, OriginalPlannerTables.Table>? ValidatedTables { get; set; }
    }

    internal sealed record Eligibility(bool ActorHasSkirt)
    {
        internal HashSet<int> Actions { get; } = [];
        internal Dictionary<int, uint> Targets { get; } = [];
        internal Dictionary<(int Action, int Recipient), uint> Topics { get; } = [];

        internal bool AllowsTarget(int action, int seat) => (Targets.GetValueOrDefault(action) & (1u << seat)) != 0;

        internal bool AllowsTopic(int action, int recipient, int seat) => (Topics.GetValueOrDefault((action, recipient)) & (1u << seat)) != 0;
    }

    internal sealed class PlanningDraws(Func<int> next)
    {
        private readonly List<int> _drawn = [];
        private int[]? _replay;

        internal int[] Capture() => _drawn.ToArray();

        internal void BeginReplay(int[] draws)
        {
            _replay = draws;
        }

        internal void EndReplay()
        {
            if (_drawn.Count != _replay!.Length)
                throw new InvalidDataException("The saved NPC planning draws do not match its scoring phase.");

            _replay = null;
        }

        internal int Next()
        {
            int drawn = _replay switch
            {
                null => next(),
                var replay when _drawn.Count < replay.Length => replay[_drawn.Count],
                _ => throw new InvalidDataException("The saved NPC planning draws end before its scoring phase.")
            };

            _drawn.Add(drawn);

            return drawn;
        }
    }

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