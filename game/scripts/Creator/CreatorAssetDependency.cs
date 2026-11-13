using System.Security.Cryptography;

// Hash effective member bytes, including missing lookups; timestamps are not cache identities.
internal sealed record CreatorAssetDependency(
    string Kind,
    string Pack,
    string Member,
    string Checksum)
{
    internal static string Hash(byte[]? bytes)
    {
        return bytes is null ? "missing" : Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal bool Matches(byte[]? bytes)
    {
        return Checksum == Hash(bytes);
    }
}
