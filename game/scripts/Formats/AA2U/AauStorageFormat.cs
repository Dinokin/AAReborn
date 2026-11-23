using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
    internal const string StyleKey = "m_currCardStyle";

    internal static JsonObject? ReadSidecar(ReadOnlySpan<byte> bytes)
    {
        // AAU serializes the original narrow name and storage bytes without converting them to UTF-8.
        using var json = JsonDocument.Parse(Encoding.Latin1.GetString(bytes));

        return ReadObject(json.RootElement);
    }

    internal static JsonObject? ReadObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        // Picojson keeps the last value for each repeated property, including in nested objects.
        var stored = new JsonObject();
        foreach (var property in element.EnumerateObject())
            stored[property.Name] = ReadNode(property.Value);

        return stored;
    }

    internal static JsonNode? ReadNode(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                return ReadObject(element);
            case JsonValueKind.Array:
                var items = new JsonArray();
                foreach (var item in element.EnumerateArray())
                    items.Add(ReadNode(item));

                return items;
            case JsonValueKind.String:
                return JsonValue.Create(element.GetString());
            case JsonValueKind.Null:
                return null;
            default:
                return JsonValue.Create(element.Clone());
        }
    }

    internal static int? ReadStyle(JsonObject storage, string cardKey)
    {
        if (storage[cardKey] is JsonObject card && card[StyleKey] is JsonValue style &&
            Number(style) is double number && number > 0 && number <= int.MaxValue)
        {
            return (int)number;
        }

        return null;
    }

    internal static double? Number(JsonValue scalar)
    {
        if (scalar.TryGetValue<double>(out double number))
            return number;

        if (scalar.TryGetValue<int>(out int integer))
            return integer;

        if (scalar.TryGetValue<long>(out long largeInteger))
            return largeInteger;

        return scalar.TryGetValue<float>(out float fraction) ? fraction : null;
    }
}
