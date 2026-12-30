namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int PromisedDateAction = 103;
    private const int PromisedDateRelationshipRow = 35;
    private const int PromisedDateMoodRow = 36;

    internal bool HasDatePromise(int ownerSeat, int partnerSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.DatePartners.Contains(partnerSeat);

    internal bool HasDatePromiseOnlyWithOthers(int ownerSeat, int excludedPartnerSeat) => !HasDatePromise(ownerSeat, excludedPartnerSeat) && _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.DatePartners.Any();

    internal static void RecordDate(Actor asker, Actor responder)
    {
        asker.Status.AddDate(responder.Seat, true);
        responder.Status.AddDate(asker.Seat, false);
    }

    private void SettleSundayDateEffects(Actor asker, IReadOnlySet<int> present, Func<int> draw)
    {
        const int missedDateRelationshipRow = 2;
        const int missedDateOwnerMoodRow = 9;
        const int missedDateRecipientMoodRow = 24;
        const int promisedDateLotterySize = 2;
        const int promisedDateCompletionLotteryValue = 0;

        if (asker.Status.OutgoingDates.Count == 0 && asker.Status.IncomingDates.Count == 0)
            return;

        CampusSocialRules? rules = GetRules();

        if (!asker.IsPlayer)
            foreach (int promisedPartnerSeat in asker.Status.OutgoingDates.ToArray())
            {
                if (promisedPartnerSeat != _playerSeat && draw() % promisedDateLotterySize == promisedDateCompletionLotteryValue && present.Contains(promisedPartnerSeat))
                    CompletePromisedDate(asker.Seat, promisedPartnerSeat, draw);
            }

        float[][]? table = ReadActivityTable(MeetingRelationshipTable, MeetingRelationshipTableRows, MeetingRelationshipTableColumns);
        int[]? missedDatePoints = table?[missedDateRelationshipRow].Select(ConvertMeetingRelationshipPoint).ToArray();

        bool? hasMissedDatePoints = null;

        foreach (int missedOutgoingPartnerSeat in asker.Status.OutgoingDates)
        {
            if (missedOutgoingPartnerSeat == asker.Seat || !present.Contains(missedOutgoingPartnerSeat) || !_actors.TryGetValue(missedOutgoingPartnerSeat, out Actor? responder))
                continue;

            ApplyPeriodSpecialMood(asker, responder, missedDateOwnerMoodRow, draw);

            if (rules is not null && missedDatePoints is not null && (hasMissedDatePoints ??= missedDatePoints.Sum() != 0))
            {
                CampusSocialRelation relation = _relationships[(asker.Seat, missedOutgoingPartnerSeat)];
                rules.ApplyRelationshipValues(missedDatePoints, asker, responder, relation, draw, requireTransformedSum: false);
            }

            ApplyPeriodSpecialMood(responder, asker, missedDateRecipientMoodRow, draw);
        }

        foreach (int missedIncomingPartnerSeat in asker.Status.IncomingDates)
        {
            if (missedIncomingPartnerSeat != asker.Seat && present.Contains(missedIncomingPartnerSeat) && _actors.ContainsKey(missedIncomingPartnerSeat))
                asker.RecordMissedDateOpinion(missedIncomingPartnerSeat);
        }
    }

    private static void FinishSundayDateHistory(Actor dateOwner)
    {
        const int missedDateEvent = 22;
        const int missedDateValue = 0;

        //519D30 records all remaining outgoing dates after effects, then clears
        //both date vectors. Its caller ages the new history after this phase.
        foreach (int missedPartnerSeat in dateOwner.Status.OutgoingDates)
            dateOwner.Status.RecordEvent(missedDateEvent, missedDateValue, dateOwner.Seat, missedPartnerSeat);

        dateOwner.Status.ClearDates();
    }

    internal int? CompletePromisedDate(int initiator, int recipient, Func<int>? draw = null)
    {
        if (initiator == recipient || !_actors.TryGetValue(initiator, out Actor? asker) || !_actors.TryGetValue(recipient, out Actor? responder) || !HasDatePromise(initiator, recipient))
            return null;

        draw ??= CampusRandom.Draw;
        Actor[] attendees = [responder];
        int? activityOutcome = ApplyActivityOutcome(PromisedDateAction, GroupTrainingModeCount, asker, attendees, draw, null);

        if (activityOutcome is not { } activityOutcomeTier)
            return null;

        // 568910 commits date history, deletes the promises, and dispatches 545140 and 53DF80.
        int[] seats =
        [
            initiator,
            recipient
        ];

        foreach (Actor actor in new[]
        {
            asker,
            responder
        })
        {
            actor.Status.RecordEvent(20, activityOutcomeTier, seats);

            if (activityOutcomeTier == GroupBestOutcome)
                actor.Status.RecordEvent(21, 0, seats);
        }

        asker.Status.RemoveDate(recipient);
        responder.Status.RemoveDate(initiator);

        if (GetRules() is { } rules)
        {
            if (LoadActivityRelationships() is { } rows)
            {
                int[] points = rows[PromisedDateRelationshipRow + activityOutcomeTier];
                CampusSocialRelation towardAsker = _relationships[(recipient, initiator)];
                rules.ApplyRelationshipValues(points, responder, asker, towardAsker, draw);
                CampusSocialRelation towardResponder = _relationships[(initiator, recipient)];
                rules.ApplyRelationshipValues(points, asker, responder, towardResponder, draw);
            }

            int recipientMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            rules.ApplyTrainingMood(recipientMoodRow, responder, draw);
            int initiatorMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            rules.ApplyTrainingMood(initiatorMoodRow, asker, draw);
        }

        return activityOutcomeTier;
    }

    internal sealed partial class Actor
    {
        internal void RecordMissedDateOpinion(int missedPartnerSeat)
        {
            // 5215B0 sets the grievance source for the remaining incoming date.
            SetOpinion(missedPartnerSeat, 0x4b, true);
            RefreshGrievance(missedPartnerSeat);
        }
    }
}