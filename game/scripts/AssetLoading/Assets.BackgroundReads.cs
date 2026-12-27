namespace AAReborn.AssetLoading;

public partial class Assets
{
    [ThreadStatic] private static Assets? _backgroundAssets;
    private List<Task>? _backgroundReads;
    private CancellationTokenSource? _stopBackgroundReads;

    internal Task<T?> PrepareInBackground<T>(Func<CancellationToken, T?> prepare, CancellationToken cancellation) where T : class
    {
        _stopBackgroundReads ??= new CancellationTokenSource();
        _backgroundReads ??= [];
        _backgroundReads.RemoveAll(static read => read.IsCompleted);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _stopBackgroundReads.Token);
        var read = Task.Run(Read);
        _backgroundReads.Add(read.ContinueWith(Observe, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));

        return read;

        T? Read()
        {
            using (stop)
            {
                if (stop.IsCancellationRequested)
                    return null;

                try
                {
                    using var scope = new BackgroundReadScope(this);

                    return prepare(stop.Token);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return null;
                }
            }
        }

        static void Observe(Task<T?> completed)
        {
            _ = completed.Exception;
        }
    }

    private void StopBackgroundReads()
    {
        if (_stopBackgroundReads is not { } stop)
            return;

        stop.Cancel();
        Task.WhenAll(_backgroundReads!).GetAwaiter().GetResult();
        stop.Dispose();
        _stopBackgroundReads = null;
        _backgroundReads = null;
    }

    private Installation CopyInstallation()
    {
        lock (_installationGate)
        {
            if (_installation is null)
                throw new IOException("The AA2 installation is closed.");

            return new Installation(_installation);
        }
    }

    internal sealed class BackgroundReadScope : IDisposable
    {
        private readonly Assets _assets;

        internal BackgroundReadScope(Assets source, bool suppressMissingAssetLog = false)
        {
            _assets = new Assets
            {
                _installation = source.CopyInstallation(),
                ClassCacheGeneration = source.ClassCacheGeneration,
                _suppressMissingAssetLog = suppressMissingAssetLog
            };

            _backgroundAssets = _assets;
        }

        public void Dispose()
        {
            _assets._installation!.Dispose();
            _backgroundAssets = null;
            _assets.Free();
        }
    }
}