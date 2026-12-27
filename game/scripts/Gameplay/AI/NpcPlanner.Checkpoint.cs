using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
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

    internal sealed record PlanningInputsCheckpoint(NpcCandidate Actor, CampusPeriod Period, NpcCandidate[] Candidates, NpcCandidate[]? Subjects);

    internal sealed record PlanningProgress(int ScoreSteps, int[] Draws, byte? InitialRetry, Eligibility Eligibility);

    internal sealed record PlanningCheckpoint(PlanningInputsCheckpoint Input, CampusPlanningSocialCheckpoint World, PlanningPreferences Preferences, PlanningProgress Progress)
    {
        internal Dictionary<string, OriginalPlannerTables.Table>? ValidatedTables { get; set; }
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
}