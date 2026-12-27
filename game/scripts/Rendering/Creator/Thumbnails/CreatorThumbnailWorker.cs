using AAReborn.AssetLoading;
using AAReborn.Storage.Cache;
using Godot;
using Thread = System.Threading.Thread;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed partial class CreatorThumbnailWorker
{
    private const int ShutdownJoinMilliseconds = 1;
    private const int NoCatalogGeneration = -1;
    private const ulong UnboundButtonInstanceId = 0;
    private static CreatorThumbnailWorker? _shared;
    private readonly Dictionary<string, ulong> _awaitingRender = [];
    private readonly Thread _cacheThread;
    private readonly Dictionary<string, ulong> _fulfilledTargets = [];
    private readonly RenderingServer.ViewportMsaa _msaa;
    private readonly Queue<QueuedRequest> _renderRequests = [];
    private readonly Dictionary<string, ulong> _requestedTargets = [];
    private readonly Queue<QueuedRequest> _requests = [];
    private readonly Queue<CreatorThumbnailResult> _results = [];
    private readonly Assets _source;
    private readonly object _sync = new();
    private readonly Thread _thread;
    private readonly Task _writer;

    private QueuedRequest? _activeRenderRequest;
    private int _assetRevision;
    private int _catalogGeneration = NoCatalogGeneration;
    private int _revision;
    private bool _stopping;
    private bool _waitingForDraw;

    private CreatorThumbnailWorker(Assets source, RenderingServer.ViewportMsaa msaa)
    {
        _source = source;
        _msaa = msaa;
        _writer = Task.Run(WriteCache);

        _thread = new Thread(Run)
        {
            Name = "Creator thumbnails",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };

        _cacheThread = new Thread(ReadCache)
        {
            Name = "Creator thumbnail cache",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };

        RenderingServer.FramePostDraw += FrameDrawn;
        _cacheThread.Start();
        _thread.Start();
    }

    internal static CreatorThumbnailWorker ForInstallation(Assets assets)
    {
        if (_shared is not null)
            return _shared;

        var msaa = (RenderingServer.ViewportMsaa)ProjectSettings.GetSetting("rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        var worker = new CreatorThumbnailWorker(assets, msaa);
        _shared = worker;
        assets.Closing += Release;

        return worker;

        void Release()
        {
            assets.Closing -= Release;
            _shared = null;
            worker.Shutdown();
        }
    }

    internal void ReplaceRequests(IReadOnlyList<CreatorThumbnailRequest> requests)
    {
        lock (_sync)
        {
            bool replaceCatalog = requests.Count == 0 || requests[0].Generation != _catalogGeneration;

            // Scroll updates must not discard images already read for this catalog.
            if (replaceCatalog)
            {
                _revision++;
                _catalogGeneration = requests.Count == 0 ? NoCatalogGeneration : requests[0].Generation;
                ClearResults();
                _fulfilledTargets.Clear();
            }

            _awaitingRender.Clear();

            if (!replaceCatalog)
            {
                foreach (QueuedRequest pending in _renderRequests)
                    _awaitingRender[pending.Request.CacheKey] = pending.Request.ButtonInstanceId;

                if (_activeRenderRequest is { } active && active.Revision == _revision)
                    _awaitingRender[active.Request.CacheKey] = active.Request.ButtonInstanceId;
            }

            _requests.Clear();
            _renderRequests.Clear();
            _requestedTargets.Clear();

            int diskGeneration = DiskCache.Generation;

            foreach (CreatorThumbnailRequest request in requests)
            {
                var queuedRequest = new QueuedRequest(request, _revision, diskGeneration);
                _requestedTargets[request.CacheKey] = request.ButtonInstanceId;

                if (Fulfilled(queuedRequest))
                    continue;

                if (_awaitingRender.TryGetValue(request.CacheKey, out ulong button) && button == request.ButtonInstanceId)
                    _renderRequests.Enqueue(queuedRequest);
                else
                    _requests.Enqueue(queuedRequest);
            }

            foreach (string cacheKey in _fulfilledTargets.Keys)
            {
                if (!_requestedTargets.ContainsKey(cacheKey))
                    _fulfilledTargets.Remove(cacheKey);
            }

            Monitor.PulseAll(_sync);
        }
    }

    internal CreatorThumbnailResult? TakeResult()
    {
        lock (_sync)
        {
            return _results.TryDequeue(out CreatorThumbnailResult? thumbnailResult) ? thumbnailResult : null;
        }
    }

    internal void ReleaseCreatorResources()
    {
        lock (_sync)
        {
            _assetRevision++;
            ReplaceRequests([]);
        }
    }

    private void FrameDrawn()
    {
        lock (_sync)
        {
            if (!_waitingForDraw)
                return;

            _waitingForDraw = false;
            Monitor.PulseAll(_sync);
        }
    }

    private void WaitForFrame()
    {
        QueuedRequest request = _activeRenderRequest!;

        lock (_sync)
        {
            _waitingForDraw = true;

            while (_waitingForDraw && IsCurrentRequest(request))
                Monitor.Wait(_sync);

            _waitingForDraw = false;

            if (!IsCurrentRequest(request))
                throw new OperationCanceledException();
        }
    }

    private bool IsCurrentRequest(QueuedRequest request)
    {
        lock (_sync)
        {
            return !_stopping && request.Revision == _revision && _requestedTargets.TryGetValue(request.Request.CacheKey, out ulong requestedButtonId) && requestedButtonId == request.Request.ButtonInstanceId;
        }
    }

    private bool Fulfilled(QueuedRequest request)
    {
        lock (_sync)
        {
            return _fulfilledTargets.TryGetValue(request.Request.CacheKey, out ulong fulfilledButtonId) && fulfilledButtonId == request.Request.ButtonInstanceId;
        }
    }

    private void Publish(QueuedRequest request, CreatorThumbnailResult thumbnailResult)
    {
        lock (_sync)
        {
            if (IsCurrentRequest(request) && !Fulfilled(request))
            {
                if (thumbnailResult.Image is not null && request.Request.ButtonInstanceId != UnboundButtonInstanceId)
                    _fulfilledTargets[request.Request.CacheKey] = request.Request.ButtonInstanceId;

                _results.Enqueue(thumbnailResult);
            }
            else
            {
                thumbnailResult.Image?.Dispose();
            }
        }
    }

    private void PublishImage(QueuedRequest request, Image image)
    {
        var thumbnailResult = new CreatorThumbnailResult(request.Request, image, null);
        Publish(request, thumbnailResult);
    }

    private void PublishError(QueuedRequest request, Exception error)
    {
        var thumbnailResult = new CreatorThumbnailResult(request.Request, null, error.Message);
        Publish(request, thumbnailResult);
    }

    private void QueueRender(QueuedRequest request)
    {
        lock (_sync)
        {
            if (!IsCurrentRequest(request) || Fulfilled(request) || _renderRequests.Contains(request))
                return;

            _renderRequests.Enqueue(request);
            Monitor.PulseAll(_sync);
        }
    }

    private void Run()
    {
        Assets.BackgroundReadScope? assets = null;
        CreatorThumbnailRenderer? renderer = null;
        var loadedAssetRevision = 0;
        int renderRevision = NoCatalogGeneration;

        try
        {
            while (true)
            {
                QueuedRequest? request;
                int assetRevision;
                int revision;

                lock (_sync)
                {
                    while (!_stopping && _renderRequests.Count == 0 && renderRevision == _revision)
                        Monitor.Wait(_sync);

                    if (_stopping)
                        return;

                    assetRevision = _assetRevision;
                    revision = _revision;
                    _renderRequests.TryDequeue(out request);
                    _activeRenderRequest = request;
                }

                if (renderRevision != revision)
                {
                    renderer?.Dispose();
                    renderer = null;
                    renderRevision = revision;
                }

                if (loadedAssetRevision != assetRevision)
                {
                    assets?.Dispose();
                    assets = null;
                    loadedAssetRevision = assetRevision;
                }

                if (request is null)
                    continue;

                Image? image = null;

                try
                {
                    if (!IsCurrentRequest(request) || Fulfilled(request))
                        continue;

                    assets ??= new Assets.BackgroundReadScope(_source, true);
                    renderer ??= new CreatorThumbnailRenderer(_msaa, WaitForFrame);
                    image = renderer.Render(request.Request);

                    if (!IsCurrentRequest(request) || Fulfilled(request))
                        continue;

                    QueueCacheWrite(request, null, image);
                    PublishImage(request, image);
                    image = null;
                }
                catch (OperationCanceledException)
                {
                    // Retiring the catalog also wakes a render waiting for a frame.
                }
                catch (Exception error)
                {
                    PublishError(request, error);
                }
                finally
                {
                    image?.Dispose();

                    lock (_sync)
                    {
                        _activeRenderRequest = null;
                    }
                }
            }
        }
        finally
        {
            renderer?.Dispose();
            assets?.Dispose();
        }
    }

    private void ClearResults()
    {
        while (_results.TryDequeue(out CreatorThumbnailResult? thumbnailResult))
            thumbnailResult.Image?.Dispose();
    }

    internal void Shutdown()
    {
        RenderingServer.FramePostDraw -= FrameDrawn;

        lock (_sync)
        {
            _stopping = true;
            _requests.Clear();
            _renderRequests.Clear();
            _requestedTargets.Clear();
            _fulfilledTargets.Clear();
            ClearResults();
            Monitor.PulseAll(_sync);
        }

        // Only application shutdown waits for the worker. Flush server commands
        // so a worker finishing a resource read cannot wait on the main thread.
        while (!_thread.Join(ShutdownJoinMilliseconds) || !_cacheThread.Join(ShutdownJoinMilliseconds))
            RenderingServer.ForceSync();

        _writes.Writer.Complete();
        _writer.GetAwaiter().GetResult();
    }

    private sealed record QueuedRequest(CreatorThumbnailRequest Request, int Revision, int DiskGeneration);
}