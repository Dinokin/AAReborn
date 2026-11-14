using Godot;

internal sealed class CharacterChestFit
{
    private enum Chain
    {
        Root = 0,
        Middle = 1,
        Tip = 2
    }

    private const int MaximumSize = 100;
    private const int SizeMidpoint = 50;
    private const float HalfSizeReciprocal = 0.02f;
    private const float SizeReciprocal = 0.01f;
    private const float DefaultTipDepthWeight = 0.3f;
    private const float MaximumRoundnessScale = 1.3f;
    private const int FigureCount = 3;
    private const int ChainCount = 3;
    private const int ShapeCount = 4;
    private const int DefaultShape = 2;
    private const int SizeHalfCount = 2;
    private const int ClothedControlOffset = 6;
    private const int BlendedHelperSlot = 16;
    private const int AlternateBlendedHelperSlot = 1;
    private const int HelperSlotsPerChain = 4;
    private const int HelperEndpointCount = 2;
    private const int HelperNamesOffset = 2;
    // Float endpoints from AA2Play's shape, pose and tip-depth routines (54E790, 54DC60, 54F830).
    // Adjacent values are the lower and upper endpoints within the selected size half.
    private static readonly float[][] ShapeCurves =
    [
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, -0.10471976f, 0f, 0.07f, 0f, -0.03f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, -0.10471976f, -0.13962634f, 0.07f, 0.08f, -0.03f, -0.04f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, -0.08726647f, 0f, 0.06f, 0f, -0.05f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, -0.08726647f, -0.12217305f, 0.06f, 0.1f, -0.05f, -0.1f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, -0.12217305f, 0f, 0.13f, 0f, -0.05f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, -0.12217305f, -0.17453294f, 0.13f, 0.14f, -0.05f, -0.03f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.2f, 1.2f, 1f, 0.9f, 1f, 0.9f, 1.1f, 1.15f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.2f, 1.15f, 0.9f, 0.9f, 0.9f, 0.9f, 1.15f, 1.05f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.2f, 1.15f, 1f, 0.95f, 1f, 0.95f, 1.1f, 1.15f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.15f, 1.15f, 0.95f, 0.95f, 0.95f, 0.95f, 1.15f, 1.1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.2f, 1.25f, 1f, 0.95f, 1f, 0.95f, 1.1f, 1.1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1f, 1f, 1f, 1.25f, 1.1f, 0.95f, 0.95f, 0.95f, 0.95f, 1.1f, 1.15f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1.05f, 1.05f, 1f, 1f, 1.4f, 1.4f, 0.7f, 0.7f, 0.7f, 0.7f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1.05f, 1.1f, 1f, 1.05f, 1.4f, 1.3f, 0.7f, 0.7f, 0.7f, 0.7f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1.1f, 1.1f, 1.1f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1.1f, 1.1f, 1.05f, 1.1f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1f, 1.05f, 1f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
        [1.05f, 1.05f, 1.05f, 1.05f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f],
    ];

