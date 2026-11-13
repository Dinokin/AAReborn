using System.Globalization;
using System.Text;

internal readonly record struct NpcCandidate(int Seat, int Room);
internal readonly record struct NpcPlan(int Action, int? TargetSeat, int Room, int? AboutSeat = null);

internal sealed partial class NpcPlanner(Func<int> draw, Func<int, bool>? hasVisitedClassroom = null)
{
    private const string Tables = "jg2p00_00_00";
    private const int AttemptLimit = 4;
    private static readonly float NativeUnit = BitConverter.Int32BitsToSingle(0x38000100);
    private readonly record struct ActionColumns(int Action, int Recipient, int? About, int? AboutSelf);

    private readonly float[][] _branch = ReadTable("03_00");
    private readonly float[][] _passive = ReadTable("04_00");
    private readonly float[][] _rooms = ReadTable("04_01");
    private readonly float[][] _groupFactors = ReadTable("05_00");
    private readonly int[][] _groups = ReadTable("05_01").Select(row => row
        .Where(value => value == (int)value && IsOrdinary((int)value))
        .Select(value => (int)value).Distinct().ToArray()).ToArray();
    private readonly float[][] _actionFactors = ReadTable("05_02");
    private readonly float[][] _targetFactors = ReadTable("05_03");
    private readonly Dictionary<int, ActionColumns> _columns = ReadColumns();

    internal NpcPlan Plan(int actorSeat, int actorRoom, CampusPeriod period, ClassData details,
        IReadOnlyList<NpcCandidate> candidates, CampusSocialState social, int attempt = 0,
        IReadOnlyList<NpcCandidate>? aboutCandidates = null)
    {
        if (!details.Roster.TryGetValue(actorSeat, out var member))
            return new(-1, null, actorRoom);

        var targets = candidates.Where(candidate => candidate.Seat != actorSeat &&
            candidate.Room is >= 0 and < 40 && !RestrictedRoom(candidate.Room, member.Gender) &&
            !Setting(candidate.Seat == details.PlayerSeat ? "disable_npc_to_pc_action" : "disable_npc_to_npc_action") &&
            details.Roster.ContainsKey(candidate.Seat)).OrderBy(candidate => candidate.Seat).ToArray();
        var nearby = targets.Where(candidate => candidate.Room == actorRoom).ToArray();
        int sociability = Math.Clamp(social.Sociability(actorSeat), 0, 4);
        int mood = Mood(actorSeat, social);
        for (int index = 0; targets.Length > 0 && index < AttemptLimit; index++)
        {
            int retry = Math.Clamp(attempt, 0, 3) + index;
            if (Pick(new[] { (0, BranchWeight(0, retry)), (1, BranchWeight(1, retry)) }) != 1)
                break;
            var selected = TryTargeted(actorSeat, actorRoom, period, mood, sociability, details, targets,
                aboutCandidates ?? targets, social);
            // 579E1D ages selection history before checking whether the targeted attempt succeeded.
            social.AgeSelectionHistory(actorSeat);
            if (selected is { } plan)
                return plan;
        }
        return PlanPassive(actorSeat, actorRoom, period, details, member, candidates, sociability, mood, social);

        float BranchWeight(int column, int retry)
        {
            float weight = Factor(_branch, 0, column) * Factor(_branch, 1 + sociability, column) *
                Factor(_branch, 6 + mood, column);
            if (details.Roster.Keys.Any(other => social.HasLover(actorSeat, other)) &&
                nearby.Any(target => !social.HasLover(actorSeat, target.Seat)))
                weight *= Factor(_branch, 19, column);
            if (nearby.Any(target => Affinity(actorSeat, target.Seat, social) == 0))
                weight *= Factor(_branch, 20, column);
            if (nearby.Any(target => Affinity(actorSeat, target.Seat, social) < 2))
                weight *= Factor(_branch, 21, column);
            if (nearby.Length == 1)
                weight *= Factor(_branch, 22, column);
            if (details.Roster.Keys.All(other => social.RelationshipCount(actorSeat, other, 0) == 0 &&
                social.RelationshipCount(actorSeat, other, 1) == 0))
                weight *= Factor(_branch, 23, column);
            if (retry > 0)
                weight *= Factor(_branch, 23 + Math.Min(retry, 3), column);
            return weight;
        }
    }

