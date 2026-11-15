internal sealed record CampusPregnancyReveal(int MotherSeat, int PartnerSeat);

internal sealed partial class CampusSocialState
{
    private const int PregnancyEventType = 46;
    private const int PregnancyExemptTrait = 36;
    private const int PregnancyLoveAxis = 0;
    private const int PregnancyLikeAxis = 1;
    private const int PregnancyNeutralLevel = 2;
    private const int PregnancyContactHistory = 0;
    private const int PregnancyConversationHistory = 1;
    private const int PregnancyContactValue = 1;

    internal void BeginPregnancyReveal(CampusPregnancyReveal reveal)
    {
        RecordContact(reveal.MotherSeat, reveal.PartnerSeat);
        RecordContact(reveal.PartnerSeat, reveal.MotherSeat);

        void RecordContact(int owner, int other)
        {
            var actor = _actors[owner];
            actor.RecordEvent(PregnancyContactHistory, PregnancyContactValue, other);
            actor.RecordEvent(PregnancyConversationHistory, PregnancyContactValue, other);
            actor.RefreshContactHistory(other);
        }
    }

    internal CampusPregnancyReveal? PregnancyReveal(int initiatorSeat, int recipientSeat)
    {
        if (initiatorSeat == _playerSeat || recipientSeat != _playerSeat ||
            CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_actors.TryGetValue(initiatorSeat, out var mother) ||
            !_actors.ContainsKey(recipientSeat) || mother.Gender != 1 ||
            mother.HasTrait(PregnancyExemptTrait) || !HasPregnancyPartner(mother, recipientSeat))
        {
            return null;
        }

        int love = RelationshipLevel(initiatorSeat, recipientSeat, PregnancyLoveAxis);
        int like = RelationshipLevel(initiatorSeat, recipientSeat, PregnancyLikeAxis);
        if (love >= PregnancyNeutralLevel && like >= PregnancyNeutralLevel)
        {
            return null;
        }

        return new(initiatorSeat, recipientSeat);
    }

    internal int? PregnancyExpulsionSubject(Func<int>? draw = null)
    {
        if (CampusSocialRules.AdditionalFlag("pc_auto_mode"))
        {
            return null;
        }

        var candidates = new List<int>();
        foreach (var actor in _actors.Values.OrderBy(
            actor => actor.Seat))
        {
            if (actor.Seat == _playerSeat || !HasPregnancyPartner(actor, _playerSeat))
            {
                continue;
            }

            int love = RelationshipLevel(actor.Seat, _playerSeat, PregnancyLoveAxis);
            int like = RelationshipLevel(actor.Seat, _playerSeat, PregnancyLikeAxis);
            if (love == PregnancyNeutralLevel && like == PregnancyNeutralLevel)
            {
                candidates.Add(actor.Seat);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        Shuffle(
            candidates,
            draw ?? Draw);

        return candidates[0];
    }

    private static bool HasPregnancyPartner(Actor actor, int partner)
    {
        return actor.Events(PregnancyEventType).Any(
            entry => entry.Seats.Contains((byte)partner));
    }
}
