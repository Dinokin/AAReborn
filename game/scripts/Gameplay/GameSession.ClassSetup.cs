using AAReborn.Storage.Cards;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;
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
    internal static InvalidClassHeaderName? ValidateNewClass(ClassData draft)
    {
        return ClassSaveFile.ValidateHeaderNames(draft);
    }

    internal RosterRandomization RandomizeRoster()
    {
        if (_active is not { } active)
            return RosterRandomization.InvalidRoster;

        var roster = active.Roster.Count == SeatCount ? new Dictionary<int, RosterMember>() : new(active.Roster);
        var occupiedNames = roster.Values.Select(RosterCard.ReadRosterName).ToHashSet();
        IEnumerable<int> vacantSeats = Enumerable.Range(0, SeatCount).Where(
            seatIndex => !roster.ContainsKey(seatIndex));
        var vacancies = new Queue<int>(
            vacantSeats);
        var initialSize = roster.Count;
        var cards = CharacterCards.Catalog();
        // 0x4BD310 filters against the occupied seats before adding any new members.
        cards.RemoveAll(MatchesOccupiedSeat);
        for (var cardIndex = cards.Count - 1; cardIndex > 0; cardIndex--)
        {
            var swap = (int)(GD.Randi() % (uint)(cardIndex + 1));
            (cards[cardIndex], cards[swap]) = (cards[swap], cards[cardIndex]);
        }

        foreach (var card in cards)
        {
            if (vacancies.Count == 0)
            {
                break;
            }

            int maximumClubIndex = active.Clubs.Count - 1;
            var club = GD.RandRange(0, maximumClubIndex);
            roster[vacancies.Dequeue()] = card.Member with
            {
                Club = club
            };
        }

        if (roster.Count == initialSize)
            return RosterRandomization.NoUnusedCards;

        return ReplaceRoster(roster) ? RosterRandomization.Changed : RosterRandomization.InvalidRoster;

        bool MatchesOccupiedSeat(CharacterCard card)
        {
            return occupiedNames.Contains(RosterCard.ReadRosterName(card.Member));
        }
    }
}
