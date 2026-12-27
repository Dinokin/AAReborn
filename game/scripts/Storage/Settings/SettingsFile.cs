using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Settings;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Logging;
using Godot;

namespace AAReborn.Storage.Settings;

internal sealed record SavedSettings(Dictionary<(string Group, string Key), Variant> Values, JsonElement Ui, ShortcutBindings Shortcuts, bool Missing = false);

internal static class SettingsFile
{
    private const string FileName = "settings.json";
    private const string UiGroup = "ui";
    private const string ShortcutsGroup = "shortcuts";

    // DEVIATION: AA2 used setting.ini. Keep Reborn preferences independent of the original game.
    internal static SavedSettings Read(IInstallationFiles files, EngineLog log)
    {
        string path = Path.Combine(files.GetRebornDirectory(), FileName);

        try
        {
            using FileStream stream = files.OpenRead(path);
            using var document = JsonDocument.Parse(stream);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected a settings object.");

            var count = 0;

            foreach (JsonProperty group in document.RootElement.EnumerateObject())
            {
                if (group.Value.ValueKind == JsonValueKind.Object && !group.NameEquals(UiGroup))
                    count += group.Value.GetPropertyCount();
            }

            var settings = new Dictionary<(string, string), Variant>(count);
            JsonElement ui = default;

            foreach (JsonProperty group in document.RootElement.EnumerateObject())
            {
                if (group.Value.ValueKind != JsonValueKind.Object)
                    continue;

                if (group.NameEquals(UiGroup))
                {
                    ui = group.Value.Clone();

                    continue;
                }

                string groupName = group.Name;

                foreach (JsonProperty property in group.Value.EnumerateObject())
                {
                    switch (property.Value.ValueKind)
                    {
                        case JsonValueKind.True or JsonValueKind.False:
                            settings[(groupName, property.Name)] = property.Value.GetBoolean();

                            break;
                        case JsonValueKind.Number:
                            settings[(groupName, property.Name)] = property.Value.GetDouble();

                            break;
                        default:
                            continue;
                    }
                }
            }

            return new SavedSettings(settings, ui, ReadShortcuts(ui));
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SavedSettings([], default, new ShortcutBindings(), true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            log.Warn($"Could not read {FileName}. {error.Message}");

            return new SavedSettings([], default, new ShortcutBindings());
        }
    }

    private static ShortcutBindings ReadShortcuts(JsonElement ui)
    {
        if (ui.ValueKind != JsonValueKind.Object || !ui.TryGetProperty(ShortcutsGroup, out JsonElement keys) || keys.ValueKind != JsonValueKind.Object)
            return new ShortcutBindings();

        Span<Key> assignments = stackalloc Key[ShortcutBindings.Entries.Length];

        for (var index = 0; index < assignments.Length; index++)
        {
            ref readonly ShortcutBindings.Binding binding = ref ShortcutBindings.Entries[index];
            assignments[index] = keys.TryGetProperty(binding.Id, out JsonElement saved) && saved.ValueKind == JsonValueKind.Number && saved.TryGetInt64(out long code) ? (Key)code : binding.Original;
        }

        return new ShortcutBindings(assignments);
    }

    private static void WriteUi(Utf8JsonWriter writer, UiAppearance appearance, ShortcutBindings shortcuts)
    {
        writer.WriteStartObject(UiGroup);
        writer.WriteString("language", appearance.Language);
        writer.WriteString("icons", appearance.Icons);
        writer.WriteString("theme", appearance.Theme);
        writer.WriteString("primary", appearance.Primary.ToHtml(false));
        writer.WriteString("selection", appearance.Selection.ToHtml(false));
        writer.WriteString("board", appearance.Board.ToHtml(false));
        writer.WriteString("header", appearance.Header.ToHtml(false));
        writer.WriteString("sidebar", appearance.Sidebar.ToHtml(false));
        writer.WriteStartObject(ShortcutsGroup);

        foreach (ShortcutBindings.Binding binding in ShortcutBindings.Entries)
        {
            Key physical = shortcuts.Assigned(binding.Original);

            if (physical != binding.Original)
                writer.WriteNumber(binding.Id, (long)physical);
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    internal static Error Write(IInstallationFiles files, Dictionary<string, Dictionary<string, Variant>> settings, UiAppearance appearance, ShortcutBindings shortcuts)
    {
        string directory = files.GetRebornDirectory();
        string path = Path.Combine(directory, FileName);
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            files.CreateDirectory(directory);

            using (FileStream stream = files.CreateNewFile(pending))
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
                {
                    Indented = true
                });

                writer.WriteStartObject();

                foreach ((string group, Dictionary<string, Variant> entries) in settings)
                {
                    writer.WriteStartObject(group);

                    foreach ((string key, Variant setting) in entries)
                    {
                        switch (setting.VariantType)
                        {
                            case Variant.Type.Bool:
                                writer.WriteBoolean(key, setting.AsBool());

                                break;
                            case Variant.Type.Int:
                                writer.WriteNumber(key, setting.AsInt32());

                                break;
                            case Variant.Type.Float:
                                writer.WriteNumber(key, setting.AsDouble());

                                break;
                            default:
                                throw new InvalidOperationException($"Unsupported setting {group}.{key}");
                        }
                    }

                    writer.WriteEndObject();
                }

                WriteUi(writer, appearance, shortcuts);
                writer.WriteEndObject();
            }

            files.MoveFile(pending, path, true);

            return Error.Ok;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            files.TryDeleteFile(pending);

            return error is UnauthorizedAccessException ? Error.FileNoPermission : Error.FileCantWrite;
        }
    }
}