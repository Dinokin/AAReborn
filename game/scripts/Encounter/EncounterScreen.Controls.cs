using Godot;

internal enum EncounterWardrobeControl
{
    MaleDisplay = 0,
    Skirt = 1,
    Shoes = 2,
    Underwear = 3,
    Outfit = 4
}

public partial class EncounterScreen
{
    private const int SwapRightInset = 60;
    private const int SwapTop = 32;
    private const int DrawerRightInset = 40;
    private const int DrawerBottomInset = 32;
    private const int WardrobeRightInset = 80;
    private const int WardrobeButtonStep = 42;
    private const int FirstWardrobeIcon = 9;
    private const int PositionCategoryGap = 20;
    private const float DisabledControlAlpha = .5f;
    private const int CategoryControlHalfHeight = 24;
    private static readonly Vector2 CategoryControlSize = new(48, 48);
    private static readonly Vector2 WardrobeControlSize = new(32, 32);
    private static readonly Vector2 DrawerControlSize = new(24, 32);
    private static readonly Vector2 PositionControlSize = new(PositionWidth, PositionHeight);
    private const int CategoryInset = 68;
    private const int CategoryStep = 58;
    private const int MenuHalfHeight = 260;
    private const int PositionWidth = 136;
    private const int PositionHeight = 24;
    private const int PositionGap = 5;
    private const int PositionLeft = CategoryInset + PositionWidth + PositionCategoryGap;

    private static readonly string[] PositionCategories =
        ["Caress", "Oral", "Mutual", "Vaginal", "Anal", "Caress climax", "Oral climax", "Vaginal climax", "Anal climax"];
    private static readonly string[] WardrobeLabels = ["Male display", "Skirt", "Shoes", "Underwear", "Outfit"];

    private Action? _refreshEncounterControls;
    private Action<Func<bool>?>? _setEncounterTerminalChoice;
    private bool _encounterControlsLoop;
    private bool _encounterControlsLocked;

