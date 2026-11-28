using AAReborn.Characters;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    internal event Action<int, RosterMember>? ModuleCharacterChanged;

    internal void PublishModuleCharacter(int seat, RosterMember updated)
    {
        if (_active?.Roster.GetValueOrDefault(seat)?.CharacterId != updated.CharacterId)
            return;

        _active.Roster[seat] = updated;
        ModuleCharacterChanged?.Invoke(seat, updated);
    }

    internal int ModuleClubType(byte club)
    {
        const int clubCount = 8;
        return _active is { } details && club < clubCount && club < details.Clubs.Count ? details.Clubs[club].Category : -1;
    }
}
