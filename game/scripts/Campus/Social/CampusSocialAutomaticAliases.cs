internal sealed partial class CampusSocialState
{
    private const int AutomaticAction84 = 84;
    private const int AutomaticAction85 = 85;
    private const int AutomaticAction86 = 86;
    private const int AutomaticAction91 = 91;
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
    private const int Automatic84RelationshipRow = 173;
    private const int Automatic85RelationshipRow = 174;
    private const int Automatic86RelationshipRow = 175;
    private const int Automatic91RelationshipRow = 180;
    private const int Automatic84MoodRow = 178;
    private const int Automatic85MoodRow = 179;
    private const int Automatic86MoodRow = 180;
    private const int Automatic91MoodRow = 185;

    internal bool CanResolveAutomaticAlias(int action, int initiator, int recipient)
    {
        if (action is not (AutomaticAction84 or AutomaticAction85 or AutomaticAction86 or AutomaticAction91) || initiator == recipient)
        {
            return false;
        }

        if (!_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        if (action != AutomaticAction91 && CampusSocialRules.AdditionalFlag("disable_close_contact"))
        {
            return false;
        }

        if (action == AutomaticAction85 && CampusSocialRules.AdditionalFlag("prevent_npc_going_home"))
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
        bool repeated = action is AutomaticAction84 or AutomaticAction85 && previousAttempts >= AutomaticRepeatThreshold;
        int relationshipRow = AutomaticAliasRelationshipRow(action, repeated);
        int moodRow = AutomaticAliasMoodRow(action, repeated);
        var outcome = new CampusSocialOutcome(
            action,
            initiator,
            recipient,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            relationshipRow);

        //43C827..43C872 updates initiator, recipient, then both moods.
        var senderRelation = _relationships[(initiator, recipient)];
        rules.ApplyRelationship(
            relationshipRow,
            AutomaticSenderRelationshipColumn,
            sender,
            receiver,
            senderRelation,
            draw);
        var recipientRelation = _relationships[(recipient, initiator)];
        rules.ApplyRelationship(
            relationshipRow,
            AutomaticRecipientRelationshipColumn,
            receiver,
            sender,
            recipientRelation,
            draw);
        ApplyAliasMood(sender, AutomaticSenderMoodColumn);
        ApplyAliasMood(receiver, AutomaticRecipientMoodColumn);

        //43E600 starts Act and the immediate gesture before43DC30's history.
        startController(outcome);
        RecordPublicPairContact(initiator, recipient);

        if (action is AutomaticAction84 or AutomaticAction85 or AutomaticAction86)
        {
            sender.RecordEvent(AutomaticContactHistoryType, 0, recipient);
            receiver.RecordEvent(AutomaticContactHistoryType, 0, initiator);
        }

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
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);

        return outcome;

        void ApplyAliasMood(Actor owner, int column)
        {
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
            AutomaticAction84 => Automatic84RelationshipRow,
            AutomaticAction85 => Automatic85RelationshipRow,
            AutomaticAction86 => Automatic86RelationshipRow,
            AutomaticAction91 => Automatic91RelationshipRow,
            _ => Automatic91RelationshipRow,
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
            AutomaticAction84 => Automatic84MoodRow,
            AutomaticAction85 => Automatic85MoodRow,
            AutomaticAction86 => Automatic86MoodRow,
            AutomaticAction91 => Automatic91MoodRow,
            _ => Automatic91MoodRow,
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
