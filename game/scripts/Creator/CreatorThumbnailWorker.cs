using Godot;
using Thread = System.Threading.Thread;

internal sealed record CreatorThumbnailRequest(
    string Key,
    string Field,
    int Id,
    int Gender,
    int UseCase,
    string? FileName,
    int Kind,
    int Generation,
    Vector2I Size)
{
    internal int PatternSlot
    {
        get; init;
    }

    internal bool GenerateIfMissing { get; init; } = true;
    internal ulong TargetId
    {
        get; init;
    }
}

internal sealed record CreatorThumbnailResult(
    CreatorThumbnailRequest Request,
    Image? Image,
    CreatorAssetDependency[] Dependencies,
    string? Error);

internal sealed class CreatorThumbnailWorker
{
    private const int ShutdownJoinMilliseconds = 1;
    private const int NoCatalogGeneration = -1;
    private const ulong UnboundTargetId = 0;
    private sealed record QueuedRequest(CreatorThumbnailRequest Item, int Revision);
    private readonly object _sync = new();
    private readonly Queue<QueuedRequest> _requests = [];
    private readonly Queue<QueuedRequest> _renderRequests = [];
    private readonly Queue<CreatorThumbnailResult> _results = [];
    private readonly Dictionary<string, ulong> _requestedTargets = [];
    private readonly Dictionary<string, ulong> _fulfilledTargets = [];
    private readonly HashSet<string> _generationKeys = [];
    private readonly Thread _thread;
    private readonly Thread _cacheThread;
    private readonly string _installationPath;
    private readonly RenderingServer.ViewportMsaa _msaa;
    private int _revision;
    private int _catalogGeneration = NoCatalogGeneration;
    private QueuedRequest? _activeRenderRequest;
    private long _drawnFrames;
    private bool _stopping;

