using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusPregnancyReveal(int MotherSeat, int PartnerSeat);

internal sealed partial class CampusSocialState
{
    private const int PregnancyEventType = 46;
    private const int PregnancyAsexualTrait = 36;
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

        void RecordContact(int ownerSeat, int counterpartSeat)
        {
            var actor = _actors[ownerSeat];
            actor.Status.RecordEvent(PregnancyContactHistory, PregnancyContactValue, counterpartSeat);
            actor.Status.RecordEvent(PregnancyConversationHistory, PregnancyContactValue, counterpartSeat);
            actor.RefreshContactHistory(counterpartSeat);
        }
    }

    internal CampusPregnancyReveal? PregnancyReveal(int motherSeat, int playerPartnerSeat)
    {
        if (motherSeat == _playerSeat || playerPartnerSeat != _playerSeat ||
            (_planningPreferences?.AutoPlayer ?? GameSession.EffectiveAutoPlayer) ||
            !_actors.TryGetValue(motherSeat, out var mother) ||
            !_actors.ContainsKey(playerPartnerSeat) || mother.Gender != 1 ||
            mother.HasTrait(PregnancyAsexualTrait) || !HasPregnancyPartner(mother, playerPartnerSeat))
        {
            return null;
        }

        int love = RelationshipLevel(motherSeat, playerPartnerSeat, PregnancyLoveAxis);
        int like = RelationshipLevel(motherSeat, playerPartnerSeat, PregnancyLikeAxis);
        if (love >= PregnancyNeutralLevel && like >= PregnancyNeutralLevel)
        {
            return null;
        }

        return new(motherSeat, playerPartnerSeat);
    }

    internal int? PregnancyExpulsionSubject(Func<int>? draw = null)
    {
        if (GameSession.EffectiveAutoPlayer)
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

        CampusRandom.Shuffle(
            candidates,
            draw ?? CampusRandom.Draw);

        return candidates[0];
    }

    private static bool HasPregnancyPartner(Actor actor, int partner)
    {
        return actor.Events(PregnancyEventType).Any(
            pregnancyEvent => pregnancyEvent.Seats.Contains((byte)partner));
    }
}
