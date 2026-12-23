using Godot;

namespace AAReborn.AssetLoading;

internal sealed class CampusAssetWorker : IDisposable
{
    private const int ShutdownJoinMilliseconds = 1;
    private readonly object _gate = new();
    private readonly Assets _source;
    private readonly Thread _worker;
    private volatile bool _busy;
    private bool _closed;
    private volatile PreparedAsset? _prepared;
    private Action? _request;

    internal CampusAssetWorker(Assets assets)
    {
        _source = assets;
        assets.Closing += Dispose;

        _worker = new Thread(Run)
        {
            IsBackground = true,
            Name = "Campus asset preparation",
            Priority = ThreadPriority.BelowNormal
        };

        _worker.Start();
    }

    internal bool Busy => _busy;

    public void Dispose()
    {
        _source.Closing -= Dispose;
        Close()?.Dispose();

        // Detached model construction can wait for the render thread during shutdown.
        while (!_worker.Join(ShutdownJoinMilliseconds))
            RenderingServer.ForceSync();
    }

    internal bool TryPrepare<T>(Func<T?> prepare, Action<T?> install) where T : class, IDisposable
    {
        lock (_gate)
        {
            if (_closed || _busy)
                return false;

            _busy = true;
            _request = () => Prepare(prepare, install);
            Monitor.Pulse(_gate);

            return true;
        }
    }

    internal bool InstallPrepared()
    {
        if (_prepared is null)
            return false;

        PreparedAsset? prepared;

        lock (_gate)
        {
            if (_prepared is null)
                return false;

            prepared = _prepared;
            _prepared = null;
            _busy = false;
        }

        prepared.Install();

        return true;
    }

    private IDisposable? Close()
    {
        lock (_gate)
        {
            _closed = true;
            _request = null;
            PreparedAsset? prepared = _prepared;
            _prepared = null;
            _busy = false;
            Monitor.Pulse(_gate);

            return prepared?.Asset;
        }
    }

    private void Run()
    {
        try
        {
            using var assets = new Assets.BackgroundReadScope(_source);

            while (true)
            {
                Action request;

                lock (_gate)
                {
                    while (!_closed && _request is null)
                        Monitor.Wait(_gate);

                    if (_closed)
                        return;

                    request = _request!;
                    _request = null;
                }

                request();
            }
        }
        catch (Exception error) when (IsAssetError(error))
        {
            Close()?.Dispose();
        }
    }

    private void Prepare<T>(Func<T?> prepare, Action<T?> install) where T : class, IDisposable
    {
        T? asset;

        try
        {
            asset = prepare();
        }
        catch (Exception error) when (IsAssetError(error))
        {
            // The ordinary load path still reports asset errors if the player needs the asset.
            asset = null;
        }

        lock (_gate)
        {
            if (!_closed)
            {
                _prepared = new PreparedAsset(asset, () => install(asset));

                return;
            }
        }

        asset?.Dispose();
    }

    private static bool IsAssetError(Exception error) => error is IOException or ArgumentException or InvalidDataException or NotSupportedException or UnauthorizedAccessException;
    private sealed record PreparedAsset(IDisposable? Asset, Action Install);
}