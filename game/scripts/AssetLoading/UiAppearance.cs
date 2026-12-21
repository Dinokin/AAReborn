using System.Text.Json;
using AAReborn.Formats.Original.Cards;
using AAReborn.Settings;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.AssetLoading;

internal sealed class UiAppearance
{
    private const int MaximumIconDimension = 2048;
    private const int MaximumBytes = 4 * 1024 * 1024;
    internal static readonly Color DefaultPrimary = new("0874ec");
    internal static readonly Color DisabledTint = new("c2cee4");
    internal static readonly Color Highlight = new("ffe452");
    internal static readonly Color DefaultSelection = new("f714a0");
    private static readonly Color DefaultHeader = new("0a1f52");
    private static readonly Color DefaultSidebar = new("0e1f43");
    private static readonly Color DefaultBoard = new("153d37");
    private readonly IInstallationFiles _files;
    private readonly Dictionary<string, IconEntry> _loadedIcons = new(StringComparer.Ordinal);
    private readonly string _preferences;
    private readonly string _root;
    private bool _dirty;

    internal UiAppearance(IInstallationFiles files)
    {
        _files = files;
        _root = Path.Combine(files.GetRebornDirectory(), "UI");
        _preferences = Path.Combine(_root, "preferences.json");

        if (Read(_preferences) is { } saved)
        {
            Shortcuts.Read(saved);
            Language = Name(saved, "language");
            Icons = Name(saved, "icons");
            Theme = Name(saved, "theme");

            if (Theme.Length == 0)
                ApplyColors(saved);
        }

        Reload();
    }

    internal ShortcutBindings Shortcuts { get; } = new();
    internal Color Header { get; private set; } = DefaultHeader;
    internal Color Sidebar { get; private set; } = DefaultSidebar;
    internal UiStrings Strings { get; private set; } = UiStrings.Defaults;
    internal string Language { get; private set; } = "";
    internal string Icons { get; private set; } = "";
    internal string Theme { get; private set; } = "";
    internal Color Primary { get; private set; } = DefaultPrimary;
    internal Color Selection { get; private set; } = DefaultSelection;
    internal Color Board { get; private set; } = DefaultBoard;
    internal bool CustomColors => Theme.Length == 0 && (Primary != DefaultPrimary || Selection != DefaultSelection || Board != DefaultBoard || Header != DefaultHeader || Sidebar != DefaultSidebar);
    internal bool InvalidPack { get; private set; }

    internal string[] Packs(Pack kind)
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

                if (kind == Pack.Icons)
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
            InvalidPack = true;

