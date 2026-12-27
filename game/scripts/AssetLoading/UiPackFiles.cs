using System.Text;
using System.Text.Json;
using AAReborn.Formats.Images;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.AssetLoading;

internal enum UiPack
{
    Languages,
    Icons,
    Themes
}

internal sealed class UiPackFiles
{
    private const int MaximumIconDimension = 2048;
    private const int MaximumBytes = 4 * 1024 * 1024;
    private readonly IInstallationFiles _files;
    private readonly Dictionary<string, IconEntry> _loadedIcons = new(StringComparer.Ordinal);
    private readonly string _root;

    internal UiPackFiles(IInstallationFiles files)
    {
        _files = files;
        _root = Path.Combine(files.GetRebornDirectory(), "UI");
    }

    internal string[]? List(UiPack kind)
    {
        string folder = Path.Combine(_root, kind.ToString());

        try
        {
            if (!_files.DirectoryExists(folder))
                return [];

            var names = new List<string>();

            foreach (InstallationEntry entry in _files.List(folder))
            {
                if (entry.IsHidden || entry.IsLink)
                    continue;

                if (kind == UiPack.Icons)
                {
                    if (entry.IsDirectory)
                        names.Add(Path.GetFileName(entry.Path));
                }
                else if (!entry.IsDirectory && entry.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(Path.GetFileNameWithoutExtension(entry.Path));
                }
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);

            return names.ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void ClearIcons()
    {
        _loadedIcons.Clear();
    }

    internal bool ReadLanguage(string language, Dictionary<string, string> translations, bool optional = false)
    {
        string path = Path.Combine(_root, "Languages", language + ".json");

        try
        {
            if (!_files.FileExists(path))
                return optional;

            using FileStream stream = _files.OpenRead(path);

            if (stream.Length > MaximumBytes)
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
                    translations[entry.Name] = translation;
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    internal JsonElement? ReadTheme(string theme)
    {
        string path = Path.Combine(_root, "Themes", theme + ".json");

        try
        {
            if (!_files.FileExists(path))
                return null;

            using FileStream stream = _files.OpenRead(path);

            if (stream.Length > MaximumBytes)
                return null;

            using var document = JsonDocument.Parse(stream);

            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal IconResult ReadIcon(string pack, string id, string folder)
    {
        if (pack.Length == 0)
            return default;

        string path = Path.Combine(_root, "Icons", pack, folder, id);

        try
        {
            bool png = _files.FileExists(path + ".png");
            string file = path + (png ? ".png" : ".svg");

            if (!png && !_files.FileExists(file))
                return default;

            DateTime revision = _files.ModifiedUtc(file);

            if (revision > DateTime.UnixEpoch && _loadedIcons.TryGetValue(file, out IconEntry? cached) && cached.Revision == revision && GodotObject.IsInstanceValid(cached.Texture))
                return new IconResult(cached.Texture);

            using FileStream stream = _files.OpenRead(file);

            if (stream.Length is > 0 and <= MaximumBytes)
            {
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);

                Texture2D? texture = LoadIcon(bytes, png);

                if (texture != null)
                {
                    if (revision > DateTime.UnixEpoch)
                        _loadedIcons[file] = new IconEntry(revision, texture);

                    return new IconResult(texture);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // One unreadable replacement must not disable the rest of the pack.
        }

        return new IconResult(null, true);
    }

    private static Texture2D? LoadIcon(byte[] bytes, bool png)
    {
        if (png)
        {
            if (!PngFormat.IsBoundedPng(bytes, MaximumIconDimension))
                return null;

            using var image = new Image();

            return image.LoadPngFromBuffer(bytes) == Error.Ok && !image.IsEmpty() && image.GetWidth() <= MaximumIconDimension && image.GetHeight() <= MaximumIconDimension ? ImageTexture.CreateFromImage(image) : null;
        }

        const float svgScale = 2;
        var texture = DpiTexture.CreateFromString(Encoding.UTF8.GetString(bytes), svgScale);

        if (texture.GetWidth() is > 0 and <= MaximumIconDimension && texture.GetHeight() is > 0 and <= MaximumIconDimension)
            return texture;

        texture.Dispose();

        return null;
    }

    internal readonly record struct IconResult(Texture2D? Texture, bool Invalid = false);

    private sealed record IconEntry(DateTime Revision, Texture2D Texture);
}