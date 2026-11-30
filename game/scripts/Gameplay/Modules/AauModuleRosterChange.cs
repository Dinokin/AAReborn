using AAReborn.Characters;

namespace AAReborn.Gameplay.Modules;

internal enum AauModuleRosterOperation : byte
{
    SelectPlayer = 0,
    Kick = 1,
    Add = 2
}

internal sealed record AauModuleRosterChange(AauModuleRosterOperation Operation, int Seat, Guid? Occupant, RosterMember? Replacement);