    internal CreatorThumbnailWorker(string installationPath, RenderingServer.ViewportMsaa msaa)
    {
        _installationPath = installationPath;
        _msaa = msaa;
        _thread = new Thread(
            Run)
        {
            Name = "Creator thumbnails",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
        _cacheThread = new Thread(
            ReadCache)
        {
            Name = "Creator thumbnail cache",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
        RenderingServer.FramePostDraw += FrameDrawn;
        _cacheThread.Start();
        _thread.Start();
    }

    internal void ReplaceRequests(IEnumerable<CreatorThumbnailRequest> requests)
    {
        var snapshot = requests.ToArray();
        lock (_sync)
        {
            bool replaceCatalog = snapshot.Length == 0 || snapshot[0].Generation != _catalogGeneration;
            // Scroll updates must not discard images already read for this catalog.
            if (replaceCatalog)
            {
                _revision++;
                _catalogGeneration = snapshot.Length == 0 ? NoCatalogGeneration : snapshot[0].Generation;
                ClearResults();
                _fulfilledTargets.Clear();
            }

            _requests.Clear();
            _renderRequests.Clear();
            _requestedTargets.Clear();
            _generationKeys.Clear();
            foreach (var request in snapshot)
            {
                var queuedRequest = new QueuedRequest(request, _revision);
                _requestedTargets[request.Key] = request.TargetId;
                if (!Fulfilled(queuedRequest))
                {
                    _requests.Enqueue(queuedRequest);
                }
                if (request.GenerateIfMissing)
                {
                    _generationKeys.Add(request.Key);
                }
            }

            var retiredKeys = _fulfilledTargets.Keys.Where(
                key => !_requestedTargets.ContainsKey(key)).ToArray();
            foreach (string key in retiredKeys)
            {
                _fulfilledTargets.Remove(key);
            }

            Monitor.PulseAll(_sync);
        }
    }

    internal CreatorThumbnailResult? TakeResult()
    {
        lock (_sync)
        {
            return _results.TryDequeue(out var result) ? result : null;
        }
    }

    private void FrameDrawn()
    {
        lock (_sync)
        {
            _drawnFrames++;
            Monitor.PulseAll(_sync);
        }
    }

    private void WaitForFrame()
    {
        var request = _activeRenderRequest!;
        lock (_sync)
        {
            long frame = _drawnFrames;
            while (_drawnFrames == frame && Current(request))
            {
                Monitor.Wait(_sync);
            }

            if (!Current(request))
            {
                throw new OperationCanceledException();
            }
        }
    }

    private bool Current(QueuedRequest request)
    {
        lock (_sync)
        {
            return !_stopping && request.Revision == _revision &&
                _requestedTargets.TryGetValue(request.Item.Key, out ulong target) && target == request.Item.TargetId;
        }
    }

    private bool Fulfilled(QueuedRequest request)
    {
        lock (_sync)
        {
            return _fulfilledTargets.TryGetValue(request.Item.Key, out ulong target) && target == request.Item.TargetId;
        }
    }

    private void Publish(QueuedRequest request, CreatorThumbnailResult result)
    {
        lock (_sync)
        {
            if (Current(request) && !Fulfilled(request))
            {
                if (result.Image is not null && request.Item.TargetId != UnboundTargetId)
                {
                    _fulfilledTargets[request.Item.Key] = request.Item.TargetId;
                }

                _results.Enqueue(result);
            }
            else
            {
                result.Image?.Dispose();
            }
        }
    }

    private void PublishImage(QueuedRequest request, Image image, CreatorAssetDependency[] dependencies)
    {
        var result = new CreatorThumbnailResult(
            request.Item,
            image,
            dependencies,
            null);
        Publish(request, result);
    }

    private void PublishError(QueuedRequest request, Exception error)
    {
        var result = new CreatorThumbnailResult(
            request.Item,
            null,
            [],
            error.Message);
        Publish(request, result);
    }

    private void ReadCache()
    {
        Assets.ThumbnailAssetScope? assets = null;
        var cache = new CreatorThumbnailCache();
        var checksums = new Dictionary<(string Kind, string Pack, string Member), string>();
        try
        {
            while (true)
            {
                QueuedRequest[] requests;
                lock (_sync)
                {
                    while (!_stopping && _requests.Count == 0)
                    {
                        Monitor.Wait(_sync);
                    }

                    if (_stopping)
                    {
                        return;
                    }

                    requests = _requests.ToArray();
                    _requests.Clear();
                }

                checksums.Clear();
                var misses = new List<QueuedRequest>();
                foreach (var request in requests)
                {
                    Image? image = null;
                    try
                    {
                        if (!Current(request) || Fulfilled(request))
                        {
                            continue;
                        }

                        assets ??= new Assets.ThumbnailAssetScope(_installationPath);
                        CreatorAssetDependency[] dependencies;
                        if (cache.ReadImage(request.Item.Key, checksums) is { } cached)
                        {
                            image = cached.Image;
                            dependencies = cached.Dependencies;
                        }
                        else if (CreatorThumbnailCache.IsPattern(request.Item.Field))
                        {
                            bool skirt = request.Item.Field == "skirtPattern";
                            using (var capture = Assets.Instance.CaptureCreatorDependencies())
                            {
                                image = WardrobePatterns.ReadThumbnail(
                                    request.Item.PatternSlot,
                                    request.Item.Id,
                                    skirt,
                                    request.Item.Size);
                                dependencies = capture.Dependencies;
                            }

                            if (!Current(request))
                            {
                                continue;
                            }

                            cache.StoreImage(request.Item.Key, image, dependencies);
                        }
                        else if (CreatorCatalog.IsAppearanceField(request.Item.Field))
                        {
                            using (var capture = Assets.Instance.CaptureCreatorDependencies())
                            {
                                image = CreatorCatalog.ReadAppearanceThumbnail(
                                    request.Item.Field,
                                    request.Item.FileName!,
                                    request.Item.Gender,
                                    request.Item.Size);
                                dependencies = capture.Dependencies;
                            }

                            if (!Current(request))
                            {
                                continue;
                            }

                            cache.StoreImage(request.Item.Key, image, dependencies);
                        }
                        else
                        {
                            misses.Add(request);

                            continue;
                        }

                        PublishImage(request, image, dependencies);
                        image = null;
                    }
                    catch (Exception error)
                    {
                        PublishError(request, error);
                    }
                    finally
                    {
                        image?.Dispose();
                    }
                }

                lock (_sync)
                {
                    foreach (var request in misses)
                    {
                        if (!Current(request) || Fulfilled(request) || !_generationKeys.Contains(request.Item.Key))
                        {
                            continue;
                        }

                        bool rendering = _activeRenderRequest is { } active && active.Revision == _revision &&
                            active.Item.Key == request.Item.Key && active.Item.TargetId == request.Item.TargetId;
                        bool queued = _renderRequests.Any(
                            pending => pending.Item.Key == request.Item.Key);
                        if (!rendering && !queued)
                        {
                            _renderRequests.Enqueue(request);
                        }
                    }

                    Monitor.PulseAll(_sync);
                }
            }
        }
        finally
        {
            assets?.Dispose();
        }
    }

    private void Run()
    {
        Assets.ThumbnailAssetScope? assets = null;
        CreatorThumbnailRenderer? renderer = null;
        var cache = new CreatorThumbnailCache();
        try
        {
            while (true)
            {
                QueuedRequest request;
                lock (_sync)
                {
                    while (!_stopping && _renderRequests.Count == 0)
                    {
                        Monitor.Wait(_sync);
                    }

                    if (_stopping)
                    {
                        return;
                    }

                    request = _renderRequests.Dequeue();
                    _activeRenderRequest = request;
                }

                Image? image = null;
                try
                {
                    assets ??= new Assets.ThumbnailAssetScope(_installationPath);
                    if (!Current(request) || Fulfilled(request))
                    {
                        continue;
                    }

                    renderer ??= new CreatorThumbnailRenderer(
                        _msaa,
                        WaitForFrame);
                    CreatorAssetDependency[] dependencies;
                    using (var capture = Assets.Instance.CaptureCreatorDependencies())
                    {
                        image = renderer.Render(request.Item);
                        dependencies = capture.Dependencies;
                    }

                    if (!Current(request) || Fulfilled(request))
                    {
                        continue;
                    }

                    cache.StoreImage(request.Item.Key, image, dependencies);
                    PublishImage(request, image, dependencies);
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
        while (_results.TryDequeue(out var result))
        {
            result.Image?.Dispose();
        }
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
            _generationKeys.Clear();
            ClearResults();
            Monitor.PulseAll(_sync);
        }

        // Only application shutdown waits for the worker. Flush server commands
        // so a worker finishing a resource read cannot wait on the main thread.
        while (!_thread.Join(ShutdownJoinMilliseconds) || !_cacheThread.Join(ShutdownJoinMilliseconds))
        {
            RenderingServer.ForceDraw(false);
        }
    }
}
