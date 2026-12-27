namespace AAReborn.AssetLoading;

internal sealed record AssetFile(string Name, byte[] Bytes)
{
    internal bool IsReplacement { get; init; }
}