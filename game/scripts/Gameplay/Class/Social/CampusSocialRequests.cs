using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusExchangeItemNames(string InitiatorItem, string RecipientItem);

internal sealed partial class CampusSocialState
{
    internal bool GustOccurred(int seat)
    {
        return _actors[seat].GustOccurred;
    }

    internal void MarkGustOccurred(int seat)
    {
        _actors[seat].GustOccurred = true;
    }

    internal static bool IsRequestConversation(int action)
    {
        return action is >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward;
    }

    internal static bool IsForcedConversation(int action)
    {
        return action is (int)CampusAction.GoodMorningKiss or (int)CampusAction.GoodbyeKiss or (int)CampusAction.UnpromptedKiss or (int)CampusAction.ForcedBreakUp or (int)CampusAction.RevealPregnancy or (int)CampusAction.AnnounceCheating or (int)CampusAction.AskToKeepSecret or (int)CampusAction.StopFollowing or (int)CampusAction.MurderNotice or (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex or (int)CampusAction.ReactToLoversQuarrel or (int)CampusAction.UnpromptedEncounter;
    }

    internal void CompleteNpcPromiseConversation(int action, int initiator, int recipient, int cycleDay, CampusPeriod period)
    {
        var initiatorActor = _actors[initiator];
        var recipientActor = _actors[recipient];
        switch (action)
        {
            case (int)CampusAction.LewdPromise:
                initiatorActor.Status.RecordEncounterAgreement(
                    recipient,
                    outgoing: true,
                    cycleDay,
                    period);
                recipientActor.Status.RecordEncounterAgreement(
                    initiator,
                    outgoing: false,
                    cycleDay,
                    period);
                break;
            case (int)CampusAction.LewdReward:
                initiatorActor.Status.RemoveOutgoingEncounterAgreement(recipient);
                recipientActor.Status.RemoveOutgoingEncounterAgreement(initiator);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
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
        var initiator = _actors[initiatorSeat];
        var recipient = _actors[recipientSeat];
        CreatorItem itemCategory = CampusConflictRules.ExchangeCategory(initiator, recipient, _relationships[(initiatorSeat, recipientSeat)]);

        return new(initiator.ItemName(itemCategory), recipient.ItemName(itemCategory));
    }

    internal sealed partial class Actor
    {
        internal bool GustOccurred
        {
            get; set;
        }
        private bool _itemsChanged;

        internal void ExchangeItem(Actor exchangePartner, CreatorItem itemCategory)
        {
            var ownItem = ItemField(itemCategory);
            var partnerItem = exchangePartner.ItemField(itemCategory);
            byte[] previousOwnItem = ownItem.ToArray();
            partnerItem.CopyTo(ownItem);
            previousOwnItem.CopyTo(partnerItem);
            _itemsChanged = exchangePartner._itemsChanged = true;
        }

        internal string ItemName(CreatorItem itemCategory)
        {
            return ReadRecordText(ItemField(itemCategory), inverted: true);
        }

        internal string AauItemName(CreatorItem item)
        {
            return AauClassStorage.Widen(RosterCard.ReadStorageName(ItemField(item)));
        }

        internal void SetAauItem(CreatorItem item, string text)
        {
            Card = (byte[])Card.Clone();
            var field = ItemField(item);
            string narrow = AauClassStorage.Narrow(text);
            // DEVIATION: original copies without checking the field length; now bounds the copy to the item field.
            int length = 0;
            while (length < field.Length - 1 && length < narrow.Length && narrow[length] != '\0')
            {
                field[length] = (byte)(narrow[length] ^ byte.MaxValue);
                length++;
            }
            field[length] = byte.MaxValue;
            AauCardChanged = true;
        }

        private Span<byte> ItemField(CreatorItem itemCategory)
        {
            return RosterCard.CreatorItemField(Card, itemCategory);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int AgreementExamInterval = 14;
    private const int AgreementAssessmentKindCount = 3;

    internal bool HasAauOutgoingPromise(int counterpart)
    {
        // AA2U's promise expression checks that the assessment kind is zero.
        return _agreements[1].Any(entry => entry.CounterpartSeat == counterpart && entry.AssessmentKind == 0);
    }

    internal void RecordEncounterAgreement(int counterpartSeat, bool outgoing, int cycleDay, CampusPeriod period)
    {
        var entries = _agreements[outgoing ? 1 : 0];
        if (entries.Any(entry => entry.CounterpartSeat == counterpartSeat))
        {
            return;
        }

        int exam = cycleDay / AgreementExamInterval;
        if (cycleDay % AgreementExamInterval == 0 && period == CampusPeriod.BeforeClass)
        {
            exam--;
        }
        else
        {
            exam %= AgreementAssessmentKindCount;
        }

        entries.Add(new(counterpartSeat, exam, 0));
        Changed = true;
    }

    internal void RemoveOutgoingEncounterAgreement(int counterpartSeat)
    {
        int index = _agreements[1].FindIndex(entry => entry.CounterpartSeat == counterpartSeat);
        if (index >= 0)
        {
            _agreements[1].RemoveAt(index);
            Changed = true;
        }
    }
}
