using Godot;

namespace AAReborn.Ui.Creator;

internal static class CreatorIcons
{
    private const float KnobSvgScale = .75f;
    private const float IconSvgScale = 2;
    private const float MenuIconSvgScale = .5f;
    private static readonly Dictionary<string, Texture2D> Cache = [];

    internal static Texture2D HorizontalStepper(Control owner, bool forward)
    {
        string key = forward ? "step-right" : "step-left";

        if (Cache.TryGetValue(key, out Texture2D? icon))
            return icon;

        using Image image = owner.GetThemeIcon("up", "SpinBox").GetImage();
        image.Rotate90(forward ? ClockDirection.Clockwise : ClockDirection.Counterclockwise);

        return Cache[key] = ImageTexture.CreateFromImage(image);
    }

    internal static Texture2D Get(string name)
    {
        if (Cache.TryGetValue(name, out Texture2D? texture))
            return texture;

        string paths = name switch
        {
            "Identity" => "<circle cx='12' cy='7' r='4'/><path d='M3 22v-3c0-6 18-6 18 0v3z'/>",
            "Face" => "<circle cx='12' cy='12' r='10'/><path d='M8 15q4 5 8 0M8 9h.1M16 9h.1'/>",
            "Hair" => "<path d='M6 20C0 23 2 10 4 6c4-8 16-5 17 4l1 11-5-2M6 9c1 12 10 14 13 0M6 10l7-6 5 6'/>",
            "Body" => "<circle cx='12' cy='4' r='2.5'/><path d='M8 9h8l4 8M8 9l-4 8m4-8 1 8-2 6m9-14-1 8 2 6M9 17h6'/>",
            "Clothing" => "<path d='m8 3-6 4 3 5 3-2v12h8V10l3 2 3-5-6-4q-4 5-8 0z'/>",
            "Personality" => "<path d='M3 3h14q5 0 5 5v5q0 5-5 5H9l-6 4v-7q-2-1-2-5V8q0-5 2-5zM6 10h.1M11 10h.1M16 10h.1'/>",
            "AAU" => "<path d='m2 8 10-5 10 5-10 5zM2 12l10 5 10-5M2 16l10 5 10-5'/>",
            "ModelEdits" => "<path d='M12 14V2m-3 3 3-3 3 3M12 14l9 5m-1-4 1 4-4 1M12 14l-9 5m4 1-4-1 1-4'/><circle cx='12' cy='14' r='2'/>",
            "new" => "<path d='M5 2h9l5 5v15H5zM14 2v6h5'/>",
            "load" => "<path d='M2 6h8l2 3h10v12H2z'/>",
            "save" => "<path d='M3 2h15l3 3v17H3zM7 2v7h10V2M7 22v-9h10v9'/>",
            "photo" => "<path d='M3 6h4l2-3h6l2 3h4v14H3z'/><circle cx='12' cy='13' r='4'/>",
            "object" => "<path d='m12 2 9 5v10l-9 5-9-5V7zM3 7l9 5 9-5M12 12v10'/>",
            "eye" => "<path d='M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z'/><circle cx='12' cy='12' r='3'/>",
            "eye-off" => "<path d='m3 3 18 18M9 5.5q8-2.5 13 6.5-1 2-3 4M6 7.5q-2.5 2-4 4.5s3.5 7 10 7q2 0 4-1'/>",
            "light" => "<circle cx='12' cy='12' r='4'/><path d='M12 2v3m0 14v3M2 12h3m14 0h3M5 5l2 2m10 10 2 2M5 19l2-2M17 7l2-2'/>",
            "edit" => "<path d='m3 21 5-1L21 7l-4-4L4 16zM14 6l4 4M4 16l4 4'/>",
            "copy" => "<rect x='6' y='6' width='15' height='16' rx='1'/><path d='M3 18H1V1h16v2M10 6v6h7V6'/>",
            "back" => "<path d='m10 3-9 9 9 9M2 12h20'/>",
            "undo" => "<path d='M5 7a9 9 0 1 1-1 10M5 1v7h7'/>",
            "redo" => "<path d='M19 7a9 9 0 1 0 1 10M19 1v7h-7'/>",
            "play" => "<path d='M7 3v18l14-9z'/>",
            "pause" => "<path d='M7 4v16m10-16v16' stroke-width='3.5'/>",
            "stop" => "<rect x='5' y='5' width='14' height='14' rx='1'/>",
            "restart" => "<path d='M5 4v16M19 4 7 12l12 8z'/>",
            "music" => "<path d='M9 17V5l11-2v12M9 9l11-2'/><ellipse cx='6' cy='18' rx='3' ry='2.5'/><ellipse cx='17' cy='16' rx='3' ry='2.5'/>",
            "settings" => "<path d='m10 2-.5 2.5-2 .9-2.2-1.2-2.2 3.7L5 9.5l-.2 2.5L2.5 13l1.2 4.1 2.5-.2 1.7 1.7-.2 2.5 4.1 1.2 1-2.3 2.5-.2 1.6 1.9 3.7-2.2-1.2-2.2.9-2L23 15v-4l-2.5-.6-.9-2L21 6.3l-3.3-2.6-2 1.6-2.2-.7L13 2z'/><circle cx='12.5' cy='12' r='3.5'/>",
            "motion" => "<rect x='2' y='5' width='20' height='15' rx='2'/><path d='M6 5v15m12-15v15M2 10h4m-4 5h4m12-5h4m-4 5h4m-12-6v7l6-3.5z'/>",
            "dropdown" => "<path d='m5 9 7 7 7-7' stroke-width='3'/>",
            "selected" => $"<path d='m3 12 6 6 12-13' stroke='#{CreatorScreen.AccentHex}' stroke-width='3'/>",
            "empty" => "",
            "knob" => $"<circle cx='12' cy='12' r='8' fill='#{CreatorScreen.InkHex}'/>",
            _ => "<circle cx='12' cy='12' r='8'/>"
        };

        using var image = new Image();
        var svgText = $"<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'><g fill='none' stroke='#{CreatorScreen.InkHex}' stroke-width='1.5' stroke-linecap='round' stroke-linejoin='round'>{paths}</g></svg>";

        float rasterScale = name switch
        {
            "knob" => KnobSvgScale,
            "dropdown" or "selected" or "empty" => MenuIconSvgScale,
            _ => IconSvgScale
        };

        image.LoadSvgFromString(svgText, rasterScale);

        var icon = ImageTexture.CreateFromImage(image);

        if (name is "eye" or "eye-off")
            icon.SetSizeOverride(new Vector2I(16, 16));

        return Cache[name] = icon;
    }
}