using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal void CommitRenderedEncounterInterruption(CampusEncounterRequest request, CampusEncounterSession session, CampusEncounterInterruptionResult interruption)
    {
        RecordInterruptedEncounterExit(request, session);
        ApplyEncounterInterruption(interruption, request);
    }

    internal bool? CompleteRenderedEncounterWitness(CampusEncounterInterruption interruption, int player)
    {
        if (interruption.ActionId == (int)CampusAction.JoinThreeCharacterEncounter ||
            !IsEncounterTeacherDismissal(interruption.ActionId, interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat))
        {
            return null;
        }

        bool returnToTitle = player == GameSession.TeacherSeat;
        if (!returnToTitle)
            CompleteTeacherDismissal(interruption.ActionId, interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat);

        return returnToTitle;
    }

    private float[][]? _encounterInterruptionMoods;
    private float[][]? _encounterEndRelationships;
    private float[][]? _encounterNoticeRelationships;
    private float[][]? _encounterInterruptionTraits;
    private bool _loadedEncounterInterruptionEffects;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CampusEncounterInterruptionResult, object>
        _appliedEncounterInterruptions = new();

    internal void ApplyEncounterInterruption(CampusEncounterInterruptionResult interruptionResult,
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
        if (_appliedEncounterInterruptions.TryGetValue(interruptionResult, out _) ||
            interruptionResult.Interruption is not { ActionId: (int)CampusAction.ContestEncounter or StopEncounterAction } interruption ||
            !_actors.TryGetValue(interruption.ObserverSeat, out var observer) ||
            !_actors.TryGetValue(interruption.TargetSeat, out var targetActor) ||
            !_actors.TryGetValue(interruption.OtherSeat, out var otherActor) ||
            observer == targetActor || observer == otherActor || targetActor == otherActor)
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
        applied.Add(interruptionResult, marker);
        draw ??= Draw;
        Actor[] roles = [observer, targetActor, otherActor];

        if (interruption.ActionId == (int)CampusAction.ContestEncounter)
        {
            // 44DC90 swaps the two winners into 0=intervenor,1=approached. The
            // early refusal path in44DAB0 uses -1 for Avoid and2 for Pardon.
            int contestEffectOutcome = interruptionResult.Choice < 0 ? interruptionResult.Response == (int)CampusResponse.Refused ? -1 : 2 :
                interruptionResult.Choice switch
                {
                    0 => 1,
                    1 => 0,
                    var unchangedChoice => unchangedChoice
                };
            bool originalEncounterForced = original?.ActionId == (int)CampusAction.ForceEncounter;

            bool OtherAggressor()
            {
                return originalEncounterForced && original!.InitiatorSeat == otherActor.Seat;
            }

            bool Reluctant(Actor actor)
            {
                return originalEncounterForced && original!.RecipientSeat == actor.Seat;
            }
            // Native order is three moods first, then six directed relationships.
            for (int moodOwnerRole = 0; moodOwnerRole < roles.Length; moodOwnerRole++)
            {
                global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor moodOwnerActor = roles[moodOwnerRole];
                int effectOwnerRole = moodOwnerRole;
                int moodEffectOutcome = contestEffectOutcome;
                bool forcedMoodContext = originalEncounterForced;
                bool ownerWasForcedRecipient = Reluctant(roles[moodOwnerRole]);
                int contestMoodRow = CampusEncounterInterruptionEffects.EndMoodRow(
                    effectOwnerRole,
                    moodEffectOutcome,
                    forcedMoodContext,
                    ownerWasForcedRecipient);
                ApplyMood(moodOwnerActor, contestMoodRow);
            }

            for (int relationshipOwnerRole = 0; relationshipOwnerRole < roles.Length; relationshipOwnerRole++)
            {
                //5452D0 is called once per owner; earlier directed updates can
                // change the pair's levels before the next owner's row is chosen.
                int relationshipEffectOutcome = contestEffectOutcome;
                bool forcedRelationshipContext = originalEncounterForced;
                bool targetStronglyLovesOther = RelationshipLevel(targetActor.Seat, otherActor.Seat, 0) == 0;
                bool otherStronglyLovesTarget = RelationshipLevel(otherActor.Seat, targetActor.Seat, 0) == 0;
                bool otherWasForcedInitiator = OtherAggressor();
                int contestRelationshipRow = CampusEncounterInterruptionEffects.EndRelationshipRow(
                    relationshipEffectOutcome,
                    forcedRelationshipContext,
                    targetStronglyLovesOther,
                    otherStronglyLovesTarget,
                    otherWasForcedInitiator);
                switch ((EncounterInterruptionRole)relationshipOwnerRole)
                {
                    case EncounterInterruptionRole.Observer:
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            0,
                            observer,
                            otherActor);
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            1,
                            observer,
                            targetActor);
                        break;
                    case EncounterInterruptionRole.Target:
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            4,
                            targetActor,
                            otherActor);
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            5,
                            targetActor,
                            observer);
                        break;
                    case EncounterInterruptionRole.Other:
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            2,
                            otherActor,
                            observer);
                        ApplyRelationship(
                            _encounterEndRelationships,
                            contestRelationshipRow,
                            3,
                            otherActor,
                            targetActor);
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
                targetActor);
            ApplyRelationship(
                _encounterNoticeRelationships,
                noticeObserverRelationshipRow,
                1,
                observer,
                otherActor);
            float[][] targetNoticeTable = _encounterNoticeRelationships;
            bool targetNeutralTowardObserver = IsNeutral(targetActor.Seat, observer.Seat);
            bool targetNeutralTowardOther = IsNeutral(targetActor.Seat, otherActor.Seat);
            int targetNoticeRelationshipRow = CampusEncounterInterruptionEffects.NoticeRelationshipRow(targetNeutralTowardObserver,
                    targetNeutralTowardOther);
            ApplyRelationship(
                targetNoticeTable,
                targetNoticeRelationshipRow,
                2,
                targetActor,
                observer);
            float[][] otherNoticeTable = _encounterNoticeRelationships;
            bool otherNeutralTowardObserver = IsNeutral(otherActor.Seat, observer.Seat);
            bool otherNeutralTowardTarget = IsNeutral(otherActor.Seat, targetActor.Seat);
            int otherNoticeRelationshipRow = CampusEncounterInterruptionEffects.NoticeRelationshipRow(otherNeutralTowardObserver,
                    otherNeutralTowardTarget);
            ApplyRelationship(
                otherNoticeTable,
                otherNoticeRelationshipRow,
                3,
                otherActor,
                observer);
            //53E2D0 reads the resulting current relationships after those updates.
            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor noticeObserverActor = observer;
            int observerNoticeMoodRow = IsNeutral(observer.Seat, targetActor.Seat) && IsNeutral(observer.Seat, otherActor.Seat) ? 6 : 5;
            ApplyMood(noticeObserverActor, observerNoticeMoodRow);
            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor noticeTargetActor = targetActor;
            int targetNoticeMoodRow = IsNeutral(targetActor.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(noticeTargetActor, targetNoticeMoodRow);
            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor noticeOtherActor = otherActor;
            int otherNoticeMoodRow = IsNeutral(otherActor.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(noticeOtherActor, otherNoticeMoodRow);
        }

        if (original is not null && (targetActor.IsPlayer || otherActor.IsPlayer))
        {
            RefreshEncounterOpinions(targetActor, otherActor);
        }

        void ApplyRelationship(
            float[][] table,
            int relationshipRow,
            int block,
            Actor relationshipOwner,
            Actor recipient)
        {
            if ((uint)relationshipRow >= table.Length)
            {
                return;
            }

            var relationships = _relationships;
            var relationshipKey = (relationshipOwner.Seat, recipient.Seat);
            if (!relationships.TryGetValue(relationshipKey, out var relation))
            {
                return;
            }

            var relationshipValues = table[relationshipRow];
            int relationshipBlockOffset = block * relationshipWidth;
            var relationshipBlockValues = relationshipValues.AsSpan(relationshipBlockOffset, relationshipWidth);
            int[] points = [(int)relationshipBlockValues[0], (int)relationshipBlockValues[1], (int)relationshipBlockValues[2], (int)relationshipBlockValues[3]];
            //545440/543240 skip a zero BASE sum, but do not gate again after
            // trait/orientation/backlog scaling. Preserve that distinction.
            if (points.Sum() != 0)
            {
                rules.ApplyRelationshipValues(
                    points,
                    relationshipOwner,
                    recipient,
                    relation,
                    draw,
                    requireTransformedSum: false);
            }
        }

        void ApplyMood(Actor moodOwner, int moodRow)
        {
            if ((uint)moodRow >= _encounterInterruptionMoods.Length)
            {
                return;
            }

            var points = CampusEncounterInterruptionEffects.MoodPoints(
                _encounterInterruptionMoods[moodRow],
                _encounterInterruptionTraits,
                moodOwner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            moodOwner.Mood.Apply(
                points,
                draw);
            //53E100→53F480 attributes a >=30 transformed mood axis to both
            //other participants, before520F50 refreshes the mood-source opinions.
            foreach (var recipient in roles)
            {
                if (recipient != moodOwner)
                {
                    moodOwner.RecordMoodSources(recipient, points);
                }
            }
        }
    }

}
