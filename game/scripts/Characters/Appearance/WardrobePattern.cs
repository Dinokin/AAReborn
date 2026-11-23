namespace AAReborn.Characters.Appearance;

internal readonly record struct WardrobePattern(int Id, int Hue, int Lightness, int ShadowHue, int ShadowLightness)
{
    internal const int MinHue = -359;
    internal const int MaxHue = 359;
    internal const int MinLightness = -100;
    internal const int MaxLightness = 100;
}
