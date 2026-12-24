using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private const int Columns = 3;
    private const int OutfitRows = 4;
    private const int PatternRows = 3;
    private const int TileWidth = 138;
    private const int TileHeight = 134;
    private const int MaxTiles = Columns * (OutfitRows + 1);
    private const int ThumbnailSize = 160;
    private const string OutfitField = "outfit";
    private const string SkirtField = "skirtPattern";
    private const string LiningField = "underwearPattern";
    private const int UploadLimit = 8;
    private readonly Dictionary<string, Button> _pending = new(MaxTiles);
    private readonly List<CreatorThumbnailRequest> _requests = new(MaxTiles);
    private int _generation;
    private Vector2I _renderSize;
    private CreatorThumbnailWorker? _worker;

    internal CreatorThumbnailCache Thumbnails { get; init; } = null!;

    private void ClearThumbnails()
    {
        _generation++;
        _worker?.ReplaceRequests([]);
        _pending.Clear();
        _requests.Clear();
        SetProcess(false);
    }

    private void RequestThumbnail(Button button, string field, int id)
    {
        int slot = field == OutfitField ? 0 : CurrentOutfit.Style;
        string key = CreatorThumbnailCache.Key(field, new CreatorCatalog.Choice(id, ""), _gender, slot);
        button.Icon = Thumbnails.ReadMemory(key);

        if (button.Icon is not null)
            return;

        if (_requests.Count == 0)
        {
            Vector2 scale = GetWindow().GetFinalTransform().Scale;
            int pixels = Math.Max(2, Mathf.RoundToInt(ThumbnailSize * Math.Min(scale.X, scale.Y)));
            _renderSize = new Vector2I(pixels, pixels);
        }

        _pending.Add(key, button);

        _requests.Add(new CreatorThumbnailRequest(key, field, id, _gender, null, _generation, _renderSize)
        {
            PatternSlot = slot,
            ButtonInstanceId = button.GetInstanceId()
        });
    }

    private void SubmitThumbnails()
    {
        if (_requests.Count > 0)
            _worker ??= CreatorThumbnailWorker.ForInstallation(Assets.Instance);

        _worker?.ReplaceRequests(_requests);
        SetProcess(_requests.Count > 0);
    }

    public override void _Process(double delta)
    {
        for (var upload = 0; upload < UploadLimit && _worker?.TakeResult() is { } result; upload++)
        {
            using Image? image = result.Image;
            CreatorThumbnailRequest request = result.Request;

            if (request.Generation != _generation || !_pending.Remove(request.CacheKey, out Button? button) || image is null)
                continue;

            var texture = ImageTexture.CreateFromImage(image);
            Thumbnails.Remember(request.CacheKey, texture);
            button.Icon = texture;
        }

        if (_pending.Count == 0)
            SetProcess(false);
    }

    private void BuildTiles(IReadOnlyList<WardrobePatterns.Choice>? patterns = null, Button? adjust = null)
    {
        bool outfits = patterns is null;
        int visibleRows = outfits ? OutfitRows : PatternRows;
        int count = patterns?.Count ?? _catalog.Count;
        int rows = (count + Columns - 1) / Columns;
        int selected = -1;
        bool skirt = _skirt;
        string field = outfits ? OutfitField : skirt ? SkirtField : LiningField;
        Label? missing = null;

        if (patterns is null)
        {
            selected = _catalog.FindIndex(style => style.Id == CurrentOutfit.Style);
        }
        else
        {
            int id = CurrentOutfit.Pattern(skirt).Id;

            for (var index = 0; index < count; index++)
            {
                if (patterns[index].Id == id)
                {
                    selected = index;

                    break;
                }
            }

            adjust!.Disabled = selected <= 0;

            if (selected < 0)
                missing = Caption(_content, W("missing", "Unavailable"), new Rect2(22, 490, 180, 40), 14);
        }

        var scroll = new ScrollContainer
        {
            Name = "Scroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        VScrollBar bar = scroll.GetVScrollBar();
        bar.CustomMinimumSize = new Vector2(10, 0);
        bar.AddThemeStyleboxOverride("scroll", Box(new Color("a8c7e6"), 5));
        bar.AddThemeStyleboxOverride("grabber", Box(new Color("387cca"), 5));
        Place(_content, scroll, new Rect2(14, outfits ? 11 : 68, 424, visibleRows * TileHeight));

        var grid = new Control
        {
            Name = "Tiles",
            MouseFilter = MouseFilterEnum.Pass,
            CustomMinimumSize = new Vector2(Columns * TileWidth, rows * TileHeight)
        };

        scroll.AddChild(grid);
        var choices = new ButtonGroup();
        int tiles = Math.Min(count, Columns * (visibleRows + 1));
        int first = -1;
        StyleBoxFlat highlight = Box(new Color("c5e3ff"), 13, Gold);
        const int border = 3;
        highlight.SetBorderWidthAll(border);
        StyleBoxFlat hover = Box(Primary.Lightened(.75f), 13);
        StyleBoxFlat tileStyle = Box(new Color("ffffff91"), 13);
        tileStyle.ContentMarginTop = hover.ContentMarginTop = border;
        tileStyle.ContentMarginBottom = hover.ContentMarginBottom = border;
        var bounds = new Rect2(0, 0, TileWidth - 8, TileHeight - 8);
        Label? check = null;

        for (var index = 0; index < tiles; index++)
        {
            int tile = index;
            Button button = Command(grid, $"Tile{tile}", "", bounds);
            button.MouseFilter = MouseFilterEnum.Pass;
            button.ExpandIcon = true;
            button.IconAlignment = HorizontalAlignment.Center;
            button.VerticalIconAlignment = outfits ? VerticalAlignment.Center : VerticalAlignment.Top;
            button.AddThemeConstantOverride("icon_max_width", outfits ? 120 : 96);
            button.AddThemeStyleboxOverride("normal", tileStyle);
            button.AddThemeStyleboxOverride("hover", hover);
            Highlight(button, highlight);
            button.ToggleMode = true;
            button.ButtonGroup = choices;
            button.Pressed += () => SelectTile(tile);

            if (outfits)
                Caption(button, "", new Rect2(10, 98, 48, 22), 13).AddThemeColorOverride("font_color", Muted);
        }

        if (outfits)
        {
            check = Caption(grid, "✓", new Rect2(0, 0, 21, 21), 14);
            check.HorizontalAlignment = HorizontalAlignment.Center;
            check.AddThemeStyleboxOverride("normal", Box(Primary, 11));
            check.AddThemeColorOverride("font_color", Colors.White);
            ShowSelection();
        }

        int start = Math.Clamp(selected / Columns, 0, Math.Max(0, rows - visibleRows)) * TileHeight;
        bar.ValueChanged += Display;
        grid.TreeExiting += DisconnectScroll;
        Display(start);
        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, start);

        void DisconnectScroll()
        {
            bar.ValueChanged -= Display;
        }

        void ShowSelection()
        {
            check!.Visible = selected >= 0;
            check.Position = new Vector2(selected % Columns * TileWidth + 101, selected / Columns * TileHeight + 8);
        }

        void Display(double offset)
        {
            int startIndex = (int)offset / TileHeight * Columns;

            if (first == startIndex)
                return;

            first = startIndex;
            _requests.Clear();
            _pending.Clear();

            for (var tile = 0; tile < tiles; tile++)
            {
                Button button = grid.GetChild<Button>(tile);
                int index = first + tile;
                button.Visible = index < count;

                if (!button.Visible)
                    continue;

                int id = patterns is null ? _catalog[index].Id : patterns[index].Id;
                button.Position = new Vector2(index % Columns * TileWidth, index / Columns * TileHeight);

                if (outfits)
                    button.GetChild<Label>(0).Text = button.AccessibilityName = $"{id:D2}";
                else
                    button.Text = id == 0 ? W("plain", "Plain") : patterns![index].Label;

                button.ButtonPressed = index == selected;

                if (outfits || id != 0)
                    RequestThumbnail(button, field, id);
                else
                    button.Icon = null;
            }

            SubmitThumbnails();
        }

        void SelectTile(int tile)
        {
            selected = first + tile;

            if (patterns is null)
            {
                OriginalWardrobeCatalog.Style style = _catalog[selected];

                if (style.Id == CurrentOutfit.Style)
                    return;

                CurrentOutfit = CurrentOutfit.SelectStyle(style);
                ShowSelection();
                _outdoor = false;
                RefreshOutfit(keepGrid: true);
            }
            else
            {
                CurrentOutfit = CurrentOutfit.WithPattern(skirt, CurrentOutfit.Pattern(skirt) with
                {
                    Id = patterns[selected].Id
                });

                _preview.OutfitPartChanged((int)(skirt ? GarmentPart.Skirt : GarmentPart.Underwear));
                adjust!.Disabled = selected == 0;

                missing?.Hide();
            }

            SelectionChanged?.Invoke();
        }
    }
}