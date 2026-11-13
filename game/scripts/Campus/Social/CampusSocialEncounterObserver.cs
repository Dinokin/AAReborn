internal sealed partial class CampusSocialState
{
    private float[][]? _encounterObserverFactors;
    private bool _loadedEncounterObserverFactors;

    internal int[] EncounterObserverWeights(
        int observer,
        int first,
        int second,
        IReadOnlyList<int> sameRoomOthers,
        IReadOnlySet<int> encounterSeats,
        IReadOnlySet<int> busySeats,
        IReadOnlySet<int>? pairedSeats = null,
        bool pairNative32 = false,
        bool firstForced = false)
    {
        if (!_loadedEncounterObserverFactors)
        {
            _loadedEncounterObserverFactors = true;
            _encounterObserverFactors = ReadActivityTable("jg2_01_06_01.lst", 136, 12);
        }
        if (_encounterObserverFactors is null || observer == first || observer == second || first == second ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(first, out var a) ||
            !_actors.TryGetValue(second, out var b) ||
            !_relationships.TryGetValue((observer, first), out var toFirst) ||
            !_relationships.TryGetValue((observer, second), out var toSecond))
        {
            return new int[CampusEncounterObserverRules.Tokens.Length];
        }

        var rows = new bool[136];
        for (int trait = 0; trait < 39; trait++)
        {
            rows[trait + 1] = actor.HasTrait(trait) && (trait != 18 || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)mood < 9)
        {
            rows[40 + mood] = true;
        }

        if ((uint)actor.Virtue < 5)
        {
            rows[49 + actor.Virtue] = true;
        }

        if ((uint)actor.Sociability < 5)
        {
            rows[54 + actor.Sociability] = true;
        }

        rows[59] = observer == 24;
        bool lovesFirst = actor.HasLover(first), lovesSecond = actor.HasLover(second);
        rows[lovesFirst && lovesSecond ? 63 : lovesFirst || lovesSecond ? 64 : 65] = true;
        int low = Math.Min(toFirst.Levels[0], toSecond.Levels[0]);
        int high = Math.Max(toFirst.Levels[0], toSecond.Levels[0]);
        int loveRow = (low, high) switch
        {
            (0, 0) => 70,
            (0, 1) => 71,
            (1, 1) => 72,
            (0, 2) => 73,
            (1, 2) => 74,
            (2, 2) => 75,
            _ => -1
        };
        if (loveRow >= 0)
        {
            rows[loveRow] = true;
        }

        rows[76] = toFirst.Dominates(0) || toFirst.Dominates(1) || toSecond.Dominates(0) || toSecond.Dominates(1);
        rows[82] = !CanJoinEncounterGroup(observer, first, second);

        // 591Dxx iterates class seats strongly loved/liked by the observer. These tests
        // deliberately do not restrict the intermediary to sameRoomOthers.
        foreach (var other in _actors.Values)
        {
            if (!_relationships.TryGetValue((observer, other.Seat), out var relation) ||
                relation.Levels[0] != 0 && relation.Levels[1] != 0)
            {
                continue;
            }

            rows[83] |= other.HasLover(first) || other.HasLover(second);
            if (_relationships.TryGetValue((other.Seat, first), out var otherFirst) &&
                _relationships.TryGetValue((other.Seat, second), out var otherSecond))
            {
                rows[84] |= otherFirst.Levels[0] == 0 || otherFirst.Levels[1] == 0 ||
                    otherSecond.Levels[0] == 0 || otherSecond.Levels[1] == 0;
            }
        }
        rows[91] = HasAgreement(first) || HasAgreement(second);
        rows[93] = a.Gender == b.Gender && actor.Orientation < 2;
        rows[94] = a.Gender != b.Gender && actor.Orientation > 2;
        rows[107] = sameRoomOthers.Count >= 3;
        rows[118] = sameRoomOthers.Count(encounterSeats.Contains) >= 3;
        rows[119] = pairedSeats is not null && sameRoomOthers.Any(pairedSeats.Contains);
        // 5852F0 reads status88: this-period received acceptances, reset by519FD0.
        rows[122] = _recent.Any(
            entry => entry.Key.Recipient == observer && entry.Key.Action == 8 &&
            entry.Value.Acceptances != 0);
        rows[123] = actor.HasTrait(25) && lovesFirst == lovesSecond;
        int eligible = sameRoomOthers.Count(
            seat => (uint)seat < ClassSaves.SeatCount &&
            actor.HasLover(seat) && _relationships.TryGetValue((observer, seat), out var relation) &&
            relation.Levels[0] == 0 && actor.Status.PairEncounterCount(seat) != 0 && !History65(seat) &&
            !encounterSeats.Contains(seat) && !busySeats.Contains(seat) &&
            actor.Status.EncounterAgreement(1, seat) is not 0 &&
            actor.Status.EncounterAgreement(0, seat) is null);
        rows[124] = eligible == 1;
        rows[125] = eligible == 0;
        rows[129] = actor.HasTrait(2) && (a.Gender == 0 || b.Gender == 0);
        rows[130] = actor.HasTrait(3) && (a.Gender == 1 || b.Gender == 1);
        rows[131] = History65(first) || History65(second);
        rows[132] = a.HasTrait(26) || a.HasTrait(34) || b.HasTrait(26) || b.HasTrait(34);
        rows[134] = pairNative32;
        rows[135] = firstForced;

        return CampusEncounterObserverRules.Evaluate(_encounterObserverFactors, rows);

        bool HasAgreement(int seat)
        {
            return actor.Status.EncounterAgreement(0, seat) is not null ||
            actor.Status.EncounterAgreement(1, seat) is not null;
        }

        bool History65(int seat)
        {
            return actor.Events(65).Any(
                entry => entry.Class < 3 && entry.Value == 1 &&
                    entry.Matches(-1, observer, seat));
        }
    }

    // 4E2260: the existing paired encounter can be joined only by the original
    // manual male player/two female relationship configuration. No generic proximity shortcut.
    internal bool CanJoinEncounterGroup(int observer, int first, int second)
    {
        if (CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(first, out var a) ||
            !_actors.TryGetValue(second, out var b) || observer == first || observer == second || first == second)
        {
            return false;
        }

        Actor[] members = [actor, a, b];
        var men = members.Where(
            member => member.Gender == 0).ToArray();
        var women = members.Where(
            member => member.Gender != 0).ToArray();
        if (men.Length != 1 || women.Length != 2 || !men[0].IsPlayer ||
            women.Any(
                woman => !woman.HasEncounterExperience) || women.Any(
                    woman => !men[0].HasLover(woman.Seat)))
        {
            return false;
        }

        foreach (var member in members)
        {
            foreach (var other in members.Where(
                other => other != member))
            {
                if (!member.HasOpinion(other.Seat) || member.Opinion(other.Seat, 6) ||
                    member.Gender != 0 && (!_relationships.TryGetValue((member.Seat, other.Seat), out var relation) ||
                        relation.Levels[0] != 0))
                {
                    return false;
                }
            }

            if (Enumerable.Range(0, ClassSaves.SeatCount).Any(
                seat =>
                member.Status.EncounterAgreement(0, seat) is not null || member.Status.EncounterAgreement(1, seat) is not null))
            {
                return false;
            }
        }

        return true;
    }
}
