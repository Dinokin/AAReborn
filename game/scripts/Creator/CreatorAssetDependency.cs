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
        if (bytes is null)
        {
            return "missing";
        }

        byte[] digest = SHA256.HashData(bytes);

        return Convert.ToHexString(digest);
    }

    internal bool Matches(byte[]? bytes)
    {
        return Checksum == Hash(bytes);
    }
}
