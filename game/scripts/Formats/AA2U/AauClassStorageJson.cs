using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.AA2U;

internal static class AauClassStorageJson
{
    private const string CardDataKey = "AAUData";
    private const string TraitPrefix = "trait_";
    private const string TraitModifiersPrefix = "traitMods_";
    private static readonly string[] Attributes = ["virtue", "sociability", "intelligenceValue", "strengthValue", "clubValue"];

    internal static AauModuleSave? Read(Stream stream, ClassData details)
    {
        // AAU writes its narrow strings directly. Latin-1 keeps each original byte intact for card record keys.
        using Stream utf8 = Encoding.CreateTranscodingStream(stream, Encoding.Latin1, Encoding.UTF8, true);

        using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
        {
            MaxDepth = int.MaxValue
        });

        if (document.RootElement.ValueKind != JsonValueKind.Object)
            return null;

        var seats = new Dictionary<string, int>(details.Roster.Count, StringComparer.Ordinal);

        foreach ((int seat, RosterMember member) in details.Roster)
        {
            byte[] card = member.NativeCard!;
            string given = RosterCard.ReadModuleText(card, CampusCardText.Given);
            string family = RosterCard.ReadModuleText(card, CampusCardText.Family);
            seats.Add(string.Create(CultureInfo.InvariantCulture, $"{seat} {given} {family}"), seat);
        }