    private static readonly float[][] ControlCurves =
    [
        [0.10471976f, 0.296706f, 0.10471976f, 0.17453294f, 0f, 0f, -0.10471976f, -0.296706f, -0.10471976f, -0.17453294f, 0f, -0.17453294f, -0.15707964f, -0.17453294f, -0.06f, -0.08f, 0.15707964f, 0.43633232f, 0.12f, 0.16f, -0.09f, -0.3f, 0.15f, 0.3f, -0.03f, -0.1f, 0.03f, 0.1f],
        [0.296706f, 0.31415927f, 0.17453294f, 0.22689281f, 0f, 0f, -0.296706f, -0.31415927f, -0.17453294f, -0.22689281f, -0.17453294f, -0.22689281f, -0.17453294f, -0.2617994f, -0.08f, -0.18f, 0.43633232f, 0.43633232f, 0.16f, 0.12f, -0.3f, -0.3f, 0.3f, 0.3f, -0.1f, -0.15f, 0.1f, 0.15f],
        [0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0f, 0f, -0.15707964f, -0.27925268f, -0.10471976f, -0.20943952f, 0f, -0.20943952f, -0.20943952f, -0.17453294f, -0.08f, -0.12f, 0.20943952f, 0.43633232f, 0.16f, 0.24f, -0.12f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f],
        [0.34906587f, 0.2617994f, 0.2617994f, 0.34906587f, 0f, 0f, -0.27925268f, -0.20943952f, -0.20943952f, -0.27925268f, -0.20943952f, -0.20943952f, -0.17453294f, -0.20943952f, -0.12f, -0.18f, 0.43633232f, 0.34906587f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f],
        [0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0f, 0f, -0.15707964f, -0.34906587f, -0.10471976f, -0.2617994f, 0f, -0.2617994f, -0.20943952f, -0.17453294f, -0.06f, -0.12f, 0.20943952f, 0.43633232f, 0.12f, 0.24f, -0.08f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f],
        [0.34906587f, 0.296706f, 0.2617994f, 0.2617994f, 0f, 0f, -0.34906587f, -0.296706f, -0.2617994f, -0.2617994f, -0.2617994f, -0.2617994f, -0.17453294f, -0.2617994f, -0.12f, -0.18f, 0.43633232f, 0.43633232f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f],
    ];

    // 54F830 uses these depth endpoints for both halves of the size slider.
    private static readonly (float Low, float High)[] TipDepths =
    [
        (0.198f, 0.27f), (0.198f, 0.27f), (0.198f, 0.27f),
        (0.198f, 0.27f), (0.198f, 0.27f), (0.198f, 0.27f),
        (0.195f, 0.24f), (0.19f, 0.25f), (0.195f, 0.24f),
        (0.195f, 0.23f), (0.195f, 0.23f), (0.19f, 0.23f),
    ];

    // Helper selectors from 54AFD0, ordered by outfit, figure, size half, then chain.
    private static readonly byte[][] HelperSlots =
    [
        [23, 22, 7, 6, 21, 20, 7, 6, 21, 20, 7, 6],
        [22, 24, 6, 8, 20, 22, 6, 8, 20, 22, 6, 8],
        [18, 17, 2, 0, 18, 17, 2, 0, 18, 17, 2, 0],
        [17, 19, 0, 3, 17, 19, 0, 3, 17, 19, 0, 3],
        [28, 27, 12, 11, 24, 23, 12, 11, 24, 23, 12, 11],
        [27, 29, 11, 13, 23, 25, 11, 13, 23, 25, 11, 13],
        [23, 25, 7, 9, 21, 20, 7, 9, 21, 20, 7, 9],
        [25, 26, 9, 10, 20, 22, 9, 10, 20, 22, 9, 10],
        [18, 20, 2, 4, 18, 17, 2, 4, 18, 17, 2, 4],
        [20, 21, 4, 5, 17, 19, 4, 10, 17, 19, 4, 10],
        [28, 30, 12, 14, 24, 23, 12, 14, 24, 23, 12, 14],
        [30, 31, 14, 15, 23, 23, 14, 10, 23, 23, 14, 10],
    ];

    private readonly Dictionary<string, Transform3D> _rest;
    private readonly byte[] _fields;
    private readonly int _shapeRow;
    private readonly int _controlRow;
    private readonly byte[] _slots;
    private readonly float _weight;

    internal CharacterChestFit(
        Dictionary<string, Transform3D> rest,
        int figure,
        bool clothed,
        ReadOnlySpan<byte> fields)
    {
        _rest = rest;
        _fields = fields.ToArray();
        int computedVal1 = (int)fields[0];
        int size = Math.Min(computedVal1, MaximumSize);
        int half = size > SizeMidpoint ? 1 : 0;
        _weight = (size - half * SizeMidpoint) * HalfSizeReciprocal;
        int shape = fields[2] < ShapeCount ? fields[2] : DefaultShape;
        _shapeRow = (figure + FigureCount * shape) * SizeHalfCount + half;
        _controlRow = figure * SizeHalfCount + half;
        _slots = HelperSlots[_controlRow + (clothed ? ClothedControlOffset : 0)];
        // Female load and clothing reload set the assist depth weight to 0.3.
        var depth = TipDepths[figure + FigureCount * (clothed ? 1 : shape)];
        TipDepth = Mathf.Lerp(depth.Low, depth.High, DefaultTipDepthWeight);
    }

