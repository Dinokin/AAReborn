using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Ui;

internal sealed class UiAppearance
{
    internal static readonly Color DefaultPrimary = new("0874ec");
    internal static readonly Color DisabledTint = new("c2cee4");
    internal static readonly Color Highlight = new("ffe452");
    internal static readonly Color DefaultSelection = new("f714a0");
    private static readonly Color DefaultHeader = new("0a1f52");
    private static readonly Color DefaultSidebar = new("0e1f43");
    private static readonly Color DefaultBoard = new("153d37");
    private readonly UiPackFiles _packs;

    internal UiAppearance(IInstallationFiles files, JsonElement saved)
    {
        _packs = new UiPackFiles(files);

        if (saved.ValueKind == JsonValueKind.Object)
        {
            Language = Name(saved, "language");
            Icons = Name(saved, "icons");
            Theme = Name(saved, "theme");

            if (Theme.Length == 0)
                ApplyColors(saved);
        }

        Reload();
    }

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
    internal bool Changed { get; private set; }

    internal string[] Packs(UiPack kind)
    {
        if (_packs.List(kind) is { } names)
            return names;

        InvalidPack = true;

        return [];
    }

    internal void Select(UiPack kind, string name)
    {
        switch (kind)
        {
            case UiPack.Languages:
                Language = name;

                break;
            case UiPack.Icons:
                _packs.ClearIcons();
                Icons = name;

                break;
            case UiPack.Themes:
                Theme = name;
                Defaults();

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Changed = true;
        Reload();
    }

    internal void Reload()
    {
        InvalidPack = false;
        Strings = UiStrings.Load(_packs, Language);

        if (Strings.InvalidPack)
        {
            InvalidPack = true;
            Language = "";
        }

        if (Icons.Length > 0 && !Packs(UiPack.Icons).Contains(Icons, StringComparer.Ordinal))
        {
            Icons = "";
            InvalidPack = true;
        }

        if (Theme.Length == 0)
            return;

        Defaults();

        if (_packs.ReadTheme(Theme) is { } colors)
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
        Changed = true;
    }

    internal void Reset()
    {
        _packs.ClearIcons();
        Language = Icons = Theme = "";
        Defaults();
        Changed = true;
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
            if (!colors.TryGetProperty(key, out JsonElement color))
                return fallback;

            string hex = ReadString(color);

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
        if (!root.TryGetProperty(key, out JsonElement property))
            return "";

        string name = ReadString(property);

        return name is "." or ".." || name.AsSpan().IndexOfAny("/\\:\0") >= 0 ? "" : name;
    }

    private static string ReadString(JsonElement property)
    {
        try
        {
            return property.ValueKind == JsonValueKind.String ? property.GetString()! : "";
        }
        catch (InvalidOperationException)
        {
            // The JSON reader defers validation of escaped surrogate pairs until decoding.
            return "";
        }
    }

    internal Texture2D? Icon(string id, string folder = "settings")
    {
        UiPackFiles.IconResult icon = _packs.ReadIcon(Icons, id, folder);
        InvalidPack |= icon.Invalid;

        return icon.Texture;
    }

    internal void Saved()
    {
        Changed = false;
    }

    internal readonly record struct SettingsChrome(Color Header, Color Sidebar);
}