    private NpcPlan? TryTargeted(int seat, int room, CampusPeriod period, int mood, int sociability, ClassData details,
        NpcCandidate[] targets, IReadOnlyList<NpcCandidate> subjects, CampusSocialState social)
    {
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        int group = Pick(Enumerable.Range(0, _groups.Length).Where(index => _groups[index].Any(IsEnabled))
            .Select(index => (index, GroupWeight(index, seat, room, period, mood, sociability, details, targets, social))));
        if (group < 0)
            return null;

        var actionWeights = _groups[group].Where(IsEnabled)
            .Select(id => (Id: id, Weight: ActionWeight(id, seat, room, period, mood, details, targets, subjects, social))).ToArray();
        int action = Pick(actionWeights);
        if (action < 0 || !Accepted(actionWeights.First(item => item.Id == action).Weight))
            return null;

        var columns = _columns[action];
        bool groupAction = CampusGroupRules.Supports(action);
        var recipientWeights = targets.Where(target => groupAction || CanTarget(target))
            .Select(target => (Id: target.Seat, Weight: RecipientWeight(action, columns.Recipient, seat, target,
                null, period, mood, details, social)))
            .ToArray();
        int recipient = Pick(recipientWeights);
        if (recipient < 0 || !Accepted(recipientWeights.First(item => item.Id == recipient).Weight))
            return null;

        if (groupAction && action != 61)
        {
            int destination = CampusGroupRules.Destination(action, seat, details);
            return destination is >= 0 and < 40 && targets.Any(target => CampusGroupRules.CanInvite(action, seat, room,
                    target, details, includeManualPlayer: !Setting("pc_auto_mode")))
                ? new NpcPlan(action, null, destination) : null;
        }

        int? about = null;
        if (columns.About is { } aboutColumn)
        {
            var others = subjects.Where(candidate => candidate.Seat != recipient && candidate.Seat != seat &&
                candidate.Room is >= 0 and < 40 && details.Roster.ContainsKey(candidate.Seat));
            if (columns.AboutSelf is not null)
                others = others.Append(new NpcCandidate(seat, room));
            int chosen = Pick(others.OrderBy(candidate => candidate.Seat)
                .Select(candidate => (candidate.Seat, RecipientWeight(action,
                    candidate.Seat == seat ? columns.AboutSelf!.Value : aboutColumn, seat, candidate, recipient,
                    period, mood, details, social))), lastAtBoundary: true);
            if (chosen < 0 || !groupAction && !social.CanAttemptAbout(action, seat, recipient, chosen))
                return null;
            about = chosen;
        }
        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (action == 61)
            return new NpcPlan(action, null, room, about);
        return new NpcPlan(action, recipient, targets.First(target => target.Seat == recipient).Room, about);

        bool CanTarget(NpcCandidate target) => action switch
        {
            81 or 82 => social.CanPlanSpecialAttack(action, seat, target.Seat, details.Weekday, period),
            41 => social.CanResolveRomance(action, seat, target.Seat, details, target.Room),
            _ when CampusSocialState.IsEncounterConversation(action) => social.CanResolveConflict(action, seat, target.Seat),
            _ => social.CanAttempt(action, seat, target.Seat),
        };

        bool IsEnabled(int id) => _columns.ContainsKey(id) && (CampusGroupRules.Supports(id)
            ? !Setting("disable_everyone_actions") : CampusSocialState.IsEncounterConversation(id) ? IsEncounterEnabled(id) :
                id is 81 or 82 ? targets.Any(target =>
                    social.CanPlanSpecialAttack(id, seat, target.Seat, details.Weekday, period)) :
                id == 41 || social.SupportsAction(id) && (id != 13 || !Setting("disable_insults_and_rumors")));
    }

    private NpcPlan PlanPassive(int seat, int room, CampusPeriod period, ClassData details, RosterMember member,
        IReadOnlyList<NpcCandidate> candidates, int sociability, int mood, CampusSocialState social)
    {
        int clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member) ?? 29;
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        bool diligent = social.HasTrait(seat, 29);
        // The remaining native passive tokens are clothing changes and leaving campus.
        int operation = Pick(new[] { (1, OperationWeight(1)), (2, Setting("disable_training_study_and_clubs") ? 0 : OperationWeight(2)) });
        if (operation == 2)
        {
            int exercise = Pick(Enumerable.Range(0, 3).Select(kind => (kind, TrainingWeight(kind))));
            if (exercise >= 0)
                return new(108 + exercise, null, exercise == 0 ? 18 : exercise == 1 ? 29 : clubRoom);
        }

        int destination = Pick(Enumerable.Range(0, 40).Where(id => !RestrictedRoom(id, member.Gender))
            .Select(id => (id, RoomWeight(id))));
        return new(-1, null, destination < 0 ? room : destination);

        float OperationWeight(int column)
        {
            float weight = Factor(_passive, 0, column) * Factor(_passive, 1 + mood, column);
            weight = Apply(weight, _passive, 10, column, social.HasTrait(seat, 14));
            weight = Apply(weight, _passive, 11, column, diligent);
            weight = Apply(weight, _passive, 12, column, period != CampusPeriod.Evening);
            weight = Apply(weight, _passive, 22, column, member.Gender == 0 ? room is 4 or 6 : room is 5 or 7);
            return Apply(weight, _passive, 27, column, seat == 24);
        }

        float TrainingWeight(int column)
        {
            // 586FF0 reads the first 14 rows of the room table for training, too.
            float weight = Factor(_rooms, 0, column) * Factor(_rooms, category < 5 ? 4 : category < 7 ? 5 : 6, column);
            int week = Math.Max(details.CycleDay - 1, 0) / 7;
            if (week is 1 or 3 or 5)
                weight *= Factor(_rooms, 1 + (week - 1) / 2, column);
            return NativeIntegerWeight(Apply(weight, _rooms, 13, column, diligent));
        }

