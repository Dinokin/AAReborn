using Godot;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial record AauTriggerEvent
{
    internal int? VirtualKey
    {
        get; init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private enum VirtualKey
    {
        None = 0,
        Backspace = 0x08,
        Tab = 0x09,
        Clear = 0x0c,
        Return = 0x0d,
        Shift = 0x10,
        Control = 0x11,
        Pause = 0x13,
        CapsLock = 0x14,
        Escape = 0x1b,
        Space = 0x20,
        PageUp = 0x21,
        PageDown = 0x22,
        End = 0x23,
        Home = 0x24,
        Left = 0x25,
        Up = 0x26,
        Right = 0x27,
        Down = 0x28,
        PrintScreen = 0x2c,
        Insert = 0x2d,
        Delete = 0x2e,
        Help = 0x2f,
        LeftWindows = 0x5b,
        RightWindows = 0x5c,
        Application = 0x5d,
        NumPadZero = 0x60,
        Multiply = 0x6a,
        Add = 0x6b,
        Subtract = 0x6d,
        Decimal = 0x6e,
        Divide = 0x6f,
        F1 = 0x70,
        NumLock = 0x90,
        ScrollLock = 0x91,
        BrowserBack = 0xa6,
        BrowserForward = 0xa7,
        BrowserRefresh = 0xa8,
        BrowserStop = 0xa9,
        BrowserSearch = 0xaa,
        BrowserFavorites = 0xab,
        BrowserHome = 0xac,
        VolumeMute = 0xad,
        VolumeDown = 0xae,
        VolumeUp = 0xaf,
        MediaNext = 0xb0,
        MediaPrevious = 0xb1,
        MediaStop = 0xb2,
        MediaPlayPause = 0xb3,
        LaunchMail = 0xb4,
        LaunchMedia = 0xb5,
        LaunchAppOne = 0xb6,
        LaunchAppTwo = 0xb7,
        OemSemicolon = 0xba,
        OemPlus = 0xbb,
        OemComma = 0xbc,
        OemMinus = 0xbd,
        OemPeriod = 0xbe,
        OemSlash = 0xbf,
        OemGrave = 0xc0,
        OemLeftBracket = 0xdb,
        OemBackslash = 0xdc,
        OemRightBracket = 0xdd,
        OemQuote = 0xde
    }

    internal void DispatchKey(InputEventKey input, bool gameWindow)
    {
        if (!gameWindow || !input.Pressed || !HasSubscribers(AauEventId.KeyPressed))
            return;

        int seat = PlayerSeat();
        // AA2U listens to WM_KEYDOWN, including repeats, and ignores WM_SYSKEYDOWN.
        Key key = input.Keycode == Key.None ? input.PhysicalKeycode : input.Keycode;
        if (!_cards.ContainsKey(seat) || input.AltPressed || key is Key.Alt or Key.F10)
            return;

        var native = ReadVirtualKey(key, input.Location);
        if (native != VirtualKey.None)
            Dispatch(new(AauEventId.KeyPressed, seat)
            {
                VirtualKey = (int)native
            });
    }

    private static VirtualKey ReadVirtualKey(Key key, KeyLocation location)
    {
        return key switch
        {
            >= Key.Key0 and <= Key.Key9 or >= Key.A and <= Key.Z => (VirtualKey)key,
            >= Key.F1 and <= Key.F24 => VirtualKey.F1 + (int)(key - Key.F1),
            >= Key.Kp0 and <= Key.Kp9 => VirtualKey.NumPadZero + (int)(key - Key.Kp0),
            Key.Backspace => VirtualKey.Backspace,
            Key.Tab or Key.Backtab => VirtualKey.Tab,
            Key.Clear => VirtualKey.Clear,
            Key.Enter or Key.KpEnter => VirtualKey.Return,
            Key.Shift => VirtualKey.Shift,
            Key.Ctrl => VirtualKey.Control,
            Key.Pause => VirtualKey.Pause,
            Key.Capslock => VirtualKey.CapsLock,
            Key.Escape => VirtualKey.Escape,
            Key.Space => VirtualKey.Space,
            Key.Pageup => VirtualKey.PageUp,
            Key.Pagedown => VirtualKey.PageDown,
            Key.End => VirtualKey.End,
            Key.Home => VirtualKey.Home,
            Key.Left => VirtualKey.Left,
            Key.Up => VirtualKey.Up,
            Key.Right => VirtualKey.Right,
            Key.Down => VirtualKey.Down,
            Key.Print => VirtualKey.PrintScreen,
            Key.Insert => VirtualKey.Insert,
            Key.Delete => VirtualKey.Delete,
            Key.Help => VirtualKey.Help,
            Key.Meta => location == KeyLocation.Right ? VirtualKey.RightWindows : VirtualKey.LeftWindows,
            Key.Menu => VirtualKey.Application,
            Key.KpMultiply => VirtualKey.Multiply,
            Key.KpAdd => VirtualKey.Add,
            Key.KpSubtract => VirtualKey.Subtract,
            Key.KpPeriod => VirtualKey.Decimal,
            Key.KpDivide => VirtualKey.Divide,
            Key.Numlock => VirtualKey.NumLock,
            Key.Scrolllock => VirtualKey.ScrollLock,
            Key.Back => VirtualKey.BrowserBack,
            Key.Forward => VirtualKey.BrowserForward,
            Key.Refresh => VirtualKey.BrowserRefresh,
            Key.Stop => VirtualKey.BrowserStop,
            Key.Search => VirtualKey.BrowserSearch,
            Key.Favorites => VirtualKey.BrowserFavorites,
            Key.Homepage => VirtualKey.BrowserHome,
            Key.Volumemute => VirtualKey.VolumeMute,
            Key.Volumedown => VirtualKey.VolumeDown,
            Key.Volumeup => VirtualKey.VolumeUp,
            Key.Medianext => VirtualKey.MediaNext,
            Key.Mediaprevious => VirtualKey.MediaPrevious,
            Key.Mediastop => VirtualKey.MediaStop,
            Key.Mediaplay => VirtualKey.MediaPlayPause,
            Key.Launchmail => VirtualKey.LaunchMail,
            Key.Launchmedia => VirtualKey.LaunchMedia,
            Key.Launch0 => VirtualKey.LaunchAppOne,
            Key.Launch1 => VirtualKey.LaunchAppTwo,
            Key.Semicolon or Key.Colon => VirtualKey.OemSemicolon,
            Key.Equal or Key.Plus => VirtualKey.OemPlus,
            Key.Comma or Key.Less => VirtualKey.OemComma,
            Key.Minus or Key.Underscore => VirtualKey.OemMinus,
            Key.Period or Key.Greater => VirtualKey.OemPeriod,
            Key.Slash or Key.Question => VirtualKey.OemSlash,
            Key.Quoteleft or Key.Asciitilde => VirtualKey.OemGrave,
            Key.Bracketleft or Key.Braceleft => VirtualKey.OemLeftBracket,
            Key.Backslash or Key.Bar => VirtualKey.OemBackslash,
            Key.Bracketright or Key.Braceright => VirtualKey.OemRightBracket,
            Key.Apostrophe or Key.Quotedbl => VirtualKey.OemQuote,
            _ => VirtualKey.None
        };
    }
}
