using Godot;
using AAReborn.Rendering;

namespace AAReborn.Ui;

internal static class MenuShortcuts
{
    internal static bool IsQuitShortcut(InputEvent input)
    {
        return input is InputEventKey key && GameCameraShortcuts.Code(key) == Key.Escape && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed;
    }
}
