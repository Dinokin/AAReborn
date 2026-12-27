using System.Collections.Immutable;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;

namespace AAReborn.Characters.Appearance;

internal enum GarmentPart
{
    None = -1,
    Primary = 0,
    Secondary = 1,
    Tertiary = 2,
    Quaternary = 3,
    Skirt = 4,
    SecondarySkirt = 5,
    Underwear = 6,
    Socks = 7,
    IndoorShoes = 8,
    OutdoorShoes = 9
}

internal readonly record struct OutfitGarments(byte Socks, byte IndoorShoes, byte OutdoorShoes, byte SkirtLength)
{
    internal static OutfitGarments ForStyle(OriginalWardrobeCatalog.Style style) => new(style.Socks, style.IndoorShoes, style.OutdoorShoes, 0);
}

internal sealed record WardrobeOutfit
{
    internal const int PaletteColorCount = 10;
    internal const int SkirtFlagExemptStyle = 3;
    private const int PaletteAlphaShift = 24;
    private const int StockFemaleStyleCount = 4;
    private const int StockFemaleSkirtStyle = 0;

    private const int MaleOnePieceStyle = 2;

    internal int Style { get; init; }

    internal byte SkirtLength { get; init; }

    internal byte Socks { get; init; }

    internal byte IndoorShoes { get; init; }

    internal byte OutdoorShoes { get; init; }

    internal OutfitGarments Garments
    {
        get => new(Socks, IndoorShoes, OutdoorShoes, SkirtLength);
        init
        {
            Socks = value.Socks;
            IndoorShoes = value.IndoorShoes;
            OutdoorShoes = value.OutdoorShoes;
            SkirtLength = value.SkirtLength;
        }
    }

    internal byte OnePieceFlag { get; init; }

    internal byte UnderwearFlag { get; init; }

    internal byte SkirtFlag { get; init; }

    internal required ImmutableArray<uint> Palette { get; init; }

    internal WardrobePattern SkirtPattern { get; init; }

    internal WardrobePattern UnderwearPattern { get; init; }

    internal byte PantyhoseOpacity => (byte)(Palette[(int)GarmentPart.Socks] >> PaletteAlphaShift);

    internal WardrobeOutfit? CompatiblePreset(int gender, List<OriginalWardrobeCatalog.Style> styles)
    {
        foreach (OriginalWardrobeCatalog.Style style in styles)
        {
            if (style.Id == Style)
                return ApplyPresetCompatibility(gender).MatchAvailablePattern(true).MatchAvailablePattern(false);
        }

        return null;
    }

    private WardrobeOutfit MatchAvailablePattern(bool skirt)
    {
        WardrobePattern pattern = Pattern(skirt);

        if (pattern.Id == 0 || Assets.Instance.ClothingPatternIds(Style, skirt).Contains(pattern.Id))
            return this;

        return WithPattern(skirt, pattern with
        {
            Id = 0
        });
    }

    private WardrobeOutfit ApplyPresetCompatibility(int gender)
    {
        if (gender == 0 && Style == MaleOnePieceStyle)
            return this with
            {
                OnePieceFlag = 1
            };

        if (gender == 1 && Style < StockFemaleStyleCount)
            return this with
            {
                SkirtFlag = Style == StockFemaleSkirtStyle ? (byte)1 : (byte)0
            };

        return this;
    }

    internal WardrobeOutfit SelectStyle(OriginalWardrobeCatalog.Style style, ImmutableArray<uint> palette = default, OutfitGarments? garments = null) =>
        // The native style picker keeps the color palette and resets garment-specific selections.
        this with
        {
            Style = style.Id,
            Palette = palette.IsDefault ? Palette : palette,
            Garments = garments ?? OutfitGarments.ForStyle(style),
            OnePieceFlag = style.OnePiece ? (byte)1 : (byte)0,
            UnderwearFlag = style.Underwear ? (byte)1 : (byte)0,
            SkirtFlag = style.Skirt && style.Id != SkirtFlagExemptStyle ? (byte)1 : (byte)0,
            SkirtPattern = default,
            UnderwearPattern = default
        };

    internal WardrobeOutfit ResetPalette(ImmutableArray<uint> palette) => this with
    {
        Palette = palette,
        SkirtPattern = default,
        UnderwearPattern = default
    };

    internal WardrobeOutfit WithColor(int part, uint color) => Palette[part] == color
        ? this
        : this with
        {
            Palette = Palette.SetItem(part, color)
        };

    internal WardrobeOutfit WithPantyhoseOpacity(byte opacity)
    {
        const int socks = (int)GarmentPart.Socks;

        return WithColor(socks, ReplaceRgb((uint)opacity << PaletteAlphaShift, Palette[socks]));
    }

    internal WardrobeOutfit WithRgb(int part, uint color) => WithColor(part, ReplaceRgb(Palette[part], color));

    internal static uint ReplaceRgb(uint packed, uint rgb)
    {
        const uint rgbMask = 0x00ffffff;

        return (packed & ~rgbMask) | (rgb & rgbMask);
    }

    internal WardrobePattern Pattern(bool skirt) => skirt ? SkirtPattern : UnderwearPattern;

    internal WardrobeOutfit WithPattern(bool skirt, WardrobePattern pattern) => skirt
        ? this with
        {
            SkirtPattern = pattern
        }
        : this with
        {
            UnderwearPattern = pattern
        };

    internal bool HasSkirt(int gender)
    {
        if (gender == 1 && (uint)Style < StockFemaleStyleCount)
            return Style == StockFemaleSkirtStyle;

        return SkirtFlag != 0;
    }

    internal bool HasSameValues(WardrobeOutfit other) => this == other ||
        (this ==
            other with
            {
                Palette = Palette
            } &&
            Palette.AsSpan().SequenceEqual(other.Palette.AsSpan()));
}