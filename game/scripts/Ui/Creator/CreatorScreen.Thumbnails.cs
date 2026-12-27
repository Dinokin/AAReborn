using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Rendering.Creator;
using AAReborn.Rendering.Creator.Thumbnails;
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
    private readonly Dictionary<ScrollContainer, ScrollBounds> _thumbnailBounds = [];
    private readonly HashSet<Button> _thumbnailButtons = [];
    private readonly Dictionary<string, CatalogThumbnail> _thumbnailRecipients = [];
    private readonly List<CreatorThumbnailRequest> _thumbnailRequests = [];
    private readonly HashSet<ScrollContainer> _thumbnailScrolls = [];
    private string? _builtPropertyPage;
    private bool _restoringPropertyScroll;

    private void ClearCatalogThumbnails()
    {
        _thumbnailGeneration++;
        _thumbnailWorker?.ReplaceRequests([]);
        _catalogThumbnails.Clear();
        _pendingThumbnails.Clear();
        _thumbnailRequests.Clear();
        _thumbnailRecipients.Clear();
        _thumbnailBounds.Clear();
        _catalogScrolls.Clear();
    }

    private void ReleaseThumbnailResources()
    {
        _thumbnailWorker?.ReleaseCreatorResources();
        _thumbnailWorker = null;
        ClearCatalogThumbnails();
        _thumbnailCache.ClearMemory();
    }

    private void ScheduleCatalogThumbnails()
    {
        // Throttle to the next frame, not to the end of a scrollbar drag.
        _catalogThumbnailsPending = true;
    }

    private void RegisterCatalogThumbnail(CatalogThumbnail registration)
    {
        _catalogThumbnails.Add(registration);

        if (registration.Grid is null && _thumbnailButtons.Add(registration.Button))
            WatchThumbnailButton(registration.Button);

        _catalogScrolls.Add(registration.Scroll);

        if (_thumbnailScrolls.Add(registration.Scroll))
            WatchThumbnailScroll(registration.Scroll);

        ScheduleCatalogThumbnails();
    }

    private void WatchThumbnailButton(Button button)
    {
        button.TreeExiting += RemoveThumbnail;

        void RemoveThumbnail()
        {
            _thumbnailButtons.Remove(button);
            _catalogThumbnails.RemoveAll(thumbnail => thumbnail.Button == button);
        }
    }

    private void WatchThumbnailScroll(ScrollContainer scroll)
    {
        VScrollBar scrollbar = scroll.GetVScrollBar();
        scrollbar.ValueChanged += _ => ScheduleCatalogThumbnails();
        scrollbar.Changed += ScheduleCatalogThumbnails;
        scroll.Resized += ScheduleCatalogThumbnails;
        scroll.VisibilityChanged += ScheduleCatalogThumbnails;
        scroll.TreeExiting += RemoveScroll;

        void RemoveScroll()
        {
            _thumbnailScrolls.Remove(scroll);
            _catalogScrolls.Remove(scroll);
            _catalogThumbnails.RemoveAll(thumbnail => ReferenceEquals(thumbnail.Scroll, scroll));
        }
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
        _thumbnailBounds.Clear();
        _thumbnailRecipients.Clear();

        foreach (CatalogThumbnail thumbnail in _catalogThumbnails)
        {
            if (!ThumbnailAlive(thumbnail))
                continue;

            ScrollBounds scroll = Bounds(thumbnail);
            bool shown = thumbnail.Grid is null ? thumbnail.Button.IsVisibleInTree() : scroll.GridVisible;
            Rect2 buttonBounds = scroll.GridArea is { } area && thumbnail.Grid is { } grid ? new Rect2(area.Position.X, area.Position.Y + thumbnail.GridRow * grid.RowHeight, area.Size.X, grid.RowHeight - CatalogGridSeparation) : thumbnail.Button.GetGlobalRect();

            if (!shown || !scroll.Nearby.Intersects(buttonBounds))
            {
                thumbnail.ClearIcon();

                continue;
            }

            if (thumbnail.PendingCaption != TileCaption.None)
                AddTileCaption(thumbnail);

            if (thumbnail.HasIcon)
                continue;

            if (_thumbnailCache.ReadMemory(thumbnail.CacheKey) is { } resident)
                thumbnail.Display(resident);
            else
                _pendingThumbnails.Add(new ThumbnailPriority(thumbnail, scroll.Visible.Intersects(buttonBounds), Math.Abs(buttonBounds.GetCenter().Y - scroll.CenterY), _pendingThumbnails.Count));
        }

        _pendingThumbnails.Sort(ComparePriority);
        var count = 0;
        var changed = false;

        foreach (ThumbnailPriority priority in _pendingThumbnails)
        {
            CatalogThumbnail thumbnail = priority.Thumbnail;
            thumbnail.Next = _thumbnailRecipients.GetValueOrDefault(thumbnail.CacheKey);
            _thumbnailRecipients[thumbnail.CacheKey] = thumbnail;

            if (thumbnail.Next is not null)
                continue;

            ulong buttonInstanceId = thumbnail.Button.GetInstanceId();

            if (count < _thumbnailRequests.Count)
            {
                CreatorThumbnailRequest previous = _thumbnailRequests[count];

                if (previous.CacheKey == thumbnail.CacheKey && previous.Generation == _thumbnailGeneration && previous.RenderSize == renderSize && previous.ButtonInstanceId == buttonInstanceId)
                {
                    count++;

                    continue;
                }
            }

            var request = new CreatorThumbnailRequest(thumbnail.CacheKey, thumbnail.CatalogField, thumbnail.Choice.Id, thumbnail.Gender, thumbnail.Choice.FileName, _thumbnailGeneration, renderSize)
            {
                PatternSlot = thumbnail.PatternSlot,
                FaceSlot = thumbnail.Choice.FaceSlot,
                EmbeddedTexture = thumbnail.Choice.EmbeddedTexture,
                TanMasks = thumbnail.Choice.TanMasks,
                ButtonInstanceId = buttonInstanceId
            };

            changed = true;

            if (count == _thumbnailRequests.Count)
                _thumbnailRequests.Add(request);
            else
                _thumbnailRequests[count] = request;

            count++;
        }

        if (!changed && count == _thumbnailRequests.Count)
            return;

        _thumbnailRequests.RemoveRange(count, _thumbnailRequests.Count - count);

        if (count > 0)
            _thumbnailWorker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);

        _thumbnailWorker?.ReplaceRequests(_thumbnailRequests);

        static int ComparePriority(ThumbnailPriority left, ThumbnailPriority right)
        {
            int visible = right.Visible.CompareTo(left.Visible);

            if (visible != 0)
                return visible;

            int distance = left.Distance.CompareTo(right.Distance);

            return distance != 0 ? distance : left.Order.CompareTo(right.Order);
        }

        ScrollBounds Bounds(CatalogThumbnail thumbnail)
        {
            ScrollContainer container = thumbnail.Scroll;

            if (_thumbnailBounds.TryGetValue(container, out ScrollBounds bounds))
                return bounds;

            Rect2 rect = container.GetGlobalRect();
            float margin = container.Size.Y * NearbyThumbnailScreens;
            bounds = new ScrollBounds(rect, rect.GrowIndividual(0, margin, 0, margin), rect.GetCenter().Y);

            if (thumbnail.Grid is { } grid)
            {
                Rect2 area = grid.Container.GetGlobalRect();
                bounds.GridVisible = grid.Container.IsVisibleInTree();

                // A theme or long label can push tiles past the regular row or column bounds.
                if (area.Position.X >= rect.Position.X && area.End.X <= rect.End.X && grid.Container.GetCombinedMinimumSize().Y == grid.Rows * grid.RowHeight - CatalogGridSeparation)
                    bounds.GridArea = area;
            }

            _thumbnailBounds.Add(container, bounds);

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
            _thumbnailRequests.Clear();
            var message = $"Could not generate creator thumbnail {request.CatalogField}/{request.ChoiceId}: {error}";
            Assets.Log?.Warn(message);

            return true;
        }

        var texture = ImageTexture.CreateFromImage(image!);
        _thumbnailCache.Remember(request.CacheKey, texture);

        _thumbnailRecipients.Remove(request.CacheKey, out CatalogThumbnail? thumbnail);

        while (thumbnail is not null)
        {
            if (ThumbnailAlive(thumbnail))
                thumbnail.Display(texture);

            CatalogThumbnail? next = thumbnail.Next;
            thumbnail.Next = null;
            thumbnail = next;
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

        internal CatalogThumbnail? Next { get; set; }
        internal int PatternSlot { get; init; }

        internal string CacheKey => _cacheKey ??= CreatorThumbnailCache.Key(CatalogField, Choice, Gender, PatternSlot);

        internal CatalogGrid? Grid { get; init; }
        internal int GridRow { get; set; }
        internal bool HasIcon { get; private set; }
        internal bool KeepCaption { get; init; }
        internal TileCaption PendingCaption { get; set; }

        internal void ClearIcon()
        {
            if (!HasIcon)
                return;

            HasIcon = false;
            Button.Icon = null;
        }

        internal void Display(Texture2D texture)
        {
            HasIcon = true;
            Button.Icon = texture;

            if (!KeepCaption)
                Button.Text = "";
        }
    }

    private record struct ScrollBounds(Rect2 Visible, Rect2 Nearby, float CenterY)
    {
        internal Rect2? GridArea;
        internal bool GridVisible;
    }

    private readonly record struct ThumbnailPriority(CatalogThumbnail Thumbnail, bool Visible, float Distance, int Order);
    private sealed record PropertyScrollState(int Outer, Dictionary<string, int> Catalogs);
}