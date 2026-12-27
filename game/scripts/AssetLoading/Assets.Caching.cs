using Godot;
using Timer = Godot.Timer;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    private const int CacheCheckSeconds = 6;

    internal void ConfigureAssetCache(bool automatic, int sizeMiB)
    {
        _installation?.Cache.Configure(automatic, sizeMiB);
    }

    private void ScheduleCacheChecks()
    {
        var timer = new Timer
        {
            WaitTime = CacheCheckSeconds,
            IgnoreTimeScale = true,
            ProcessMode = ProcessModeEnum.Always,
            Autostart = true
        };

        timer.Timeout += () => _installation?.CheckCache(false);
        AddChild(timer);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationOsMemoryWarning)
            _installation?.CheckCache(true);
    }

    private static CacheProbe<T> Lookup<T>(Dictionary<string, T?> cache, string pack, string name) where T : Resource
    {
        const int stackLimit = 512;
        int length = pack.Length + name.Length + 1;
        Span<char> key = length <= stackLimit ? stackalloc char[length] : new char[length];
        pack.CopyTo(key);
        key[pack.Length] = '/';
        name.CopyTo(key[(pack.Length + 1)..]);
        bool found = cache.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out T? asset);

        return new CacheProbe<T>(found, asset);
    }

    private T? GetAsset<T>(Dictionary<string, T?> cache, string name, Func<Installation, T?> load) where T : Resource
    {
        if (_installation is null)
            return null;

        T? asset = null;

        try
        {
            asset = load(_installation);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var assetLoadFailureMessage = $"Could not load AA2 asset {name}. {error.Message}";
            Log?.Warn(assetLoadFailureMessage);
        }

        cache[name] = asset;

        return asset;
    }

    private readonly record struct CacheProbe<T>(bool Found, T? Asset) where T : Resource;

    private sealed partial class Installation
    {
        internal void CheckCache(bool memoryWarning)
        {
            _packed.TrimScratch(Cache.CheckMemoryPressure(memoryWarning));
        }
    }
}