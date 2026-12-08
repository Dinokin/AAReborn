using Godot;
using Thread = System.Threading.Thread;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Storage.Cards;
using System.Threading.Channels;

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
    private const int PendingWriteLimit = 8;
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
    private readonly Thread _thread;
    private readonly Thread _cacheThread;
    private readonly record struct CacheWrite(string Path, Image Image, object Manifest);
    private readonly Channel<CacheWrite> _writes = Channel.CreateBounded<CacheWrite>(new BoundedChannelOptions(PendingWriteLimit) { SingleReader = true });
    private readonly Task _writer;
    private Task _lastAccessoryEnqueue = Task.CompletedTask;
    private readonly Assets _source;
    private readonly RenderingServer.ViewportMsaa _msaa;
    private int _revision;
    private int _assetRevision;
    private int _catalogGeneration = NoCatalogGeneration;
    private QueuedRequest? _activeRenderRequest;
    private bool _waitingForDraw;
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
        _writer = Task.Run(WriteCache);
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

            _requests.Clear();
            _renderRequests.Clear();
            _requestedTargets.Clear();
            foreach (var request in requests)
            {
                var queuedRequest = new QueuedRequest(request, _revision);
                _requestedTargets[request.CacheKey] = request.ButtonInstanceId;
                if (!Fulfilled(queuedRequest))
                {
                    _requests.Enqueue(queuedRequest);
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
            if (!_waitingForDraw)
                return;

            _waitingForDraw = false;
            Monitor.PulseAll(_sync);
        }
    }

    private void WaitForFrame()
    {
        var request = _activeRenderRequest!;
        lock (_sync)
        {
            _waitingForDraw = true;
            while (_waitingForDraw && IsCurrentRequest(request))
                Monitor.Wait(_sync);

            _waitingForDraw = false;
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

    internal Task QueueAccessoryWrite(string path, Image image, object manifest)
    {
        _lastAccessoryEnqueue = QueueCacheWrite(path, image, manifest).AsTask();
        return _lastAccessoryEnqueue;
    }

    private ValueTask QueueCacheWrite(string path, Image image, object manifest)
    {
        // The UI and writer dispose their images independently.
        var copy = (Image)image.Duplicate();
        return _writes.Writer.WriteAsync(new(path, copy, manifest));
    }

    private async Task WriteCache()
    {
        await foreach (var write in _writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            using var image = write.Image;
            try
            {
                CreatorThumbnailStore.Write(write.Path, image, write.Manifest);
            }
            catch (Exception error)
            {
                GD.PushWarning($"Could not save creator thumbnail cache: {error.Message}");
            }
        }
    }

    private void ReadCache()
    {
        Assets.BackgroundReadScope? assets = null;
        int loadedAssetRevision = 0;
        var cache = new CreatorThumbnailCache();
        var checksums = new Dictionary<(string Kind, string Pack, string Member), string>();
        int checksumRevision = NoCatalogGeneration;
        try
        {
            while (true)
            {
                QueuedRequest? request;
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
                    _requests.TryDequeue(out request);
                }

                if (loadedAssetRevision != assetRevision)
                {
                    assets?.Dispose();
                    assets = null;
                    checksums.Clear();
                    loadedAssetRevision = assetRevision;
                }

                if (request is null)
                    continue;
                if (checksumRevision != request.Revision)
                {
                    checksums.Clear();
                    checksumRevision = request.Revision;
                }

                Image? image = null;
                try
                {
                    if (!IsCurrentRequest(request) || Fulfilled(request))
                        continue;

                    assets ??= new Assets.BackgroundReadScope(_source, suppressMissingAssetLog: true);
                    CreatorAssetDependency[] dependencies;
                    ValueTask queuedWrite = default;
                    if (cache.ReadImage(request.Request.CacheKey, checksums) is { } cached)
                    {
                        image = cached.Image;
                        dependencies = cached.Dependencies;
                    }
                    else if (request.Request.CatalogField is CreatorCatalog.SkinDecalField or CreatorCatalog.HairHighlightField || CreatorCatalog.IsPattern(request.Request.CatalogField) || CreatorCatalog.IsBodyTexture(request.Request.CatalogField))
                    {
                        using (var capture = Assets.Instance.CaptureCreatorDependencies())
                        {
                            image = CreatorThumbnailRenderer.ReadSwatch(request.Request);
                            dependencies = capture.Dependencies;
                        }

                        if (!IsCurrentRequest(request))
                            continue;

                        queuedWrite = QueueCacheWrite(cache.FilePath(request.Request.CacheKey), image, dependencies);
                    }
                    else
                    {
                        QueueRender(request);
                        continue;
                    }

                    PublishImage(request, image, dependencies);
                    image = null;
                    if (!queuedWrite.IsCompletedSuccessfully)
                        queuedWrite.AsTask().GetAwaiter().GetResult();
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
        }
        finally
        {
            assets?.Dispose();
        }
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
        int loadedAssetRevision = 0;
        int renderRevision = NoCatalogGeneration;
        var cache = new CreatorThumbnailCache();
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
                    {
                        return;
                    }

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
                    {
                        continue;
                    }

                    assets ??= new Assets.BackgroundReadScope(_source, suppressMissingAssetLog: true);
                    renderer ??= new CreatorThumbnailRenderer(
                        _msaa,
                        WaitForFrame);
                    CreatorAssetDependency[] dependencies;
                    using (var capture = Assets.Instance.CaptureCreatorDependencies())
                    {
                        image = renderer.Render(request.Request, capture);
                        dependencies = capture.Dependencies;
                    }

                    if (!IsCurrentRequest(request) || Fulfilled(request))
                    {
                        continue;
                    }

                    var queuedWrite = QueueCacheWrite(cache.FilePath(request.Request.CacheKey), image, dependencies);
                    PublishImage(request, image, dependencies);
                    image = null;
                    if (!queuedWrite.IsCompletedSuccessfully)
                        queuedWrite.AsTask().GetAwaiter().GetResult();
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
            ClearResults();
            Monitor.PulseAll(_sync);
        }

        // Only application shutdown waits for the worker. Flush server commands
        // so a worker finishing a resource read cannot wait on the main thread.
        while (!_thread.Join(ShutdownJoinMilliseconds) || !_cacheThread.Join(ShutdownJoinMilliseconds))
            RenderingServer.ForceSync();

        _lastAccessoryEnqueue.GetAwaiter().GetResult();
        _writes.Writer.Complete();
        _writer.GetAwaiter().GetResult();
    }
}
