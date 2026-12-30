using System.Runtime.CompilerServices;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusWitnessEnding(CampusSpecialRemoval? TeacherDismissal);

internal sealed partial class CampusSocialState
{
    private readonly ConditionalWeakTable<CampusEncounterInterruptionResult, object> _appliedEncounterInterruptions = new();

    private float[][]? _encounterEndRelationships;

    private float[][]? _encounterInterruptionMoods;
    private float[][]? _encounterInterruptionTraits;
    private float[][]? _encounterNoticeRelationships;
    private bool _loadedEncounterInterruptionEffects;

    internal CampusWitnessEnding? CompleteRenderedEncounterWitness(CampusEncounterInterruption interruption, int player)
    {
        if (interruption.ActionId == (int)CampusAction.JoinThreeCharacterEncounter || !IsEncounterTeacherDismissal(interruption.ActionId, interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat))
            return null;

        return new CampusWitnessEnding(player == GameSession.TeacherSeat ? null : CompleteTeacherDismissal(interruption.ActionId, interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat));
    }

    internal void ApplyEncounterInterruption(CampusEncounterInterruptionResult interruptionResult, CampusEncounterRequest? original = null, Func<int>? draw = null)
    {
        const int relationshipWidth = 4;
        const int noticeObserverRelationshipRow = 9;

        if (_appliedEncounterInterruptions.TryGetValue(interruptionResult, out _) || interruptionResult.Interruption is not { ActionId: (int)CampusAction.ContestEncounter or StopEncounterAction } interruption || !_actors.TryGetValue(interruption.ObserverSeat, out Actor? observer) || !_actors.TryGetValue(interruption.TargetSeat, out Actor? targetActor) || !_actors.TryGetValue(interruption.OtherSeat, out Actor? otherActor) || observer == targetActor || observer == otherActor || targetActor == otherActor)
            return;

        if (!_loadedEncounterInterruptionEffects)
        {
            _loadedEncounterInterruptionEffects = true;
            _encounterInterruptionMoods = ReadInterruptionMoods();
            _encounterEndRelationships = ReadInterruptionContestRelationships();
            _encounterNoticeRelationships = ReadInterruptionNoticeRelationships();
            _encounterInterruptionTraits = ReadInterruptionTraits();
        }

        if (_encounterInterruptionMoods is null || _encounterEndRelationships is null || _encounterNoticeRelationships is null || _encounterInterruptionTraits is null || GetRules() is not { } rules)
            return;

        var marker = new object();
        _appliedEncounterInterruptions.Add(interruptionResult, marker);
        draw ??= CampusRandom.Draw;

        Actor[] roles =
        [
            observer,
            targetActor,
            otherActor
        ];

        if (interruption.ActionId == (int)CampusAction.ContestEncounter)
        {
            // 44DC90 swaps the two winners into 0=intervenor,1=approached. The
            // early refusal path in44DAB0 uses -1 for Avoid and2 for Pardon.
            int contestEffectOutcome = interruptionResult.Choice < 0
                ? interruptionResult.Response == (int)CampusResponse.Refused ? -1 : 2
                : interruptionResult.Choice switch
                {
                    0 => 1,
                    1 => 0,
                    var unchangedChoice => unchangedChoice
                };

            CampusEncounterForcedParticipants forcedParticipants = original?.GetForcedParticipants(_playerSeat) ?? default;
            bool originalEncounterForced = forcedParticipants.Any;

            bool otherWasForcedInitiator = originalEncounterForced && ((otherActor.Seat == original!.InitiatorSeat && forcedParticipants.Recipient) || (otherActor.Seat == original.RecipientSeat && forcedParticipants.Initiator));

            bool Reluctant(Actor actor) => originalEncounterForced && ((actor.Seat == original!.InitiatorSeat && forcedParticipants.Initiator) || (actor.Seat == original.RecipientSeat && forcedParticipants.Recipient));

            // Native order is three moods first, then six directed relationships.
            for (var moodOwnerRole = 0; moodOwnerRole < roles.Length; moodOwnerRole++)
            {
                Actor moodOwnerActor = roles[moodOwnerRole];
                bool ownerWasForcedRecipient = Reluctant(roles[moodOwnerRole]);
                int contestMoodRow = EndMoodRow(moodOwnerRole, contestEffectOutcome, originalEncounterForced, ownerWasForcedRecipient);
                ApplyMood(moodOwnerActor, contestMoodRow);
            }

            for (var relationshipOwnerRole = 0; relationshipOwnerRole < roles.Length; relationshipOwnerRole++)
            {
                //5452D0 is called once per owner; earlier directed updates can
                // change the pair's levels before the next owner's row is chosen.
                bool targetStronglyLovesOther = RelationshipLevel(targetActor.Seat, otherActor.Seat, 0) == 0;
                bool otherStronglyLovesTarget = RelationshipLevel(otherActor.Seat, targetActor.Seat, 0) == 0;
                int contestRelationshipRow = EndRelationshipRow(contestEffectOutcome, originalEncounterForced, targetStronglyLovesOther, otherStronglyLovesTarget, otherWasForcedInitiator);

                switch ((EncounterInterruptionRole)relationshipOwnerRole)
                {
                    case EncounterInterruptionRole.Observer:
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 0, observer, otherActor);
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 1, observer, targetActor);

                        break;
                    case EncounterInterruptionRole.Target:
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 4, targetActor, otherActor);
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 5, targetActor, observer);

