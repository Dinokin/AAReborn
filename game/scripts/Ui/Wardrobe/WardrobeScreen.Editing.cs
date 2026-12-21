using System.Collections.Immutable;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private const int ColumnWidth = PanelWidth - 44;
    private const int RowHeight = 60;
    private const int FullPercent = 100;
    private const int AlphaShift = 24;
    private static readonly string[] Parts = ["Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"];

    private void RefreshPage()
    {
        ClearThumbnails();
        _tabs[(int)_page].ButtonPressed = true;

        if (_content is not null)
        {
            _scroll.RemoveChild(_content);
            _content.QueueFree();
        }

        _content = new Control
        {
            Name = "Content",
            MouseFilter = MouseFilterEnum.Pass
        };

        _scroll.AddChild(_content);

        if (_page != Page.Outfits)
            _scroll.ScrollVertical = 0;

        switch (_page)
        {
            case Page.Outfits:
                BuildTiles(_scroll, _content);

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
        string[] socks = female ? ["None", "Knee socks", "Short socks", "Loose socks", "Ankle socks", "Pantyhose"] : ["None", "Socks"];
        string[] shoes = female ? ["None", "Slippers", "Loafers", "Sneakers", "Pumps"] : ["None", "Slippers", "Loafers", "Sneakers"];
        var top = 6;
        Row(Piece.Socks, W("socks", "Socks"), socks, CurrentOutfit.Socks);

        if (female && CurrentOutfit.Socks == OriginalLegSelection.IntegratedSockSelection)
        {
            uint opacity = CurrentOutfit.Palette[(int)GarmentPart.Socks] >> AlphaShift;
            SliderRow(_content, new SliderLabel(W("opacity", "Opacity"), top), new Vector3I(0, FullPercent, Mathf.RoundToInt(opacity * (float)FullPercent / byte.MaxValue)), ChangeOpacity);
            top += RowHeight;
        }

        Row(Piece.IndoorShoes, W("indoor", "Indoor shoes"), shoes, CurrentOutfit.IndoorShoes);
        Row(Piece.OutdoorShoes, W("outdoor", "Outdoor shoes"), shoes, CurrentOutfit.OutdoorShoes);

        if (female)
            Row(Piece.Length, W("length", "Skirt length"), ["Long", "Short"], CurrentOutfit.SkirtLength);

        _content.CustomMinimumSize = new Vector2(ColumnWidth, top);

        void Row(Piece piece, string title, string[] options, int selected)
        {
            Caption(_content, title, new Rect2(12, top, 194, 46));
            string label = selected < options.Length ? W("piece." + options[selected].Replace(" ", ""), options[selected]) : selected.ToString();
            Button button = Command(_content, piece.ToString(), label + "    ▾", new Rect2(208, top, ColumnWidth - 218, 46));
            button.MouseFilter = MouseFilterEnum.Pass;
            button.Pressed += Choose;
            top += RowHeight;

            void Choose()
            {
                const int pieceListWidth = 264;
                VBoxContainer list = ChoiceList(title, options.Length, pieceListWidth);

                for (var index = 0; index < options.Length; index++)
                {
                    var id = (byte)index;
                    string text = W("piece." + options[index].Replace(" ", ""), options[index]);
                    ListButton(list, text, index == selected).Pressed += () => SetPiece(piece, id);
                }
            }
        }
    }

    private void SetPiece(Piece piece, byte id)
    {
        Dismiss();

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
        RefreshPage();
        SelectionChanged?.Invoke();
    }

    private void ChangeOpacity(int percent)
    {
        const int socks = (int)GarmentPart.Socks;
        var opacity = (uint)Mathf.RoundToInt(percent * (float)byte.MaxValue / FullPercent);
        CurrentOutfit = CurrentOutfit.WithColor(socks, WardrobeOutfit.ReplaceRgb(opacity << AlphaShift, CurrentOutfit.Palette[socks]));
        _preview.OutfitPartChanged(socks);
    }

    private void BuildColors()
    {
        const int spacing = 63;
        var swatches = new StyleBoxFlat?[Parts.Length];
        int mask = _catalog.Find(style => style.Id == CurrentOutfit.Style)?.EditableParts ?? 0;
        var count = 0;

        for (var index = 0; index < Parts.Length; index++)
        {
            if ((mask & (1 << index)) == 0)
                continue;

            int part = index;
            int x = count % 2 * (ColumnWidth / 2);
            int y = count / 2 * spacing;
            string title = W($"color.{part}", Parts[part]);
            Button color = Command(_content, $"Color{part}", title, new Rect2(x + 5, y + 2, ColumnWidth / 2 - 10, 52));
            color.AccessibilityName = title;
            color.Text = "";
            Caption(color, title, new Rect2(12, 0, color.Size.X - 102, 52), 16);
            StyleBoxFlat swatch = Box(PartColor(part), 6, Edge);
            swatches[part] = swatch;
            color.MouseFilter = MouseFilterEnum.Pass;

            var sample = new Panel
            {
                MouseFilter = MouseFilterEnum.Ignore
            };

            sample.AddThemeStyleboxOverride("panel", swatch);
            Place(color, sample, new Rect2(color.Size.X - 82, 8, 72, 36));
            color.Pressed += () => EditColor(part, title, swatch);
            count++;
        }

        int bottom = (count + 1) / 2 * spacing + 12;
        Button reset = Command(_content, "Reset", W("reset", "Reset colors and patterns"), new Rect2(8, bottom, ColumnWidth - 16, 48));
        ImmutableArray<uint>? palette = OriginalWardrobeCatalog.DefaultPalette(_gender == 0, CurrentOutfit.Style, Assets.Instance.ReadOptionalMember, Assets.Instance.ReadRegisteredMember);
        reset.Disabled = palette is null;
        reset.Pressed += Reset;
        _content.CustomMinimumSize = new Vector2(ColumnWidth, bottom + 54);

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

                if (!pattern && previous.Palette[part] == resetOutfit.Palette[part])
                    continue;

                _preview.OutfitPartChanged(part);

                if (swatches[part] is { } swatch)
                    swatch.BgColor = PartColor(part);
            }

            SelectionChanged?.Invoke();
        }
    }

    private Color PartColor(int part) => new((CurrentOutfit.Palette[part] << 8) | byte.MaxValue);

    private void EditColor(int part, string title, StyleBoxFlat swatch)
    {
        Color original = PartColor(part);
        Panel panel = Dialog(title, PanelHeight, true);
        BindColorPicker(panel, original, SetColor);
        _revert = () => SetColor(original);

        void SetColor(Color color)
        {
            swatch.BgColor = color;
            CurrentOutfit = CurrentOutfit.WithRgb(part, color.ToRgba32() >> 8);
            _preview.OutfitPartChanged(part);
        }
    }

    private void BuildPatterns()
    {
        var top = 0;
        OriginalWardrobeCatalog.Style? style = _catalog.Find(candidate => candidate.Id == CurrentOutfit.Style);

        if (style?.Skirt == true)
            Pattern(true, W("skirtPattern", "Skirt texture"));

        if (style?.Underwear == true)
            Pattern(false, W("lining", "Underwear texture"));

        SubmitThumbnails();

        if (top == 0)
            Caption(_content, W("none", "No patterns for this outfit."), new Rect2(16, 12, ColumnWidth - 32, 54));

        _content.CustomMinimumSize = new Vector2(ColumnWidth, Math.Max(top, RowHeight));

        void Pattern(bool skirt, string title)
        {
            IReadOnlyList<WardrobePatterns.Choice> options = WardrobePatterns.List(CurrentOutfit.Style, skirt);

            if (options.Count < 2)
                return;

            WardrobePattern pattern = CurrentOutfit.Pattern(skirt);
            string selected = pattern.Id == 0 ? W("plain", "Plain") : $"{pattern.Id:D3}";
            string name = skirt ? "Skirt" : "Lining";

            var frame = new Panel
            {
                Name = name + "Card",
                MouseFilter = MouseFilterEnum.Pass
            };

            frame.AddThemeStyleboxOverride("panel", Box(Colors.White, 10, Edge));
            Place(_content, frame, new Rect2(4, top, ColumnWidth - 8, 184));
            Button button = Command(frame, name, "", new Rect2(12, 12, 160, 160));
            button.AccessibilityName = title;
            button.ExpandIcon = true;
            button.IconAlignment = HorizontalAlignment.Center;
            button.AddThemeConstantOverride("icon_max_width", 144);
            button.MouseFilter = MouseFilterEnum.Pass;
            button.Pressed += Choose;
            Caption(frame, title, new Rect2(194, 20, ColumnWidth - 214, 34), 19);
            Caption(frame, selected, new Rect2(194, 54, ColumnWidth - 214, 32)).AddThemeColorOverride("font_color", Muted);
            const int actionWidth = (ColumnWidth - 224) / 2;
            Command(frame, "Choose", W("choose", "Choose"), new Rect2(194, 106, actionWidth, 48)).Pressed += Choose;
            top += 198;

            if (pattern.Id == 0)
            {
                button.Text = selected;

                return;
            }

            if (!options.Any(choice => choice.Id == pattern.Id))
            {
                button.Text = W("missing", "Unavailable");

                return;
            }

            RequestThumbnail(button, skirt ? SkirtField : LiningField, pattern.Id);
            Command(frame, "Adjust", W("adjust", "Adjust"), new Rect2(204 + actionWidth, 106, actionWidth, 48)).Pressed += OpenAdjustments;

            void OpenAdjustments()
            {
                Panel panel = Dialog(title, PanelHeight, true);
                _revert = () => Update(pattern);
                Adjust(panel, Adjustment.Hue, W("hue", "Hue"), pattern.Hue);
                Adjust(panel, Adjustment.Lightness, W("light", "Lightness"), pattern.Lightness);
                Adjust(panel, Adjustment.ShadowHue, W("shadowHue", "Shadow hue"), pattern.ShadowHue);
                Adjust(panel, Adjustment.ShadowLightness, W("shadowLight", "Shadow lightness"), pattern.ShadowLightness);
            }

            void Choose()
            {
                ClearThumbnails();
                Panel panel = Dialog(title, 582);

                var scroll = new ScrollContainer
                {
                    Name = "PatternGrid",
                    HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                    FollowFocus = true
                };

                Place(panel, scroll, new Rect2(24, 68, 452, PatternRows * PatternHeight));

                var grid = new Control
                {
                    Name = "Content"
                };

                scroll.AddChild(grid);
                BuildTiles(scroll, grid, options, skirt);
            }

            void Adjust(Panel panel, Adjustment adjustment, string label, int amount)
            {
                bool hue = adjustment is Adjustment.Hue or Adjustment.ShadowHue;
                SliderRow(panel, new SliderLabel(label, 86 + 78 * (int)adjustment), hue ? new Vector3I(WardrobePattern.MinHue, WardrobePattern.MaxHue, amount) : new Vector3I(WardrobePattern.MinLightness, WardrobePattern.MaxLightness, amount), Change);

                void Change(int position)
                {
                    WardrobePattern current = CurrentOutfit.Pattern(skirt);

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
                CurrentOutfit = CurrentOutfit.WithPattern(skirt, edited);
                _preview.OutfitPartChanged((int)(skirt ? GarmentPart.Skirt : GarmentPart.Underwear));
            }
        }
    }

    private void SliderRow(Control parent, SliderLabel label, Vector3I limits, Action<int> change)
    {
        Caption(parent, label.Title, new Rect2(16, label.Top, 176, 46));

        var slider = new HSlider
        {
            AccessibilityName = label.Title,
            MinValue = limits.X,
            MaxValue = limits.Y,
            Step = 1,
            Value = limits.Z,
            Scrollable = false
        };

        Place(parent, slider, new Rect2(194, label.Top, ColumnWidth - 270, 46));
        string format = limits.X == 0 ? "0'%'" : "0";
        Label amount = Caption(parent, limits.Z.ToString(format), new Rect2(ColumnWidth - 72, label.Top, 62, 46));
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

    private readonly record struct SliderLabel(string Title, int Top);
}