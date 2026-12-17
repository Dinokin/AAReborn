using AAReborn.Rendering;
using Godot;

namespace AAReborn.Ui;

internal static class MenuShortcuts
{
    internal static bool IsQuitShortcut(InputEvent input) => input is InputEventKey key && GameCameraShortcuts.Code(key) == Key.Escape && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed;
}