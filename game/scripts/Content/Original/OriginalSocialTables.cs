using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalSocialTables
{
    private const string Pack = "jg2p00_00_00";

    internal static float[][] Read(Func<string, string, byte[]?> readMember, OriginalCoefficientTableLayout layout)
    {
        byte[] bytes = readMember(Pack, layout.Name) ?? throw new InvalidDataException($"Missing {layout.Name}.");

        return OriginalTableFormat.ReadStrictCoefficients(bytes, layout);
    }
}