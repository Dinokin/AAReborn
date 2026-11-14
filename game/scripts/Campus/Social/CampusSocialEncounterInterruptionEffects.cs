internal sealed partial class CampusSocialState
{
    private float[][]? _encounterInterruptionMoods;
    private float[][]? _encounterEndRelationships;
    private float[][]? _encounterNoticeRelationships;
    private float[][]? _encounterInterruptionTraits;
    private bool _loadedEncounterInterruptionEffects;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CampusEncounterInterruptionResult, object>
        _appliedEncounterInterruptions = new();

    internal void ApplyEncounterInterruption(CampusEncounterInterruptionResult result,
        CampusEncounterRequest? original = null, Func<int>? draw = null)
    {
        if (_appliedEncounterInterruptions.TryGetValue(result, out _) ||
            result.Interruption is not { Action: 66 or 67 } interruption ||
            !_actors.TryGetValue(interruption.ObserverSeat, out var observer) ||
            !_actors.TryGetValue(interruption.TargetSeat, out var target) ||
            !_actors.TryGetValue(interruption.OtherSeat, out var other) ||
            observer == target || observer == other || target == other)
        {
            return;
        }

        if (!_loadedEncounterInterruptionEffects)
        {
            _loadedEncounterInterruptionEffects = true;
            _encounterInterruptionMoods = ReadActivityTable("jg2_01_01_04.lst", 34, 9);
            _encounterEndRelationships = ReadActivityTable("jg2_01_02_04.lst", 34, 24);
            _encounterNoticeRelationships = ReadActivityTable("jg2_01_02_05.lst", 13, 16);
            _encounterInterruptionTraits = ReadActivityTable("jg2_00_00_04.lst", 40, 2);
        }
        if (_encounterInterruptionMoods is null || _encounterEndRelationships is null ||
            _encounterNoticeRelationships is null || _encounterInterruptionTraits is null || GetRules() is not { } rules)
        {
            return;
        }

        _appliedEncounterInterruptions.Add(result, new());
        draw ??= Draw;
        Actor[] roles = [observer, target, other];

        if (interruption.Action == 66)
        {
            // 44DC90 swaps the two winners into 0=intervenor,1=approached. The
            // early refusal path in44DAB0 uses -1 for Avoid and2 for Pardon.
            int outcome = result.Choice < 0 ? result.Response == 0 ? -1 : 2 :
                result.Choice switch
                {
                    0 => 1,
                    1 => 0,
                    var value => value
                };
            bool forced = original?.Action == 38;

            bool OtherAggressor()
            {
                return forced && original!.InitiatorSeat == other.Seat;
            }

            bool Reluctant(Actor actor)
            {
                return forced && original!.RecipientSeat == actor.Seat;
            }
            // Native order is three moods first, then six directed relationships.
            for (int role = 0; role < roles.Length; role++)
            {
                ApplyMood(roles[role], CampusEncounterInterruptionEffects.EndMoodRow(
                    role,
                    outcome,
                    forced,
                    Reluctant(roles[role])));
            }

            for (int role = 0; role < roles.Length; role++)
            {
                //5452D0 is called once per owner; earlier directed updates can
                // change the pair's levels before the next owner's row is chosen.
                int row = CampusEncounterInterruptionEffects.EndRelationshipRow(
                    outcome,
                    forced,
                    RelationshipLevel(target.Seat, other.Seat, 0) == 0,
                    RelationshipLevel(other.Seat, target.Seat, 0) == 0,
                    OtherAggressor());
                if (role == 0)
                {
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        0,
                        observer,
                        other);
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        1,
                        observer,
                        target);
                }
                else if (role == 1)
                {
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        4,
                        target,
                        other);
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        5,
                        target,
                        observer);
                }
                else
                {
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        2,
                        other,
                        observer);
                    ApplyRelationship(
                        _encounterEndRelationships,
                        row,
                        3,
                        other,
                        target);
                }
            }
        }
        else
        {
            //457A10→543240: the observer's two blocks, then each participant's
            // block toward the observer. No participant-to-participant block.
            ApplyRelationship(
                _encounterNoticeRelationships,
                9,
                0,
                observer,
                target);
            ApplyRelationship(
                _encounterNoticeRelationships,
                9,
                1,
                observer,
                other);
            ApplyRelationship(
                _encounterNoticeRelationships,
                CampusEncounterInterruptionEffects.NoticeRelationshipRow(IsNeutral(target.Seat, observer.Seat),
                    IsNeutral(target.Seat, other.Seat)),
                2,
                target,
                observer);
            ApplyRelationship(
                _encounterNoticeRelationships,
                CampusEncounterInterruptionEffects.NoticeRelationshipRow(IsNeutral(other.Seat, observer.Seat),
                    IsNeutral(other.Seat, target.Seat)),
                3,
                other,
                observer);
            //53E2D0 reads the resulting current relationships after those updates.
            ApplyMood(observer, IsNeutral(observer.Seat, target.Seat) && IsNeutral(observer.Seat, other.Seat) ? 6 : 5);
            ApplyMood(target, IsNeutral(target.Seat, observer.Seat) ? 7 : 8);
            ApplyMood(other, IsNeutral(other.Seat, observer.Seat) ? 7 : 8);
        }

        void ApplyRelationship(
            float[][] table,
            int row,
            int block,
            Actor owner,
            Actor recipient)
        {
            if ((uint)row >= table.Length || !_relationships.TryGetValue((owner.Seat, recipient.Seat), out var relation))
            {
                return;
            }

            var source = table[row].AsSpan(block * 4, 4);
            int[] points = [(int)source[0], (int)source[1], (int)source[2], (int)source[3]];
            //545440/543240 skip a zero BASE sum, but do not gate again after
            // trait/orientation/backlog scaling. Preserve that distinction.
            if (points.Sum() != 0)
            {
                rules.ApplyRelationshipValues(
                    points,
                    owner,
                    recipient,
                    relation,
                    draw,
                    requireTransformedSum: false);
            }
        }

        void ApplyMood(Actor owner, int row)
        {
            if ((uint)row >= _encounterInterruptionMoods.Length)
            {
                return;
            }

            var points = CampusEncounterInterruptionEffects.MoodPoints(_encounterInterruptionMoods[row],
                _encounterInterruptionTraits, owner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(points, draw);
            //53E100→53F480 attributes a >=30 transformed mood axis to both
            //other participants, before520F50 refreshes the mood-source opinions.
            foreach (var recipient in roles)
            {
                if (recipient != owner)
                {
                    owner.RecordMoodSources(recipient, points);
                }
            }
        }
    }

}

