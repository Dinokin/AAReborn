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
    private const int OutfitRows = 2;
    private const int OutfitHeight = (PanelHeight - 82) / OutfitRows;
    private const int PatternRows = 3;
    private const int PatternHeight = 145;
    private const int MaxTiles = Columns * (PatternRows + 1);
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

    private void BuildTiles(ScrollContainer scroll, Control grid, IReadOnlyList<WardrobePatterns.Choice>? patterns = null, bool skirt = false)
    {
        grid.MouseFilter = MouseFilterEnum.Pass;
        bool outfits = patterns is null;
        int stride = outfits ? (ColumnWidth + 6) / Columns : 144;
        int height = outfits ? OutfitHeight : PatternHeight;
        int visibleRows = outfits ? OutfitRows : PatternRows;
        int count = patterns?.Count ?? _catalog.Count;
        int rows = (count + Columns - 1) / Columns;
        int firstRow = -1;
        string field = outfits ? OutfitField : skirt ? SkirtField : LiningField;
        grid.CustomMinimumSize = new Vector2(Columns * stride - 6, rows * height);
        var choices = new ButtonGroup();
        int tiles = Math.Min(count, Columns * (visibleRows + 1));
        int selected = -1;

        if (outfits)
        {
            selected = _catalog.FindIndex(style => style.Id == CurrentOutfit.Style);
        }
        else
        {
            int pattern = CurrentOutfit.Pattern(skirt).Id;

            for (var index = 0; index < count; index++)
            {
                if (patterns![index].Id == pattern)
                {
                    selected = index;

                    break;
                }
            }
        }

        for (var index = 0; index < tiles; index++)
        {
            int tile = index;
            Button button = Command(grid, $"Tile{tile}", "", new Rect2(index % Columns * stride, 0, stride - 8, height - 8));
            button.MouseFilter = MouseFilterEnum.Pass;
            button.ExpandIcon = true;
            button.IconAlignment = HorizontalAlignment.Center;
            button.VerticalIconAlignment = VerticalAlignment.Top;
            button.AddThemeConstantOverride("icon_max_width", outfits ? stride - 12 : 102);
            button.ToggleMode = true;
            button.ButtonGroup = choices;
            button.Pressed += () => SelectTile(tile);
        }

        int row = Math.Clamp(selected / Columns, 0, Math.Max(0, rows - visibleRows));
        VScrollBar bar = scroll.GetVScrollBar();
        bar.ValueChanged += Display;
        grid.TreeExiting += DisconnectScroll;
        Display(row * height);
        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, row * height);

        void DisconnectScroll()
        {
            bar.ValueChanged -= Display;
        }

        void Display(double offset)
        {
            int first = (int)offset / height;

            if (first == firstRow)
                return;

            firstRow = first;
            _requests.Clear();
            _pending.Clear();

            for (var tile = 0; tile < tiles; tile++)
            {
                Button button = grid.GetChild<Button>(tile);
                int index = first * Columns + tile;
                button.Visible = index < count;

                if (!button.Visible)
                    continue;

                int id = patterns is null ? _catalog[index].Id : patterns[index].Id;
                button.Position = new Vector2(button.Position.X, index / Columns * height);
                button.Text = outfits ? $"{id:D2}" : id == 0 ? W("plain", "Plain") : patterns![index].Label;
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
            selected = firstRow * Columns + tile;

            if (patterns is null)
            {
                OriginalWardrobeCatalog.Style style = _catalog[selected];

                if (style.Id == CurrentOutfit.Style)
                    return;

                CurrentOutfit = CurrentOutfit.SelectStyle(style);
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
                Dismiss();
            }

            SelectionChanged?.Invoke();
        }
    }
}