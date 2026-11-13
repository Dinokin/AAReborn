using Godot;

public partial class CreatorScreen
{
    private sealed record CatalogThumbnail(
        Button Button,
        string Field,
        int Id,
        int Gender,
        ScrollContainer Scroll,
        int UseCase)
    {
        internal int Kind
        {
            get
            {
                return Field switch
                {
                    "outfit" => -2,
                    "irisShape" or "eyeTexture" or "eyeHighlight" => -3,
                    "eyebrow" => -4,
                    _ => Field.StartsWith("hair", StringComparison.Ordinal) ? int.Parse(Field[4..]) : -1
                };
            }
        }

        internal string Key
        {
            get
            {
                return CreatorThumbnailCache.Key(
                    Field,
                    Id,
                    Gender,
                    UseCase);
            }
        }
    }
    private readonly List<CatalogThumbnail> _catalogThumbnails = [];
    private readonly Queue<(CatalogThumbnail Item, int Generation)> _catalogThumbnailQueue = [];
    private readonly HashSet<ScrollContainer> _catalogScrolls = [];
    private Dictionary<(string Kind, string Pack, string Member), string> _thumbnailChecksums = [];
    private sealed record PropertyScrollState(int Outer, Dictionary<string, int> Catalogs);
    private readonly Dictionary<string, PropertyScrollState> _propertyScrollStates = [];
    private string? _builtPropertyPage;
    private bool _restoringPropertyScroll;

    private void ClearCatalogThumbnails()
    {
        _thumbnailGeneration++;
        _catalogThumbnailQueue.Clear();
        _catalogThumbnails.Clear();
        _catalogScrolls.Clear();

    }

    private void ScheduleCatalogThumbnails()
    {
        // Throttle to the next frame, not to the end of a scrollbar drag.
        if (_thumbnailDelay < 0 || _thumbnailDelay > 0)
        {
            _thumbnailDelay = 0;
        }
    }

    private void RegisterCatalogThumbnail(
        Button button,
        string field,
        int id,
        int gender,
        ScrollContainer scroll,
        int useCase = 0)
    {
        var item = new CatalogThumbnail(
            button,
            field,
            id,
            gender,
            scroll,
            useCase);
        _catalogThumbnails.Add(item);
        if (_thumbnailCache.ReadMemory(item.Key, _thumbnailChecksums) is { } resident)
        {
            button.Icon = resident;
            button.Text = "";
        }
        if (_catalogScrolls.Add(scroll))
        {
            scroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        }

        ScheduleCatalogThumbnails();
    }

    private bool ThumbnailNear(CatalogThumbnail item, int screens)
    {
        return IsInstanceValid(item.Button) &&
        !item.Button.IsQueuedForDeletion() && IsInstanceValid(item.Scroll) && item.Button.IsVisibleInTree() &&
        item.Scroll.GetGlobalRect()
            .GrowIndividual(
                0,
                item.Scroll.Size.Y * screens,
                0,
                item.Scroll.Size.Y * screens)
            .Intersects(item.Button.GetGlobalRect()) &&
        _propertyScroll.GetGlobalRect()
            .GrowIndividual(
                0,
                _propertyScroll.Size.Y * screens,
                0,
                _propertyScroll.Size.Y * screens)
            .Intersects(item.Button.GetGlobalRect());
    }

    private void QueueVisibleCatalogThumbnails()
    {
        _catalogThumbnailQueue.Clear();
        // Visible entries first, then one screen ahead and behind. Keep two screens
        // resident on either side so reversing direction does not flicker or reread disk.
        foreach (var item in _catalogThumbnails)
        {
            if (!ThumbnailNear(item, 2) && IsInstanceValid(item.Button))
            {
                item.Button.Icon = null;
            }
        }

        foreach (var item in _catalogThumbnails.Where(
            item => item.Button.Icon is null && ThumbnailNear(item, 1))
            .OrderBy(
                item => ThumbnailNear(item, 0) ? 0 : 1)
            .ThenBy(
                item => Math.Abs(item.Button.GetGlobalRect().GetCenter().Y - item.Scroll.GetGlobalRect().GetCenter().Y)))
        {
            _catalogThumbnailQueue.Enqueue((item, _thumbnailGeneration));
        }

        GenerateCatalogThumbnails();
    }