        var classStorage = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);
        var members = new Dictionary<int, AauModuleMemberSave>();

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            string key = property.Name;

            if (AauModuleSave.IsRebornStorageKey(key))
                continue;

            if (seats.TryGetValue(key, out int seat))
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    classStorage.Remove(key);
                    Dictionary<string, AauStoredValue> storage = ReadTable(property.Value, 0, true);

                    if (storage.Count != 0)
                        members[seat] = ReadMember(storage);
                    else
                        members.Remove(seat);

                    continue;
                }

                members.Remove(seat);
            }

            StoreProperty(classStorage, key, property.Value, 0);
        }

        var imported = new AauModuleSave(classStorage, members);

        if (!imported.HasStoredModuleValues && !members.Values.Any(static member => member.ActiveStyle != 0))
            return null;

        classStorage.Add(AauModuleSave.ImportedStorageKey, new AauValue(true));

        return imported;
    }

    internal static AauModuleSave Merge(AauModuleSave? saved, AauModuleSave imported)
    {
        if (saved is null)
            return imported;

        var members = new Dictionary<int, AauModuleMemberSave>(saved.Members);

        foreach ((int seat, AauModuleMemberSave member) in imported.Members)
        {
            members[seat] = members.TryGetValue(seat, out AauModuleMemberSave? existing)
                ? existing with
                {
                    CardStorage = AddMissing(existing.CardStorage, member.CardStorage),
                    ActiveStyle = existing.ActiveStyle == 0 ? member.ActiveStyle : existing.ActiveStyle,
                    Modifiers = AddMissing(existing.Modifiers, member.Modifiers)
                }
                : member;
        }

        return saved with
        {
            ClassStorage = AddMissing(saved.ClassStorage, imported.ClassStorage),
            Members = members
        };

        static IReadOnlyDictionary<string, T> AddMissing<T>(IReadOnlyDictionary<string, T> current, IReadOnlyDictionary<string, T> additions)
        {
            if (current.Count == 0)
                return additions;

            if (additions.Count == 0)
                return current;

            var combined = new Dictionary<string, T>(current, StringComparer.Ordinal);

            foreach ((string key, T entry) in additions)
                combined.TryAdd(key, entry);

            return combined;
        }
    }

    private static AauModuleMemberSave ReadMember(Dictionary<string, AauStoredValue> storage)
    {
        AauStoredValue style = storage.GetValueOrDefault(AauModuleSave.CardStyleStorageKey);
        var member = new AauModuleMemberSave(storage, ReadOnlyDictionary<string, AauValue>.Empty, style.Type == AauValueKind.Integer && style.Integer > 0 ? style.Integer : 0);

        if (storage.GetValueOrDefault(CardDataKey).Table is not { } cardData)
            return member;

        var modifiers = new Dictionary<string, AauValue>(StringComparer.Ordinal);

        foreach (string attribute in Attributes)
        {
            if (cardData.GetValueOrDefault(attribute) is { Type: AauValueKind.Integer } total)
                modifiers.Add(attribute, total.Scalar);

            AddModifiers(attribute, cardData.GetValueOrDefault(attribute + "Mods").Table);
        }

        foreach ((string key, AauStoredValue entry) in cardData)
        {
            if (entry.Type == AauValueKind.Integer && IsTraitKey(key, TraitPrefix))
                modifiers.Add(key, entry.Scalar);
            else if (entry.Table is { } contributions && IsTraitKey(key, TraitModifiersPrefix))
                AddModifiers(TraitPrefix + key[TraitModifiersPrefix.Length..], contributions);
        }

        return member with
        {
            Modifiers = modifiers
        };

        void AddModifiers(string attribute, IReadOnlyDictionary<string, AauStoredValue>? contributions)
        {
            if (contributions is null)
                return;

            foreach ((string name, AauStoredValue amount) in contributions)
            {
                if (amount.Type == AauValueKind.Integer)
                    modifiers[attribute + "/" + name] = amount.Scalar;
            }
        }
    }

    private static bool IsTraitKey(string key, string prefix)
    {
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> trait = key.AsSpan(prefix.Length);

        return !trait.IsEmpty && (trait.Length == 1 || trait[0] != '0') && int.TryParse(trait, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static Dictionary<string, AauStoredValue> ReadTable(JsonElement table, int depth, bool cardStorage = false)
    {
        var entries = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);

        foreach (JsonProperty property in table.EnumerateObject())
        {
            string key = property.Name;

            if (!cardStorage || !AauModuleSave.IsRebornStorageKey(key))
                StoreProperty(entries, key, property.Value, depth);
        }

        return entries;
    }

    private static void StoreProperty(Dictionary<string, AauStoredValue> entries, string key, JsonElement property, int depth)
    {
        if (ReadValue(property, depth) is { } entry)
            entries[key] = entry;
        else
            entries.Remove(key);
    }

    private static AauStoredValue? ReadValue(JsonElement element, int depth)
    {
        if (depth >= AauModuleSave.MaximumStorageDepth)
            return null;

        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                return new AauStoredValue(new AauValue(true));
            case JsonValueKind.False:
                return new AauStoredValue(new AauValue(false));
            case JsonValueKind.Null:
                return default(AauStoredValue);
            case JsonValueKind.String:
                return new AauStoredValue(new AauValue(Widen(element.GetString()!)));
            case JsonValueKind.Number:
                if (!element.TryGetDouble(out double number))
                    return null;

                if (number is >= int.MinValue and <= int.MaxValue && number == Math.Truncate(number))
                    return new AauStoredValue(new AauValue((int)number));

                var narrowed = (float)number;

                return float.IsFinite(narrowed) ? new AauStoredValue(new AauValue(narrowed)) : null;
            case JsonValueKind.Object:
                return new AauStoredValue(ReadTable(element, depth + 1));
            case JsonValueKind.Array:
                int count = element.GetArrayLength();

                if (count > AauModuleSave.MaximumListEntries)
                    return null;

                var items = new AauStoredValue[count];
                var index = 0;

                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (ReadValue(item, depth + 1) is not { } child)
                        return null;

                    items[index++] = child;
                }

                return new AauStoredValue(items);
            default:
                throw new JsonException("Unexpected AA2Unlimited storage value.");
        }
    }

    private static string Widen(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('\u0080', '\u00ff') < 0)
            return text;

        return string.Create(text.Length, text, WidenBytes);

        static void WidenBytes(Span<char> destination, string source)
        {
            for (var index = 0; index < source.Length; index++)
                destination[index] = source[index] <= byte.MaxValue ? unchecked((char)(sbyte)source[index]) : source[index];
        }
    }
}