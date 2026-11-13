using Godot;

internal enum EncounterWardrobeControl
{
    MaleDisplay, Skirt, Shoes, Underwear, Outfit
}

public partial class EncounterScreen
{
    private const int CategoryInset = 68;
    private const int CategoryStep = 58;
    private const int MenuHalfHeight = 260;
    private const int PositionWidth = 136;
    private const int PositionHeight = 24;
    private const int PositionGap = 5;
    private const int PositionLeft = CategoryInset + PositionWidth + 20;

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
            var icon = AddEncounterButton(
                categories,
                $"Category{category}",
                PositionCategories[category],
                $"sph_98_00_{category:00}.tga",
                new Vector2(48, 48),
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

            icons[index] = (icon, AddHighlight(icon, categorySelected));
            AttachHover(icon, categoryGlow);
        }

        swap = trySwapRoles is null ? null : AddEncounterButton(
            layer,
            "SwapRoles",
            "Swap roles",
            "sph_99_01_00.tga",
            new Vector2(32, 32),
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
            swap.Position = new Vector2(FrameSize.X - 60, 32);
            AttachHover(swap, Assets.Instance.Texture("sph_99_01_01.bmp"));
        }

        drawer = tryWardrobe is null ? null : AddEncounterButton(
            layer,
            "WardrobeDrawer",
            "Show wardrobe controls",
            "sph_99_00_03.tga",
            new Vector2(24, 32),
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
            drawer.Position = new Vector2(FrameSize.X - 40, FrameSize.Y - 32);
            drawerGlow = AttachHover(drawer, closeDrawerGlow);
        }

        if (tryWardrobe is not null)
        {
            for (int index = 0; index < wardrobeButtons.Length; index++)
            {
                var command = (EncounterWardrobeControl)index;
                var button = AddEncounterButton(
                    wardrobe,
                    command.ToString(),
                    WardrobeLabels[index],
                    $"sph_99_00_{9 - index:00}.tga",
                    new Vector2(32, 32),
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
            new Vector2(48, 48),
            () =>
        {
            if (!_ending && terminalChoice?.Invoke() == true)
            {
                playSelectSound?.Invoke();
            }
        });
        if (terminal is not null)
        {
            terminal.Position = new Vector2(FrameSize.X - CategoryInset, FrameSize.Y * 0.5f);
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
            int limit = _encounterControlsLoop ? icons.Length : 5;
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
                    button.Position = new Vector2(FrameSize.X - CategoryInset, FrameSize.Y / 2 - MenuHalfHeight + CategoryStep * shown++);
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
            float maximumTop = Mathf.Max(minimumTop, FrameSize.Y / 2 + MenuHalfHeight - height);
            float top = Mathf.Clamp(owner.Position.Y + 24 - height * 0.5f, minimumTop, maximumTop);
            int rating = compatibility();
            for (int index = 0; index < rows.Length; index++)
            {
                var style = rows[index];
                var button = AddEncounterButton(
                    positions,
                    $"Position{style.Index}",
                    style.Name,
                    $"sp{style.Stem}_00.tga",
                    new Vector2(PositionWidth, PositionHeight),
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
                        drawerOpen = style.Category < 5;
                        SetEncounterControlPhase(looping: style.Category < 5, locked: style.Category >= 5);
                    });
                if (button is null)
                {
                    continue;
                }

                button.Position = new Vector2(FrameSize.X - PositionLeft, top + index * (PositionHeight + PositionGap));
                button.Disabled = style.CompatibilityRequired > rating;
                if (button.Disabled)
                {
                    button.Modulate = new Color(
                        1f,
                        1f,
                        1f,
                        0.5f);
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
            drawer.Modulate = new Color(
                1f,
                1f,
                1f,
                drawer.Disabled ? 0.5f : 1f);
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
                var state = wardrobeState?.Invoke(command) ?? new EncounterWardrobeState(
                    command == EncounterWardrobeControl.MaleDisplay ? pairMode != 1 : pairMode != 2, true);
                button.Visible = state.Visible;
                button.Disabled = !state.Enabled;
                button.Modulate = new Color(
                    1f,
                    1f,
                    1f,
                    button.Disabled ? 0.5f : 1f);
                if (button.Visible)
                {
                    button.Position = new Vector2(FrameSize.X - 80 - 42 * shown++, FrameSize.Y - 32);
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
        _setEncounterTerminalChoice?.Invoke(tryFinish);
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

    private static TextureRect? AddHighlight(TextureButton owner, Texture2D? art)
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
                BlendMode = CanvasItemMaterial.BlendModeEnum.Add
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