    private async void GenerateCatalogThumbnails()
    {
        if (_thumbnailBusy)
        {
            return;
        }

        _thumbnailBusy = true;
        try
        {
            while (IsInsideTree() && _catalogThumbnailQueue.TryDequeue(out var request))
            {
                var item = request.Item;
                if (request.Generation != _thumbnailGeneration || !ThumbnailNear(item, 1) || item.Button.Icon is not null)
                {
                    continue;
                }

                try
                {
                    // Yield between entries, including disk hits: large catalogs never load in one UI callback.
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (!IsInstanceValid(this) || !IsInsideTree())
                    {
                        return;
                    }

                    if (request.Generation != _thumbnailGeneration || !ThumbnailNear(item, 1) || item.Button.Icon is not null)
                    {
                        continue;
                    }

                    if (_thumbnailCache.Read(item.Key, _thumbnailChecksums) is { } cached)
                    {
                        item.Button.Icon = cached;
                        item.Button.Text = "";
                        continue;
                    }
                    CreatorAssetDependency[] dependencies;
                    using (var capture = Assets.Instance.CaptureCreatorDependencies())
                    {
                        var document = CreatorThumbnailCache.Neutral(
                            item.Field,
                            item.Id,
                            item.Gender,
                            item.UseCase);
                        _thumbnailPreview.Display(new(document.ToMember(), "", 0), thumbnailKind: item.Kind);
                        dependencies = capture.Dependencies;
                    }
                    _thumbnailPreview.FreezeAnimation();
                    _thumbnailPreview.FrameCatalogThumbnail(item.Kind);
                    _thumbnailPreview.RenderOnce();
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (!IsInstanceValid(this) || !IsInsideTree())
                    {
                        return;
                    }

                    _thumbnailPreview.RenderOnce();
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (!IsInstanceValid(this) || !IsInsideTree())
                    {
                        return;
                    }

                    if (!_thumbnailPreview.PreviewAvailable)
                    {
                        continue;
                    }

                    using var image = _thumbnailPreview.Capture();
                    var texture = _thumbnailCache.Store(item.Key, image, dependencies);
                    foreach (var dependency in dependencies)
                    {
                        _thumbnailChecksums[(dependency.Kind, dependency.Pack, dependency.Member)] = dependency.Checksum;
                    }

                    if (request.Generation == _thumbnailGeneration && ThumbnailNear(item, 2))
                    {
                        item.Button.Icon = texture;
                        item.Button.Text = "";
                    }
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
                {
                    GD.PushWarning($"Could not generate creator thumbnail {item.Field}/{item.Id}: {error.Message}");
                }
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            GD.PushWarning($"Could not generate creator catalog thumbnail: {error.Message}");
        }
        finally { _thumbnailBusy = false; }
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

        _propertyScrollStates[_builtPropertyPage] = new(
            _propertyScroll.ScrollVertical,
            _catalogScrolls.ToDictionary(
                scroll => scroll.Name.ToString(),
                scroll => scroll.ScrollVertical));
        // Searching can create many distinct pages; keep the browsing history bounded.
        while (_propertyScrollStates.Count > 64)
        {
            _propertyScrollStates.Remove(_propertyScrollStates.Keys.First());
        }
    }

    private async void RestorePropertyScroll()
    {
        string page = $"{Document.Gender}/{_category}/{Section}" +
            (_category == "Hair" && Section == "Style" ? $"/{_hairKind}/{_hairSearch}" : "") +
            (_category == "Clothing" ? $"/{_useCase}" : "");
        _builtPropertyPage = page;
        var state = _propertyScrollStates.GetValueOrDefault(page) ?? new PropertyScrollState(0, []);
        _restoringPropertyScroll = true;
        int generation = _thumbnailGeneration;
        for (int frame = 0; frame < 2; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree() || generation != _thumbnailGeneration)
            {
                return;
            }

            _propertyScroll.ScrollVertical = state.Outer;
            foreach (var scroll in _catalogScrolls)
            {
                scroll.ScrollVertical = state.Catalogs.GetValueOrDefault(scroll.Name.ToString());
            }
        }
        _restoringPropertyScroll = false;
        ScheduleCatalogThumbnails();
    }

    private void PreserveCatalogSelection(Action change)
    {
        // Selecting an item updates the existing grid. Dependent outfit controls
        // are refreshed separately, leaving its textures, queue and scroll intact.
        change();
    }
}
