using System.Threading.Channels;
using AAReborn.AssetLoading;
using AAReborn.Storage;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Rendering.Creator;

internal sealed partial class CreatorThumbnailWorker
{
    private const int PendingWriteLimit = 8;
    private readonly CreatorThumbnailStore _store = new(CreatorThumbnailCache.Recipe);

    private readonly Channel<CacheWrite> _writes = Channel.CreateBounded<CacheWrite>(new BoundedChannelOptions(PendingWriteLimit)
    {
        SingleReader = true
    });

    private void QueueCacheWrite(QueuedRequest request, string? path, Image image)
    {
        if (request.DiskGeneration < 0 || request.DiskGeneration != DiskCache.Generation || _writes.Reader.Count >= PendingWriteLimit)
            return;

        // The UI and writer dispose their images independently.
        var copy = (Image)image.Duplicate();

        if (!_writes.Writer.TryWrite(new CacheWrite(path ?? _store.FilePath(request.Request.CacheKey), copy, request.DiskGeneration)))
            copy.Dispose();
    }

    private async Task WriteCache()
    {
        await foreach (CacheWrite write in _writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            using Image image = write.Image;

            try
            {
                if (write.DiskGeneration == DiskCache.Generation)
                    _store.Write(write.Path, image, write.DiskGeneration);
            }
            catch (Exception error)
            {
                Assets.Log?.Warn($"Could not save creator thumbnail cache: {error.Message}");
            }
        }
    }

    private void ReadCache()
    {
        Assets.BackgroundReadScope? assets = null;
        var loadedAssetRevision = 0;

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
                        return;

                    assetRevision = _assetRevision;
                    _requests.TryDequeue(out request);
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

                    string? path = null;

                    if (request.DiskGeneration >= 0 && request.DiskGeneration == DiskCache.Generation)
                    {
                        path = _store.FilePath(request.Request.CacheKey);
                        image = CreatorThumbnailStore.Read(path);
                    }

                    if (image is not null)
                    {
                        PublishImage(request, image);
                        image = null;

                        continue;
                    }

                    if (!request.Request.IsSwatch)
                    {
                        QueueRender(request);

                        continue;
                    }

                    assets ??= new Assets.BackgroundReadScope(_source, true);
                    image = CreatorThumbnailSwatch.Read(request.Request);

                    if (!IsCurrentRequest(request))
                        continue;

                    QueueCacheWrite(request, path, image);
                    PublishImage(request, image);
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
        }
        finally
        {
            assets?.Dispose();
        }
    }

    private readonly record struct CacheWrite(string Path, Image Image, int DiskGeneration);
}