            return [];
        }
    }

    internal void Select(Pack kind, string name)
    {
        switch (kind)
        {
            case Pack.Languages:
                Language = name;

                break;
            case Pack.Icons:
                _loadedIcons.Clear();
                Icons = name;

                break;
            case Pack.Themes:
                Theme = name;
                Defaults();

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        _dirty = true;
        Reload();
    }

    internal void Reload()
    {
        InvalidPack = false;
        Strings = UiStrings.Load(_files, Language);

        if (Strings.InvalidPack)
        {
            InvalidPack = true;
            Language = "";
        }

        if (Icons.Length > 0 && !Packs(Pack.Icons).Contains(Icons, StringComparer.Ordinal))
        {
            Icons = "";
            InvalidPack = true;
        }

        if (Theme.Length == 0)
            return;

        Defaults();

        if (Read(Path.Combine(_root, "Themes", Theme + ".json")) is { } colors)
        {
            ApplyColors(colors);
        }
        else
        {
            Theme = "";
            InvalidPack = true;
        }
    }

    internal void Edit(Color primary, Color selection, Color board, SettingsChrome chrome)
    {
        Theme = "";
        Primary = primary;
        Selection = selection;
        Board = board;
        Header = chrome.Header;
        Sidebar = chrome.Sidebar;
        _dirty = true;
    }

    internal void Reset()
    {
        Shortcuts.Reset();
        _loadedIcons.Clear();
        Language = Icons = Theme = "";
        Defaults();
        _dirty = true;
        Reload();
    }

    private void Defaults()
    {
        Primary = DefaultPrimary;
        Selection = DefaultSelection;
        Board = DefaultBoard;
        Header = DefaultHeader;
        Sidebar = DefaultSidebar;
    }

    private void ApplyColors(JsonElement colors)
    {
        Primary = ReadColor("primary", Primary);
        Selection = ReadColor("selection", Selection);
        Board = ReadColor("board", Board);
        Header = ReadColor("header", Header);
        Sidebar = ReadColor("sidebar", Sidebar);

        Color ReadColor(string key, Color fallback)
        {
            if (!colors.TryGetProperty(key, out _))
                return fallback;

            string hex = Name(colors, key);

            if (Color.HtmlIsValid(hex))
                return Color.FromHtml(hex) with
                {
                    A = 1
                };

            InvalidPack = true;

            return fallback;
        }
    }

    private static string Name(JsonElement root, string key)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(key, out JsonElement property) || property.ValueKind != JsonValueKind.String)
            return "";

        string name = property.GetString()!;

        return name is "." or ".." || name.AsSpan().IndexOfAny("/\\:\0") >= 0 ? "" : name;
    }

    private JsonElement? Read(string path)
    {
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

    internal ImageTexture? Icon(string id, string folder = "settings")
    {
        if (Icons.Length == 0)
            return null;

        string path = Path.Combine(_root, "Icons", Icons, folder, id);

        try
        {
            bool png = _files.FileExists(path + ".png");
            string file = path + (png ? ".png" : ".svg");

            if (!png && !_files.FileExists(file))
                return null;

            DateTime revision = _files.ModifiedUtc(file);

            if (revision > DateTime.UnixEpoch && _loadedIcons.TryGetValue(file, out IconEntry? cached) && cached.Revision == revision && GodotObject.IsInstanceValid(cached.Texture))
                return cached.Texture;

            using FileStream stream = _files.OpenRead(file);

            if (stream.Length is > 0 and <= MaximumBytes)
            {
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);

                if (png && !RosterCard.IsBoundedPng(bytes, MaximumIconDimension))
                {
                    InvalidPack = true;

                    return null;
                }

                using var image = new Image();
                Error result = png ? image.LoadPngFromBuffer(bytes) : image.LoadSvgFromBuffer(bytes, 2);

                if (result == Error.Ok && !image.IsEmpty() && image.GetWidth() <= MaximumIconDimension && image.GetHeight() <= MaximumIconDimension)
                {
                    var texture = ImageTexture.CreateFromImage(image);

                    if (revision > DateTime.UnixEpoch)
                        _loadedIcons[file] = new IconEntry(revision, texture);

                    return texture;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // One unreadable replacement must not disable the rest of the pack.
        }

        InvalidPack = true;

        return null;
    }

    internal bool Save()
    {
        if (!_dirty && !Shortcuts.Changed)
            return true;

        string pending = _preferences + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            _files.CreateDirectory(_root);

            using (FileStream stream = _files.CreateNewFile(pending))
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
                {
                    Indented = true
                });

                writer.WriteStartObject();
                writer.WriteString("language", Language);
                writer.WriteString("icons", Icons);
                writer.WriteString("theme", Theme);
                writer.WriteString("primary", Primary.ToHtml(false));
                writer.WriteString("selection", Selection.ToHtml(false));
                writer.WriteString("board", Board.ToHtml(false));
                writer.WriteString("header", Header.ToHtml(false));
                writer.WriteString("sidebar", Sidebar.ToHtml(false));
                Shortcuts.Write(writer);
                writer.WriteEndObject();
            }

            _files.MoveFile(pending, _preferences, true);
            _dirty = false;
            Shortcuts.Saved();

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _files.TryDeleteFile(pending);

            return false;
        }
    }

    private sealed record IconEntry(DateTime Revision, ImageTexture Texture);

    internal enum Pack
    {
        Languages,
        Icons,
        Themes
    }

    internal readonly record struct SettingsChrome(Color Header, Color Sidebar);
}