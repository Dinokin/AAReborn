using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int GoodMorningKissAction = (int)CampusAction.GoodMorningKiss;
    private const int GoodbyeKissAction = (int)CampusAction.GoodbyeKiss;
    private const int UnpromptedKissAction = (int)CampusAction.UnpromptedKiss;
    private const int StopFollowingAction = (int)CampusAction.StopFollowing;
    private const int AutomaticKissHistoryType = 4;
    private const int AutomaticRepeatedAttemptHistoryType = 69;
    private const int AutomaticPartingHistoryType = 3;
    private const int AutomaticAcceptedResponse = (int)CampusResponse.Accepted;
    private const int AutomaticAcceptedScore = 100;
    private const uint AutomaticRepeatThreshold = 3;
    private const int AutomaticSenderRelationshipColumn = 0;
    private const int AutomaticRecipientRelationshipColumn = 4;
    private const int AutomaticSenderMoodColumn = 0;
    private const int AutomaticRecipientMoodColumn = 9;
    private const int AutomaticRepeatRelationshipRow = 185;
    private const int AutomaticRepeatMoodRow = 190;
    private const int GoodMorningKissRelationshipRow = 173;
    private const int GoodbyeKissRelationshipRow = 174;
    private const int UnpromptedKissRelationshipRow = 175;
    private const int StopFollowingRelationshipRow = 180;
    private const int GoodMorningKissMoodRow = 178;
    private const int GoodbyeKissMoodRow = 179;
    private const int UnpromptedKissMoodRow = 180;
    private const int StopFollowingMoodRow = 185;
    private const int AutomaticNoEffectsRow = -1;

    internal void BeginManualForcedConversation(int actionId, int initiator, int recipient)
    {
        if (actionId is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction)
        {
            RecordManualKiss(initiator, recipient);
        }
        RecordForcedConversationOutcome(actionId, _actors[initiator], _actors[recipient]);
    }

    internal CampusSocialOutcome? ResolveManualForcedConversation(int actionId, int initiator, int recipient, Func<int> draw, int? subject = null)
    {
        if (actionId is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex)
        {
            return ResolveManualConcernReport(
                actionId,
                initiator,
                recipient,
                subject);
        }

        if (!CanResolveAutomaticAlias(actionId, initiator, recipient))
        {
            return null;
        }

        uint previousAttempts = _actors[recipient].Status.ActionHistory(initiator, actionId, sent: false).Total;
        bool repeatedAliasAttempt = actionId is GoodMorningKissAction or GoodbyeKissAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.PromisedDate && previousAttempts >= AutomaticRepeatThreshold;
        int relationshipRow = AutomaticAliasRelationshipRow(actionId, repeatedAliasAttempt);
        int moodRow = AutomaticAliasMoodRow(actionId, repeatedAliasAttempt);
        var outcome = new CampusSocialOutcome(
            actionId,
            initiator,
            recipient,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            relationshipRow);
        ApplyManualTerminalEffects(
            outcome,
            moodRow,
            draw,
            repeatedAliasAttempt);
        if (actionId == (int)CampusAction.UnpromptedEncounter)
        {
            int partner = initiator == _playerSeat ? recipient : initiator;
            ConsumeEarnedManualEncounterAgreements(partner);
            _pendingEncounters.Add(outcome);
        }

        return outcome;
    }

    private static void RecordForcedConversationOutcome(int actionId, Actor sender, Actor receiver)
    {
        if (actionId == (int)CampusAction.ForcedBreakUp)
        {
            ApplyRomanceOutcome((int)CampusAction.BreakUp, AutomaticAcceptedResponse, sender, receiver);
        }
        if (actionId == (int)CampusAction.MurderNotice)
        {
            sender.Status.RecordEvent(19, 0, sender.Seat, receiver.Seat);
            receiver.Status.RecordEvent(19, 0, sender.Seat, receiver.Seat);
        }
    }

    internal bool CanResolveAutomaticAlias(int actionId, int initiator, int recipient)
    {
        if (actionId is not (GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.AnnounceCheating or (int)CampusAction.AskToKeepSecret or (int)CampusAction.MurderNotice or (int)CampusAction.ReactToLoversQuarrel or (int)CampusAction.UnpromptedEncounter or (int)CampusAction.PromisedDate) || initiator == recipient)
        {
            return false;
        }

        if (!_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        if (actionId is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction && CampusSocialRules.AdditionalFlag("disable_close_contact"))
        {
            return false;
        }

        if (actionId == GoodbyeKissAction && CampusSocialRules.AdditionalFlag("prevent_npc_going_home"))
        {
            return false;
        }

        bool ignored = HasFightIgnoreHistory(recipient, initiator);

        return !ignored && GetRules() is not null;
    }

    internal CampusSocialOutcome? ResolveAutomaticAlias(
        int actionId,
        int initiator,
        int recipient,
        Func<int> draw,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolveAutomaticAlias(actionId, initiator, recipient))
        {
            return null;
        }

        var sender = _actors[initiator];
        var receiver = _actors[recipient];
        var rules = _rules!;
        RecordPublicPairContact(sender, receiver);

        //43C610 forces accepted metadata, but passes response0 to the effects.
        uint previousAttempts = receiver.Status.ActionHistory(initiator, actionId, sent: false).Total;
        bool repeatedAliasAttempt = actionId is GoodMorningKissAction or GoodbyeKissAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.PromisedDate && previousAttempts >= AutomaticRepeatThreshold;
        int relationshipRow = AutomaticAliasRelationshipRow(actionId, repeatedAliasAttempt);
        int moodRow = AutomaticAliasMoodRow(actionId, repeatedAliasAttempt);
        var outcome = new CampusSocialOutcome(
            actionId,
            initiator,
            recipient,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            relationshipRow);

        var senderRelation = _relationships[(initiator, recipient)];
        var recipientRelation = _relationships[(recipient, initiator)];
        if (relationshipRow != AutomaticNoEffectsRow)
        {
            rules.ApplyRelationship(
                relationshipRow,
                AutomaticSenderRelationshipColumn,
                sender,
                receiver,
                senderRelation,
                draw);
            rules.ApplyRelationship(
                relationshipRow,
                AutomaticRecipientRelationshipColumn,
                receiver,
                sender,
                recipientRelation,
                draw);
        }
        ApplyAliasMood(sender, AutomaticSenderMoodColumn);
        ApplyAliasMood(receiver, AutomaticRecipientMoodColumn);

        //43E600 starts Act and the immediate gesture before43DC30's history.
        startController(outcome);
        RecordPublicPairContact(_actors[initiator], _actors[recipient]);

        if (actionId is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction)
        {
            sender.Status.RecordEvent(AutomaticKissHistoryType, 0, recipient);
            receiver.Status.RecordEvent(AutomaticKissHistoryType, 0, initiator);
        }

        RecordForcedConversationOutcome(actionId, sender, receiver);

        sender.Status.RecordAction(
            recipient,
            actionId,
            AutomaticAcceptedResponse,
            sent: true);
        receiver.Status.RecordAction(
            initiator,
            actionId,
            AutomaticAcceptedResponse,
            sent: false);
        var aliasHistoryKey = (initiator, recipient, actionId);
        _recent[aliasHistoryKey] = _recent.GetValueOrDefault(aliasHistoryKey).Add(AutomaticAcceptedResponse);
        _daily[aliasHistoryKey] = _daily.GetValueOrDefault(aliasHistoryKey).Add(AutomaticAcceptedResponse);
        if (actionId == (int)CampusAction.ForcedBreakUp)
        {
            RefreshRomanceOpinionOutcome(outcome);
        }
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(sender, receiver, outcome.Response);

        return outcome;

        void ApplyAliasMood(Actor moodOwner, int moodBlockOffset)
        {
            if (moodRow == AutomaticNoEffectsRow)
            {
                return;
            }

            //Both53C7A0 calls write69 to the normalized recipient. Its native
            //history merge policy determines the resulting single entry.
            if (repeatedAliasAttempt)
            {
                receiver.Status.RecordEvent(AutomaticRepeatedAttemptHistoryType, 0, initiator);
            }

            var moodSourceActor = receiver;
            if (moodOwner == receiver)
            {
                moodSourceActor = sender;
            }

            rules.ApplyMood(
                moodRow,
                moodBlockOffset,
                moodOwner,
                draw,
                moodSourceActor);
        }
    }

    private static int AutomaticAliasRelationshipRow(int actionId, bool repeated)
    {
        if (repeated)
        {
            return AutomaticRepeatRelationshipRow;
        }

        return actionId switch
        {
            GoodMorningKissAction => GoodMorningKissRelationshipRow,
            GoodbyeKissAction => GoodbyeKissRelationshipRow,
            UnpromptedKissAction => UnpromptedKissRelationshipRow,
            StopFollowingAction => StopFollowingRelationshipRow,
            (int)CampusAction.ForcedBreakUp => 176,
            (int)CampusAction.RevealPregnancy => 177,
            (int)CampusAction.AnnounceCheating => 178,
            (int)CampusAction.AskToKeepSecret => 179,
            (int)CampusAction.MurderNotice => 181,
            (int)CampusAction.ReactToLoversQuarrel => 182,
            (int)CampusAction.UnpromptedEncounter => 183,
            (int)CampusAction.PromisedDate => AutomaticNoEffectsRow,
            _ => throw new ArgumentOutOfRangeException(nameof(actionId)),
        };
    }

    private static int AutomaticAliasMoodRow(int actionId, bool repeated)
    {
        if (repeated)
        {
            return AutomaticRepeatMoodRow;
        }

        return actionId switch
        {
            GoodMorningKissAction => GoodMorningKissMoodRow,
            GoodbyeKissAction => GoodbyeKissMoodRow,
            UnpromptedKissAction => UnpromptedKissMoodRow,
            StopFollowingAction => StopFollowingMoodRow,
            (int)CampusAction.ForcedBreakUp => 181,
            (int)CampusAction.RevealPregnancy => 182,
            (int)CampusAction.AnnounceCheating => 183,
            (int)CampusAction.AskToKeepSecret => 184,
            (int)CampusAction.MurderNotice => 186,
            (int)CampusAction.ReactToLoversQuarrel => 187,
            (int)CampusAction.UnpromptedEncounter => 188,
            (int)CampusAction.PromisedDate => AutomaticNoEffectsRow,
            _ => throw new ArgumentOutOfRangeException(nameof(actionId)),
        };
    }

    internal bool TryRecordEveningAcknowledgement(int speakerSeat, int playerSeat)
    {
        if (IsNeutral(speakerSeat, playerSeat) || HasHistorySeat(speakerSeat, AutomaticPartingHistoryType, int.MaxValue, playerSeat))
            return false;

        RecordAutomaticParting(speakerSeat, playerSeat);

        return true;
    }

    internal void RecordAutomaticParting(int initiator, int recipient)
    {
        //439510→51AE00: only the departing sender owns event3.
        if (_actors.TryGetValue(initiator, out var sender))
        {
            sender.Status.RecordEvent(AutomaticPartingHistoryType, 0, recipient);
        }
    }
}
