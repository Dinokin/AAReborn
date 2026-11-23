using AAReborn.Storage.Cards;
using AAReborn.Gameplay.Class;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed record AauCardExpulsion(int Target, int Action, CampusSpecialAttackRequest? Attack = null);

internal sealed partial record AauTriggerEvent
{
    internal AauCardExpulsion? Expulsion
    {
        get;
        init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private readonly HashSet<int> _removingMembers = [];

    private enum RosterAction
    {
        RemoveCard = 119,
        AddCard = 120
    }

    private static bool SupportsRosterAction(int id)
    {
        return (RosterAction)id is RosterAction.RemoveCard or RosterAction.AddCard;
    }

    private void ExecuteRosterAction(RosterAction action, AauValue[] arguments)
    {
        int seat = arguments[0].Integer;
        if ((uint)seat >= ClassData.SeatCount || sessionCallbacks is null)
            return;

        switch (action)
        {
            case RosterAction.RemoveCard:
                RemoveModuleCard(seat);
                break;
            case RosterAction.AddCard:
                AddModuleCard(seat, unchecked((byte)arguments[1].Integer) != 0, arguments[2].String);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    internal void AddModuleCard(int seat, bool female, string filename)
    {
        if ((uint)seat < ClassData.SeatCount && _timingPeriod is (int)OutsideCampusPeriod.Morning or (int)CampusPeriod.Home)
            sessionCallbacks?.AddMember(seat, CharacterCards.FindTransferCard(dataDirectory, female, filename)?.Member);
    }

    internal void RemoveModuleCard(int seat)
    {
        if ((uint)seat < ClassData.SeatCount)
            sessionCallbacks?.RemoveMember(seat);
    }
}
