internal sealed partial class CampusSocialState
{
    private const int GoodMorningKissAction = (int)CampusAction.GoodMorningKiss;
    private const int GoodbyeKissAction = (int)CampusAction.GoodbyeKiss;
    private const int UnpromptedKissAction = (int)CampusAction.UnpromptedKiss;
    private const int StopFollowingAction = (int)CampusAction.StopFollowing;
    private const int AutomaticContactHistoryType = 4;
    private const int AutomaticRepeatedHistoryType = 69;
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

    internal void BeginManualForcedConversation(int action, int initiator, int recipient)
    {
        if (action is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction)
        {
            RecordManualKiss(initiator, recipient);
        }
        RecordForcedConversationOutcome(action, _actors[initiator], _actors[recipient]);
    }

    internal CampusSocialOutcome? ResolveManualForcedConversation(int action, int initiator, int recipient, Func<int> draw, int? subject = null)
    {
        if (action is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex)
        {
            return ResolveManualConcernReport(
                action,
                initiator,
                recipient,
                subject);
        }

        if (!CanResolveAutomaticAlias(action, initiator, recipient))
        {
            return null;
        }

        uint previousAttempts = _actors[recipient].Status.Action(initiator, action, sent: false).Total;
        bool repeated = action is GoodMorningKissAction or GoodbyeKissAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.PromisedDate && previousAttempts >= AutomaticRepeatThreshold;
        int relationshipRow = AutomaticAliasRelationshipRow(action, repeated);
        int moodRow = AutomaticAliasMoodRow(action, repeated);
        var outcome = new CampusSocialOutcome(
            action,
            initiator,
            recipient,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            relationshipRow);
        ApplyManualTerminalEffects(
            outcome,
            moodRow,
            draw,
            repeated);
        if (action == (int)CampusAction.UnpromptedEncounter)
        {
            int partner = initiator == _playerSeat ? recipient : initiator;
            ConsumeEarnedManualEncounterAgreements(partner);
            _pendingEncounters.Add(outcome);
        }

        return outcome;
    }

    private static void RecordForcedConversationOutcome(int action, Actor sender, Actor receiver)
    {
        if (action == (int)CampusAction.ForcedBreakUp)
        {
            ApplyRomanceOutcome((int)CampusAction.BreakUp, AutomaticAcceptedResponse, sender, receiver);
        }
        if (action == (int)CampusAction.MurderNotice)
        {
            sender.RecordEvent(19, 0, sender.Seat, receiver.Seat);
            receiver.RecordEvent(19, 0, sender.Seat, receiver.Seat);
        }
    }

    internal bool CanResolveAutomaticAlias(int action, int initiator, int recipient)
    {
        if (action is not (GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction or StopFollowingAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.AnnounceCheating or (int)CampusAction.AskToKeepSecret or (int)CampusAction.MurderNotice or (int)CampusAction.ReactToLoversQuarrel or (int)CampusAction.UnpromptedEncounter or (int)CampusAction.PromisedDate) || initiator == recipient)
        {
            return false;
        }

        if (!_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        if (action is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction && CampusSocialRules.AdditionalFlag("disable_close_contact"))
        {
            return false;
        }

        if (action == GoodbyeKissAction && CampusSocialRules.AdditionalFlag("prevent_npc_going_home"))
        {
            return false;
        }

        bool ignored = HasFightIgnoreHistory(recipient, initiator);

        return !ignored && GetRules() is not null;
    }

    internal CampusSocialOutcome? ResolveAutomaticAlias(
        int action,
        int initiator,
        int recipient,
        Func<int> draw,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolveAutomaticAlias(action, initiator, recipient))
        {
            return null;
        }

        var sender = _actors[initiator];
        var receiver = _actors[recipient];
        var rules = _rules!;
        RecordPublicPairContact(initiator, recipient);

        //43C610 forces accepted metadata, but passes response0 to the effects.
        uint previousAttempts = receiver.Status.Action(initiator, action, sent: false).Total;
        bool repeated = action is GoodMorningKissAction or GoodbyeKissAction or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.PromisedDate && previousAttempts >= AutomaticRepeatThreshold;
        int relationshipRow = AutomaticAliasRelationshipRow(action, repeated);
        int moodRow = AutomaticAliasMoodRow(action, repeated);
        var outcome = new CampusSocialOutcome(
            action,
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
        RecordPublicPairContact(initiator, recipient);

        if (action is GoodMorningKissAction or GoodbyeKissAction or UnpromptedKissAction)
        {
            sender.RecordEvent(AutomaticContactHistoryType, 0, recipient);
            receiver.RecordEvent(AutomaticContactHistoryType, 0, initiator);
        }

        RecordForcedConversationOutcome(action, sender, receiver);

        sender.Status.RecordAction(
            recipient,
            action,
            AutomaticAcceptedResponse,
            sent: true);
        receiver.Status.RecordAction(
            initiator,
            action,
            AutomaticAcceptedResponse,
            sent: false);
        var key = (initiator, recipient, action);
        _recent[key] = _recent.GetValueOrDefault(key).Add(AutomaticAcceptedResponse);
        _daily[key] = _daily.GetValueOrDefault(key).Add(AutomaticAcceptedResponse);
        if (action == (int)CampusAction.ForcedBreakUp)
        {
            RefreshRomanceOpinionOutcome(outcome);
        }
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(sender, receiver, outcome.Response);

        return outcome;

        void ApplyAliasMood(Actor owner, int column)
        {
            if (moodRow == AutomaticNoEffectsRow)
            {
                return;
            }

            //Both53C7A0 calls write69 to the normalized recipient. Its native
            //history merge policy determines the resulting single entry.
            if (repeated)
            {
                receiver.RecordEvent(AutomaticRepeatedHistoryType, 0, initiator);
            }

            var other = receiver;
            if (owner == receiver)
            {
                other = sender;
            }

            rules.ApplyMood(
                moodRow,
                column,
                owner,
                draw,
                other);
        }
    }

    private static int AutomaticAliasRelationshipRow(int action, bool repeated)
    {
        if (repeated)
        {
            return AutomaticRepeatRelationshipRow;
        }

        return action switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private static int AutomaticAliasMoodRow(int action, bool repeated)
    {
        if (repeated)
        {
            return AutomaticRepeatMoodRow;
        }

        return action switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    internal void RecordAutomaticParting(int initiator, int recipient)
    {
        //439510→51AE00: only the departing sender owns event3.
        if (_actors.TryGetValue(initiator, out var sender))
        {
            sender.RecordEvent(AutomaticPartingHistoryType, 0, recipient);
        }
    }
}
