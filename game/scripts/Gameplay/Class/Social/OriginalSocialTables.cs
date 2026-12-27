using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Class.Social;

internal static class OriginalSocialTables
{
    internal static float[][] Read(Func<string, string, byte[]?> readMember, OriginalCoefficientTableLayout layout)
    {
        byte[] bytes = readMember(OriginalTableFiles.Play, layout.Name) ?? throw new InvalidDataException($"Missing {layout.Name}.");

        return OriginalTableFormat.ReadStrictCoefficients(bytes, layout);
    }
}