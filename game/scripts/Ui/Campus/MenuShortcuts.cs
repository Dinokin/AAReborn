using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus;

internal static class MenuShortcuts
{
    internal static bool IsQuitShortcut(InputEvent input) => input is InputEventKey key && ShortcutBindings.Code(key) == Key.Escape && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed;
}