using Godot;

namespace AAReborn.Settings;

internal sealed class ShortcutBindings
{
    internal static readonly Binding[] Entries =
    [
        new(Key.Escape, "exit", "Menu"),
        new(Key.F1, "quicksave", "Quicksave"),
        new(Key.Z, "auto_pc", "Toggle Auto PC"),
        new(Key.M, "map", "Map"),
        new(Key.Print, "screenshot", "Screenshot"),
        new(Key.A, "wheel_down", "Mouse wheel down / slow down"),
        new(Key.S, "wheel_up", "Mouse wheel up / speed up"),
        new(Key.Space, "camera_control", "Conversation camera / encounter lighting"),
        new(Key.R, "camera_reset", "Reset camera"),
        new(Key.Left, "move_left", "Move left"),
        new(Key.Right, "move_right", "Move right"),
        new(Key.Up, "move_forward", "Move forward"),
        new(Key.Down, "move_back", "Move back"),
        new(Key.Home, "zoom_in", "Zoom in"),
        new(Key.End, "zoom_out", "Zoom out"),
        new(Key.Pageup, "raise", "Raise camera"),
        new(Key.Pagedown, "lower", "Lower camera"),
        new(Key.Kp4, "rotate_left", "Rotate left"),
        new(Key.Kp6, "rotate_right", "Rotate right"),
        new(Key.Kp8, "rotate_up", "Rotate up"),
        new(Key.Kp2, "rotate_down", "Rotate down"),
        new(Key.Kp5, "reset_rotation", "Reset rotation"),
        new(Key.Period, "roll_left", "Roll left"),
        new(Key.Backslash, "roll_right", "Roll right"),
        new(Key.Slash, "reset_roll", "Reset roll"),
        new(Key.Semicolon, "narrow", "Narrow perspective"),
        new(Key.Bracketright, "widen", "Widen perspective"),
        new(Key.Apostrophe, "reset_perspective", "Reset perspective"),
        new(Key.Q, "focus_head", "Focus on head"),
        new(Key.W, "focus_chest", "Focus on chest"),
        new(Key.E, "focus_pelvis", "Focus on pelvis"),
        new(Key.Key1, "show_outlines", "Show character outlines"),
        new(Key.Key2, "show_focus_point", "Show focus point"),
        new(Key.Key3, "show_current_character", "Toggle PC"),
        new(Key.Key4, "show_partner", "Toggle partner"),
        new(Key.Key5, "show_body_detail", "Show penis/toy"),
        new(Key.Key6, "show_background_characters", "Show background characters"),
        new(Key.Key7, "show_3d_objects", "Show 3D objects"),
        new(Key.Key8, "click_to_move_focus", "Move focus point on click"),
        new(Key.Key9, "boy_transparency_enabled", "Toggle transparency")
    ];

    // The scene handlers already dispatch on the original controls. Resolve both press and release through the same map.
    private readonly Dictionary<Key, Key> _assigned = new(Entries.Length);
    private readonly Dictionary<Key, Key> _commands = new(Entries.Length);

    internal ShortcutBindings(ReadOnlySpan<Key> saved = default)
    {
        if (saved.IsEmpty)
        {
            UseDefaults();

            return;
        }

        for (var index = 0; index < Entries.Length; index++)
        {
            Key original = Entries[index].Original;
            Key physical = Enum.IsDefined(saved[index]) ? saved[index] : original;

            if (physical != Key.None && !_commands.TryAdd(physical, original))
            {
                UseDefaults();

                return;
            }

            _assigned.Add(original, physical);
        }
    }

    internal bool Changed { get; private set; }

    internal void Reset()
    {
        UseDefaults();
        Changed = true;
    }

    private void UseDefaults()
    {
        _assigned.Clear();
        _commands.Clear();

        foreach (Binding binding in Entries)
            Assign(binding.Original, binding.Original);
    }

    internal static Key Code(InputEventKey keyEvent)
    {
        Key key = Physical(keyEvent);

        return GameSettings.Instance?.Shortcuts is { } shortcuts ? shortcuts.Resolve(key) ?? Key.None : key;
    }

    internal static Key Physical(InputEventKey keyEvent)
    {
        if (keyEvent.Keycode == Key.Colon)
            return Key.Apostrophe;

        if (keyEvent.Keycode is Key.Semicolon or Key.Bracketright or Key.Period or Key.Slash or Key.Backslash or Key.Apostrophe)
            return keyEvent.Keycode;

        return keyEvent.PhysicalKeycode == Key.None ? keyEvent.Keycode : keyEvent.PhysicalKeycode;
    }

    internal Key Assigned(Key original) => _assigned[original];

    internal Key? Resolve(Key physical) => _commands.TryGetValue(physical, out Key command) ? command : null;

    internal bool TryAssign(Key original, Key physical)
    {
        if (physical != Key.None && _commands.TryGetValue(physical, out Key owner) && owner != original)
            return false;

        _commands.Remove(_assigned[original]);
        Assign(original, physical);
        Changed = true;

        return true;
    }

    private void Assign(Key original, Key physical)
    {
        _assigned[original] = physical;

        if (physical != Key.None)
            _commands[physical] = original;
    }

    internal void Saved()
    {
        Changed = false;
    }

    internal readonly record struct Binding(Key Original, string Id, string Caption);
}