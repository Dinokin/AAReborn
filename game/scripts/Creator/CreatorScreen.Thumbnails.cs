using Godot;

public partial class CreatorScreen
{
    private enum CatalogThumbnailKind
    {
        General = -1,
        Outfit = -2,
        Eye = -3,
        Eyebrow = -4,
    }

    private const int HairFieldPrefixLength = 4;
    private const int NearbyThumbnailScreens = 1;
    private const int RetainedThumbnailScreens = 2;
    private const int MaximumPropertyScrollPages = 64;
    private const int PropertyScrollRestoreFrames = 2;
    private sealed record CatalogThumbnail(
        Button Button,
        string Field,
        int Id,
        int Gender,
        ScrollContainer Scroll,
        int UseCase,
        string? FileName)
    {
        internal int Kind
        {
            get
            {
                return Field switch
                {
                    "outfit" => (int)CatalogThumbnailKind.Outfit,
                    "irisShape" or "eyeTexture" or "eyeHighlight" => (int)CatalogThumbnailKind.Eye,
                    "eyebrow" => (int)CatalogThumbnailKind.Eyebrow,
                    _ => ReadHairKind(Field)
                };
            }
        }

        private static int ReadHairKind(string field)
        {
            if (!field.StartsWith("hair", StringComparison.Ordinal))
            {
                return (int)CatalogThumbnailKind.General;
            }

            string suffix = field[HairFieldPrefixLength..];

            return int.Parse(suffix);
        }

        internal string Key
        {
            get
            {
                return CreatorThumbnailCache.Key(
                    Field,
                    Id,
                    Gender,
                    UseCase,
                    FileName);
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
        int useCase = 0,
        string? fileName = null)
    {
        var item = new CatalogThumbnail(
            button,
            field,
            id,
            gender,
            scroll,
            useCase,
            fileName);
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
        if (!IsInstanceValid(item.Button) || item.Button.IsQueuedForDeletion() ||
            !IsInstanceValid(item.Scroll) || !item.Button.IsVisibleInTree())
        {
            return false;
        }

        var scrollBounds = item.Scroll.GetGlobalRect();
        float scrollTop = item.Scroll.Size.Y * screens;
        float scrollBottom = item.Scroll.Size.Y * screens;
        var nearbyScrollBounds = scrollBounds.GrowIndividual(
            0,
            scrollTop,
            0,
            scrollBottom);
        var buttonBounds = item.Button.GetGlobalRect();
        if (!nearbyScrollBounds.Intersects(buttonBounds))
        {
            return false;
        }

        var propertyBounds = _propertyScroll.GetGlobalRect();
        float propertyTop = _propertyScroll.Size.Y * screens;
        float propertyBottom = _propertyScroll.Size.Y * screens;
        var nearbyPropertyBounds = propertyBounds.GrowIndividual(
            0,
            propertyTop,
            0,
            propertyBottom);
        var currentButtonBounds = item.Button.GetGlobalRect();

        return nearbyPropertyBounds.Intersects(currentButtonBounds);
    }

    private void QueueVisibleCatalogThumbnails()
    {
        _catalogThumbnailQueue.Clear();
        // Visible entries first, then one screen ahead and behind. Keep two screens
        // resident on either side so reversing direction does not flicker or reread disk.
        foreach (var item in _catalogThumbnails)
        {
            if (!ThumbnailNear(item, RetainedThumbnailScreens) && IsInstanceValid(item.Button))
            {
                item.Button.Icon = null;
            }
        }

        foreach (var item in _catalogThumbnails.Where(
            item => item.Button.Icon is null && ThumbnailNear(item, NearbyThumbnailScreens))
            .OrderBy(
                item => ThumbnailNear(item, 0) ? 0 : 1)
            .ThenBy(
                item =>
                {
                    float computedValue14 = item.Button.GetGlobalRect().GetCenter().Y - item.Scroll.GetGlobalRect().GetCenter().Y;

                    return Math.Abs(computedValue14);
                }))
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
                if (request.Generation != _thumbnailGeneration || !ThumbnailNear(item, NearbyThumbnailScreens) || item.Button.Icon is not null)
                {
                    continue;
                }

                try
                {
                    // Yield between entries, including disk hits: large catalogs never load in one UI callback.
                    global::Godot.GodotObject computedSource4 = GetTree();
                    await ToSignal(computedSource4, SceneTree.SignalName.ProcessFrame);
                    if (!IsInstanceValid(this) || !IsInsideTree())
                    {
                        return;
                    }

                    if (request.Generation != _thumbnailGeneration || !ThumbnailNear(item, NearbyThumbnailScreens) || item.Button.Icon is not null)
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
                            item.UseCase,
                            item.FileName);
                        global::CharacterPreview receiverThumbnailPreview = _thumbnailPreview;
                        global::RosterMember computedMember9 = document.ToMember();
                        global::CharacterCard computedSelected = new(computedMember9, "", 0);
                        receiverThumbnailPreview.Display(computedSelected, thumbnailKind: item.Kind);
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

                    if (request.Generation == _thumbnailGeneration && ThumbnailNear(item, RetainedThumbnailScreens))
                    {
                        item.Button.Icon = texture;
                        item.Button.Text = "";
                    }
                }
                catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
                {
                    string computedMessage = $"Could not generate creator thumbnail {item.Field}/{item.Id}: {error.Message}";
                    GD.PushWarning(computedMessage);
                }
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            string computedMessage2 = $"Could not generate creator catalog thumbnail: {error.Message}";
            GD.PushWarning(computedMessage2);
        }
        finally
        {
            _thumbnailBusy = false;
        }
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

        var states = _propertyScrollStates;
        string page = _builtPropertyPage;
        int outer = _propertyScroll.ScrollVertical;
        var catalogs = _catalogScrolls.ToDictionary(
            scroll => scroll.Name.ToString(),
            scroll => scroll.ScrollVertical);
        states[page] = new(outer, catalogs);
        // Searching can create many distinct pages; keep the browsing history bounded.
        while (_propertyScrollStates.Count > MaximumPropertyScrollPages)
        {
            global::System.Collections.Generic.Dictionary<string, global::CreatorScreen.PropertyScrollState> receiverPropertyScrollStates = _propertyScrollStates;
            string computedKey = _propertyScrollStates.Keys.First();
            receiverPropertyScrollStates.Remove(computedKey);
        }
    }

    private async void RestorePropertyScroll()
    {
        string section = Section == CreatorSection.None ? "" : Section.ToString();
        string page = $"{Document.Gender}/{_category}/{section}" +
            (_category == CreatorCategory.Hair && Section == CreatorSection.Style ? $"/{_hairKind}/{_hairSearch}" : "") +
            (_category == CreatorCategory.Clothing ? $"/{_useCase}" : "");
        _builtPropertyPage = page;
        var state = _propertyScrollStates.GetValueOrDefault(page) ?? new PropertyScrollState(0, []);
        _restoringPropertyScroll = true;
        int generation = _thumbnailGeneration;
        for (int frame = 0; frame < PropertyScrollRestoreFrames; frame++)
        {
            global::Godot.GodotObject computedSource5 = GetTree();
            await ToSignal(computedSource5, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree() || generation != _thumbnailGeneration)
            {
                return;
            }

            _propertyScroll.ScrollVertical = state.Outer;
            foreach (var scroll in _catalogScrolls)
            {
                var catalogs = state.Catalogs;
                string name = scroll.Name.ToString();
                scroll.ScrollVertical = catalogs.GetValueOrDefault(name);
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
