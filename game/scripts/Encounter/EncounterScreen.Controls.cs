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
        int openCategoryIndex = -1;
        int selectedPosition = -1;
        bool drawerOpen = false;

        for (int categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
        {
            int capturedCategoryIndex = categoryIndex;
            global::Godot.Control categoryParent = categories;
            string categoryNodeName = $"Category{capturedCategoryIndex}";
            string categoryLabel = PositionCategories[capturedCategoryIndex];
            string categoryTextureMember = $"sph_98_00_{capturedCategoryIndex:00}.tga";
            var icon = AddEncounterButton(
                categoryParent,
                categoryNodeName,
                categoryLabel,
                categoryTextureMember,
                CategoryControlSize,
                () =>
                {
                    if (_ending || _encounterControlsLocked)
                    {
                        return;
                    }

                    playSelectSound?.Invoke();
                    openCategoryIndex = openCategoryIndex == capturedCategoryIndex ? -1 : capturedCategoryIndex;
                    RefreshPositions();
                });
            if (icon is null)
            {
                continue;
            }

            icons[categoryIndex] = (icon, AddHighlight(icon, categorySelected, additive: false));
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
            global::Godot.TextureButton swapButton = swap;
            global::Godot.Texture2D? swapHoverTexture = Assets.Instance.Texture("sph_99_01_01.bmp");
            AttachHover(swapButton, swapHoverTexture);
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
            for (int wardrobeIndex = 0; wardrobeIndex < wardrobeButtons.Length; wardrobeIndex++)
            {
                var command = (EncounterWardrobeControl)wardrobeIndex;
                global::Godot.Control wardrobeParent = wardrobe;
                string wardrobeNodeName = command.ToString();
                string wardrobeLabel = WardrobeLabels[wardrobeIndex];
                string wardrobeTextureMember = $"sph_99_00_{FirstWardrobeIcon - wardrobeIndex:00}.tga";
                var button = AddEncounterButton(
                    wardrobeParent,
                    wardrobeNodeName,
                    wardrobeLabel,
                    wardrobeTextureMember,
                    WardrobeControlSize,
                    () =>
                    {
                        if (!_ending && !_encounterControlsLocked && tryWardrobe(command))
                        {
                            playSelectSound?.Invoke();
                            RefreshWardrobe();
                        }
                    });
                wardrobeButtons[wardrobeIndex] = button;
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
            int categoryLimit = _encounterControlsLoop ? icons.Length : (int)EncounterStyleCategory.CaressClimax;
            int rating = compatibility();
            for (int categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
            {
                var button = icons[categoryIndex].Button;
                if (button is null)
                {
                    continue;
                }

                button.Visible = !_encounterControlsLocked && categoryIndex < categoryLimit &&
                    categoryRows[categoryIndex].Any(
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
            if (openCategoryIndex >= 0 && icons[openCategoryIndex].Button?.Visible != true)
            {
                openCategoryIndex = -1;
            }

            for (int categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
            {
                if (icons[categoryIndex].Highlight is { } highlight)
                {
                    highlight.Visible = categoryIndex == openCategoryIndex;
                }
            }
            foreach (Node previousPositionNode in positions.GetChildren())
            {
                positions.RemoveChild(previousPositionNode);
                previousPositionNode.QueueFree();
            }
            if (openCategoryIndex < 0 || icons[openCategoryIndex].Button is not { } categoryButton)
            {
                return;
            }

            // 0x47E5F0 centers the compact submenu on the category and constrains it to the category strip.
            var rows = categoryRows[openCategoryIndex].ToArray();
            int height = rows.Length * PositionHeight + (rows.Length - 1) * PositionGap;
            float minimumTop = FrameSize.Y / 2 - MenuHalfHeight;
            float upperStripTop = minimumTop;
            float lowerStripTopLimit = FrameSize.Y / 2 + MenuHalfHeight - height;
            float maximumTop = Mathf.Max(upperStripTop, lowerStripTopLimit);
            float centeredSubmenuTop = categoryButton.Position.Y + CategoryControlHalfHeight - height * 0.5f;
            float top = Mathf.Clamp(centeredSubmenuTop, minimumTop, maximumTop);
            int rating = compatibility();
            for (int positionIndex = 0; positionIndex < rows.Length; positionIndex++)
            {
                var style = rows[positionIndex];
                global::Godot.Control positionParent = positions;
                string positionNodeName = $"Position{style.StyleIndex}";
                string positionLabel = style.Name;
                string positionTextureMember = $"sp{style.Stem}_00.tga";
                var positionButton = AddEncounterButton(
                    positionParent,
                    positionNodeName,
                    positionLabel,
                    positionTextureMember,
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

                        selectedPosition = style.StyleIndex;
                        openCategoryIndex = -1;
                        drawerOpen = style.Category < (int)EncounterStyleCategory.CaressClimax;
                        bool isLoopingStyle = style.Category < (int)EncounterStyleCategory.CaressClimax;
                        bool locksControls = style.Category >= (int)EncounterStyleCategory.CaressClimax;
                        SetEncounterControlPhase(looping: isLoopingStyle, locked: locksControls);
                    });
                if (positionButton is null)
                {
                    continue;
                }

                float positionX = FrameSize.X - PositionLeft;
                float positionY = top + positionIndex * (PositionHeight + PositionGap);
                positionButton.Position = new Vector2(positionX, positionY);
                positionButton.Disabled = style.CompatibilityRequired > rating;
                if (positionButton.Disabled)
                {
                    positionButton.Modulate = new Color(
                        1f,
                        1f,
                        1f,
                        DisabledControlAlpha);
                }
                else if (style.StyleIndex == selectedPosition)
                {
                    var highlight = AddHighlight(positionButton, positionGlow);
                    if (highlight is not null)
                    {
                        highlight.Show();
                    }
                }
                else
                {
                    AttachHover(positionButton, positionGlow);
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
            for (int wardrobeIndex = 0; wardrobeIndex < wardrobeButtons.Length; wardrobeIndex++)
            {
                if (wardrobeButtons[wardrobeIndex] is not { } button)
                {
                    continue;
                }

                var command = (EncounterWardrobeControl)wardrobeIndex;
                EncounterWardrobeState wardrobeControlState;
                if (wardrobeState is not null)
                {
                    wardrobeControlState = wardrobeState(command);
                }
                else
                {
                    bool controlVisible = command == EncounterWardrobeControl.MaleDisplay ? pairMode != (int)EncounterPairMode.Female : pairMode != (int)EncounterPairMode.Male;
                    wardrobeControlState = new EncounterWardrobeState(controlVisible, true);
                }
                button.Visible = wardrobeControlState.Visible;
                button.Disabled = !wardrobeControlState.Enabled;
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

    private static Control AddControlLayer(Control parentControl, string name)
    {
        var layer = new Control
        {
            Name = name,
            MouseFilter = MouseFilterEnum.Ignore
        };
        parentControl.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return layer;
    }

    private static TextureButton? AddEncounterButton(
        Control parentControl,
        string name,
        string label,
        string member,
        Vector2 buttonSize,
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
            Size = buttonSize,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = art,
            TextureDisabled = art,
        };
        button.Pressed += pressed;
        parentControl.AddChild(button);

        return button;
    }

    private static TextureRect? AddHighlight(TextureButton highlightButton, Texture2D? art, bool additive = true)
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
        highlightButton.AddChild(layer);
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
