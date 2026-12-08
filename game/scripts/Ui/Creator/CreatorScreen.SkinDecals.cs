using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const float DefaultDecalWidth = 0.12f;
    private const int FullPercent = 100;
    private const int HalfTurnDegrees = 180;
    private sealed class DecalGroup
    {
        internal bool Folded { get; set; }
        internal bool Visible { get; set; } = true;
    }

    private readonly ConditionalWeakTable<SkinDecal, DecalGroup> _decalGroups = new();
    private Label _decalPlacementHint = null!;
    private Button? _decalPlacement;
    private Action<SkinDecal>? _syncDecalTransform;
    private int _placingDecal = -1;

    private void StopDecalPlacement()
    {
        _preview.EditSkinDecal(null);
        _syncDecalTransform = null;
        _placingDecal = -1;
        _preview.MouseDefaultCursorShape = CursorShape.Arrow;
        _decalPlacementHint.Hide();
        if (_decalPlacement is { } previous)
        {
            previous.SetPressedNoSignal(false);
            previous.Text = "Place on skin";
            _decalPlacement = null;
        }
    }

    private void PlaceSkinDecal(SkinDecal decal)
    {
        if (_placingDecal < 0)
            return;

        var current = Document.Decals[_placingDecal];
        _history.BeginGesture();
        SetSkinDecal(Document, _placingDecal, decal);
        if (decal.Size != current.Size || decal.Rotation != current.Rotation)
            _syncDecalTransform?.Invoke(decal);
        if (_refreshDelay >= 0)
        {
            _refreshDelay = 0;
            return;
        }

        RefreshPreviewAppearance();
        _renderedDocument!.Appearance = Document.Appearance;
    }

    private CharacterAppearanceSettings? VisibleSkinDecals(CharacterAppearanceSettings? appearance)
    {
        if (appearance is null || appearance.Decals.IsEmpty)
            return appearance;

        var layers = appearance.Decals;
        ImmutableArray<SkinDecal>.Builder? visible = null;
        for (int index = 0; index < layers.Length; index++)
        {
            if (_decalGroups.TryGetValue(layers[index], out var group) && !group.Visible)
            {
                if (visible is null)
                {
                    visible = ImmutableArray.CreateBuilder<SkinDecal>(layers.Length - 1);
                    visible.AddRange(layers.AsSpan(0, index));
                }
            }
            else
            {
                visible?.Add(layers[index]);
            }
        }

        return visible is null ? appearance : appearance with { Decals = visible.DrainToImmutable() };
    }

    private void UpdateSkinDecal(int index, SkinDecal decal, bool rebuild = false)
    {
        if (decal == Document.Decals[index])
            return;

        Change(document => SetSkinDecal(document, index, decal), rebuild);
        if (_placingDecal == index)
            _preview.EditSkinDecal(decal);
    }

    private void SetSkinDecal(CreatorDocument document, int index, SkinDecal decal)
    {
        var layers = document.Decals;
        if (_decalGroups.TryGetValue(layers[index], out var state))
            _decalGroups.Add(decal, state);
        document.Decals = layers.SetItem(index, decal);
    }

    private void BuildSkinDecals()
    {
        _properties.AddChild(new HSeparator());
        var add = new Button { Text = "Add decal", Name = "AddDecal", CustomMinimumSize = new(0, CreatorControlHeight) };
        _properties.AddChild(add);
        add.Pressed += () => OpenSkinDecalBrowser(add, null, Add);
        var decals = Document.Decals;
        for (int index = 0; index < decals.Length; index++)
            BuildSkinDecalGroup(index, decals[index]);

        void Add(string source)
        {
            var decal = new SkinDecal(source, SkinDecalRegion.Body, new Vector2(0.5f, 0.5f), DefaultDecalWidth, 0, Colors.White);
            int index = Document.Decals.Length;
            Change(document => document.Decals = document.Decals.Add(decal), true);
            var place = _properties.GetNode<Button>($"SkinDecal{index}/Fields/Place");
            place.ButtonPressed = true;
            RevealCatalogSelection(_propertyScroll, place, false);
        }
    }

    private void BuildSkinDecalGroup(int index, SkinDecal decal)
    {
        var state = _decalGroups.GetOrCreateValue(decal);
        var group = new FoldableContainer { Name = $"SkinDecal{index}", Title = $"Decal {index + 1}", Folded = state.Folded };
        _properties.AddChild(group);
        var fields = new VBoxContainer { Name = "Fields" };
        fields.AddThemeConstantOverride("separation", PropertiesSeparation);
        group.AddChild(fields);
        var visible = new CheckButton { Text = "Show in preview", ButtonPressed = state.Visible, AccessibilityName = $"Show decal {index + 1} in preview" };
        fields.AddChild(visible);
        var image = new Button
        {
            TooltipText = decal.Source,
            AccessibilityName = $"Change image for decal {index + 1}",
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Left,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new(0, LargeSelectionHeight),
            ToggleMode = true
        };
        fields.AddChild(image);
        var caption = Text(image, Path.GetFileNameWithoutExtension(decal.Source));
        caption.MouseFilter = MouseFilterEnum.Ignore;
        caption.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        caption.OffsetLeft = LargeSelectionHeight;
        caption.OffsetRight = -CatalogSelectionPadding;
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        image.AddThemeConstantOverride("icon_max_width", LargeMiniatureSize);
        RegisterDecalThumbnail(image, decal.Source, _propertyScroll);
        image.Pressed += () => OpenSkinDecalBrowser(image, decal.Source, Replace);
        var place = new Button
        {
            Name = "Place",
            Text = "Place on skin",
            ToggleMode = true,
            TooltipText = "Click skin to place. Drag the center or arrows to move, the ring to rotate, or the square to resize. Hold Shift for finer control.",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        fields.AddChild(place);
        var activeStyle = Box(Accent);
        place.AddThemeStyleboxOverride("pressed", activeStyle);
        place.AddThemeStyleboxOverride("hover_pressed", activeStyle);
        place.AddThemeColorOverride("font_pressed_color", InkOnAccent);
        place.AddThemeColorOverride("font_hover_pressed_color", InkOnAccent);
        place.Disabled = !state.Visible;
        visible.Toggled += SetPreviewVisible;
        group.FoldingChanged += Fold;
        var syncSize = AddSlider("Size", new(1, FullPercent), decal.Size * FullPercent, Resize);
        var syncRotation = AddSlider("Rotation", new(-HalfTurnDegrees, HalfTurnDegrees), decal.Rotation, Rotate);
        place.Toggled += TogglePlacement;
        var original = new CheckButton { Text = "Use image colors", ButtonPressed = !decal.UseTint };
        fields.AddChild(original);
        original.Toggled += OriginalColors;
        ColorControl("Decal color", decal.Tint.ToArgb32(), Tint, fields);
        AddSlider("Opacity", new(0, FullPercent), decal.Tint.A * FullPercent, Fade);
        var actions = new HBoxContainer();
        fields.AddChild(actions);
        AddAction("Move back", index == 0, () => Reorder(-1));
        AddAction("Move forward", index == Document.Decals.Length - 1, () => Reorder(1));
        AddAction("Remove", false, Remove);

        void Replace(string source)
        {
            UpdateSkinDecal(index, Document.Decals[index] with { Source = source }, true);
        }

        void SetPreviewVisible(bool show)
        {
            state.Visible = show;
            place.Disabled = !show;
            if (!show && _placingDecal == index)
                StopDecalPlacement();
            _preview.UpdateAppearance(VisibleSkinDecals(Document.Appearance));
        }

        void TogglePlacement(bool enabled)
        {
            StopDecalPlacement();
            if (!enabled)
                return;

            _decalPlacement = place;
            _placingDecal = index;
            place.Text = "Finish placement";
            place.SetPressedNoSignal(true);
            _syncDecalTransform = SyncTransform;
            _preview.EditSkinDecal(Document.Decals[index]);
            _preview.MouseDefaultCursorShape = CursorShape.Cross;
            _decalPlacementHint.Text = OS.HasFeature("android")
                ? $"Placing decal {index + 1} · Drag on skin"
                : $"Placing decal {index + 1} · Drag on skin · Shift for precision";
            _decalPlacementHint.Show();
        }

        void SyncTransform(SkinDecal edited)
        {
            syncSize(edited.Size * FullPercent);
            syncRotation(edited.Rotation);
        }

        void Fold(bool folded)
        {
            state.Folded = folded;
            if (folded && _placingDecal == index)
                StopDecalPlacement();
        }

        void Resize(float percent)
        {
            UpdateSkinDecal(index, Document.Decals[index] with { Size = percent / FullPercent });
        }

        void Rotate(float degrees)
        {
            UpdateSkinDecal(index, Document.Decals[index] with { Rotation = degrees });
        }

        void Tint(uint rgb)
        {
            var current = Document.Decals[index];
            original.SetPressedNoSignal(false);
            UpdateSkinDecal(index, current with { UseTint = true, Tint = new Color(CharacterModel.ReadAppearanceColor(rgb), current.Tint.A) });
        }

        void OriginalColors(bool enabled)
        {
            UpdateSkinDecal(index, Document.Decals[index] with { UseTint = !enabled });
        }

        void Fade(float percent)
        {
            var current = Document.Decals[index];
            UpdateSkinDecal(index, current with { Tint = new Color(current.Tint, percent / FullPercent) });
        }

        void AddAction(string label, bool disabled, Action pressed)
        {
            var button = new Button { Text = label, Disabled = disabled, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(0, CreatorControlHeight) };
            actions.AddChild(button);
            button.Pressed += pressed;
        }

        void Reorder(int direction)
        {
            int adjacent = index + direction;
            var layers = Document.Decals;
            Change(document => document.Decals = layers.SetItem(adjacent, layers[index]).SetItem(index, layers[adjacent]), true);
        }

        void Remove()
        {
            Change(document => document.Decals = document.Decals.RemoveAt(index), true);
        }

        Action<double> AddSlider(string label, Vector2I limits, float initial, Action<float> update)
        {
            var row = new HBoxContainer();
            fields.AddChild(row);
            var title = Text(row, label);
            title.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
            title.VerticalAlignment = VerticalAlignment.Center;
            var slider = new HSlider { MinValue = limits.X, MaxValue = limits.Y, Value = initial, Step = 1, Scrollable = false, AccessibilityName = $"Decal {label}", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(slider);
            var reading = Text(row, "");
            reading.CustomMinimumSize = new(SliderNumberWidth, CreatorRowHeight);
            reading.HorizontalAlignment = HorizontalAlignment.Right;
            reading.VerticalAlignment = VerticalAlignment.Center;
            Display(slider.Value);
            _continuousControls.Add(slider);
            slider.DragStarted += _history.BeginGesture;
            slider.DragEnded += _ => EndContinuousEdit();
            slider.ValueChanged += Changed;

            return Sync;

            void Sync(double amount)
            {
                slider.SetValueNoSignal(amount);
                Display(amount);
            }

            void Display(double amount)
            {
                reading.Text = amount.ToString("0.#") + (label == "Rotation" ? "°" : "%");
            }

            void Changed(double amount)
            {
                Display(amount);
                update((float)amount);
            }
        }
    }

    private void RegisterDecalThumbnail(Button button, string source, ScrollContainer scroll)
    {
        var choice = new CreatorCatalog.Choice(0, Path.GetFileNameWithoutExtension(source)) { FileName = source, EmbeddedTexture = Document.EmbeddedDecal(source) };
        RegisterCatalogThumbnail(new(button, CreatorCatalog.SkinDecalField, choice, Document.Gender, scroll));
    }

    private void OpenSkinDecalBrowser(Button trigger, string? selected, Action<string> choose)
    {
        var content = OpenCreatorPopover(trigger, SearchablePopoverSize, InspectorPopoverTop);
        var search = new LineEdit { PlaceholderText = "Search decals", ClearButtonEnabled = true };
        content.AddChild(search);
        var scroll = new ScrollContainer { Name = "SkinDecalBrowser", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill, FollowFocus = true };
        content.AddChild(scroll);
        var grid = new GridContainer { Columns = LargePreviewColumns, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(grid);
        var sources = SkinDecalCatalog.Sources(Document);
        foreach (string source in sources)
        {
            var tile = AccessoryTile(grid, Path.GetFileNameWithoutExtension(source), source, string.Equals(source, selected, StringComparison.OrdinalIgnoreCase));
            RegisterDecalThumbnail(tile, source, scroll);
            tile.Pressed += Select;

            void Select()
            {
                CloseCreatorPopover(false);
                if (string.Equals(selected, source, StringComparison.OrdinalIgnoreCase))
                    return;

                if (tile.Icon is null)
                {
                    var bytes = Document.EmbeddedDecal(source)?.Bytes ?? SkinDecalCatalog.Read(source, null);
                    using var probe = bytes is null ? null : CharacterTextureFormat.DecodeImage(source, bytes, normalizeDds: true);
                    if (probe is null)
                    {
                        ShowError($"Could not read decal image {source}.");
                        return;
                    }
                }
                choose(source);
            }
        }
        var empty = Text(content, sources.Length == 0 ? "Place PNG, JPEG, WebP, BMP, TGA, or DDS images in override/decals." : "No matching decals.");
        empty.Visible = sources.Length == 0;
        search.TextChanged += Filter;
        search.GrabFocus();

        void Filter(string query)
        {
            bool any = false;
            for (int index = 0; index < sources.Length; index++)
            {
                var tile = grid.GetChild<Button>(index);
                tile.Visible = sources[index].Contains(query, StringComparison.OrdinalIgnoreCase);
                any |= tile.Visible;
            }
            empty.Visible = !any;
            scroll.ScrollVertical = 0;
            ScheduleCatalogThumbnails();
        }
    }
}