                        break;
                    case EncounterInterruptionRole.Other:
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 2, otherActor, observer);
                        ApplyRelationship(_encounterEndRelationships, contestRelationshipRow, 3, otherActor, targetActor);

                        break;
                }
            }
        }
        else
        {
            //457A10→543240: the observer's two blocks, then each participant's
            // block toward the observer. No participant-to-participant block.
            ApplyRelationship(_encounterNoticeRelationships, noticeObserverRelationshipRow, 0, observer, targetActor);
            ApplyRelationship(_encounterNoticeRelationships, noticeObserverRelationshipRow, 1, observer, otherActor);
            float[][] targetNoticeTable = _encounterNoticeRelationships;
            bool targetNeutralTowardObserver = IsNeutral(targetActor.Seat, observer.Seat);
            bool targetNeutralTowardOther = IsNeutral(targetActor.Seat, otherActor.Seat);
            int targetNoticeRelationshipRow = NoticeRelationshipRow(targetNeutralTowardObserver, targetNeutralTowardOther);
            ApplyRelationship(targetNoticeTable, targetNoticeRelationshipRow, 2, targetActor, observer);
            float[][] otherNoticeTable = _encounterNoticeRelationships;
            bool otherNeutralTowardObserver = IsNeutral(otherActor.Seat, observer.Seat);
            bool otherNeutralTowardTarget = IsNeutral(otherActor.Seat, targetActor.Seat);
            int otherNoticeRelationshipRow = NoticeRelationshipRow(otherNeutralTowardObserver, otherNeutralTowardTarget);
            ApplyRelationship(otherNoticeTable, otherNoticeRelationshipRow, 3, otherActor, observer);
            //53E2D0 reads the resulting current relationships after those updates.
            int observerNoticeMoodRow = IsNeutral(observer.Seat, targetActor.Seat) && IsNeutral(observer.Seat, otherActor.Seat) ? 6 : 5;
            ApplyMood(observer, observerNoticeMoodRow);
            int targetNoticeMoodRow = IsNeutral(targetActor.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(targetActor, targetNoticeMoodRow);
            int otherNoticeMoodRow = IsNeutral(otherActor.Seat, observer.Seat) ? 7 : 8;
            ApplyMood(otherActor, otherNoticeMoodRow);
        }

        if (original is not null && (targetActor.IsPlayer || otherActor.IsPlayer))
            RefreshEncounterOpinions(targetActor, otherActor);

        void ApplyRelationship(float[][] table, int relationshipRow, int block, Actor relationshipOwner, Actor recipient)
        {
            if ((uint)relationshipRow >= table.Length)
                return;

            (int, int) relationshipKey = (relationshipOwner.Seat, recipient.Seat);

            if (!_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
                return;

            float[] relationshipValues = table[relationshipRow];
            int relationshipBlockOffset = block * relationshipWidth;
            Span<float> relationshipBlockValues = relationshipValues.AsSpan(relationshipBlockOffset, relationshipWidth);

            int[] points =
            [
                (int)relationshipBlockValues[0],
                (int)relationshipBlockValues[1],
                (int)relationshipBlockValues[2],
                (int)relationshipBlockValues[3]
            ];

            //545440/543240 skip a zero BASE sum, but do not gate again after
            // trait/orientation/backlog scaling. Preserve that distinction.
            if (points.Sum() != 0)
                rules.ApplyRelationshipValues(points, relationshipOwner, recipient, relation, draw, requireTransformedSum: false);
        }

        void ApplyMood(Actor moodOwner, int moodRow)
        {
            if ((uint)moodRow >= _encounterInterruptionMoods.Length)
                return;

            int[] points = ReactionMoodPoints(_encounterInterruptionMoods[moodRow], _encounterInterruptionTraits, moodOwner.HasTrait);

            if (points.Sum() == 0)
                return;

            moodOwner.Mood.Apply(points, draw);

            //53E100→53F480 attributes a >=30 transformed mood axis to both
            //other participants, before520F50 refreshes the mood-source opinions.
            foreach (Actor recipient in roles)
            {
                if (recipient != moodOwner)
                    moodOwner.RecordMoodSources(recipient, points);
            }
        }
    }

    private static int EndMoodRow(int moodOwnerRole, int contestEffectOutcome, bool forced, bool reluctant)
    {
        const int ordinaryBaseRow = 19;
        const int reluctantBaseRow = 24;
        const int forcedBaseRow = 29;
        int moodBaseRow = moodOwnerRole == (int)EncounterInterruptionRole.Observer || !forced ? ordinaryBaseRow : reluctant ? reluctantBaseRow : forcedBaseRow;

        return moodBaseRow + (moodOwnerRole == (int)EncounterInterruptionRole.Other ? contestEffectOutcome == 2 ? 4 : 2 : contestEffectOutcome == 2 ? 3 : contestEffectOutcome == moodOwnerRole ? 0 : 1);
    }

    private static int EndRelationshipRow(int contestEffectOutcome, bool forced, bool targetLovesOther, bool otherLovesTarget, bool otherIsAggressor)
    {
        const int maximumContestEffectOutcome = 3;
        const int ordinaryBaseRow = 6;
        const int otherLoverAggressorBaseRow = 18;
        const int otherLoverBaseRow = 26;
        const int targetLoverAggressorBaseRow = 22;
        const int targetLoverBaseRow = 30;
        const int neitherLoverAggressorBaseRow = 10;
        const int neitherLoverBaseRow = 14;

        if ((uint)contestEffectOutcome > maximumContestEffectOutcome)
            return -1;

        int relationshipBaseRow = !forced || (targetLovesOther && otherLovesTarget) ? ordinaryBaseRow : !targetLovesOther && otherLovesTarget ? otherIsAggressor ? otherLoverAggressorBaseRow : otherLoverBaseRow : targetLovesOther && !otherLovesTarget ? otherIsAggressor ? targetLoverAggressorBaseRow : targetLoverBaseRow : otherIsAggressor ? neitherLoverAggressorBaseRow : neitherLoverBaseRow;

        return relationshipBaseRow + contestEffectOutcome;
    }

    private static int NoticeRelationshipRow(bool neutralTowardObserver, bool neutralTowardPartner)
    {
        const int noticeBaseRow = 9;

        return noticeBaseRow + (neutralTowardObserver ? 2 : 0) + (neutralTowardPartner ? 1 : 0);
    }
}