using Godot;

namespace AAReborn.Ui;

internal static class UiFonts
{
    internal enum Weight
    {
        Regular = 400,
        Medium = 500,
        Semibold = 600,
        Bold = 700
    }

    private static readonly FontVariation Regular = GD.Load<FontVariation>("res://game/themes/ui_font.tres");
    private static readonly FontFile Source = (FontFile)Regular.BaseFont;
    private static readonly Godot.Collections.Array<Font> ThemeFallbacks = Regular.Fallbacks;
    internal static readonly FontVariation Medium = Create(Weight.Medium);
    internal static readonly FontVariation Semibold = Create(Weight.Semibold);
    internal static readonly FontVariation Bold = Create(Weight.Bold);

    internal static FontVariation Create(Weight weight, FontFile? face = null)
    {
        return new FontVariation
        {
            BaseFont = face ?? Source,
            Fallbacks = ThemeFallbacks,
            VariationOpentype = new Godot.Collections.Dictionary { ["weight"] = (int)weight }
        };
    }

    internal static FontFile CreateFace()
    {
        // Share the native font bytes without duplicating the source's populated glyph caches.
        var face = new FontFile();
        using Variant bytes = Source.Get(FontFile.PropertyName.Data);
        face.Set(FontFile.PropertyName.Data, bytes);

        return face;
    }
}