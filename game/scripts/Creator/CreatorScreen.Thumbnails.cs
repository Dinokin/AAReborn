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
    private const int MaximumThumbnailUploadsPerFrame = 8;
    private const int MaximumPropertyScrollPages = 64;
    private const int PropertyScrollRestoreFrames = 2;
    private const int MinimumThumbnailDimension = 2;
    private sealed record CatalogThumbnail(
        Button Button,
        string Field,
        int Id,
        int Gender,
        ScrollContainer Scroll,
        int UseCase,
        string? FileName)
    {
        internal int PatternSlot
        {
            get; init;
        }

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
                    FileName,
                    PatternSlot);
            }
        }
    }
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
        string? fileName = null,
        int patternSlot = 0)
    {
        var item = new CatalogThumbnail(
            button,
            field,
            id,
            gender,
            scroll,
            useCase,
            fileName)
        {
            PatternSlot = patternSlot
        };
        _catalogThumbnails.Add(item);
        if (_thumbnailButtons.Add(button))
        {
            button.TreeExiting += () =>
            {
                _thumbnailButtons.Remove(button);
                _catalogThumbnails.RemoveAll(
                    thumbnail => thumbnail.Button == button);
            };
        }
        if (_thumbnailCache.ReadMemory(item.Key, _thumbnailChecksums) is { } resident)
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

    private bool ThumbnailNear(CatalogThumbnail item, int screens)
    {
        if (!ThumbnailAlive(item) || !item.Button.IsVisibleInTree())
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
        if (_creatorPopover is not null && _creatorPopover.IsAncestorOf(item.Button))
        {
            return true;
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

    private static bool ThumbnailAlive(CatalogThumbnail item)
    {
        return IsInstanceValid(item.Button) && !item.Button.IsQueuedForDeletion() &&
            IsInstanceValid(item.Scroll) && !item.Scroll.IsQueuedForDeletion();
    }

    private void QueueVisibleCatalogThumbnails()
    {
        var requests = new List<CreatorThumbnailRequest>();
        var scale = GetWindow().GetFinalTransform().Scale;
        float pixelScale = Mathf.Min(scale.X, scale.Y);
        float pixelDimension = ThumbnailRenderSize.X * pixelScale;
        int roundedDimension = Mathf.RoundToInt(pixelDimension);
        int dimension = Mathf.Max(MinimumThumbnailDimension, roundedDimension);
        var size = new Vector2I(dimension, dimension);
        // Cache reads cover the whole catalog; only missing previews need visibility checks.
        foreach (var item in _catalogThumbnails)
        {
            if (!ThumbnailAlive(item))
            {
                continue;
            }

            if (item.Button.Icon is null && _thumbnailCache.ReadMemory(item.Key, _thumbnailChecksums) is { } resident)
            {
                item.Button.Icon = resident;
                item.Button.Text = "";
            }
        }

        foreach (var item in _catalogThumbnails.Where(
            item => ThumbnailAlive(item) && item.Button.Icon is null)
            .OrderByDescending(
                item => ThumbnailNear(item, 0))
            .ThenByDescending(
                item => ThumbnailNear(item, NearbyThumbnailScreens))
            .ThenBy(
                item =>
                {
                    float computedValue14 = item.Button.GetGlobalRect().GetCenter().Y - item.Scroll.GetGlobalRect().GetCenter().Y;

                    return Math.Abs(computedValue14);
                }))
        {
            bool generateIfMissing = ThumbnailNear(item, NearbyThumbnailScreens);
            ulong targetId = item.Button.GetInstanceId();
            var request = new CreatorThumbnailRequest(
                item.Key,
                item.Field,
                item.Id,
                item.Gender,
                item.UseCase,
                item.FileName,
                item.Kind,
                _thumbnailGeneration,
                size)
            {
                PatternSlot = item.PatternSlot,
                GenerateIfMissing = generateIfMissing,
                TargetId = targetId
            };
            requests.Add(request);
        }

        if (requests.Count > 0)
        {
            _thumbnailWorker ??= Assets.Instance.CreatorThumbnails;
        }

        var distinctRequests = requests.DistinctBy(
            request => request.Key);
        _thumbnailWorker?.ReplaceRequests(distinctRequests);
    }

    private bool ReadCatalogThumbnail()
    {
        if (_thumbnailWorker?.TakeResult() is not { } result)
        {
            return false;
        }

        using var image = result.Image;
        var request = result.Request;
        if (request.Generation != _thumbnailGeneration)
        {
            return true;
        }

        if (result.Error is { } error)
        {
            string message = $"Could not generate creator thumbnail {request.Field}/{request.Id}: {error}";
            GD.PushWarning(message);

            return true;
        }

        foreach (var dependency in result.Dependencies)
        {
            _thumbnailChecksums[(dependency.Kind, dependency.Pack, dependency.Member)] = dependency.Checksum;
        }

        var texture = ImageTexture.CreateFromImage(image!);
        _thumbnailCache.Remember(request.Key, texture, result.Dependencies);
        foreach (var item in _catalogThumbnails)
        {
            if (item.Field == request.Field && item.Id == request.Id && item.Gender == request.Gender &&
                item.FileName == request.FileName && item.PatternSlot == request.PatternSlot &&
                ThumbnailAlive(item))
            {
                item.Button.Icon = texture;
                item.Button.Text = "";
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

}
