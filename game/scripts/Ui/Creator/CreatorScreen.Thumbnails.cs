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
        string CatalogField,
        int ChoiceId,
        int Gender,
        ScrollContainer Scroll,
        int UseCase,
        string? FileName)
    {
        internal int PatternSlot
        {
            get; init;
        }

        internal int RenderKind
        {
            get
            {
                return CatalogField switch
                {
                    "outfit" => (int)CatalogThumbnailKind.Outfit,
                    "irisShape" or "eyeTexture" or "eyeHighlight" => (int)CatalogThumbnailKind.Eye,
                    "eyebrow" => (int)CatalogThumbnailKind.Eyebrow,
                    _ => ReadHairKind(CatalogField)
                };
            }
        }

        private static int ReadHairKind(string catalogField)
        {
            if (!catalogField.StartsWith("hair", StringComparison.Ordinal))
            {
                return (int)CatalogThumbnailKind.General;
            }

            string suffix = catalogField[HairFieldPrefixLength..];

            return int.Parse(suffix);
        }

        internal string CacheKey
        {
            get
            {
                return CreatorThumbnailCache.Key(
                    CatalogField,
                    ChoiceId,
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
        if (_thumbnailDelay < 0 || _thumbnailDelay > 0)
        {
            _thumbnailDelay = 0;
        }
    }

    private void RegisterCatalogThumbnail(
        Button button,
        string catalogField,
        int choiceId,
        int gender,
        ScrollContainer scroll,
        int useCase = 0,
        string? fileName = null,
        int patternSlot = 0)
    {
        var registration = new CatalogThumbnail(
            button,
            catalogField,
            choiceId,
            gender,
            scroll,
            useCase,
            fileName)
        {
            PatternSlot = patternSlot
        };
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

    private bool ThumbnailNear(CatalogThumbnail thumbnail, int screens)
    {
        if (!ThumbnailAlive(thumbnail) || !thumbnail.Button.IsVisibleInTree())
        {
            return false;
        }

        var scrollBounds = thumbnail.Scroll.GetGlobalRect();
        float scrollTop = thumbnail.Scroll.Size.Y * screens;
        float scrollBottom = thumbnail.Scroll.Size.Y * screens;
        var nearbyScrollBounds = scrollBounds.GrowIndividual(
            0,
            scrollTop,
            0,
            scrollBottom);
        var buttonBounds = thumbnail.Button.GetGlobalRect();
        if (!nearbyScrollBounds.Intersects(buttonBounds))
        {
            return false;
        }
        if (_creatorPopover is not null && _creatorPopover.IsAncestorOf(thumbnail.Button))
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
        var currentButtonBounds = thumbnail.Button.GetGlobalRect();

        return nearbyPropertyBounds.Intersects(currentButtonBounds);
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

        foreach (var thumbnail in _catalogThumbnails.Where(
            thumbnail => ThumbnailAlive(thumbnail) && thumbnail.Button.Icon is null)
            .OrderByDescending(
                thumbnail => ThumbnailNear(thumbnail, 0))
            .ThenByDescending(
                thumbnail => ThumbnailNear(thumbnail, NearbyThumbnailScreens))
            .ThenBy(
                thumbnail =>
                {
                    float verticalDistance = thumbnail.Button.GetGlobalRect().GetCenter().Y - thumbnail.Scroll.GetGlobalRect().GetCenter().Y;

                    return Math.Abs(verticalDistance);
                }))
        {
            bool generateIfMissing = ThumbnailNear(thumbnail, NearbyThumbnailScreens);
            ulong buttonInstanceId = thumbnail.Button.GetInstanceId();
            var request = new CreatorThumbnailRequest(
                thumbnail.CacheKey,
                thumbnail.CatalogField,
                thumbnail.ChoiceId,
                thumbnail.Gender,
                thumbnail.UseCase,
                thumbnail.FileName,
                thumbnail.RenderKind,
                _thumbnailGeneration,
                renderSize)
            {
                PatternSlot = thumbnail.PatternSlot,
                GenerateIfMissing = generateIfMissing,
                ButtonInstanceId = buttonInstanceId
            };
            requests.Add(request);
        }

        if (requests.Count > 0)
        {
            _thumbnailWorker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);
        }

        var distinctRequests = requests.DistinctBy(
            request => request.CacheKey);
        _thumbnailWorker?.ReplaceRequests(distinctRequests);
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
            if (thumbnail.CatalogField == request.CatalogField && thumbnail.ChoiceId == request.ChoiceId && thumbnail.Gender == request.Gender &&
                thumbnail.FileName == request.FileName && thumbnail.PatternSlot == request.PatternSlot &&
                ThumbnailAlive(thumbnail))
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
            global::System.Collections.Generic.Dictionary<string, global::CreatorScreen.PropertyScrollState> scrollStates = _propertyScrollStates;
            string oldestPageKey = _propertyScrollStates.Keys.First();
            scrollStates.Remove(oldestPageKey);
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
            global::Godot.GodotObject sceneTree = GetTree();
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
