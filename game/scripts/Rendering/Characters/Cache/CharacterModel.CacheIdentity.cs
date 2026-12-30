using System.IO.Hashing;
using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private static string BaseCacheKey(RosterMember member, ReadOnlySpan<byte> fields, bool male, CardModelOverrides? overrides)
    {
        ReadOnlySpan<char> installation = Assets.Files.Identity;
        var hash = new XxHash128();
        hash.Append("base"u8);

        hash.Append(MemoryMarshal.AsBytes([
            installation.Length,
            male ? 0 : 1
        ]));

        hash.Append(MemoryMarshal.AsBytes(installation));
        hash.Append(fields[OriginalCardFields.MaleHeight..OriginalCardFields.Intelligence]);
        overrides?.AppendCacheIdentity(hash, member);

        return $"{hash.GetCurrentHashAsUInt128():X32}";
    }

    private static string OutfitCacheKey(string baseKey, BodyModelKey key, WardrobeOutfit? outfit)
    {
        var hash = new XxHash128();
        hash.Append("outfit"u8);
        hash.Append(MemoryMarshal.AsBytes(baseKey.AsSpan()));

        hash.Append(MemoryMarshal.AsBytes([
            key.Height,
            key.Slot,
            key.Variant
        ]));

        hash.Append(MemoryMarshal.AsBytes(key.Prefix.AsSpan()));

        if (outfit is not null)
        {
            Span<byte> record = stackalloc byte[WardrobeFormat.RecordSize];
            record.Clear();
            WardrobeFormat.WriteOutfit(record, outfit);
            hash.Append(record);
        }

        return $"{hash.GetCurrentHashAsUInt128():X32}";
    }
}