    private void AddEncounterControls(
        IReadOnlyList<EncounterStyle> styles,
        int pairMode,
        Func<EncounterStyle, bool> tryPosition,
        Func<int> compatibility,
        Func<bool>? trySwapRoles,
        Func<EncounterWardrobeControl, bool>? tryWardrobe,
        Action? playSelectSound,
        Func<EncounterWardrobeControl, EncounterWardrobeState>? wardrobeState = null)
    {
        var layer = AddControlLayer(this, "EncounterControls");
        var categories = AddControlLayer(layer, "Categories");
        var positions = AddControlLayer(layer, "Positions");
        var wardrobe = AddControlLayer(layer, "Wardrobe");
        var categoryRows = styles.Where(
            style => style.IsAvailableForPair(pairMode)).ToLookup(
                style => style.Category);
        var icons = new (TextureButton? Button, TextureRect? Highlight)[PositionCategories.Length];
        var wardrobeButtons = new TextureButton?[WardrobeLabels.Length];
        var categoryGlow = Assets.Instance.Texture("sp_03_00_10.bmp");
        var categorySelected = Assets.Instance.Texture("sp_03_00_11.tga");
        var positionGlow = Assets.Instance.Texture("sp_03_02_00.bmp");
        var wardrobeGlow = Assets.Instance.Texture("sph_99_00_10.bmp");
        var closeDrawer = Assets.Instance.Texture("sph_99_00_03.tga");
        var openDrawer = Assets.Instance.Texture("sph_99_00_01.tga");
        var closeDrawerGlow = Assets.Instance.Texture("sph_99_00_04.bmp");
        var openDrawerGlow = Assets.Instance.Texture("sph_99_00_02.bmp");
        TextureButton? swap = null;
        TextureButton? drawer = null;
        TextureRect? drawerGlow = null;
        int openCategory = -1;
        int selectedPosition = -1;
        bool drawerOpen = false;

        for (int index = 0; index < icons.Length; index++)
        {
            int category = index;
            global::Godot.Control computedParent = categories;
            string computedName = $"Category{category}";
            string computedLabel = PositionCategories[category];
            string computedMember = $"sph_98_00_{category:00}.tga";
            var icon = AddEncounterButton(
                computedParent,
                computedName,
                computedLabel,
                computedMember,
                CategoryControlSize,
                () =>
                {
                    if (_ending || _encounterControlsLocked)
                    {
                        return;
                    }

                    playSelectSound?.Invoke();
                    openCategory = openCategory == category ? -1 : category;
                    RefreshPositions();
                });
            if (icon is null)
            {
                continue;
            }

            icons[index] = (icon, AddHighlight(icon, categorySelected, additive: false));
            AttachHover(icon, categoryGlow);
        }

        swap = trySwapRoles is null ? null : AddEncounterButton(
            layer,
            "SwapRoles",
            "Swap roles",
            "sph_99_01_00.tga",
            WardrobeControlSize,
            () =>
            {
                if (!_ending && !_encounterControlsLocked && trySwapRoles())
                {
                    playSelectSound?.Invoke();
                    Refresh();
                }
            });
        if (swap is not null)
        {
            float swapX = FrameSize.X - SwapRightInset;
            swap.Position = new Vector2(swapX, SwapTop);
            global::Godot.TextureButton computedButton = swap;
            global::Godot.Texture2D? computedArt = Assets.Instance.Texture("sph_99_01_01.bmp");
            AttachHover(computedButton, computedArt);
        }

        drawer = tryWardrobe is null ? null : AddEncounterButton(
            layer,
            "WardrobeDrawer",
            "Show wardrobe controls",
            "sph_99_00_03.tga",
            DrawerControlSize,
            () =>
            {
                if (_ending || _encounterControlsLocked)
                {
                    return;
                }

                playSelectSound?.Invoke();
                drawerOpen = !drawerOpen;
                RefreshWardrobe();
            });
        if (drawer is not null)
        {
            float drawerX = FrameSize.X - DrawerRightInset;
            float drawerY = FrameSize.Y - DrawerBottomInset - DrawerControlSize.Y;
            drawer.Position = new Vector2(drawerX, drawerY);
            drawerGlow = AttachHover(drawer, closeDrawerGlow);
        }

        if (tryWardrobe is not null)
        {
            for (int index = 0; index < wardrobeButtons.Length; index++)
            {
                var command = (EncounterWardrobeControl)index;
                global::Godot.Control computedParent2 = wardrobe;
                string computedName2 = command.ToString();
                string computedLabel2 = WardrobeLabels[index];
                string computedMember2 = $"sph_99_00_{FirstWardrobeIcon - index:00}.tga";
                var button = AddEncounterButton(
                    computedParent2,
                    computedName2,
                    computedLabel2,
                    computedMember2,
                    WardrobeControlSize,
                    () =>
                    {
                        if (!_ending && !_encounterControlsLocked && tryWardrobe(command))
                        {
                            playSelectSound?.Invoke();
                            RefreshWardrobe();
                        }
                    });
                wardrobeButtons[index] = button;
                if (button is not null)
                {
                    AttachHover(button, wardrobeGlow);
                }
            }
        }

        Func<bool>? terminalChoice = null;
        var terminal = AddEncounterButton(
            layer,
            "FinishOutside",
            "Finish outside",
            "sph_98_00_09.tga",
            CategoryControlSize,
            () =>
        {
            if (!_ending && terminalChoice?.Invoke() == true)
            {
                playSelectSound?.Invoke();
            }
        });
        if (terminal is not null)
        {
            float terminalX = FrameSize.X - CategoryInset;
            float terminalY = FrameSize.Y * 0.5f;
            terminal.Position = new Vector2(terminalX, terminalY);
            terminal.Hide();
            AttachHover(terminal, categoryGlow);
            _setEncounterTerminalChoice = choice =>
            {
                terminalChoice = choice;
                terminal.Visible = choice is not null;
            };
        }

        _refreshEncounterControls = Refresh;
        Refresh();

        void Refresh()
        {
            int shown = 0;
            int limit = _encounterControlsLoop ? icons.Length : (int)EncounterStyleCategory.CaressClimax;
            int rating = compatibility();
            for (int index = 0; index < icons.Length; index++)
            {
                var button = icons[index].Button;
                if (button is null)
                {
                    continue;
                }

                button.Visible = !_encounterControlsLocked && index < limit &&
                    categoryRows[index].Any(
                        style => style.CompatibilityRequired <= rating);
                if (button.Visible)
                {
                    float categoryX = FrameSize.X - CategoryInset;
                    float categoryY = FrameSize.Y / 2 - MenuHalfHeight + CategoryStep * shown++;
                    button.Position = new Vector2(categoryX, categoryY);
                }
            }
            if (swap is not null)
            {
                swap.Visible = _encounterControlsLoop && !_encounterControlsLocked;
            }

            RefreshWardrobe();
            RefreshPositions();
        }

        void RefreshPositions()
        {
            if (openCategory >= 0 && icons[openCategory].Button?.Visible != true)
            {
                openCategory = -1;
            }

            for (int index = 0; index < icons.Length; index++)
            {
                if (icons[index].Highlight is { } highlight)
                {
                    highlight.Visible = index == openCategory;
                }
            }
            foreach (Node previous in positions.GetChildren())
            {
                positions.RemoveChild(previous);
                previous.QueueFree();
            }
            if (openCategory < 0 || icons[openCategory].Button is not { } owner)
            {
                return;
            }

            // 0x47E5F0 centers the compact submenu on the category and constrains it to the category strip.
            var rows = categoryRows[openCategory].ToArray();
            int height = rows.Length * PositionHeight + (rows.Length - 1) * PositionGap;
            float minimumTop = FrameSize.Y / 2 - MenuHalfHeight;
            float computedA = minimumTop;
            float computedB = FrameSize.Y / 2 + MenuHalfHeight - height;
            float maximumTop = Mathf.Max(computedA, computedB);
            float computedValue = owner.Position.Y + CategoryControlHalfHeight - height * 0.5f;
            float top = Mathf.Clamp(computedValue, minimumTop, maximumTop);
            int rating = compatibility();
            for (int index = 0; index < rows.Length; index++)
            {
                var style = rows[index];
                global::Godot.Control computedParent3 = positions;
                string computedName3 = $"Position{style.Index}";
                string computedLabel3 = style.Name;
                string computedMember3 = $"sp{style.Stem}_00.tga";
                var button = AddEncounterButton(
                    computedParent3,
                    computedName3,
                    computedLabel3,
                    computedMember3,
                    PositionControlSize,
                    () =>
                    {
                        if (_ending || _encounterControlsLocked || style.CompatibilityRequired > compatibility())
                        {
                            return;
                        }

                        playSelectSound?.Invoke();
                        if (!tryPosition(style))
                        {
                            return;
                        }

                        selectedPosition = style.Index;
                        openCategory = -1;
                        drawerOpen = style.Category < (int)EncounterStyleCategory.CaressClimax;
                        bool computedLooping = style.Category < (int)EncounterStyleCategory.CaressClimax;
                        bool computedLocked = style.Category >= (int)EncounterStyleCategory.CaressClimax;
                        SetEncounterControlPhase(looping: computedLooping, locked: computedLocked);
                    });
                if (button is null)
                {
                    continue;
                }

                float positionX = FrameSize.X - PositionLeft;
                float positionY = top + index * (PositionHeight + PositionGap);
                button.Position = new Vector2(positionX, positionY);
                button.Disabled = style.CompatibilityRequired > rating;
                if (button.Disabled)
                {
                    button.Modulate = new Color(
                        1f,
                        1f,
                        1f,
                        DisabledControlAlpha);
                }
                else if (style.Index == selectedPosition)
                {
                    var highlight = AddHighlight(button, positionGlow);
                    if (highlight is not null)
                    {
                        highlight.Show();
                    }
                }
                else
                {
                    AttachHover(button, positionGlow);
                }
            }
        }

        void RefreshWardrobe()
        {
            if (drawer is null)
            {
                return;
            }

            drawer.Disabled = !_encounterControlsLoop || _encounterControlsLocked;
            float drawerAlpha = drawer.Disabled ? DisabledControlAlpha : 1f;
            drawer.Modulate = new Color(
                1f,
                1f,
                1f,
                drawerAlpha);
            drawer.TextureNormal = drawerOpen ? closeDrawer : openDrawer;
            drawer.TextureDisabled = drawer.TextureNormal;
            drawer.AccessibilityName = drawerOpen ? "Hide wardrobe controls" : "Show wardrobe controls";
            if (drawerGlow is not null)
            {
                drawerGlow.Texture = drawerOpen ? closeDrawerGlow : openDrawerGlow;
            }

            wardrobe.Visible = !drawer.Disabled && drawerOpen;
            int shown = 0;
            for (int index = 0; index < wardrobeButtons.Length; index++)
            {
                if (wardrobeButtons[index] is not { } button)
                {
                    continue;
                }

                var command = (EncounterWardrobeControl)index;
                EncounterWardrobeState state;
                if (wardrobeState is not null)
                {
                    state = wardrobeState(command);
                }
                else
                {
                    bool visible = command == EncounterWardrobeControl.MaleDisplay ? pairMode != (int)EncounterPairMode.Female : pairMode != (int)EncounterPairMode.Male;
                    state = new EncounterWardrobeState(visible, true);
                }
                button.Visible = state.Visible;
                button.Disabled = !state.Enabled;
                float buttonAlpha = button.Disabled ? DisabledControlAlpha : 1f;
                button.Modulate = new Color(
                    1f,
                    1f,
                    1f,
                    buttonAlpha);
                if (button.Visible)
                {
                    float wardrobeX = FrameSize.X - WardrobeRightInset - WardrobeButtonStep * shown++;
                    float wardrobeY = FrameSize.Y - DrawerBottomInset - WardrobeControlSize.Y;
                    button.Position = new Vector2(wardrobeX, wardrobeY);
                }
            }
        }
    }

