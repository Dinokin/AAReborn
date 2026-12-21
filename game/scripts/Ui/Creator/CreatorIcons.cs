using Godot;

namespace AAReborn.Ui.Creator;

internal static class CreatorIcons
{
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

        return Cache[name] = GD.Load<Texture2D>($"res://game/textures/creator/{name}.svg");
    }
}