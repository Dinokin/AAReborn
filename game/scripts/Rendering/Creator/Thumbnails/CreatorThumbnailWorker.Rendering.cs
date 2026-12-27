using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed partial class CreatorThumbnailWorker
{
    private QueuedRequest? _activeRenderRequest;
    private bool _waitingForDraw;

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

    private void ProcessRenderRequests()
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
}