internal static class CampusEncounterInterruptionEffects
{
    internal static int EndMoodRow(
        int ownerRole,
        int outcome,
        bool forced,
        bool reluctant)
    {
        int start = ownerRole == 0 || !forced ? 19 : reluctant ? 24 : 29;

        return start + (ownerRole == 2 ? outcome == 2 ? 4 : 2 : outcome == 2 ? 3 :
            outcome == ownerRole ? 0 : 1);
    }

    internal static int EndRelationshipRow(
        int outcome,
        bool forced,
        bool targetLovesOther,
        bool otherLovesTarget,
        bool otherIsAggressor)
    {
        if ((uint)outcome > 3)
        {
            return -1;
        }

        int start = !forced || targetLovesOther && otherLovesTarget ? 6 :
            !targetLovesOther && otherLovesTarget ? otherIsAggressor ? 18 : 26 :
            targetLovesOther && !otherLovesTarget ? otherIsAggressor ? 22 : 30 :
            otherIsAggressor ? 10 : 14;

        return start + outcome;
    }

    internal static int NoticeRelationshipRow(bool neutralTowardObserver, bool neutralTowardPartner)
    {
        return 9 + (neutralTowardObserver ? 2 : 0) + (neutralTowardPartner ? 1 : 0);
    }

    internal static int[] MoodPoints(float[] source, float[][] traits, Func<int, bool> hasTrait)
    {
        const int unstableTrait = 16;
        const int unstableTraitRow = 17;
        const int secondAxisTrait = 19;
        const int secondAxisTraitRow = 20;
        const int secondTraitAxis = 6;
        int[] moodTraits = [9, 10, 11, 18, 12, 17, 13, 14, 15];
        int[] traitRows = [10, 11, 12, 19, 13, 18, 14, 15, 16];
        var points = new int[moodTraits.Length];

        for (int axis = 0; axis < points.Length; axis++)
        {
            int value = (int)source[axis];

            // Each trait step uses C# float arithmetic before truncating to an integer.
            if (hasTrait(unstableTrait))
            {
                float scaledValue = value * traits[unstableTraitRow][0];
                value = (int)scaledValue;
            }
            else
            {
                int axisTrait = moodTraits[axis];

                if (hasTrait(axisTrait))
                {
                    int traitRow = traitRows[axis];
                    float scaledValue = value * traits[traitRow][0];
                    value = (int)scaledValue;
                }

                if (axis == secondTraitAxis && hasTrait(secondAxisTrait))
                {
                    float scaledValue = value * traits[secondAxisTraitRow][0];
                    value = (int)scaledValue;
                }
            }

            points[axis] = value;
        }

        return points;
    }
}
