using System.Globalization;
using System.Text.Json;
using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

internal sealed class UiStrings
{
    private const int MaxPackBytes = 4 * 1024 * 1024;
    internal static readonly UiStrings Defaults = new();
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    internal bool InvalidPack { get; private set; }

    internal string Get(string key, string fallback) => _overrides.GetValueOrDefault(key, fallback);

    internal static UiStrings Load(IInstallationFiles files, string language)
    {
        string folder = Path.Combine(files.GetRebornDirectory(), "UI", "Languages");
        var strings = new UiStrings();

        if (language.Length > 0)
        {
            if (strings.ReadPack(files, Path.Combine(folder, language + ".json")))
                return strings;

            strings.InvalidPack = true;
        }

        strings.Automatic(files, Path.Combine(folder, "default.json"));
        CultureInfo locale = CultureInfo.CurrentUICulture;

        if (locale.Parent.Name.Length != 0)
            strings.Automatic(files, Path.Combine(folder, locale.Parent.Name + ".json"));

        if (locale.Name.Length != 0)
            strings.Automatic(files, Path.Combine(folder, locale.Name + ".json"));

        return strings;
    }

    private void Automatic(IInstallationFiles files, string path)
    {
        if (!ReadPack(files, path, true))
            InvalidPack = true;
    }

    private bool ReadPack(IInstallationFiles files, string path, bool optional = false)
    {
        try
        {
            if (!files.FileExists(path))
                return optional;

            using FileStream stream = files.OpenRead(path);

            if (stream.Length > MaxPackBytes)
                return false;

            using var document = JsonDocument.Parse(stream);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("strings", out JsonElement strings) || strings.ValueKind != JsonValueKind.Object)
                return false;

            foreach (JsonProperty entry in strings.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String)
                    continue;

                string? translation = entry.Value.GetString();

                if (!string.IsNullOrWhiteSpace(translation))
                    _overrides[entry.Name] = translation;
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}