namespace AAReborn.AssetLoading;

internal sealed class CampusAssetWorker : IDisposable
{
    private sealed record PreparedAsset(IDisposable? Asset, Action Install);

    private readonly object _gate = new();
    private readonly Thread _worker;
    private Action? _request;
    private PreparedAsset? _prepared;
    private bool _busy;
    private bool _closed;

    internal CampusAssetWorker(Assets assets)
    {
        _worker = new Thread(() => Run(assets))
        {
            IsBackground = true,
            Name = "Campus asset preparation",
            Priority = ThreadPriority.BelowNormal
        };
        _worker.Start();
    }

    internal bool Busy
    {
        get
        {
            lock (_gate)
            {
                return _busy;
            }
        }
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

    internal void InstallPrepared()
    {
        PreparedAsset? prepared;
        lock (_gate)
        {
            if (_prepared is null)
                return;

            prepared = _prepared;
            _prepared = null;
            _busy = false;
        }

        prepared.Install();
    }

    public void Dispose()
    {
        Close()?.Dispose();
        // Only CPU preparation runs here, so teardown can release the private archive cache without waiting on rendering.
        _worker.Join();
    }

    private IDisposable? Close()
    {
        lock (_gate)
        {
            _closed = true;
            _request = null;
            var prepared = _prepared;
            _prepared = null;
            _busy = false;
            Monitor.Pulse(_gate);

            return prepared?.Asset;
        }
    }

    private void Run(Assets source)
    {
        try
        {
            // The shared PPX reader holds its cache lock through decompression.
            using var assets = new Assets.BackgroundReadScope(source);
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

    private static bool IsAssetError(Exception error)
    {
        return error is IOException or ArgumentException or InvalidDataException or NotSupportedException or UnauthorizedAccessException;
    }
}
