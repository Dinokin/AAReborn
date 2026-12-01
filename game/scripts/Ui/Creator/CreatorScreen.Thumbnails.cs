using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int NearbyThumbnailScreens = 1;
    private const int MaximumThumbnailUploadsPerFrame = 8;
    private const int MaximumPropertyScrollPages = 64;
    private const int PropertyScrollRestoreFrames = 2;
    private const int MinimumThumbnailDimension = 2;
    private sealed record CatalogThumbnail(
        Button Button,
        string CatalogField,
        CreatorCatalog.Choice Choice,
        int Gender,
        ScrollContainer Scroll)
    {
        private string? _cacheKey;

        internal int PatternSlot
        {
            get; init;
        }

        internal string CacheKey
        {
            get
            {
                if (_cacheKey is not null)
                    return _cacheKey;

                string? fileIdentity = Choice.EmbeddedTexture is { } embedded
                    ? $"{Choice.FileName}/{CreatorAssetDependency.Hash(embedded.Bytes)}" : Choice.FileName;

                return _cacheKey = CreatorThumbnailCache.Key(
                    CatalogField,
                    Choice.Id,
                    Gender,
                    fileIdentity,
                    PatternSlot);
            }
        }
    }
    private readonly record struct ScrollBounds(Rect2 Visible, Rect2 Nearby, float CenterY);
    private readonly record struct ThumbnailPriority(CatalogThumbnail Thumbnail, bool Visible, bool Nearby, float Distance);
    private readonly List<CatalogThumbnail> _catalogThumbnails = [];
    private readonly HashSet<ScrollContainer> _catalogScrolls = [];
    private readonly HashSet<Button> _thumbnailButtons = [];
    private readonly HashSet<ScrollContainer> _thumbnailScrolls = [];
    private Dictionary<(string Kind, string Pack, string Member), string> _thumbnailChecksums = [];
    private sealed record PropertyScrollState(int Outer, Dictionary<string, int> Catalogs);
    private readonly Dictionary<string, PropertyScrollState> _propertyScrollStates = [];
    private string? _builtPropertyPage;
    private bool _restoringPropertyScroll;

    private void ClearCatalogThumbnails()
    {
        _thumbnailGeneration++;
        _thumbnailWorker?.ReplaceRequests([]);
        _catalogThumbnails.Clear();
        _catalogScrolls.Clear();

    }

    private void ReleaseThumbnailResources()
    {
        _thumbnailWorker?.ReleaseCreatorResources();
        _thumbnailWorker = null;
        ClearCatalogThumbnails();
        _thumbnailCache.ClearMemory();
        _thumbnailChecksums.Clear();
    }

    private void ScheduleCatalogThumbnails()
    {
        // Throttle to the next frame, not to the end of a scrollbar drag.
        _catalogThumbnailsPending = true;
    }

    private void RegisterCatalogThumbnail(CatalogThumbnail registration)
    {
        var button = registration.Button;
        var scroll = registration.Scroll;
        _catalogThumbnails.Add(registration);
        if (_thumbnailButtons.Add(button))
        {
            button.TreeExiting += () =>
            {
                _thumbnailButtons.Remove(button);
                _catalogThumbnails.RemoveAll(
                    thumbnail => thumbnail.Button == button);
            };
        }
        if (_thumbnailCache.ReadMemory(registration.CacheKey, _thumbnailChecksums) is { } resident)
        {
            button.Icon = resident;
            button.Text = "";
        }
        _catalogScrolls.Add(scroll);
        if (_thumbnailScrolls.Add(scroll))
        {
            scroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
            scroll.TreeExiting += () =>
            {
                _thumbnailScrolls.Remove(scroll);
                _catalogScrolls.Remove(scroll);
                _catalogThumbnails.RemoveAll(
                    thumbnail => ReferenceEquals(thumbnail.Scroll, scroll));
            };
        }

        ScheduleCatalogThumbnails();
    }

    private static bool ThumbnailAlive(CatalogThumbnail thumbnail)
    {
        return IsInstanceValid(thumbnail.Button) && !thumbnail.Button.IsQueuedForDeletion() &&
            IsInstanceValid(thumbnail.Scroll) && !thumbnail.Scroll.IsQueuedForDeletion();
    }

    private void QueueVisibleCatalogThumbnails()
    {
        var requests = new List<CreatorThumbnailRequest>();
        var scale = GetWindow().GetFinalTransform().Scale;
        float pixelScale = Mathf.Min(scale.X, scale.Y);
        float pixelDimension = ThumbnailRenderSize.X * pixelScale;
        int roundedDimension = Mathf.RoundToInt(pixelDimension);
        int dimension = Mathf.Max(MinimumThumbnailDimension, roundedDimension);
        var renderSize = new Vector2I(dimension, dimension);
        // Cache reads cover the whole catalog; only missing previews need visibility checks.
        foreach (var thumbnail in _catalogThumbnails)
        {
            if (!ThumbnailAlive(thumbnail))
            {
                continue;
            }

            if (thumbnail.Button.Icon is null && _thumbnailCache.ReadMemory(thumbnail.CacheKey, _thumbnailChecksums) is { } resident)
            {
                thumbnail.Button.Icon = resident;
                thumbnail.Button.Text = "";
            }
        }

        var boundsByScroll = new Dictionary<ScrollContainer, ScrollBounds>();
        var pending = _catalogThumbnails.Where(NeedsThumbnail).Select(ThumbnailOrder)
            .OrderByDescending(priority => priority.Visible)
            .ThenByDescending(priority => priority.Nearby)
            .ThenBy(priority => priority.Distance)
            .DistinctBy(priority => priority.Thumbnail.CacheKey);
        foreach (var priority in pending)
        {
            var thumbnail = priority.Thumbnail;
            ulong buttonInstanceId = thumbnail.Button.GetInstanceId();
            var request = new CreatorThumbnailRequest(
                thumbnail.CacheKey,
                thumbnail.CatalogField,
                thumbnail.Choice.Id,
                thumbnail.Gender,
                thumbnail.Choice.FileName,
                _thumbnailGeneration,
                renderSize)
            {
                PatternSlot = thumbnail.PatternSlot,
                EmbeddedTexture = thumbnail.Choice.EmbeddedTexture,
                GenerateIfMissing = priority.Nearby,
                ButtonInstanceId = buttonInstanceId
            };
            requests.Add(request);
        }

        if (requests.Count > 0)
        {
            _thumbnailWorker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);
        }

        _thumbnailWorker?.ReplaceRequests(requests);

        ScrollBounds Bounds(ScrollContainer container)
        {
            if (boundsByScroll.TryGetValue(container, out var bounds))
                return bounds;

            var rect = container.GetGlobalRect();
            float margin = container.Size.Y * NearbyThumbnailScreens;
            bounds = new(rect, rect.GrowIndividual(0, margin, 0, margin), rect.GetCenter().Y);
            boundsByScroll.Add(container, bounds);

            return bounds;
        }

        ThumbnailPriority ThumbnailOrder(CatalogThumbnail thumbnail)
        {
            var scroll = Bounds(thumbnail.Scroll);
            var buttonBounds = thumbnail.Button.GetGlobalRect();
            float distance = Math.Abs(buttonBounds.GetCenter().Y - scroll.CenterY);
            if (!thumbnail.Button.IsVisibleInTree())
                return new(thumbnail, false, false, distance);

            bool visible = scroll.Visible.Intersects(buttonBounds);
            bool nearby = scroll.Nearby.Intersects(buttonBounds);
            if (nearby && (_creatorPopover is null || !_creatorPopover.IsAncestorOf(thumbnail.Button)))
            {
                var property = Bounds(_propertyScroll);
                visible &= property.Visible.Intersects(buttonBounds);
                nearby = property.Nearby.Intersects(buttonBounds);
            }

            return new(thumbnail, visible, nearby, distance);
        }

        static bool NeedsThumbnail(CatalogThumbnail thumbnail)
        {
            return ThumbnailAlive(thumbnail) && thumbnail.Button.Icon is null;
        }
    }

    private bool ReadCatalogThumbnail()
    {
        if (_thumbnailWorker?.TakeResult() is not { } thumbnailResult)
        {
            return false;
        }

        using var image = thumbnailResult.Image;
        var request = thumbnailResult.Request;
        if (request.Generation != _thumbnailGeneration)
        {
            return true;
        }

        if (thumbnailResult.Error is { } error)
        {
            string message = $"Could not generate creator thumbnail {request.CatalogField}/{request.ChoiceId}: {error}";
            GD.PushWarning(message);

            return true;
        }

        foreach (var dependency in thumbnailResult.Dependencies)
        {
            _thumbnailChecksums[(dependency.Kind, dependency.Pack, dependency.Member)] = dependency.Checksum;
        }

        var texture = ImageTexture.CreateFromImage(image!);
        _thumbnailCache.Remember(request.CacheKey, texture, thumbnailResult.Dependencies);
        foreach (var thumbnail in _catalogThumbnails)
        {
            if (thumbnail.CacheKey == request.CacheKey && ThumbnailAlive(thumbnail))
            {
                thumbnail.Button.Icon = texture;
                thumbnail.Button.Text = "";
            }
        }

        return true;
    }

    private void ResetPropertyScroll()
    {
        _propertyScrollStates.Clear();
        _builtPropertyPage = null;
        _restoringPropertyScroll = false;
    }

    private void SavePropertyScroll()
    {
        if (_builtPropertyPage is null || _restoringPropertyScroll)
        {
            return;
        }

        string page = _builtPropertyPage;
        int outer = _propertyScroll.ScrollVertical;
        var catalogs = _catalogScrolls.ToDictionary(
            scroll => scroll.Name.ToString(),
            scroll => scroll.ScrollVertical);
        _propertyScrollStates[page] = new(outer, catalogs);
        // Searching can create many distinct pages; keep the browsing history bounded.
        while (_propertyScrollStates.Count > MaximumPropertyScrollPages)
        {
            string oldestPageKey = _propertyScrollStates.Keys.First();
            _propertyScrollStates.Remove(oldestPageKey);
        }
    }

    private async void RestorePropertyScroll()
    {
        string section = Section == CreatorSection.None ? "" : Section.ToString();
        string page = $"{Document.Gender}/{_category}/{section}" +
            (_category == CreatorCategory.Hair && Section == CreatorSection.Style ? $"/{_hairPartIndex}/{_hairSearch}" : "") +
            (_category == CreatorCategory.Clothing ? $"/{_useCase}" : "");
        _builtPropertyPage = page;
        var scrollState = _propertyScrollStates.GetValueOrDefault(page) ?? new PropertyScrollState(0, []);
        _restoringPropertyScroll = true;
        int generation = _thumbnailGeneration;
        for (int frame = 0; frame < PropertyScrollRestoreFrames; frame++)
        {
            GodotObject sceneTree = GetTree();
            await ToSignal(sceneTree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree() || generation != _thumbnailGeneration)
            {
                return;
            }

            _propertyScroll.ScrollVertical = scrollState.Outer;
            foreach (var scroll in _catalogScrolls)
            {
                var catalogs = scrollState.Catalogs;
                string name = scroll.Name.ToString();
                scroll.ScrollVertical = catalogs.GetValueOrDefault(name);
            }
        }
        _restoringPropertyScroll = false;
        ScheduleCatalogThumbnails();
    }

}
