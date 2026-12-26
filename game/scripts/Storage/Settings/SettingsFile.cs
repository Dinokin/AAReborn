using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Settings;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Settings;

internal sealed record SavedSettings(Dictionary<(string Group, string Key), Variant> Values, JsonElement Ui, bool Missing = false)
{
    internal bool AutomaticAssetCache => !Values.TryGetValue(("additional", GameSettings.AutomaticAssetCacheKey), out Variant automatic) || automatic.VariantType != Variant.Type.Bool || automatic.AsBool();
    internal Variant AssetCacheSize => Values.GetValueOrDefault(("additional", GameSettings.AssetCacheSizeKey));
}

internal static class SettingsFile
{
    private const string StartupDisplayPath = "user://startup-display.cfg";
    private const string FileName = "settings.json";
    private const string UiGroup = "ui";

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

            return new SavedSettings(settings, ui);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SavedSettings([], default, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            log.Warn($"Could not read {FileName}. {error.Message}");

            return new SavedSettings([], default);
        }
    }

    internal static Error Write(IInstallationFiles files, Dictionary<string, Dictionary<string, Variant>> settings, UiAppearance appearance)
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

                writer.WriteStartObject(UiGroup);
                appearance.Write(writer);
                writer.WriteEndObject();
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

    internal static void WriteStartupDisplay(Vector2I size, Window.ModeEnum mode)
    {
        string path = ProjectSettings.GlobalizePath(StartupDisplayPath);

        string contents = FormattableString.Invariant($"""
                                                       config_version=5
                                                       [display]
                                                       window/size/window_width_override={size.X}
                                                       window/size/window_height_override={size.Y}
                                                       window/size/mode={(int)mode}
                                                       """);

        try
        {
            if (File.Exists(path) && File.ReadAllText(path) == contents)
                return;

            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(pending, contents);
                File.Move(pending, path, true);
            }
            finally
            {
                File.Delete(pending);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The game can still load the installation's settings at startup.
        }
    }
}