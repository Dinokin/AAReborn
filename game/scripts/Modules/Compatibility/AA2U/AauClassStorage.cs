using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal sealed class AauClassStorage
{
    internal const string StyleKey = "m_currCardStyle";
    private const string CardDataKey = "AAUData";
    private readonly JsonObject _root;

    internal AauClassStorage(JsonObject? snapshot = null)
    {
        _root = snapshot is null ? new JsonObject() : (JsonObject)snapshot.DeepClone();
    }

    internal JsonObject Snapshot()
    {
        return (JsonObject)_root.DeepClone();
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

    private static JsonNode? ReadNode(JsonElement element)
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

    internal JsonObject CaptureStyles(IReadOnlyDictionary<int, RosterMember> roster)
    {
        var snapshot = new AauClassStorage(_root);
        foreach (var (seat, member) in roster)
        {
            string key = RosterCard.AauStorageKey(member, seat);
            if (member.AauStyleIndex != 0 && (snapshot._root[key] is not JsonObject card || !card.ContainsKey(StyleKey)))
                snapshot.SetCard(key, StyleKey, new(member.AauStyleIndex));
        }

        return snapshot._root;
    }

    internal AauValue ReadClass(string key, AauValue fallback)
    {
        return Read(_root[Narrow(key)], fallback);
    }

    internal string ReadLuaJson(string key)
    {
        int nul = key.IndexOf('\0');
        return ExpandLuaJsonBytes(_root[nul < 0 ? key : key[..nul]]?.ToJsonString() ?? "null");
    }

    internal static string ExpandLuaJsonBytes(string json)
    {
        var narrow = new StringBuilder(json.Length);

        // AAU JSON strings carry the original narrow bytes. Lua's decoder treats a Unicode escape as UTF-8.
        for (int index = 0; index < json.Length; index++)
        {
            if (json[index] != '\\' || index + 1 == json.Length)
            {
                narrow.Append(json[index]);
                continue;
            }

            if (index + 5 < json.Length && json.AsSpan(index + 1, 3).SequenceEqual("u00") &&
                byte.TryParse(json.AsSpan(index + 4, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte encoded) && encoded >= 128)
            {
                narrow.Append((char)encoded);
                index += 5;
                continue;
            }

            narrow.Append(json[index]);
            narrow.Append(json[++index]);
        }

        return narrow.ToString();
    }

    internal void SetLuaJson(string key, string json)
    {
        using var document = JsonDocument.Parse(json);
        int nul = key.IndexOf('\0');
        _root[nul < 0 ? key : key[..nul]] = ReadNode(document.RootElement);
    }

    internal AauValue ReadCard(string cardKey, string key, AauValue fallback)
    {
        return _root[cardKey] is JsonObject card ? Read(card[Narrow(key)], fallback) : fallback;
    }

    internal void SetClass(string key, AauValue stored)
    {
        _root[Narrow(key)] = ToJson(stored);
    }

    internal void SetCard(string cardKey, string key, AauValue stored)
    {
        EnsureObject(_root, cardKey)[Narrow(key)] = ToJson(stored);
    }

    internal int ReadCardData(string cardKey, string key, int fallback)
    {
        return Read(CardData(cardKey)?[key], new(fallback)).Integer;
    }

    internal void SetCardData(string cardKey, string key, int scalar)
    {
        EnsureObject(EnsureObject(_root, cardKey), CardDataKey)[key] = scalar;
    }

    internal int ReadCardModifier(string cardKey, string modifiersKey, string name)
    {
        return CardData(cardKey)?[modifiersKey] is JsonObject modifiers ? Read(modifiers[Narrow(name)], new(0)).Integer : 0;
    }

    internal void SetCardModifier(string cardKey, string modifiersKey, string name, int amount)
    {
        var card = EnsureObject(_root, cardKey);
        var cardData = EnsureObject(card, CardDataKey);
        EnsureObject(cardData, modifiersKey)[Narrow(name)] = amount;
    }

    private JsonObject? CardData(string cardKey)
    {
        return _root[cardKey] is JsonObject card ? card[CardDataKey] as JsonObject : null;
    }

    private static JsonObject EnsureObject(JsonObject parent, string key)
    {
        if (parent[key] is JsonObject child)
            return child;

        var added = new JsonObject();
        parent[key] = added;

        return added;
    }

    private static AauValue Read(JsonNode? node, AauValue fallback)
    {
        if (node is not JsonValue scalar)
            return fallback;

        return fallback.Type switch
        {
            AauValueType.Integer => Number(scalar) is { } integer ? new(unchecked((int)integer)) : fallback,
            AauValueType.Boolean => scalar.TryGetValue<bool>(out bool flag) ? new(flag) : fallback,
            AauValueType.Float => Number(scalar) is { } number ? new((float)number) : fallback,
            AauValueType.String => scalar.TryGetValue<string>(out string? text) ? new(Widen(text)) : fallback,
            AauValueType.Invalid => fallback,
            _ => throw new InvalidDataException("Invalid AA2U storage value type.")
        };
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

    internal static string Narrow(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('\u0100', char.MaxValue) < 0)
            return text;

        return string.Create(text.Length, text, static (characters, source) =>
        {
            for (int index = 0; index < characters.Length; index++)
                characters[index] = unchecked((char)(byte)source[index]);
        });
    }

    internal static string Widen(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('\u0080', '\u00ff') < 0)
            return text;

        return string.Create(text.Length, text, static (characters, source) =>
        {
            for (int index = 0; index < characters.Length; index++)
                characters[index] = source[index] <= byte.MaxValue ? unchecked((char)(sbyte)source[index]) : source[index];
        });
    }

    private static JsonNode ToJson(AauValue stored)
    {
        return stored.Type switch
        {
            AauValueType.Integer => JsonValue.Create((double)stored.Integer)!,
            AauValueType.Boolean => JsonValue.Create(stored.Boolean)!,
            AauValueType.Float when float.IsFinite(stored.Float) => JsonValue.Create((double)stored.Float)!,
            AauValueType.Float => throw new InvalidDataException("AA2U storage cannot hold a nonfinite number."),
            AauValueType.String => JsonValue.Create(Narrow(stored.String))!,
            AauValueType.Invalid => throw new InvalidDataException("Cannot store an invalid AA2U value."),
            _ => throw new ArgumentOutOfRangeException(nameof(stored))
        };
    }
}
