using System.Collections.Immutable;
using System.Numerics;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Ui.Editors;
using Godot;
using Vector2 = Godot.Vector2;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private const int FullPercent = 100;

    private static readonly string[] Parts =
    [
        "Top 1",
        "Top 2",
        "Top 3",
        "Top 4",
        "Bottom 1",
        "Bottom 2",
        "Underwear",
        "Socks",
        "Indoor shoes",
        "Outdoor shoes"
    ];

    private int _colorPart;
    private Action? _revert;
    private bool _skirt = true;

    private void RefreshPage()
    {
        _revert = null;
        ClearThumbnails();
        Button tab = _tabs[(int)_page];
        tab.ButtonPressed = true;
        _underline.Position = new Vector2(tab.Position.X + 19, TabHeight - 5);

        if (_content is not null)
        {
            _editor.RemoveChild(_content);
            _content.QueueFree();
        }

        _content = new Control
        {
            Name = "Content",
            MouseFilter = MouseFilterEnum.Pass
        };

        Place(_editor, _content, new Rect2(0, TabHeight, PanelWidth, PanelHeight - TabHeight));

        switch (_page)
        {
            case Page.Outfits:
                BuildTiles();

                break;
            case Page.Pieces:
                BuildPieces();

                break;
            case Page.Colors:
                BuildColors();

                break;
            case Page.Patterns:
                BuildPatterns();

                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void BuildPieces()
    {
        bool female = _gender == 1;
        List<CreatorCatalog.Choice> socks = female ? CreatorCatalog.FemaleSocks : CreatorCatalog.MaleSocks;
        List<CreatorCatalog.Choice> shoes = female ? CreatorCatalog.FemaleShoes : CreatorCatalog.MaleShoes;
        var top = 16;
        Row(Piece.Socks, W("socks", "Socks"), socks, CurrentOutfit.Socks);

        if (female && CurrentOutfit.Socks == OriginalLegSelection.IntegratedSockSelection)
        {
            byte opacity = CurrentOutfit.PantyhoseOpacity;
            SliderRow(new SliderLabel(W("opacity", "Opacity"), new Vector2(22, top - 6)), new Vector3I(0, FullPercent, Mathf.RoundToInt(opacity * (float)FullPercent / byte.MaxValue)), ChangeOpacity);
            top += 32;
        }

        Row(Piece.IndoorShoes, W("indoor", "Indoor shoes"), shoes, CurrentOutfit.IndoorShoes);
        Row(Piece.OutdoorShoes, W("outdoor", "Outdoor shoes"), shoes, CurrentOutfit.OutdoorShoes);

        if (female)
            Row(Piece.Length, W("length", "Skirt length"), CreatorCatalog.SkirtLengths, CurrentOutfit.SkirtLength);

        void Row(Piece piece, string title, List<CreatorCatalog.Choice> options, int selected)
        {
            int columns = Math.Min(3, options.Count);
            int stride = (PanelWidth - 32) / columns;
            Caption(_content, title, new Rect2(20, top, PanelWidth - 40, 32), 18);
            var choices = new ButtonGroup();

            for (var index = 0; index < options.Count; index++)
            {
                const string separator = " - ";
                var id = (byte)options[index].Id;
                string name = options[index].Name;
                int prefix = name.IndexOf(separator, StringComparison.Ordinal);
                string label = prefix < 0 ? name : name[(prefix + separator.Length)..];
                string text = W("piece." + label.Replace(" ", ""), label);
                Button choice = Command(_content, $"{piece}{index}", text, new Rect2(20 + index % columns * stride, top + 36 + index / columns * 42, stride - 8, 37));
                choice.ToggleMode = true;
                choice.ButtonGroup = choices;
                choice.ButtonPressed = id == selected;
                choice.Pressed += () => SetPiece(piece, id);
            }

            top += 48 + (options.Count + columns - 1) / columns * 42;
        }
    }

    private void SetPiece(Piece piece, byte id)
    {
        bool opacityChanged = piece == Piece.Socks && CurrentOutfit.Socks == OriginalLegSelection.IntegratedSockSelection != (id == OriginalLegSelection.IntegratedSockSelection);

        CurrentOutfit = piece switch
        {
            Piece.Socks => CurrentOutfit with
            {
                Socks = id
            },
            Piece.IndoorShoes => CurrentOutfit with
            {
                IndoorShoes = id
            },
            Piece.OutdoorShoes => CurrentOutfit with
            {
                OutdoorShoes = id
            },
            Piece.Length => CurrentOutfit with
            {
                SkirtLength = id
            },
            _ => throw new ArgumentOutOfRangeException(nameof(piece))
        };

        if (piece == Piece.Length)
        {
            _preview.ChangeSkirtLength();
        }
        else
        {
            if (piece is Piece.IndoorShoes or Piece.OutdoorShoes)
                _outdoor = piece == Piece.OutdoorShoes;

            _preview.ChangeLegwear(_outdoor);
        }

        _preview.ChangeWardrobePose();

        if (opacityChanged)
            RefreshPage();

        SelectionChanged?.Invoke();
    }

    private void ChangeOpacity(int percent)
    {
        CurrentOutfit = CurrentOutfit.WithPantyhoseOpacity((byte)Mathf.RoundToInt(percent * (float)byte.MaxValue / FullPercent));
        _preview.OutfitPartChanged((int)GarmentPart.Socks);
    }

    private void BuildColors()
    {
        const int buttonHeight = 40;
        const int rowSpacing = 4;
        const int swatchSize = 26;
        int mask = _catalog.Find(style => style.Id == CurrentOutfit.Style)?.EditableParts ?? 0;
        var count = 0;
        var choices = new ButtonGroup();
        StyleBoxFlat selected = Box(Paper, 10, Gold);
        var clear = new StyleBoxEmpty();
        ImmutableArray<uint>? palette = OriginalWardrobeCatalog.DefaultPalette(_gender == 0, CurrentOutfit.Style, Assets.Instance.ReadOptionalMember, Assets.Instance.ReadRegisteredMember);
        Button reset = Command(_content, "Reset", W("reset", "Reset colors and patterns"), new Rect2(20, 510, PanelWidth - 40, 35));
        reset.AddThemeStyleboxOverride("normal", clear);
        reset.AddThemeColorOverride("font_color", Primary);
        reset.Disabled = palette is null;
        reset.Pressed += Reset;
        Panel? picker = null;
        StyleBoxFlat idle = Box(new Color("ffffffbb"), 10);

        if (mask != 0 && (mask & (1 << _colorPart)) == 0)
            _colorPart = BitOperations.TrailingZeroCount((uint)mask);

        for (var index = 0; index < Parts.Length; index++)
        {
            if ((mask & (1 << index)) == 0)
                continue;

            int part = index;
            string title = W($"color.{part}", Parts[part]);
            Button color = Command(_content, $"Color{part}", "", new Rect2(16 + count % 2 * 203, 10 + count / 2 * (buttonHeight + rowSpacing), 194, buttonHeight));
            color.AccessibilityName = title;
            color.ToggleMode = true;
            color.ButtonGroup = choices;
            color.ButtonPressed = part == _colorPart;
            color.AddThemeStyleboxOverride("normal", idle);
            Highlight(color, selected);
            Caption(color, title, new Rect2(45, 0, 146, buttonHeight), 15);
            StyleBoxFlat swatch = Box(PartColor(part), 7, new Color("12336130"));

            var sample = new Panel
            {
                MouseFilter = MouseFilterEnum.Ignore
            };

            sample.AddThemeStyleboxOverride("panel", swatch);
            Place(color, sample, new Rect2(9, (buttonHeight - swatchSize) / 2, swatchSize, swatchSize));
            color.Pressed += SelectPart;
            count++;

            if (color.ButtonPressed)
                Edit();

            void SelectPart()
            {
                if (part != _colorPart)
                    Edit();
            }

            void Edit()
            {
                if (picker is not null)
                {
                    _content.RemoveChild(picker);
                    picker.QueueFree();
                }

                _colorPart = part;
                Color original = PartColor(part);

                picker = new Panel
                {
                    Name = "Picker"
                };

                picker.AddThemeStyleboxOverride("panel", clear);
                Place(_content, picker, new Rect2(16, 230, 408, 280));
                Caption(picker, W("originalNew", "Original  ›  New"), new Rect2(108, 222, 130, 40), 14).HorizontalAlignment = HorizontalAlignment.Center;
                BindColorPicker(picker, original, SetColor, true);

                void SetColor(Color chosen)
                {
                    swatch.BgColor = chosen;
                    CurrentOutfit = CurrentOutfit.WithRgb(part, chosen.ToRgba32() >> 8);
                    _preview.OutfitPartChanged(part);
                }
            }
        }

        void Reset()
        {
            WardrobeOutfit previous = CurrentOutfit;
            WardrobeOutfit resetOutfit = previous.ResetPalette(palette!.Value);
            CurrentOutfit = resetOutfit;

            for (var part = 0; part < Parts.Length; part++)
            {
                bool pattern = part switch
                {
                    (int)GarmentPart.Skirt => previous.SkirtPattern != resetOutfit.SkirtPattern,
                    (int)GarmentPart.Underwear => previous.UnderwearPattern != resetOutfit.UnderwearPattern,
                    _ => false
                };

                if (pattern || previous.Palette[part] != resetOutfit.Palette[part])
                    _preview.OutfitPartChanged(part);
            }

            RefreshPage();
            SelectionChanged?.Invoke();
        }
    }

    private Color PartColor(int part) => new((CurrentOutfit.Palette[part] << 8) | byte.MaxValue);

    private void BuildPatterns()
    {
        OriginalWardrobeCatalog.Style? style = _catalog.Find(candidate => candidate.Id == CurrentOutfit.Style);
        IReadOnlyList<WardrobePatterns.Choice>? skirts = style?.Skirt == true ? WardrobePatterns.List(CurrentOutfit.Style, true) : null;
        IReadOnlyList<WardrobePatterns.Choice>? linings = style?.Underwear == true ? WardrobePatterns.List(CurrentOutfit.Style, false) : null;
        bool hasSkirt = skirts is { Count: > 1 };
        bool hasLining = linings is { Count: > 1 };

        if (!hasSkirt && !hasLining)
        {
            Caption(_content, W("none", "No patterns for this outfit."), new Rect2(28, 240, PanelWidth - 56, 54)).HorizontalAlignment = HorizontalAlignment.Center;

            return;
        }

        _skirt = hasSkirt && (_skirt || !hasLining);
        var group = new ButtonGroup();

        if (hasSkirt)
            TextureChoice(true, W("skirtPattern", "Skirt texture"), 16);

        if (hasLining)
            TextureChoice(false, W("lining", "Underwear texture"), hasSkirt ? 224 : 16);

        Button adjust = Command(_content, "Adjust", W("adjust", "Adjust"), new Rect2(266, 490, 154, 43));
        Emphasize(adjust);
        BuildTiles(_skirt ? skirts : linings, adjust);
        adjust.Pressed += AdjustPattern;

        void TextureChoice(bool skirt, string title, int left)
        {
            Button button = Command(_content, skirt ? "Skirt" : "Lining", title, new Rect2(left, 12, 200, 42));
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.ButtonPressed = skirt == _skirt;
            button.Pressed += SelectTexture;

            void SelectTexture()
            {
                if (_skirt == skirt)
                    return;

                _skirt = skirt;
                RefreshPage();
            }
        }
    }

    private void AdjustPattern()
    {
        WardrobePattern pattern = CurrentOutfit.Pattern(_skirt);
        ClearThumbnails();
        _content.GetNode<Control>("Scroll").Hide();
        _content.GetNode<Button>("Adjust").Hide();

        var preview = new Button
        {
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            FocusMode = FocusModeEnum.None
        };

        Place(_content, preview, new Rect2(159, 66, 126, 126));
        RequestThumbnail(preview, _skirt ? SkirtField : LiningField, pattern.Id);
        SubmitThumbnails();
        Caption(_content, $"{pattern.Id:D3}", new Rect2(159, 193, 126, 30)).HorizontalAlignment = HorizontalAlignment.Center;
        _revert = CancelAdjustments;
        Adjust(Adjustment.Hue, W("hue", "Hue"), pattern.Hue);
        Adjust(Adjustment.Lightness, W("light", "Lightness"), pattern.Lightness);
        Adjust(Adjustment.ShadowHue, W("shadowHue", "Shadow hue"), pattern.ShadowHue);
        Adjust(Adjustment.ShadowLightness, W("shadowLight", "Shadow lightness"), pattern.ShadowLightness);
        Button done = Command(_content, "Done", TextFor("common.done", "Done"), new Rect2(300, 492, 119, 43));
        Emphasize(done);
        done.Pressed += RefreshPage;
        Command(_content, "Cancel", TextFor("common.cancel", "Cancel"), new Rect2(25, 492, 119, 43)).Pressed += CancelAdjustments;

        void CancelAdjustments()
        {
            Update(pattern);
            RefreshPage();
        }

        void Adjust(Adjustment adjustment, string label, int amount)
        {
            bool hue = adjustment is Adjustment.Hue or Adjustment.ShadowHue;
            Vector2 origin = new(26, 223 + (int)adjustment * 65);
            SliderRow(new SliderLabel(label, origin), hue ? new Vector3I(WardrobePattern.MinHue, WardrobePattern.MaxHue, amount) : new Vector3I(WardrobePattern.MinLightness, WardrobePattern.MaxLightness, amount), Change);

            void Change(int position)
            {
                WardrobePattern current = CurrentOutfit.Pattern(_skirt);

                Update(adjustment switch
                {
                    Adjustment.Hue => current with
                    {
                        Hue = position
                    },
                    Adjustment.Lightness => current with
                    {
                        Lightness = position
                    },
                    Adjustment.ShadowHue => current with
                    {
                        ShadowHue = position
                    },
                    Adjustment.ShadowLightness => current with
                    {
                        ShadowLightness = position
                    },
                    _ => throw new ArgumentOutOfRangeException(nameof(adjustment))
                });
            }
        }

        void Update(WardrobePattern edited)
        {
            CurrentOutfit = CurrentOutfit.WithPattern(_skirt, edited);
            _preview.OutfitPartChanged((int)(_skirt ? GarmentPart.Skirt : GarmentPart.Underwear));
        }
    }

    private void SliderRow(SliderLabel label, Vector3I limits, Action<int> change)
    {
        bool opacity = limits.X == 0;
        Caption(_content, label.Title, new Rect2(label.Origin, new Vector2(opacity ? 78 : 232, 30)), opacity ? 14 : 17);

        var slider = new HSlider
        {
            AccessibilityName = label.Title,
            MinValue = limits.X,
            MaxValue = limits.Y,
            Step = 1,
            Value = limits.Z,
            Scrollable = false
        };

        Place(_content, slider, opacity ? new Rect2(label.Origin + new Vector2(78, 0), new Vector2(258, 30)) : new Rect2(label.Origin + new Vector2(0, 32), new Vector2(392, 30)));
        string format = limits.X == 0 ? "0'%'" : "0";
        Label amount = Caption(_content, limits.Z.ToString(format), new Rect2(label.Origin + new Vector2(337, 0), new Vector2(55, 30)), 15);
        amount.HorizontalAlignment = HorizontalAlignment.Right;
        slider.ValueChanged += Changed;

        void Changed(double position)
        {
            amount.Text = position.ToString(format);
            change((int)position);
        }
    }

    private enum Piece
    {
        Socks,
        IndoorShoes,
        OutdoorShoes,
        Length
    }

    private enum Adjustment
    {
        Hue,
        Lightness,
        ShadowHue,
        ShadowLightness
    }

    private readonly record struct SliderLabel(string Title, Vector2 Origin);
}