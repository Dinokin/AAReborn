using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Gameplay;

internal enum RosterTransferResult
{
    Changed,
    CardUnavailable,
    InvalidSeat
}

internal readonly record struct RosterDeparture(RosterMember? Farewell);

internal enum RosterRandomization
{
    Changed,
    NoUnusedCards,
    InvalidRoster
}

public partial class GameSession
{
    internal RosterTransferResult TryTransferIn(int seat, CharacterCardSummary card, int club)
    {
        // Check the live roster before loading a confirmed card, which installs its packed files.
        if (_phase != ClassPhase.Night || _active is not { } active || seat is < 0 or >= SeatCount || (uint)club >= active.Clubs.Count || active.Roster.ContainsKey(seat))
            return RosterTransferResult.InvalidSeat;

        if (card.Load() is not { } loaded)
            return RosterTransferResult.CardUnavailable;

        return SetMember(seat, loaded.Member with
        {
            Club = club
        })
            ? RosterTransferResult.Changed
            : RosterTransferResult.InvalidSeat;
    }

    internal RosterDeparture? TransferOutMember(int seat, Guid characterId)
    {
        // DEVIATION: a delayed confirmation used to act on the current occupant. Only remove the character named by the prompt.
        if (_phase != ClassPhase.Night || _active is not { } active || !active.Roster.TryGetValue(seat, out RosterMember? departing) || departing.CharacterId != characterId)
            return null;

        bool playFarewell = active.SelectedPlayer is { } selected && active.Roster.TryGetValue(selected.Seat, out RosterMember? player) && selected.CharacterId == player.CharacterId && Social.HasStrongLove(seat, selected.Seat);

        return TryRemoveMember(seat, characterId) ? new RosterDeparture(playFarewell ? departing : null) : null;
    }

    internal RosterRandomization RandomizeRoster()
    {
        if (_phase != ClassPhase.Night || _active is not { } active)
            return RosterRandomization.InvalidRoster;

        var roster = new Dictionary<int, RosterMember>(SeatCount);
        // 0x4BD310 filters against the occupied seats before adding any new members.
        HashSet<RosterCard.RosterName>? occupiedNames = null;

        if (active.Roster.Count is > 0 and < SeatCount)
        {
            occupiedNames = new HashSet<RosterCard.RosterName>(active.Roster.Count);

            foreach ((int seat, RosterMember member) in active.Roster)
            {
                roster.Add(seat, member);
                occupiedNames.Add(RosterCard.ReadRosterName(member));
            }
        }

        string[] paths = CharacterCards.CatalogPaths().ToArray();

        for (int cardIndex = paths.Length - 1; cardIndex > 0; cardIndex--)
        {
            var swap = (int)(GD.Randi() % (uint)(cardIndex + 1));
            (paths[cardIndex], paths[swap]) = (paths[swap], paths[cardIndex]);
        }

        int initialSize = roster.Count;
        int maximumClubIndex = active.Clubs.Count - 1;
        var nextSeat = 0;

        foreach (string path in paths)
        {
            if (roster.Count == SeatCount)
                break;

            if (CharacterCards.Read(path, occupiedNames: occupiedNames) is not { } card)
                continue;

            while (roster.ContainsKey(nextSeat))
                nextSeat++;

            roster.Add(nextSeat++, card.Member with
            {
                Club = GD.RandRange(0, maximumClubIndex)
            });
        }

        if (roster.Count == initialSize)
            return RosterRandomization.NoUnusedCards;

        return ReplaceRoster(roster) ? RosterRandomization.Changed : RosterRandomization.InvalidRoster;
    }

    internal void ApplyWardrobe(int seat, RosterMember edited, bool all)
    {
        if (_phase != ClassPhase.Night || _active is null || !_active.Roster.TryGetValue(seat, out RosterMember? source) || source.CharacterId != edited.CharacterId)
            return;

        _active.Roster[seat] = edited;

        if (edited.ActiveAauAppearance is { } active)
        {
            IReadOnlyList<AauCardStyle> styles = AauCardMetadata.ReadStyles(edited.NativeCard!);

            if ((uint)active.Index < styles.Count)
                edited.SetAauAppearance(new AauMemberAppearance(active.Index, styles[active.Index].ProjectNative(edited.NativeCard!)));
        }

        if (!all)
            return;

        WardrobeStyle[] defaults = [new(AauCardMetadata.DefaultStyleName, 0, edited.Wardrobe!)];

        foreach ((int memberSeat, RosterMember member) in _active.Roster)
        {
            if (memberSeat != seat && member.Gender == source.Gender)
                _active.Roster[memberSeat] = AauCardMetadata.ApplyWardrobes(member, defaults);
        }
    }
}