    private void SetEncounterControlPhase(bool looping, bool locked = false)
    {
        _encounterControlsLoop = looping;
        _encounterControlsLocked = locked;
        _refreshEncounterControls?.Invoke();
    }

    private void SetEncounterTerminalChoice(Func<bool>? tryFinish)
    {
        _setEncounterTerminalChoice?.Invoke(
            tryFinish);
    }

    private static Control AddControlLayer(Control parent, string name)
    {
        var layer = new Control
        {
            Name = name,
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return layer;
    }

    private static TextureButton? AddEncounterButton(
        Control parent,
        string name,
        string label,
        string member,
        Vector2 size,
        Action pressed)
    {
        if (Assets.Instance.Texture(member) is not { } art)
        {
            return null;
        }

        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = label,
            Size = size,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = art,
            TextureDisabled = art,
        };
        button.Pressed += pressed;
        parent.AddChild(button);

        return button;
    }

    private static TextureRect? AddHighlight(TextureButton owner, Texture2D? art, bool additive = true)
    {
        if (art is null)
        {
            return null;
        }

        var layer = new TextureRect
        {
            Texture = art,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            Material = new CanvasItemMaterial
            {
                BlendMode = additive ? CanvasItemMaterial.BlendModeEnum.Add : CanvasItemMaterial.BlendModeEnum.Mix
            },
        };
        owner.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return layer;
    }

    private static TextureRect? AttachHover(TextureButton button, Texture2D? art)
    {
        if (AddHighlight(button, art) is not { } highlight)
        {
            return null;
        }

        button.MouseEntered += Refresh;
        button.MouseExited += Refresh;
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;

        return highlight;

        void Refresh()
        {
            highlight.Visible = !button.Disabled && (button.IsHovered() || button.HasFocus());
        }
    }
}
