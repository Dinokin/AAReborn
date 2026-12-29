using AAReborn.Characters;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    [ThreadStatic] private static RosterMember? _assetCharacter;
    private bool _suppressMissingAssetLog;

    internal static bool IsAssetError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private byte[]? ReportIfMissing(byte[]? bytes, string name, string? folder = null, bool optional = false)
    {
        if (bytes is null && !optional)
            ReportMissingAsset(name, folder);

        return bytes;
    }

    internal void ReportMissingAsset(string name, string? folder = null)
    {
        if (_suppressMissingAssetLog || Log is not { } log)
            return;

        string? character = null;

        if (_assetCharacter is { } member)
        {
            character = $"{member.Family} {member.Given}".Trim();

            if (character.Length == 0)
                character = member.CardFilename;
        }

        log.Write(folder is null ? $"Asset not found: {name}" : $"Asset not found: {folder}/{name}", character);
    }

    internal readonly struct CharacterAssetContext : IDisposable
    {
        private readonly RosterMember? _previous;

        internal CharacterAssetContext(RosterMember member)
        {
            _previous = _assetCharacter;
            _assetCharacter = member;
        }

        public void Dispose()
        {
            _assetCharacter = _previous;

            if (_previous is null)
                _characterFiles?.Clear();
        }
    }
}