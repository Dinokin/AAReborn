using Godot;
using Godot.Collections;

namespace AAReborn.Ui;

internal static class UiFonts
{
    private static readonly FontVariation Regular = GD.Load<FontVariation>("res://game/themes/ui_font.tres");
    private static readonly FontFile Source = (FontFile)Regular.BaseFont;
    private static readonly Array<Font> ThemeFallbacks = Regular.Fallbacks;
    internal static readonly FontVariation Medium = Create(Weight.Medium);
    internal static readonly FontVariation Semibold = Create(Weight.Semibold);
    internal static readonly FontVariation Bold = Create(Weight.Bold);

    internal static FontVariation Create(Weight weight, FontFile? face = null) => new()
    {
        BaseFont = face ?? Source,
        Fallbacks = ThemeFallbacks,
        VariationOpentype = new Dictionary
        {
            ["weight"] = (int)weight
        }
    };

    internal static FontFile CreateFace()
    {
        // Share the native font bytes without duplicating the source's populated glyph caches.
        var face = new FontFile();
        using Variant bytes = Source.Get(FontFile.PropertyName.Data);
        face.Set(FontFile.PropertyName.Data, bytes);

        return face;
    }

    internal enum Weight
    {
        Regular = 400,
        Medium = 500,
        Semibold = 600,
        Bold = 700
    }
}