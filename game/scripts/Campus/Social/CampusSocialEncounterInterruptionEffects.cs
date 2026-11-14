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
        const int effectMoodRows = 34;
        const int effectMoodColumns = 9;
        const int endRelationshipRows = 34;
        const int endRelationshipColumns = 24;
        const int noticeRelationshipRows = 13;
        const int noticeRelationshipColumns = 16;
        const int effectTraitRows = 40;
        const int effectTraitColumns = 2;
        const int relationshipWidth = 4;
        const int noticeObserverRelationshipRow = 9;
        if (_appliedEncounterInterruptions.TryGetValue(result, out _) ||
            result.Interruption is not { Action: (int)CampusAction.ContestEncounter or EncounterInterruptionAction67 } interruption ||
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
            _encounterInterruptionMoods = ReadActivityTable("jg2_01_01_04.lst", effectMoodRows, effectMoodColumns);
            _encounterEndRelationships = ReadActivityTable("jg2_01_02_04.lst", endRelationshipRows, endRelationshipColumns);
            _encounterNoticeRelationships = ReadActivityTable("jg2_01_02_05.lst", noticeRelationshipRows, noticeRelationshipColumns);
            _encounterInterruptionTraits = ReadActivityTable("jg2_00_00_04.lst", effectTraitRows, effectTraitColumns);
        }
        if (_encounterInterruptionMoods is null || _encounterEndRelationships is null ||
            _encounterNoticeRelationships is null || _encounterInterruptionTraits is null || GetRules() is not { } rules)
        {
            return;
        }

        var applied = _appliedEncounterInterruptions;
        var marker = new object();
        applied.Add(result, marker);
        draw ??= Draw;
        Actor[] roles = [observer, target, other];

        if (interruption.Action == (int)CampusAction.ContestEncounter)
        {
            // 44DC90 swaps the two winners into 0=intervenor,1=approached. The
            // early refusal path in44DAB0 uses -1 for Avoid and2 for Pardon.
            int outcome = result.Choice < 0 ? result.Response == (int)CampusResponse.Refused ? -1 : 2 :
                result.Choice switch
                {
                    0 => 1,
                    1 => 0,
                    var value => value
                };
            bool forced = original?.Action == (int)CampusAction.ForceEncounter;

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
                global::CampusSocialState.Actor computedOwner = roles[role];
                int computedOwnerRole = role;
                int computedOutcome2 = outcome;
                bool computedForced2 = forced;
                bool computedReluctant = Reluctant(roles[role]);
                int computedRow = CampusEncounterInterruptionEffects.EndMoodRow(
                    computedOwnerRole,
                    computedOutcome2,
                    computedForced2,
                    computedReluctant);
                ApplyMood(computedOwner, computedRow);
            }

            for (int role = 0; role < roles.Length; role++)
            {
                //5452D0 is called once per owner; earlier directed updates can
                // change the pair's levels before the next owner's row is chosen.
                int computedOutcome = outcome;
                bool computedForced = forced;
                bool computedTargetLovesOther = RelationshipLevel(target.Seat, other.Seat, 0) == 0;
                bool computedOtherLovesTarget = RelationshipLevel(other.Seat, target.Seat, 0) == 0;
                bool computedOtherIsAggressor = OtherAggressor();
                int row = CampusEncounterInterruptionEffects.EndRelationshipRow(
                    computedOutcome,
                    computedForced,
                    computedTargetLovesOther,
                    computedOtherLovesTarget,
                    computedOtherIsAggressor);
                switch ((EncounterInterruptionRole)role)
                {
                    case EncounterInterruptionRole.Observer:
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
                        break;
                    case EncounterInterruptionRole.Target:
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
                        break;
                    case EncounterInterruptionRole.Other:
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
                        break;
                }
            }
        }
        else
        {
            //457A10→543240: the observer's two blocks, then each participant's
            // block toward the observer. No participant-to-participant block.
            ApplyRelationship(
                _encounterNoticeRelationships,
                noticeObserverRelationshipRow,
                0,
                observer,
                target);
            ApplyRelationship(
                _encounterNoticeRelationships,
                noticeObserverRelationshipRow,
                1,
                observer,
                other);
            float[][] computedTable = _encounterNoticeRelationships;
            bool computedNeutralTowardObserver = IsNeutral(target.Seat, observer.Seat);
            bool computedNeutralTowardPartner = IsNeutral(target.Seat, other.Seat);
            int computedRow2 = CampusEncounterInterruptionEffects.NoticeRelationshipRow(computedNeutralTowardObserver,
                    computedNeutralTowardPartner);
            ApplyRelationship(
                computedTable,
                computedRow2,
                2,
                target,
                observer);
            float[][] computedTable2 = _encounterNoticeRelationships;
            bool computedNeutralTowardObserver2 = IsNeutral(other.Seat, observer.Seat);
            bool computedNeutralTowardPartner2 = IsNeutral(other.Seat, target.Seat);
            int computedRow3 = CampusEncounterInterruptionEffects.NoticeRelationshipRow(computedNeutralTowardObserver2,
                    computedNeutralTowardPartner2);
            ApplyRelationship(
                computedTable2,
                computedRow3,
                3,
                other,
                observer);
            //53E2D0 reads the resulting current relationships after those updates.
            global::CampusSocialState.Actor computedOwner2 = observer;
            int computedRow4 = IsNeutral(observer.Seat, target.Seat) && IsNeutral(observer.Seat, other.Seat) ? 6 : 5;
            ApplyMood(computedOwner2, computedRow4);
            global::CampusSocialState.Actor computedOwner3 = target;
            int computedRow5 = IsNeutral(target.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(computedOwner3, computedRow5);
            global::CampusSocialState.Actor computedOwner4 = other;
            int computedRow6 = IsNeutral(other.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(computedOwner4, computedRow6);
        }

        if (original is not null && (target.IsPlayer || other.IsPlayer))
        {
            RefreshEncounterOpinions(target, other);
        }

        void ApplyRelationship(
            float[][] table,
            int row,
            int block,
            Actor owner,
            Actor recipient)
        {
            if ((uint)row >= table.Length)
            {
                return;
            }

            var relationships = _relationships;
            var key = (owner.Seat, recipient.Seat);
            if (!relationships.TryGetValue(key, out var relation))
            {
                return;
            }

            var values = table[row];
            int offset = block * relationshipWidth;
            var source = values.AsSpan(offset, relationshipWidth);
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

            var points = CampusEncounterInterruptionEffects.MoodPoints(
                _encounterInterruptionMoods[row],
                _encounterInterruptionTraits,
                owner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(
                points,
                draw);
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
        const int ordinaryBaseRow = 19;
        const int reluctantBaseRow = 24;
        const int forcedBaseRow = 29;
        int start = ownerRole == (int)CampusSocialState.EncounterInterruptionRole.Observer || !forced ? ordinaryBaseRow : reluctant ? reluctantBaseRow : forcedBaseRow;

        return start + (ownerRole == (int)CampusSocialState.EncounterInterruptionRole.Other ? outcome == 2 ? 4 : 2 : outcome == 2 ? 3 :
            outcome == ownerRole ? 0 : 1);
    }

    internal static int EndRelationshipRow(
        int outcome,
        bool forced,
        bool targetLovesOther,
        bool otherLovesTarget,
        bool otherIsAggressor)
    {
        const int maximumOutcome = 3;
        const int ordinaryBaseRow = 6;
        const int otherLoverAggressorBaseRow = 18;
        const int otherLoverBaseRow = 26;
        const int targetLoverAggressorBaseRow = 22;
        const int targetLoverBaseRow = 30;
        const int neitherLoverAggressorBaseRow = 10;
        const int neitherLoverBaseRow = 14;
        if ((uint)outcome > maximumOutcome)
        {
            return -1;
        }

        int start = !forced || targetLovesOther && otherLovesTarget ? ordinaryBaseRow :
            !targetLovesOther && otherLovesTarget ? otherIsAggressor ? otherLoverAggressorBaseRow : otherLoverBaseRow :
            targetLovesOther && !otherLovesTarget ? otherIsAggressor ? targetLoverAggressorBaseRow : targetLoverBaseRow :
            otherIsAggressor ? neitherLoverAggressorBaseRow : neitherLoverBaseRow;

        return start + outcome;
    }

    internal static int NoticeRelationshipRow(bool neutralTowardObserver, bool neutralTowardPartner)
    {
        const int noticeBaseRow = 9;

        return noticeBaseRow + (neutralTowardObserver ? 2 : 0) + (neutralTowardPartner ? 1 : 0);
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
