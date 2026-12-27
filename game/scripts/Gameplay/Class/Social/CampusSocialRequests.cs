using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusExchangeItemNames(string InitiatorItem, string RecipientItem);

internal sealed partial class CampusSocialState
{
    internal bool GustOccurred(int seat) => _actors[seat].GustOccurred;

    internal void MarkGustOccurred(int seat)
    {
        _actors[seat].GustOccurred = true;
    }

    internal static bool IsRequestConversation(int action) => action is >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward;

    internal void CompleteNpcPromiseConversation(int action, int initiator, int recipient, int cycleDay, CampusPeriod period)
    {
        Actor initiatorActor = _actors[initiator];
        Actor recipientActor = _actors[recipient];

        switch (action)
        {
            case (int)CampusAction.LewdPromise:
                initiatorActor.Status.RecordEncounterAgreement(recipient, true, cycleDay, period);
                recipientActor.Status.RecordEncounterAgreement(initiator, false, cycleDay, period);

                break;
            case (int)CampusAction.LewdReward:
                initiatorActor.Status.RemoveOutgoingEncounterAgreement(recipient);
                recipientActor.Status.RemoveOutgoingEncounterAgreement(initiator);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    internal void ConsumeEncounterAgreements(int initiator, int recipient)
    {
        Actor asker = _actors[initiator];
        Actor responder = _actors[recipient];
        asker.Status.ConsumeEncounterAgreements(recipient);
        responder.Status.ConsumeEncounterAgreements(initiator);
        RefreshAgreementOpinion(asker, recipient);
        RefreshAgreementOpinion(responder, initiator);
    }

    private static void RefreshAgreementOpinion(Actor actor, int counterpartSeat)
    {
        if (!actor.HasOpinion(counterpartSeat))
            return;

        bool hasAgreement = actor.Status.HasIncomingEncounterAgreement(counterpartSeat) || actor.Status.EncounterAgreement(1, counterpartSeat) is not null;
        actor.SetOpinion(counterpartSeat, 0x3f, hasAgreement);
    }

    private static void RefreshAcceptedAgreementOpinions(Actor initiator, Actor recipient, int response)
    {
        if (response == (int)CampusResponse.Accepted)
        {
            RefreshAgreementOpinion(initiator, recipient.Seat);
            RefreshAgreementOpinion(recipient, initiator.Seat);
        }
    }

    internal CampusExchangeItemNames ReadExchangeItemNames(int initiatorSeat, int recipientSeat)
    {
        Actor initiator = _actors[initiatorSeat];
        Actor recipient = _actors[recipientSeat];
        CreatorItem itemCategory = CampusConflictRules.ExchangeCategory(initiator, recipient, _relationships[(initiatorSeat, recipientSeat)]);

        return new CampusExchangeItemNames(initiator.ItemName(itemCategory), recipient.ItemName(itemCategory));
    }

    internal sealed partial class Actor
    {
        private bool _itemsChanged;

        internal bool GustOccurred { get; set; }

        internal void ExchangeItem(Actor exchangePartner, CreatorItem itemCategory)
        {
            RosterCard.ExchangeCreatorItems(Card, exchangePartner.Card, itemCategory);
            _itemsChanged = exchangePartner._itemsChanged = true;
        }

        internal string ItemName(CreatorItem itemCategory) => RosterCard.ReadCreatorItem(Card, itemCategory);

        internal string ItemStorageName(CreatorItem item) => RosterCard.ReadCreatorItemStorageName(Card, item);

        internal void SetItemStorageName(CreatorItem item, string storageName)
        {
            Card = RosterCard.WithCreatorItemStorageName(Card, item, storageName);
            CardChanged = true;
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int AgreementExamInterval = 14;
    private const int AgreementAssessmentKindCount = 3;

    internal void RecordEncounterAgreement(int counterpartSeat, bool outgoing, int cycleDay, CampusPeriod period)
    {
        List<Agreement> entries = _agreements[outgoing ? 1 : 0];

        if (entries.Any(entry => entry.CounterpartSeat == counterpartSeat))
            return;

        int exam = cycleDay / AgreementExamInterval;

        if (cycleDay % AgreementExamInterval == 0 && period == CampusPeriod.BeforeClass)
            exam--;
        else
            exam %= AgreementAssessmentKindCount;

        entries.Add(new Agreement(counterpartSeat, exam, 0));
        _planningCopy = null;
    }

    internal void RemoveOutgoingEncounterAgreement(int counterpartSeat)
    {
        int index = _agreements[1].FindIndex(entry => entry.CounterpartSeat == counterpartSeat);

        if (index >= 0)
        {
            _agreements[1].RemoveAt(index);
            _planningCopy = null;
        }
    }
}