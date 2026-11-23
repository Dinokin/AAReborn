using AAReborn.Gameplay;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private enum WorldAction
    {
        ChangePlayer = 50,
        SetAutoPlayer = 79,
        SetPeriodTimer = 107,
        Notification = 108,
        SetGust = 123
    }

    private enum WorldBoolean
    {
        AutoPlayer = 38,
        PrivateRoom = 48
    }

    private enum WorldInteger
    {
        PlayerDestination = 136
    }

    private Func<int>? _playerDestination;
    private Action<bool>? _setConversationGust;

    internal void ConnectWorldConversation(Func<int> read, Action<bool> setGust)
    {
        _playerDestination = read;
        _setConversationGust = setGust;
    }

    internal void DisconnectWorldConversation(Func<int> read)
    {
        if (_playerDestination == read)
        {
            _playerDestination = null;
            _setConversationGust = null;
        }
    }

    private static bool SupportsWorldAction(int id)
    {
        return (WorldAction)id is WorldAction.ChangePlayer or WorldAction.SetAutoPlayer or WorldAction.SetPeriodTimer
            or WorldAction.Notification or WorldAction.SetGust;
    }

    private static bool SupportsWorldExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Boolean => (WorldBoolean)id is WorldBoolean.AutoPlayer or WorldBoolean.PrivateRoom,
            AauValueType.Integer => (WorldInteger)id == WorldInteger.PlayerDestination,
            _ => false
        };
    }

    private void ExecuteWorldAction(WorldAction action, AauValue[] arguments, AauEventId eventId)
    {
        switch (action)
        {
            case WorldAction.ChangePlayer:
                int seat = arguments[0].Integer;
                if (_cards.ContainsKey(seat))
                    sessionCallbacks?.SwitchPlayer(seat);
                break;
            case WorldAction.SetAutoPlayer:
                GameSession.Instance?.SetClassAutoPlayer(arguments[0].Boolean);
                break;
            case WorldAction.SetPeriodTimer:
                SetModulePeriodTimer(arguments[0].Integer);
                break;
            case WorldAction.Notification:
                sessionCallbacks?.Notify(arguments[0].String, arguments[1].Boolean);
                break;
            case WorldAction.SetGust:
                if (eventId is AauEventId.HighDetailInitializing or AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine)
                    _setConversationGust?.Invoke(arguments[0].Boolean);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    private int PlayerDestination()
    {
        return _playerDestination?.Invoke() ?? -1;
    }

    private sealed partial class AauInvocation
    {
        private AauValue ReadWorldExpression(AauValueType type, int id, AauValue[] arguments)
        {
            return type switch
            {
                AauValueType.Boolean when (WorldBoolean)id == WorldBoolean.AutoPlayer => new(GameSession.EffectiveAutoPlayer),
                AauValueType.Boolean when (WorldBoolean)id == WorldBoolean.PrivateRoom => new((CampusRoom)arguments[0].Integer is >= CampusRoom.MaleHome and <= CampusRoom.AthleticFieldPrivateRoom),
                AauValueType.Integer when (WorldInteger)id == WorldInteger.PlayerDestination => new(triggerEvent.Id is AauEventId.NpcResponse or AauEventId.NpcAfterResponse ? runtime.PlayerDestination() : -1),
                _ => throw new InvalidDataException($"AA2U world expression {type}/{id} was not bound.")
            };
        }
    }
}
