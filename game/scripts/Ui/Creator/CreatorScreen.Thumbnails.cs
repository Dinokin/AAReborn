using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int NearbyThumbnailScreens = 1;
    private const int MaximumThumbnailUploadsPerFrame = 8;
    private const int MaximumPropertyScrollPages = 64;
    private const int PropertyScrollRestoreFrames = 2;
    private const int MinimumThumbnailDimension = 2;
    private readonly HashSet<ScrollContainer> _catalogScrolls = [];
    private readonly List<CatalogThumbnail> _catalogThumbnails = [];
    private readonly List<ThumbnailPriority> _pendingThumbnails = [];
    private readonly Dictionary<string, PropertyScrollState> _propertyScrollStates = [];
    private readonly HashSet<Button> _thumbnailButtons = [];
    private readonly Dictionary<(string Kind, string Pack, string Member), string> _thumbnailChecksums = [];
    private readonly HashSet<ScrollContainer> _thumbnailScrolls = [];
    private string? _builtPropertyPage;
    private bool _restoringPropertyScroll;

    private void ClearCatalogThumbnails()
    {
        _thumbnailGeneration++;
        _thumbnailWorker?.ReplaceRequests([]);
        _catalogThumbnails.Clear();
        _pendingThumbnails.Clear();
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
        Button button = registration.Button;
        ScrollContainer scroll = registration.Scroll;
        _catalogThumbnails.Add(registration);

        if (_thumbnailButtons.Add(button))
            button.TreeExiting += () =>
            {
                _thumbnailButtons.Remove(button);
                _catalogThumbnails.RemoveAll(thumbnail => thumbnail.Button == button);
            };

        _catalogScrolls.Add(scroll);

        if (_thumbnailScrolls.Add(scroll))
        {
            VScrollBar scrollbar = scroll.GetVScrollBar();
            scrollbar.ValueChanged += _ => ScheduleCatalogThumbnails();
            scrollbar.Changed += ScheduleCatalogThumbnails;
            scroll.Resized += ScheduleCatalogThumbnails;
            scroll.VisibilityChanged += ScheduleCatalogThumbnails;

            scroll.TreeExiting += () =>
            {
                _thumbnailScrolls.Remove(scroll);
                _catalogScrolls.Remove(scroll);
                _catalogThumbnails.RemoveAll(thumbnail => ReferenceEquals(thumbnail.Scroll, scroll));
            };
        }

        ScheduleCatalogThumbnails();
    }

    private static bool ThumbnailAlive(CatalogThumbnail thumbnail) => IsInstanceValid(thumbnail.Button) && !thumbnail.Button.IsQueuedForDeletion() && IsInstanceValid(thumbnail.Scroll) && !thumbnail.Scroll.IsQueuedForDeletion();

    private void QueueVisibleCatalogThumbnails()
    {
        Vector2 scale = GetWindow().GetFinalTransform().Scale;
        float pixelScale = Mathf.Min(scale.X, scale.Y);
        float pixelDimension = ThumbnailRenderSize.X * pixelScale;
        int roundedDimension = Mathf.RoundToInt(pixelDimension);
        int dimension = Mathf.Max(MinimumThumbnailDimension, roundedDimension);
        var renderSize = new Vector2I(dimension, dimension);
        _pendingThumbnails.Clear();
        var boundsByScroll = new Dictionary<ScrollContainer, ScrollBounds>();

        foreach (CatalogThumbnail thumbnail in _catalogThumbnails)
        {
            if (!ThumbnailAlive(thumbnail))
                continue;

            ScrollBounds scroll = Bounds(thumbnail.Scroll);
            Rect2 buttonBounds = thumbnail.Button.GetGlobalRect();
            bool nearby = thumbnail.Button.IsVisibleInTree() && scroll.Nearby.Intersects(buttonBounds);
            bool visible = scroll.Visible.Intersects(buttonBounds);

            if (nearby && thumbnail.Scroll != _propertyScroll && (_creatorPopover is null || !_creatorPopover.IsAncestorOf(thumbnail.Button)))
            {
                ScrollBounds property = Bounds(_propertyScroll);
                visible &= property.Visible.Intersects(buttonBounds);
                nearby = property.Nearby.Intersects(buttonBounds);
            }

            if (!nearby)
            {
                if (thumbnail.Button.Icon is not null)
                    thumbnail.Button.Icon = null;

                continue;
            }

            if (thumbnail.PendingCaption != TileCaption.None)
                AddTileCaption(thumbnail);

            if (thumbnail.Button.Icon is not null)
                continue;

            if (_thumbnailCache.ReadMemory(thumbnail.CacheKey, _thumbnailChecksums) is { } resident)
                thumbnail.Display(resident);
            else
                _pendingThumbnails.Add(new ThumbnailPriority(thumbnail, visible, Math.Abs(buttonBounds.GetCenter().Y - scroll.CenterY)));
        }

        var requests = new List<CreatorThumbnailRequest>(_pendingThumbnails.Count);
        var requestedKeys = new HashSet<string>();

        foreach (ThumbnailPriority priority in _pendingThumbnails.OrderByDescending(priority => priority.Visible).ThenBy(priority => priority.Distance))
        {
            CatalogThumbnail thumbnail = priority.Thumbnail;

            if (!requestedKeys.Add(thumbnail.CacheKey))
                continue;

            ulong buttonInstanceId = thumbnail.Button.GetInstanceId();
            var request = new CreatorThumbnailRequest(thumbnail.CacheKey, thumbnail.CatalogField, thumbnail.Choice.Id, thumbnail.Gender, thumbnail.Choice.FileName, _thumbnailGeneration, renderSize) { PatternSlot = thumbnail.PatternSlot, FaceSlot = thumbnail.Choice.FaceSlot, EmbeddedTexture = thumbnail.Choice.EmbeddedTexture, TanMasks = thumbnail.Choice.TanMasks, ButtonInstanceId = buttonInstanceId };
            requests.Add(request);
        }

        if (requests.Count > 0)
            _thumbnailWorker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);

        _thumbnailWorker?.ReplaceRequests(requests);

        ScrollBounds Bounds(ScrollContainer container)
        {
            if (boundsByScroll.TryGetValue(container, out ScrollBounds bounds))
                return bounds;

            Rect2 rect = container.GetGlobalRect();
            float margin = container.Size.Y * NearbyThumbnailScreens;
            bounds = new ScrollBounds(rect, rect.GrowIndividual(0, margin, 0, margin), rect.GetCenter().Y);
            boundsByScroll.Add(container, bounds);

            return bounds;
        }
    }

    private bool ReadCatalogThumbnail()
    {
        if (_thumbnailWorker?.TakeResult() is not { } thumbnailResult)
            return false;

        using Image? image = thumbnailResult.Image;
        CreatorThumbnailRequest request = thumbnailResult.Request;

        if (request.Generation != _thumbnailGeneration)
            return true;

        if (thumbnailResult.Error is { } error)
        {
            var message = $"Could not generate creator thumbnail {request.CatalogField}/{request.ChoiceId}: {error}";
            GD.PushWarning(message);

            return true;
        }

        foreach (CreatorAssetDependency dependency in thumbnailResult.Dependencies)
            _thumbnailChecksums[(dependency.Kind, dependency.Pack, dependency.Member)] = dependency.Checksum;

        var texture = ImageTexture.CreateFromImage(image!);
        _thumbnailCache.Remember(request.CacheKey, texture, thumbnailResult.Dependencies);

        foreach (ThumbnailPriority priority in _pendingThumbnails)
        {
            CatalogThumbnail thumbnail = priority.Thumbnail;

            if (thumbnail.CacheKey == request.CacheKey && ThumbnailAlive(thumbnail))
                thumbnail.Display(texture);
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
            return;

        string page = _builtPropertyPage;
        int outer = _propertyScroll.ScrollVertical;
        var catalogs = _catalogScrolls.ToDictionary(scroll => scroll.Name.ToString(), scroll => scroll.ScrollVertical);
        _propertyScrollStates[page] = new PropertyScrollState(outer, catalogs);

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
        string page = $"{Document.Gender}/{_category}/{section}" + (_category == CreatorCategory.Hair && Section == CreatorSection.Style ? $"/{_hairPartIndex}" : "") + (_category == CreatorCategory.Clothing ? $"/{_useCase}" : "");
        _builtPropertyPage = page;
        PropertyScrollState scrollState = _propertyScrollStates.GetValueOrDefault(page) ?? new PropertyScrollState(0, []);
        _restoringPropertyScroll = true;
        int generation = _thumbnailGeneration;

        for (var frame = 0; frame < PropertyScrollRestoreFrames; frame++)
        {
            GodotObject sceneTree = GetTree();
            await ToSignal(sceneTree, SceneTree.SignalName.ProcessFrame);

            if (!IsInstanceValid(this) || !IsInsideTree() || generation != _thumbnailGeneration)
                return;

            _propertyScroll.ScrollVertical = scrollState.Outer;

            foreach (ScrollContainer scroll in _catalogScrolls)
            {
                Dictionary<string, int> catalogs = scrollState.Catalogs;
                var name = scroll.Name.ToString();
                scroll.ScrollVertical = catalogs.GetValueOrDefault(name);
            }
        }

        _restoringPropertyScroll = false;
        ScheduleCatalogThumbnails();
    }

    private sealed record CatalogThumbnail(Button Button, string CatalogField, CreatorCatalog.Choice Choice, int Gender, ScrollContainer Scroll)
    {
        private string? _cacheKey;

        internal int PatternSlot { get; init; }

        internal string CacheKey => _cacheKey ??= CreatorThumbnailCache.Key(CatalogField, Choice, Gender, PatternSlot);

        internal bool KeepCaption { get; init; }
        internal TileCaption PendingCaption { get; set; }

        internal void Display(Texture2D texture)
        {
            Button.Icon = texture;

            if (!KeepCaption)
                Button.Text = "";
        }
    }

    private readonly record struct ScrollBounds(Rect2 Visible, Rect2 Nearby, float CenterY);
    private readonly record struct ThumbnailPriority(CatalogThumbnail Thumbnail, bool Visible, float Distance);
    private sealed record PropertyScrollState(int Outer, Dictionary<string, int> Catalogs);
}