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
        var first = _actors[initiator];
        var second = _actors[recipient];
        switch (action)
        {
            case (int)CampusAction.LewdPromise:
                first.Status.RecordEncounterAgreement(
                    recipient,
                    outgoing: true,
                    cycleDay,
                    period);
                second.Status.RecordEncounterAgreement(
                    initiator,
                    outgoing: false,
                    cycleDay,
                    period);
                break;
            case (int)CampusAction.LewdReward:
                first.Status.RemoveOutgoingEncounterAgreement(recipient);
                second.Status.RemoveOutgoingEncounterAgreement(initiator);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    private static void RefreshAcceptedAgreementOpinions(Actor first, Actor second, int response)
    {
        if (response == (int)CampusResponse.Accepted)
        {
            RefreshAgreementOpinion(first, second.Seat);
            RefreshAgreementOpinion(second, first.Seat);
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

        internal void ExchangeItem(Actor other, int kind)
        {
            int ownOffset = RosterCard.PreviewLength(Card) + SouvenirOffset + kind * SouvenirBytes;
            int otherOffset = RosterCard.PreviewLength(other.Card) + SouvenirOffset + kind * SouvenirBytes;
            byte[] own = Card.AsSpan(ownOffset, SouvenirBytes).ToArray();
            other.Card.AsSpan(otherOffset, SouvenirBytes).CopyTo(Card.AsSpan(ownOffset, SouvenirBytes));
            own.CopyTo(other.Card.AsSpan(otherOffset, SouvenirBytes));
            _itemsChanged = other._itemsChanged = true;
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int AgreementExamInterval = 14;
    private const int AgreementExamKinds = 3;

    internal void RecordEncounterAgreement(int seat, bool outgoing, int cycleDay, CampusPeriod period)
    {
        var entries = _agreements[outgoing ? 1 : 0];
        if (entries.Any(entry => entry.Seat == seat))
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
            exam %= AgreementExamKinds;
        }

        entries.Add(new(seat, exam, 0));
        Changed = _agreementsChanged = true;
    }

    internal void RemoveOutgoingEncounterAgreement(int seat)
    {
        int index = _agreements[1].FindIndex(entry => entry.Seat == seat);
        if (index >= 0)
        {
            _agreements[1].RemoveAt(index);
            Changed = _agreementsChanged = true;
        }
    }
}
