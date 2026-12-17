using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering;

internal static class DisplayShortcuts
{
    internal static bool Toggle(Key key)
    {
        string? setting = key switch
        {
            Key.Key1 => "show_shadows",
            Key.Key2 => "show_outlines",
            Key.Key3 => "show_focus_point",
            Key.Key4 => "show_current_character",
            Key.Key5 => "show_partner",
            Key.Key6 => "show_body_detail",
            Key.Key7 => "show_background_characters",
            Key.Key8 => "show_3d_objects",
            Key.Key9 => "click_to_move_focus",
            Key.Key0 => "boy_transparency_enabled",
            _ => null
        };

        if (setting is null)
            return false;

        GameSettings settings = GameSettings.Instance;
        bool enabled = !settings.GetValue("system", setting).AsBool();
        settings.SetValue("system", setting, enabled);

        return true;
    }
}