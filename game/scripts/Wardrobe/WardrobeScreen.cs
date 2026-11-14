using Godot;

public partial class WardrobeScreen : ClassMenuScreen
{
    private static readonly (WardrobeSlot Slot, string Label)[] UseCases =
    [
        (WardrobeSlot.Uniform, "Uniform"),
        (WardrobeSlot.Sports, "Sports"),
        (WardrobeSlot.Swimsuit, "Swimsuit"),
        (WardrobeSlot.Club, "Club"),
    ];
    private const int StylesPerPage = 12;

    internal RosterMember Member
    {
        get;
        init;
    } = null!;
    internal event Action? SelectionChanged;
    internal event Action<byte[], bool>? Applied;

    private readonly List<(WardrobeFile.Style Style, Texture2D? Icon)> _styles = [];
    private readonly List<TextureButton> _tabs = [];
    private readonly List<TextureButton> _styleButtons = [];
    private CharacterCard _card = null!;
    private byte[] _wardrobe = [];
    private CharacterPreview _preview = null!;
    private TextureButton _reset = null!;
    private TextureButton? _previous;
    private TextureButton? _next;
    private int _useCase = (int)WardrobeSlot.Uniform;
    private int _page;
    private bool _expandedClothes;

    public override void _Ready()
    {
        PrepareButtonArt();
        _wardrobe = WardrobeFile.Read(Member).ToArray();
        _card = RosterCard.PreviewMember(Member with
        {
            Wardrobe = _wardrobe
        });

        var background = Member.Gender == 0 ? "sp_00_08_00_00.bmp" : "sp_00_08_00_01.bmp";
        AddArt(new Rect2(
            0,
            0,
            1280,
            720), Texture(background));
        var marker = new TextureRect
        {
            Name = "CameraCenter",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            LightingProfile = 0,
            Size = new Vector2(1280, 720),
            RenderSize = new Vector2I(1280, 720),
            CameraInputArea = new Rect2(
                272,
                64,
                736,
                592),
            CameraCenterMarker = marker,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        AddArt(new Rect2(
            0,
            0,
            1280,
            64), Texture("sp_00_08_00_02.bmp"));
        AddArt(new Rect2(
            0,
            656,
            1280,
            64), Texture("sp_00_08_00_03.bmp"));
        AddChild(marker);
        AddChild(_preview);

        BuildClothesPanel();
        BuildEditingPanels();
        AddFooter(
            "SaveOutfit",
            "sp_07_01_02.tga",
            792,
            OpenPresetSave);
        AddFooter(
            "LoadOutfit",
            "sp_07_01_03.tga",
            864,
            OpenPresetLoad);
        _reset = AddFooter(
            "Reset",
            "sp_07_01_04.tga",
            936,
            ResetPalette);
        AddFooter(
            "CameraReset",
            "sp_07_01_05.tga",
            1008,
            () =>
        {
            _preview.ResetCamera();
            SelectionChanged?.Invoke();
        });
        AddFooter(
            "Single",
            "sp_07_01_06.tga",
            1080,
            () => Applied?.Invoke(_wardrobe, false));
        AddFooter(
            "All",
            "sp_07_01_07.tga",
            1152,
            () => Applied?.Invoke(_wardrobe, true));
        AddFooter(
            "End",
            "sp_07_01_09.tga",
            1224,
            Back);
        RefreshOutfit(resetCamera: true);
    }

    private void BuildClothesPanel()
    {
        int iconGroup = Member.Gender == 0 ? 2 : 1;
        foreach (var style in WardrobeFile.Styles(Member))
        {
            string name = FormattableString.Invariant($"sp_00_00_{iconGroup:D2}_{style.Id:D2}.tga");
            _styles.Add((style, Assets.Instance.Texture(style.Pack, name)));
        }

        _expandedClothes = _styles.Count > (Member.Gender == 0 ? 3 : 4);
        var panel = Texture(_expandedClothes ? "sp_00_00_00_01.tga" : "sp_00_00_00_00.tga");
        AddArt(new Rect2(
            8,
            64,
            256,
            _expandedClothes ? 296 : 168), panel);
        for (int index = 0; index < UseCases.Length; index++)
        {
            var use = UseCases[index];
            int useCase = (int)use.Slot;
            var bounds = new Rect2(
                26 + 56 * index,
                96,
                52,
                24);
            var button = AddButton(
                use.Label,
                bounds,
                () => SelectUseCase(useCase));
            AddSelection(button);
            _tabs.Add(button);
        }

        for (int index = 0; index < Math.Min(_styles.Count, StylesPerPage); index++)
        {
            int row = index;
            var button = AddButton(
                $"Style{index}",
                new Rect2(
                    32 + index % 4 * 56,
                    176 + index / 4 * 48,
                    40,
                    40),
                () => SelectStyle(row));
            AddSelection(button);
            _styleButtons.Add(button);
        }

        if (_expandedClothes)
        {
            _next = AddButton(
                "Next",
                new Rect2(
                    120,
                    328,
                    64,
                    24),
                () => ChangePage(1));
            _previous = AddButton(
                "Previous",
                new Rect2(
                    192,
                    328,
                    64,
                    24),
                () => ChangePage(-1));
        }
    }

    private void SelectUseCase(int useCase)
    {
        if (_useCase == useCase)
        {
            return;
        }

        _useCase = useCase;
        _part = -1;
        int index = _styles.FindIndex(
            choice => choice.Style.Id == WardrobeFile.StyleId(_wardrobe, _useCase));
        _page = Math.Max(0, index) / StylesPerPage;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void SelectStyle(int row)
    {
        var (style, _) = _styles[_page * StylesPerPage + row];
        if (style.Id == WardrobeFile.StyleId(_wardrobe, _useCase))
        {
            return;
        }

        WardrobeFile.SetStyle(CurrentRecord(), style);
        _part = -1;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void ResetPalette()
    {
        if (WardrobeFile.DefaultPalette(Member.Gender == 0, WardrobeFile.StyleId(_wardrobe, _useCase)) is not { } palette)
        {
            return;
        }

        WardrobeFile.ResetPalette(CurrentRecord(), palette);
        RefreshEditingPanels();
        for (int part = 0; part < PartNames.Length; part++)
        {
            _preview.OutfitPartChanged(part);
        }

        SelectionChanged?.Invoke();
    }

    private Span<byte> CurrentRecord()
    {
        return _wardrobe.AsSpan(_useCase * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
    }

    private void RefreshOutfit(bool resetCamera = false)
    {
        RefreshSelection();
        RefreshEditingPanels();
        _preview.Display(
            _card,
            _useCase,
            resetCamera,
            _part == 9);
        _reset.Disabled = WardrobeFile.DefaultPalette(Member.Gender == 0, WardrobeFile.StyleId(_wardrobe, _useCase)) is null;
        RefreshButtonArt(_reset);
    }

    private void ChangePage(int step)
    {
        _page += step;
        RefreshSelection();
        SelectionChanged?.Invoke();
    }

    private void RefreshSelection()
    {
        for (int index = 0; index < _tabs.Count; index++)
        {
            _tabs[index].GetNode<Panel>("Selection").Visible = index == _useCase;
        }

        int style = WardrobeFile.StyleId(_wardrobe, _useCase);
        for (int row = 0; row < _styleButtons.Count; row++)
        {
            var button = _styleButtons[row];
            int index = _page * StylesPerPage + row;
            button.Visible = index < _styles.Count;
            if (!button.Visible)
            {
                continue;
            }

            var choice = _styles[index];
            button.TextureNormal = choice.Icon;
            button.AccessibilityName = $"Clothing style {choice.Style.Id + 1}";
            button.GetNode<Panel>("Selection").Visible = style == choice.Style.Id;
        }
        if (_next is not null && _previous is not null)
        {
            _next.Disabled = (_page + 1) * StylesPerPage >= _styles.Count;
            _previous.Disabled = _page == 0;
        }
    }

    private static void AddSelection(TextureButton button)
    {
        var highlight = new Panel
        {
            Name = "Selection",
            MouseFilter = MouseFilterEnum.Ignore
        };
        highlight.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var outline = new StyleBoxFlat
        {
            DrawCenter = false,
            BorderColor = new Color("#fcdf53")
        };
        outline.SetBorderWidthAll(2);
        highlight.AddThemeStyleboxOverride("panel", outline);
        button.AddChild(highlight);
    }

    private TextureRect AddArt(Rect2 bounds, Texture2D? texture, Control? parent = null)
    {
        var art = new TextureRect
        {
            Position = bounds.Position,
            Size = bounds.Size,
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        (parent ?? this).AddChild(art);

        return art;
    }

    private TextureButton AddFooter(
        string name,
        string asset,
        int x,
        Action action)
    {
        var button = AddButton(name, new Rect2(
            x,
            664,
            48,
            48), action);
        button.TextureNormal = Texture(asset);
        StyleButton(button);

        return button;
    }

    private TextureButton AddButton(
        string name,
        Rect2 bounds,
        Action? action,
        Control? parent = null)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            Position = bounds.Position,
            Size = bounds.Size,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        if (action is not null)
        {
            button.Pressed += action;
        }

        (parent ?? this).AddChild(button);

        return button;
    }

    public override void Back()
    {
        if (_presetBack is { } back)
        {
            back();
        }
        else
        {
            base.Back();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_presetBack is null || !input.IsActionPressed("ui_cancel"))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        Back();
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _presetBack is null && _preview.HandlesCameraButton(input);
    }
}
