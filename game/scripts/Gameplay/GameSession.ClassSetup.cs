using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Gameplay;

internal enum RosterRandomization
{
    Changed,
    NoUnusedCards,
    InvalidRoster
}

public partial class GameSession
{
    internal RosterRandomization RandomizeRoster()
    {
        if (_active is not { } active)
            return RosterRandomization.InvalidRoster;

        Dictionary<int, RosterMember> roster = active.Roster.Count == SeatCount ? new Dictionary<int, RosterMember>() : new Dictionary<int, RosterMember>(active.Roster);
        var occupiedNames = roster.Values.Select(RosterCard.ReadRosterName).ToHashSet();
        IEnumerable<int> vacantSeats = Enumerable.Range(0, SeatCount).Where(seatIndex => !roster.ContainsKey(seatIndex));
        var vacancies = new Queue<int>(vacantSeats);
        int initialSize = roster.Count;
        List<CharacterCardSummary> cards = CharacterCards.CatalogSummaries(true);
        // 0x4BD310 filters against the occupied seats before adding any new members.
        cards.RemoveAll(MatchesOccupiedSeat);

        for (int cardIndex = cards.Count - 1; cardIndex > 0; cardIndex--)
        {
            var swap = (int)(GD.Randi() % (uint)(cardIndex + 1));
            (cards[cardIndex], cards[swap]) = (cards[swap], cards[cardIndex]);
        }

        foreach (CharacterCardSummary entry in cards)
        {
            if (vacancies.Count == 0)
                break;

            if (entry.Load() is not { } card)
                continue;

            int maximumClubIndex = active.Clubs.Count - 1;
            int club = GD.RandRange(0, maximumClubIndex);

            roster[vacancies.Dequeue()] = card.Member with
            {
                Club = club
            };
        }

        if (roster.Count == initialSize)
            return RosterRandomization.NoUnusedCards;

        return ReplaceRoster(roster) ? RosterRandomization.Changed : RosterRandomization.InvalidRoster;

        bool MatchesOccupiedSeat(CharacterCardSummary card) => occupiedNames.Contains(card.Entry.Name);
    }
}