    internal float TipDepth
    {
        get;
    }

    internal void Configure(Span<float> values, int chain)
    {
        switch ((Chain)chain)
        {
            case Chain.Root:
                ConfigureRoot(values);
                break;
            case Chain.Middle:
                ConfigureMiddle(values);
                break;
            case Chain.Tip:
                ConfigureTip(values);
                break;
            default:
                return;
        }
    }

    private void ConfigureRoot(Span<float> values)
    {
        byte roundness = _fields[3];
        byte direction = _fields[4];
        byte height = _fields[5];
        byte spacing = _fields[6];
        byte depth = _fields[7];
        values[12] = Control(direction, 0, 6);
        values[13] = Control(spacing, 12, 16);
        values[14] = 0;
        values[15] = Control(spacing, 14, 18);
        values[16] = Control(height, 20, 22);
        values[17] = Control(depth, 24, 26);
        values[18] = 1;
        values[19] = 1 + (MaximumRoundnessScale - 1) * roundness * SizeReciprocal;
        values[20] = 1;
    }

    private void ConfigureMiddle(Span<float> values)
    {
        var shape = ShapeCurves[_shapeRow];
        byte direction = _fields[4];
        values[12] = Control(direction, 2, 8);
        values[13] = values[14] = 0;
        values[18] = Interpolate(shape, 0);
        values[19] = Interpolate(shape, 2);
        values[20] = Interpolate(shape, 4);
    }

    private void ConfigureTip(Span<float> values)
    {
        var shape = ShapeCurves[_shapeRow];
        byte direction = _fields[4];
        bool directional = _fields[2] != 0;
        values[12] = directional ? Control(direction, 4, 10) : 0;
        values[13] = directional ? 0 : Interpolate(shape, 14);
        values[14] = directional ? 0 : Interpolate(shape, 16);
        values[15] = Interpolate(shape, 12);
        values[16] = values[17] = 0;
        values[18] = Interpolate(shape, 6);
        values[19] = Interpolate(shape, 8);
        values[20] = Interpolate(shape, 10);
    }

    internal Transform3D? ResolveHelper(string[] names, int chain, int slot)
    {
        string helperName = HelperName(names, slot);
        var rest = _rest.TryGetValue(helperName, out var original) ? original : (Transform3D?)null;
        if (chain >= ChainCount || slot is not (BlendedHelperSlot or AlternateBlendedHelperSlot))
        {
            return rest;
        }

        int index = chain * HelperSlotsPerChain + (slot == BlendedHelperSlot ? 0 : HelperEndpointCount);
        string lowerName = HelperName(names, _slots[index]);
        if (!_rest.TryGetValue(lowerName, out var lower))
        {
            return rest;
        }
        string upperName = HelperName(names, _slots[index + 1]);

        return _rest.TryGetValue(upperName, out var upper)
            ? lower.InterpolateWith(upper, _weight) : rest;
    }

    internal static string HelperName(string[] names, int slot)
    {
        return slot + HelperNamesOffset < names.Length ? names[slot + HelperNamesOffset] : "";
    }

    private float Control(byte input, int low, int high)
    {
        int inputValue = input;
        float offset = Math.Min(inputValue, MaximumSize) * SizeReciprocal - 0.5f;
        var curves = ControlCurves[_controlRow];
        int index = offset < 0 ? low : high;

        return Interpolate(curves, index) * (2 * Mathf.Abs(offset));
    }

    private float Interpolate(float[] values, int index)
    {
        float computedFrom = values[index];
        float computedTo = values[index + 1];

        return Mathf.Lerp(computedFrom, computedTo, _weight);
    }
}