        float RoomWeight(int id)
        {
            float weight = Factor(_rooms, 0, id);
            int weekday = (int)details.Weekday;
            weight *= Factor(_rooms, seat == 24 ? 11 : weekday == 0 ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekday, id);
            weight *= Factor(_rooms, weekday == 0 ? 15 : 16, id);
            weight = Apply(weight, _rooms, 18, id, social.HasTrait(seat, 23));
            weight = Apply(weight, _rooms, 19, id, diligent);
            if (id == clubRoom && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
                weight *= Factor(_rooms, period == CampusPeriod.BeforeClass ? 23 : 24, id);
            if (sociability <= 1 && id != room && !candidates.Any(candidate => candidate.Room == id))
                weight *= Factor(_rooms, 25 + sociability, id);
            weight *= Factor(_rooms, 32 + member.Gender, id);
            weight = Apply(weight, _rooms, 34 + member.Gender, id, social.HasTrait(seat, 32));
            return NativeIntegerWeight(weight);
        }
    }

    private static int Affinity(int seat, int other, CampusSocialState social) =>
        Math.Min(social.RelationshipLevel(seat, other, 0), social.RelationshipLevel(seat, other, 1));

    private static int OrientationPair(int seat, bool sameGender, CampusSocialState social) => social.Orientation(seat) switch
    {
        0 => sameGender ? -1 : 1,
        1 => sameGender ? 0 : 1,
        2 => 1,
        3 => sameGender ? 1 : 0,
        4 => sameGender ? 1 : -1,
        _ => 0,
    };

    private static int Mood(int seat, CampusSocialState social) =>
        Setting("everyone_in_mood") ? 6 : Math.Clamp(social.Mood(seat), 0, 8);

    private bool HasVisitedClassroom(int seat, int room) => room == 19 || hasVisitedClassroom?.Invoke(seat) == true;

    private static bool RestrictedRoom(int room, int gender) => gender == 0
        ? room is 5 or 7 or 21 : room is 4 or 6 or 20;

    private static bool Setting(string key) => GameSettings.Instance?.GetValue("additional", key).AsBool() == true;

    private bool Accepted(float weight) => weight > 0 && draw() * NativeUnit * 100 <= weight;

    private int Pick(IEnumerable<(int Id, float Weight)> candidates, bool lastAtBoundary = false)
    {
        var choices = candidates.Where(item => item.Weight > 0 && float.IsFinite(item.Weight)).ToArray();
        if (choices.Length == 0)
            return -1;
        float total = 0;
        foreach (var item in choices)
            total += item.Weight;
        float threshold = draw() * NativeUnit * total;
        float end = 0;
        int selected = -1;
        foreach (var item in choices)
        {
            float start = end;
            end += item.Weight;
            if (threshold < start || threshold > end)
                continue;
            if (!lastAtBoundary)
                return item.Id;
            selected = item.Id;
        }
        return selected;
    }

    private static float NativeIntegerWeight(float weight) => weight is >= 0.01f and < 1 ? 1
        : MathF.Round(weight, MidpointRounding.AwayFromZero);

    private static float Apply(float weight, float[][] table, int row, int column, bool enabled) =>
        enabled ? weight * Factor(table, row, column) : weight;

    private static float Factor(float[][] table, int row, int column) =>
        (uint)row < table.Length && (uint)column < table[row].Length ? table[row][column] : 0;

    private static bool IsOrdinary(int action) => CampusSocialState.IsEncounterConversation(action) ||
        action is >= 0 and <= 26 or 31 or 41 or >= 53 and <= 57 or 61 or 81 or 82;

    private static Dictionary<int, ActionColumns> ReadColumns()
    {
        var rows = ReadTable("05_08");
        var columns = new Dictionary<int, ActionColumns>();
        for (int ordinal = 0; ordinal < rows.Length; ordinal++)
        {
            var row = rows[ordinal];
            if (row.Length < 3 || row[0] != (int)row[0] || !IsOrdinary((int)row[0]) || row[1] is not (0 or 1 or 2))
                continue;
            int count = (int)row[1] + 1;
            if (row.Length < count + 2 || row.Skip(2).Take(count).Any(value => value is < 0 or >= 109 || value != (int)value))
                continue;
            columns.TryAdd((int)row[0], new ActionColumns(ordinal, (int)row[2], count > 1 ? (int)row[3] : null,
                count > 2 ? (int)row[4] : null));
        }
        return columns;
    }

    private static float[][] ReadTable(string suffix)
    {
        var bytes = Assets.Instance.ReadMember(Tables, $"jg2_01_{suffix}.lst");
        return bytes is null ? [] : Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r', '\t').Split('\t').Select(cell =>
                float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
                    ? value : -1).ToArray()).ToArray();
    }
}
