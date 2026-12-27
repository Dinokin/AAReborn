using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Storage.Settings;
using Godot;

namespace AAReborn.Settings;

public partial class GameSettings : Node
{
    private readonly Dictionary<string, Dictionary<string, Variant>> _values = [];

    private bool _dirty;

    public static GameSettings Instance { get; private set; } = null!;

    internal ShortcutBindings Shortcuts { get; private set; } = null!;

    public event Action<string, string>? ValueChanged;

    public override void _Ready()
    {
        RegisterDynamicSettings();
        Instance = this;
        Assets.Instance.Mounted += LoadInstallationSettings;
        LoadInstallationSettings();
    }

    private void LoadInstallationSettings()
    {
        SavedSettings? saved = Assets.Instance.TakeSettings();
        ApplySettings(saved?.Values);

        if (saved is not null)
        {
            Shortcuts = saved.Shortcuts;
            _dirty = saved.Missing;
            _displayDirty = false;
        }

        ApplyRuntimeSettings(saved is not null);
    }

    public override void _ExitTree()
    {
        if (Instance != this)
            return;

        if (Assets.Instance is { } assets)
        {
            assets.Mounted -= LoadInstallationSettings;
            Error result = Save();

            if (result != Error.Ok)
                Assets.Log?.Warn($"Could not save game settings: {result}");
        }

        Engine.TimeScale = 1;
        Instance = null!;
    }

    public Variant GetValue(string group, string key)
    {
        lock (_values)
        {
            return _values.TryGetValue(group, out Dictionary<string, Variant>? values) && values.TryGetValue(key, out Variant storedSetting) ? storedSetting : default;
        }
    }

    public bool SetValue(string group, string key, Variant requestedSetting)
    {
        if (!_schema.TryGetValue(group, out Dictionary<string, Setting>? groupSchema) || !groupSchema.TryGetValue(key, out Setting setting))
            return false;

        Variant normalized = setting.Normalize(requestedSetting);

        if (normalized.VariantType == Variant.Type.Nil)
            return false;

        lock (_values)
        {
            ref Variant current = ref CollectionsMarshal.GetValueRefOrNullRef(_values[group], key);

            bool unchanged = normalized.VariantType switch
            {
                Variant.Type.Bool => current.AsBool() == normalized.AsBool(),
                Variant.Type.Int => current.AsInt32() == normalized.AsInt32(),
                Variant.Type.Float => current.AsDouble() == normalized.AsDouble(),
                _ => throw new InvalidOperationException($"Unsupported setting {group}.{key}")
            };

            if (unchanged)
                return true;

            current = normalized;
        }

        _dirty = true;

        if (group == "additional")
            ApplyRuntimeChange(key, normalized);

        ValueChanged?.Invoke(group, key);

        return true;
    }

    public void ResetAll()
    {
        foreach ((string group, Dictionary<string, Setting> groupSchema) in _schema)
        {
            foreach ((string key, Setting setting) in groupSchema)
                SetValue(group, key, setting.Default);
        }

        Shortcuts?.Reset();
    }

    public Error Save()
    {
        Assets assets = Assets.Instance;

        if (assets.OpenedFiles is not { } files || (!_dirty && !Shortcuts.Changed && !assets.Appearance.Changed))
            return Error.Ok;

        // Class-only overrides expire with the class. Persist only stored preferences.
        Error result = SettingsFile.Write(files, _values, assets.Appearance, Shortcuts);

        if (result == Error.Ok)
        {
            if (_displayDirty)
                RememberStartupDisplay();

            _dirty = false;
            _displayDirty = false;
            Shortcuts.Saved();
            assets.Appearance.Saved();
        }

        return result;
    }

    private void ApplySettings(Dictionary<(string, string), Variant>? saved)
    {
        RegisterSoundChannels();

        lock (_values)
        {
            foreach ((string group, Dictionary<string, Setting> groupSchema) in _schema)
            {
                if (!_values.TryGetValue(group, out Dictionary<string, Variant>? groupValues))
                {
                    groupValues = new Dictionary<string, Variant>(groupSchema.Count);
                    _values.Add(group, groupValues);
                }
                else if (group == "sound")
                {
                    groupValues.Clear();
                    groupValues.EnsureCapacity(groupSchema.Count);
                }

                foreach ((string key, Setting setting) in groupSchema)
                {
                    Variant normalized = saved is not null && saved.TryGetValue((group, key), out Variant stored) ? setting.Normalize(stored) : default;
                    groupValues[key] = normalized.VariantType == Variant.Type.Nil ? setting.Default : normalized;
                }
            }
        }
    }
}