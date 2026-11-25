using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed record AauCardNames(string Family, string Given)
{
    internal string StorageKey(int seat)
    {
        return FormattableString.Invariant($"{seat} {Family} {Given}");
    }
}

internal static class AauStorageFormat
{
    private const string StyleKey = "m_currCardStyle";

    internal static Dictionary<int, RosterMember> ReadSidecar(ReadOnlySpan<byte> bytes, Dictionary<int, RosterMember> roster)
    {
        // AAU stores the original narrow name bytes without converting them to UTF-8.
        using var json = JsonDocument.Parse(Encoding.Latin1.GetString(bytes));

        return ApplyStyles(json.RootElement, roster);
    }

    internal static Dictionary<int, RosterMember> ApplyStyles(JsonElement storage, Dictionary<int, RosterMember> roster)
    {
        if (storage.ValueKind != JsonValueKind.Object)
            return roster;

        Dictionary<int, RosterMember>? styled = null;
        foreach (var (seat, member) in roster)
        {
            if (!storage.TryGetProperty(RosterCard.AauStorageKey(member, seat), out var card) || card.ValueKind != JsonValueKind.Object ||
                !card.TryGetProperty(StyleKey, out var style) || style.ValueKind != JsonValueKind.Number ||
                !style.TryGetDouble(out double index) || index <= 0 || index > int.MaxValue || (int)index == member.AauStyleIndex)
                continue;

            styled ??= new(roster);
            styled[seat] = member with
            {
                AauStyleIndex = (int)index
            };
        }

        return styled ?? roster;
    }

    internal static byte[] WriteStyles(IReadOnlyDictionary<int, RosterMember> roster)
    {
        JsonObject? storage = null;
        foreach (var (seat, member) in roster)
        {
            if (member.AauStyleIndex == 0)
                continue;

            storage ??= new();
            storage[RosterCard.AauStorageKey(member, seat)] = new JsonObject
            {
                [StyleKey] = member.AauStyleIndex
            };
        }

        return storage is null ? [] : JsonSerializer.SerializeToUtf8Bytes(storage);
    }
}
