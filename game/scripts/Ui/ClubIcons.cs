using Godot;

namespace AAReborn.Ui;

internal static class ClubIcons
{
    private static readonly string[] IconNames =
    [
        "track",
        "swimming",
        "baseball",
        "volley",
        "dojo",
        "music",
        "culture",
        "other"
    ];

    internal static string Name(int index) => IconNames[index];

    internal static Texture2D ActivityIcon(int index)
    {
        string id = IconNames[index];

        return GD.Load<Texture2D>(id == "music" ? "res://game/textures/svgs/music_1.svg" : $"res://game/textures/svgs/{id}.svg");
    }
}