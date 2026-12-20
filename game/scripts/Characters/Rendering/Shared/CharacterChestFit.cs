using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class CharacterChestFit
{
    private const int ChainCount = 3;
    private const int BlendedHelperSlot = 16;
    private const int AlternateBlendedHelperSlot = 1;
    private const int HelperSlotsPerChain = 4;
    private const int HelperEndpointCount = 2;

    private const int HelperNamesOffset = 2;
    private readonly NativeCharacter.ChestFit _fit;

    private readonly Dictionary<string, Transform3D> _rest;

    internal CharacterChestFit(Dictionary<string, Transform3D> rest, int figure, bool clothed, ReadOnlySpan<byte> chestFields)
    {
        _rest = rest;
        _fit = NativeCharacter.FitChest(figure, clothed, chestFields);
    }

    internal float TipDepth => _fit.Depth;

    internal void Configure(Span<float> groupParameters, int chain)
    {
        NativeCharacter.ConfigureChest(_fit, groupParameters, chain);
    }

    internal Transform3D? ResolveHelper(string[] names, int chain, int slot)
    {
        string helperName = HelperName(names, slot);
        Transform3D? rest = _rest.TryGetValue(helperName, out Transform3D original) ? original : null;

        if (chain >= ChainCount || slot is not (BlendedHelperSlot or AlternateBlendedHelperSlot))
            return rest;

        int helperEndpointOffset = chain * HelperSlotsPerChain + (slot == BlendedHelperSlot ? 0 : HelperEndpointCount);
        string lowerName = HelperName(names, _fit.Slots[helperEndpointOffset]);

        if (!_rest.TryGetValue(lowerName, out Transform3D lower))
            return rest;

        string upperName = HelperName(names, _fit.Slots[helperEndpointOffset + 1]);

        return _rest.TryGetValue(upperName, out Transform3D upper) ? NativeCharacter.BlendHelper(lower, upper, _fit.Blend) : rest;
    }

    internal static string HelperName(string[] names, int slot) => slot + HelperNamesOffset < names.Length ? names[slot + HelperNamesOffset] : "";
}