using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    internal bool? AutoPlayer { get; private set; }

    internal void ReceiveKey(Key key, int? roomTarget = null)
    {
        int player = ScriptPlayerSeat;

        if (player < 0)
            return;

        int virtualKey = VirtualKey(key);

        if (virtualKey != 0)
            Dispatch(new AauTriggerEvent(AauEventId.KeyPressed, player, new KeyContext(virtualKey, roomTarget)));
    }

    internal bool ClearAutoPlayer()
    {
        if (!AutoPlayer.HasValue)
            return false;

        AutoPlayer = null;

        return true;
    }

    private static void AddInputOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.AutoPC, static (invocation, operands) => invocation.Session.AutoPlayer = operands[0].Boolean);
        operations.Action(AauActionOpcode.Notification, static (invocation, operands) => invocation.Session._game.ShowModuleNotice(operands[0].String, operands[1].Boolean));
        operations.Action(AauActionOpcode.WriteLog, static (_, operands) => Assets.Log?.Write(operands[0].String));
        operations.Expression(AauBooleanOpcode.GetAutoPC, static (_, _) => new AauValue(GameSession.EffectiveAutoPlayer));
        operations.Expression(AauIntegerOpcode.GetKeyPressVal, static (invocation, _) => new AauValue((invocation.Signal.Context as KeyContext)?.Code ?? -1));
    }

    private static int VirtualKey(Key key)
    {
        const int VirtualFunctionKeyStart = 0x70;
        const int VirtualNumpadStart = 0x60;

        return key switch
        {
            >= Key.A and <= Key.Z => (int)key,
            >= Key.Key0 and <= Key.Key9 => (int)key,
            >= Key.F1 and <= Key.F24 => VirtualFunctionKeyStart + (int)(key - Key.F1),
            >= Key.Kp0 and <= Key.Kp9 => VirtualNumpadStart + (int)(key - Key.Kp0),
            Key.Backspace => 0x08,
            Key.Tab => 0x09,
            Key.Enter or Key.KpEnter => 0x0d,
            Key.Shift => 0x10,
            Key.Ctrl => 0x11,
            Key.Alt => 0x12,
            Key.Pause => 0x13,
            Key.Capslock => 0x14,
            Key.Escape => 0x1b,
            Key.Space => 0x20,
            Key.Pageup => 0x21,
            Key.Pagedown => 0x22,
            Key.End => 0x23,
            Key.Home => 0x24,
            Key.Left => 0x25,
            Key.Up => 0x26,
            Key.Right => 0x27,
            Key.Down => 0x28,
            Key.Print => 0x2c,
            Key.Insert => 0x2d,
            Key.Delete => 0x2e,
            Key.Meta => 0x5b,
            Key.Menu => 0x5d,
            Key.KpMultiply => 0x6a,
            Key.KpAdd => 0x6b,
            Key.KpSubtract => 0x6d,
            Key.KpPeriod => 0x6e,
            Key.KpDivide => 0x6f,
            Key.Numlock => 0x90,
            Key.Scrolllock => 0x91,
            Key.Semicolon => 0xba,
            Key.Equal => 0xbb,
            Key.Comma => 0xbc,
            Key.Minus => 0xbd,
            Key.Period => 0xbe,
            Key.Slash => 0xbf,
            Key.Quoteleft => 0xc0,
            Key.Bracketleft => 0xdb,
            Key.Backslash => 0xdc,
            Key.Bracketright => 0xdd,
            Key.Apostrophe => 0xde,
            _ => 0
        };
    }

    private sealed record KeyContext(int Code, int? RoomTarget) : AauEventContext;
}