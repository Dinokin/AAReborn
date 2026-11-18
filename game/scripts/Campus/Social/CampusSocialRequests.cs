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

    internal sealed partial class Actor
    {
        internal bool GustOccurred
        {
            get; set;
        }
        private const int SouvenirOffset = 0x74b;
        private const int SouvenirBytes = 0x104;
        private bool _itemsChanged;

        internal void ExchangeItem(Actor exchangePartner, CreatorItem itemCategory)
        {
            int ownOffset = RosterCard.PreviewLength(Card) + SouvenirOffset + (int)itemCategory * SouvenirBytes;
            int otherOffset = RosterCard.PreviewLength(exchangePartner.Card) + SouvenirOffset + (int)itemCategory * SouvenirBytes;
            byte[] own = Card.AsSpan(ownOffset, SouvenirBytes).ToArray();
            exchangePartner.Card.AsSpan(otherOffset, SouvenirBytes).CopyTo(Card.AsSpan(ownOffset, SouvenirBytes));
            own.CopyTo(exchangePartner.Card.AsSpan(otherOffset, SouvenirBytes));
            _itemsChanged = exchangePartner._itemsChanged = true;
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int AgreementExamInterval = 14;
    private const int AgreementAssessmentKindCount = 3;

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
        Changed = _agreementsChanged = true;
    }

    internal void RemoveOutgoingEncounterAgreement(int counterpartSeat)
    {
        int index = _agreements[1].FindIndex(entry => entry.CounterpartSeat == counterpartSeat);
        if (index >= 0)
        {
            _agreements[1].RemoveAt(index);
            Changed = _agreementsChanged = true;
        }
    }
}
