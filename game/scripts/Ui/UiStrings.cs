using System.Globalization;
using AAReborn.AssetLoading;

namespace AAReborn.Ui;

internal sealed class UiStrings
{
    internal static readonly UiStrings Defaults = new();
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    internal bool InvalidPack { get; private set; }

    internal string Get(string key, string fallback) => _overrides.GetValueOrDefault(key, fallback);

    internal static UiStrings Load(UiPackFiles files, string language)
    {
        var strings = new UiStrings();

        if (language.Length > 0)
        {
            if (files.ReadLanguage(language, strings._overrides))
                return strings;

            strings.InvalidPack = true;
        }

        strings.Automatic(files, "default");
        CultureInfo locale = CultureInfo.CurrentUICulture;

        if (locale.Parent.Name.Length != 0)
            strings.Automatic(files, locale.Parent.Name);

        if (locale.Name.Length != 0)
            strings.Automatic(files, locale.Name);

        return strings;
    }

    private void Automatic(UiPackFiles files, string language)
    {
        if (!files.ReadLanguage(language, _overrides, true))
            InvalidPack = true;
    }
}