using System.Collections.Immutable;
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
    internal static OutfitGarments ForStyle(OriginalWardrobeCatalog.Style style)
    {
        return new(style.Socks, style.IndoorShoes, style.OutdoorShoes, 0);
    }
}

internal sealed record WardrobeOutfit
{
    internal const int PaletteColorCount = 10;
    internal const int SkirtFlagExemptStyle = 3;
    private const int StockFemaleStyleCount = 4;
    private const int StockFemaleSkirtStyle = 0;

    internal int Style
    {
        get; init;
    }
    internal byte SkirtLength
    {
        get; init;
    }
    internal byte Socks
    {
        get; init;
    }
    internal byte IndoorShoes
    {
        get; init;
    }
    internal byte OutdoorShoes
    {
        get; init;
    }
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
    internal byte OnePieceFlag
    {
        get; init;
    }
    internal byte UnderwearFlag
    {
        get; init;
    }
    internal byte SkirtFlag
    {
        get; init;
    }
    internal required ImmutableArray<uint> Palette
    {
        get; init;
    }
    internal WardrobePattern SkirtPattern
    {
        get; init;
    }
    internal WardrobePattern UnderwearPattern
    {
        get; init;
    }

    private const int MaleOnePieceStyle = 2;

    internal WardrobeOutfit ApplyPresetCompatibility(int gender)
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

    internal WardrobeOutfit SelectStyle(OriginalWardrobeCatalog.Style style, ImmutableArray<uint> palette = default, OutfitGarments? garments = null)
    {
        // The native style picker keeps the color palette and resets garment-specific selections.
        return this with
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
    }

    internal WardrobeOutfit ResetPalette(ImmutableArray<uint> palette)
    {
        return this with
        {
            Palette = palette,
            SkirtPattern = default,
            UnderwearPattern = default
        };
    }

    internal WardrobeOutfit WithColor(int part, uint color)
    {
        return Palette[part] == color ? this : this with
        {
            Palette = Palette.SetItem(part, color)
        };
    }

    internal WardrobeOutfit WithRgb(int part, uint color)
    {
        return WithColor(part, ReplaceRgb(Palette[part], color));
    }

    internal static uint ReplaceRgb(uint packed, uint rgb)
    {
        const uint rgbMask = 0x00ffffff;

        return (packed & ~rgbMask) | (rgb & rgbMask);
    }

    internal WardrobePattern Pattern(bool skirt)
    {
        return skirt ? SkirtPattern : UnderwearPattern;
    }

    internal WardrobeOutfit WithPattern(bool skirt, WardrobePattern pattern)
    {
        return skirt ? this with
        {
            SkirtPattern = pattern
        } : this with
        {
            UnderwearPattern = pattern
        };
    }

    internal bool HasSkirt(int gender)
    {
        if (gender == 1 && (uint)Style < StockFemaleStyleCount)
            return Style == StockFemaleSkirtStyle;

        return SkirtFlag != 0;
    }

    internal bool HasSameValues(WardrobeOutfit other)
    {
        return this == other || this == (other with
        {
            Palette = Palette
        }) && Palette.AsSpan().SequenceEqual(other.Palette.AsSpan());
    }
}
