using AAReborn.Formats.Original.Cards;
using Godot;
using static AAReborn.Rendering.Characters.Shared.Native.NativeCharacter;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal sealed class CharacterChestFit
{
    private const int FigureCount = 3;
    private const int MaximumSlider = 100;
    private const int Midpoint = MaximumSlider / 2;
    private const int RangesPerFigure = 2;
    private const int ChainCount = 3;
    private const int BlendedHelperSlot = 16;
    private const int AlternateBlendedHelperSlot = 1;
    private const int HelperSlotsPerChain = 4;
    private const int HelperEndpointCount = 2;

    private const int HelperNamesOffset = 2;
    internal readonly int AnimationKey;
    internal readonly int BaselinePreset;
    internal readonly int LowerPreset;

    internal readonly ChestFit Settings;
    private readonly int _helperOffset;
    private readonly Dictionary<string, Transform3D> _rest;

    internal CharacterChestFit(Dictionary<string, Transform3D> rest, int figure, bool clothed, ReadOnlySpan<byte> fields)
    {
        const int bankSize = 5;
        const int banksPerFigure = 2;
        const int keysPerFigure = 3;
        const int firstBaseline = 1;
        const int firstSize = 3;
        const int shapeCount = 4;
        const int fallbackShape = 2;
        const int clothedTipShape = 1;

        if ((uint)figure >= FigureCount || fields.Length <= OriginalCardFields.ChestDepth)
            throw new ArgumentOutOfRangeException();

        _rest = rest;
        int size = Math.Min((int)fields[OriginalCardFields.ChestSize], MaximumSlider);
        int half = size > Midpoint ? 1 : 0;
        int offset = size - half * Midpoint;
        int bank = clothed ? 1 : 0;
        int control = figure * RangesPerFigure + half;
        int shape = fields[OriginalCardFields.ChestShape];

        if (shape >= shapeCount)
            shape = fallbackShape;

        BaselinePreset = firstBaseline + bankSize * bank;
        LowerPreset = firstSize + half + bankSize * (bank + banksPerFigure * figure);
        AnimationKey = keysPerFigure * figure + half;
        _helperOffset = (control + bank * FigureCount * RangesPerFigure) * ChainCount * HelperSlotsPerChain;

        Settings = new ChestFit
        {
            Mode = clothed ? SpringShape.Preset : shape == 0 ? SpringShape.Curved : SpringShape.Directional,
            ShapeCurve = control + FigureCount * RangesPerFigure * shape,
            ControlCurve = control,
            TipCurve = figure + FigureCount * (clothed ? clothedTipShape : shape),
            Weight = (float)offset / Midpoint,
            Blend = offset * (1f / Midpoint),
            Roundness = fields[OriginalCardFields.ChestRoundness],
            Direction = Center(fields[OriginalCardFields.ChestDirection]),
            Height = Center(fields[OriginalCardFields.ChestHeight]),
            Spacing = Center(fields[OriginalCardFields.ChestSpacing]),
            Depth = Center(fields[OriginalCardFields.ChestDepth])
        };
    }

    // AA2Play 0x54AFD0 pairs the two helpers for each chain by clothing, figure and size range.
    private static ReadOnlySpan<byte> HelperSlots =>
    [
        23,
        22,
        7,
        6,
        21,
        20,
        7,
        6,
        21,
        20,
        7,
        6,
        22,
        24,
        6,
        8,
        20,
        22,
        6,
        8,
        20,
        22,
        6,
        8,
        18,
        17,
        2,
        0,
        18,
        17,
        2,
        0,
        18,
        17,
        2,
        0,
        17,
        19,
        0,
        3,
        17,
        19,
        0,
        3,
        17,
        19,
        0,
        3,
        28,
        27,
        12,
        11,
        24,
        23,
        12,
        11,
        24,
        23,
        12,
        11,
        27,
        29,
        11,
        13,
        23,
        25,
        11,
        13,
        23,
        25,
        11,
        13,
        23,
        25,
        7,
        9,
        21,
        20,
        7,
        9,
        21,
        20,
        7,
        9,
        25,
        26,
        9,
        10,
        20,
        22,
        9,
        10,
        20,
        22,
        9,
        10,
        18,
        20,
        2,
        4,
        18,
        17,
        2,
        4,
        18,
        17,
        2,
        4,
        20,
        21,
        4,
        5,
        17,
        19,
        4,
        10,
        17,
        19,
        4,
        10,
        28,
        30,
        12,
        14,
        24,
        23,
        12,
        14,
        24,
        23,
        12,
        14,
        30,
        31,
        14,
        15,
        23,
        23,
        14,
        10,
        23,
        23,
        14,
        10
    ];

    private static float Center(byte slider) => (Math.Min((int)slider, MaximumSlider) * (1f / MaximumSlider) - .5f) * 2f;

    internal HelperPose ResolveHelper(string[] names, int chain, int slot)
    {
        string helperName = HelperName(names, slot);
        HelperPose rest = _rest.TryGetValue(helperName, out Transform3D original) ? new HelperPose(original, default, false, true) : default;

        if (chain >= ChainCount || slot is not (BlendedHelperSlot or AlternateBlendedHelperSlot))
            return rest;

        int helperEndpointOffset = _helperOffset + chain * HelperSlotsPerChain + (slot == BlendedHelperSlot ? 0 : HelperEndpointCount);
        string lowerName = HelperName(names, HelperSlots[helperEndpointOffset]);

        if (!_rest.TryGetValue(lowerName, out Transform3D lower))
            return rest;

        string upperName = HelperName(names, HelperSlots[helperEndpointOffset + 1]);

        return _rest.TryGetValue(upperName, out Transform3D upper) ? new HelperPose(lower, upper, true, true) : rest;
    }

    internal static string HelperName(string[] names, int slot) => slot + HelperNamesOffset < names.Length ? names[slot + HelperNamesOffset] : "";

    internal readonly record struct HelperPose(Transform3D Local, Transform3D Upper, bool Blend, bool Found);
}