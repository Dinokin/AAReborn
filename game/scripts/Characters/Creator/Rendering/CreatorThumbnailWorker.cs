using Godot;
using Thread = System.Threading.Thread;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Creator.Rendering;

internal enum CatalogThumbnailKind
{
    FrontHair = 0,
    SideHair = 1,
    BackHair = 2,
    ExtraHair = 3,
    General = -1,
    Outfit = -2,
    Eye = -3,
    Eyebrow = -4,
    Lips = -5,
    Glasses = -6,
    Face = -7
}

internal sealed record CreatorThumbnailRequest(
    string CacheKey,
    string CatalogField,
    int ChoiceId,
    int Gender,
    string? FileName,
    int Generation,
    Vector2I RenderSize)
{
    internal CatalogThumbnailKind RenderKind
    {
        get
        {
            return CatalogField switch
            {
                "outfit" => CatalogThumbnailKind.Outfit,
                "face" => CatalogThumbnailKind.Face,
                "glasses" => CatalogThumbnailKind.Glasses,
                "irisShape" or "eyeTexture" or CreatorCatalog.RightIrisField or "eyeHighlight" or "eyelid" or "upperLash" or "lowerLash" => CatalogThumbnailKind.Eye,
                "eyebrow" => CatalogThumbnailKind.Eyebrow,
                "lipColor" => CatalogThumbnailKind.Lips,
                _ => (CatalogThumbnailKind)(CreatorCatalog.HairPart(CatalogField) ?? (int)CatalogThumbnailKind.General)
            };
        }
    }

    internal int PatternSlot
    {
        get; init;
    }
    internal CreatorCatalog.TanMask[]? TanMasks { get; init; }
    internal CharacterEmbeddedAsset? EmbeddedTexture
    {
        get; init;
    }

    internal bool GenerateIfMissing { get; init; } = true;
    internal int FaceSlot { get; init; }
    internal ulong ButtonInstanceId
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
    private const ulong UnboundButtonInstanceId = 0;
    private static CreatorThumbnailWorker? _shared;
    private sealed record QueuedRequest(CreatorThumbnailRequest Request, int Revision);
    private readonly object _sync = new();
    private readonly Queue<QueuedRequest> _requests = [];
    private readonly Queue<QueuedRequest> _renderRequests = [];
    private readonly Queue<CreatorThumbnailResult> _results = [];
    private readonly Dictionary<string, ulong> _requestedTargets = [];
    private readonly Dictionary<string, ulong> _fulfilledTargets = [];
    private readonly HashSet<string> _generationKeys = [];
    private readonly Thread _thread;
    private readonly Thread _cacheThread;
    private readonly Assets _source;
    private readonly RenderingServer.ViewportMsaa _msaa;
    private int _revision;
    private int _assetRevision;
    private int _catalogGeneration = NoCatalogGeneration;
    private QueuedRequest? _activeRenderRequest;
    private long _drawnFrames;
    private bool _stopping;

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

    private CreatorThumbnailWorker(Assets source, RenderingServer.ViewportMsaa msaa)
    {
        _source = source;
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
                _requestedTargets[request.CacheKey] = request.ButtonInstanceId;
                if (!Fulfilled(queuedRequest))
                {
                    _requests.Enqueue(queuedRequest);
                }
                if (request.GenerateIfMissing)
                {
                    _generationKeys.Add(request.CacheKey);
                }
            }

            foreach (string cacheKey in _fulfilledTargets.Keys)
                if (!_requestedTargets.ContainsKey(cacheKey))
                    _fulfilledTargets.Remove(cacheKey);

            Monitor.PulseAll(_sync);
        }
    }

    internal CreatorThumbnailResult? TakeResult()
    {
        lock (_sync)
        {
            return _results.TryDequeue(out var thumbnailResult) ? thumbnailResult : null;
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
            while (_drawnFrames == frame && IsCurrentRequest(request))
            {
                Monitor.Wait(_sync);
            }

            if (!IsCurrentRequest(request))
            {
                throw new OperationCanceledException();
            }
        }
    }

    private bool IsCurrentRequest(QueuedRequest request)
    {
        lock (_sync)
        {
            return !_stopping && request.Revision == _revision &&
                _requestedTargets.TryGetValue(request.Request.CacheKey, out ulong requestedButtonId) && requestedButtonId == request.Request.ButtonInstanceId;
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
                {
                    _fulfilledTargets[request.Request.CacheKey] = request.Request.ButtonInstanceId;
                }

                _results.Enqueue(thumbnailResult);
            }
            else
            {
                thumbnailResult.Image?.Dispose();
            }
        }
    }

    private void PublishImage(QueuedRequest request, Image image, CreatorAssetDependency[] dependencies)
    {
        var thumbnailResult = new CreatorThumbnailResult(
            request.Request,
            image,
            dependencies,
            null);
        Publish(request, thumbnailResult);
    }

    private void PublishError(QueuedRequest request, Exception error)
    {
        var thumbnailResult = new CreatorThumbnailResult(
            request.Request,
            null,
            [],
            error.Message);
        Publish(request, thumbnailResult);
    }

    private void ReadCache()
    {
        Assets.BackgroundReadScope? assets = null;
        int loadedAssetRevision = 0;
        var cache = new CreatorThumbnailCache();
        var checksums = new Dictionary<(string Kind, string Pack, string Member), string>();
        try
        {
            while (true)
            {
                QueuedRequest[] requests;
                int assetRevision;
                lock (_sync)
                {
                    while (!_stopping && _requests.Count == 0 && loadedAssetRevision == _assetRevision)
                        Monitor.Wait(_sync);

                    if (_stopping)
                    {
                        return;
                    }

                    assetRevision = _assetRevision;
                    requests = _requests.ToArray();
                    _requests.Clear();
                }

                if (loadedAssetRevision != assetRevision)
                {
                    assets?.Dispose();
                    assets = null;
                    loadedAssetRevision = assetRevision;
                }

                checksums.Clear();
                var misses = new List<QueuedRequest>();
                foreach (var request in requests)
                {
                    Image? image = null;
                    try
                    {
                        if (!IsCurrentRequest(request) || Fulfilled(request))
                        {
                            continue;
                        }

                        assets ??= new Assets.BackgroundReadScope(_source);
                        CreatorAssetDependency[] dependencies;
                        if (cache.ReadImage(request.Request.CacheKey, checksums) is { } cached)
                        {
                            image = cached.Image;
                            dependencies = cached.Dependencies;
                        }
                        else if (request.Request.CatalogField is (CreatorCatalog.SkinDecalField or CreatorCatalog.HairHighlightField) && !request.Request.GenerateIfMissing)
                        {
                            continue;
                        }
                        else if (request.Request.CatalogField is CreatorCatalog.SkinDecalField or CreatorCatalog.HairHighlightField || CreatorCatalog.IsPattern(request.Request.CatalogField) || CreatorCatalog.IsBodyTexture(request.Request.CatalogField))
                        {
                            using (var capture = Assets.Instance.CaptureCreatorDependencies())
                            {
                                image = CreatorThumbnailRenderer.ReadSwatch(request.Request);
                                dependencies = capture.Dependencies;
                            }

                            if (!IsCurrentRequest(request))
                            {
                                continue;
                            }

                            cache.StoreImage(request.Request.CacheKey, image, dependencies);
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
                        if (!IsCurrentRequest(request) || Fulfilled(request) || !_generationKeys.Contains(request.Request.CacheKey))
                        {
                            continue;
                        }

                        bool rendering = _activeRenderRequest is { } active && active.Revision == _revision &&
                            active.Request.CacheKey == request.Request.CacheKey && active.Request.ButtonInstanceId == request.Request.ButtonInstanceId;
                        bool queued = _renderRequests.Any(
                            pending => pending.Request.CacheKey == request.Request.CacheKey);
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
        Assets.BackgroundReadScope? assets = null;
        CreatorThumbnailRenderer? renderer = null;
        int loadedAssetRevision = 0;
        var cache = new CreatorThumbnailCache();
        try
        {
            while (true)
            {
                QueuedRequest? request;
                int assetRevision;
                lock (_sync)
                {
                    while (!_stopping && _renderRequests.Count == 0 && loadedAssetRevision == _assetRevision)
                        Monitor.Wait(_sync);

                    if (_stopping)
                    {
                        return;
                    }

                    assetRevision = _assetRevision;
                    _renderRequests.TryDequeue(out request);
                    _activeRenderRequest = request;
                }

                if (loadedAssetRevision != assetRevision)
                {
                    renderer?.Dispose();
                    renderer = null;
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
                    {
                        continue;
                    }

                    assets ??= new Assets.BackgroundReadScope(_source);
                    renderer ??= new CreatorThumbnailRenderer(
                        _msaa,
                        WaitForFrame);
                    CreatorAssetDependency[] dependencies;
                    using (var capture = Assets.Instance.CaptureCreatorDependencies())
                    {
                        image = renderer.Render(request.Request);
                        dependencies = capture.Dependencies;
                    }

                    if (!IsCurrentRequest(request) || Fulfilled(request))
                    {
                        continue;
                    }

                    cache.StoreImage(request.Request.CacheKey, image, dependencies);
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
        while (_results.TryDequeue(out var thumbnailResult))
        {
            thumbnailResult.Image?.Dispose();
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
