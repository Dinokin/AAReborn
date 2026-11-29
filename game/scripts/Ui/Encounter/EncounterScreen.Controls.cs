using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Encounter;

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
    private static readonly Vector2 TouchSpeedInset = new(24, 24);
    private static readonly Vector2 TouchSpeedButtonSize = new(54, 48);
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

    private bool _controlsLooping;
    private Action? _refreshEncounterControls;
    private Action<Func<bool>?>? _setEncounterTerminalChoice;

    private PanelContainer AddTouchSpeedControls(Control layer)
    {
        var panel = new PanelContainer
        {
            Name = "TouchSpeed",
            Position = TouchSpeedInset,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        panel.AddChild(row);
        layer.AddChild(panel);
        row.AddChild(new Label { Text = "Speed", MouseFilter = MouseFilterEnum.Ignore });
        AddButton("−", "Decrease animation speed", -PlaybackSpeedStep);
        AddButton("+", "Increase animation speed", PlaybackSpeedStep);

        return panel;

        void AddButton(string text, string label, float step)
        {
            var button = new Button
            {
                Text = text,
                AccessibilityName = label,
                CustomMinimumSize = TouchSpeedButtonSize,
            };
            row.AddChild(button);
            button.Pressed += Press;

            void Press()
            {
                if (!Session.Ending && !Session.InterruptionPending && CanAdjustPlayback)
                    ChangeSpeed(step);
            }
        }
    }

    private void AddEncounterControls(IReadOnlyList<EncounterStyle> styles)
    {
        var layer = AddControlLayer(this, "EncounterControls");
        var categories = AddControlLayer(layer, "Categories");
        var positions = AddControlLayer(layer, "Positions");
        var wardrobe = AddControlLayer(layer, "Wardrobe");
        var touchSpeed = OS.HasFeature("android") ? AddTouchSpeedControls(layer) : null;
        VisibilityChanged += _cameraTouch.Reset;
        var categoryRows = styles.Where(
            style => style.IsAvailableForPair(Session.PairMode)).ToLookup(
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
                    if (Session.Ending || Session.ControlsLocked)
                    {
                        return;
                    }

                    SelectCueRequested?.Invoke();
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

        swap = AddEncounterButton(
            layer,
            "SwapRoles",
            "Swap roles",
            "sph_99_01_00.tga",
            WardrobeControlSize,
            () =>
            {
                if (!Session.Ending && !Session.ControlsLocked && TrySwapRoles())
                    SelectCueRequested?.Invoke();
            });
        if (swap is not null)
        {
            float swapX = FrameSize.X - SwapRightInset;
            swap.Position = new Vector2(swapX, SwapTop);
            global::Godot.TextureButton swapButton = swap;
            global::Godot.Texture2D? swapHoverTexture = Assets.Instance.Texture("sph_99_01_01.bmp");
            AttachHover(swapButton, swapHoverTexture);
        }

        drawer = AddEncounterButton(
            layer,
            "WardrobeDrawer",
            "Show wardrobe controls",
            "sph_99_00_03.tga",
            DrawerControlSize,
            () =>
            {
                if (Session.Ending || Session.ControlsLocked)
                {
                    return;
                }

                SelectCueRequested?.Invoke();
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
                    if (!Session.Ending && !Session.ControlsLocked && TryWardrobe(command))
                    {
                        SelectCueRequested?.Invoke();
                        RefreshWardrobe();
                    }
                });
            wardrobeButtons[wardrobeIndex] = button;
            if (button is not null)
            {
                AttachHover(button, wardrobeGlow);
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
            if (!Session.Ending && terminalChoice?.Invoke() == true)
            {
                SelectCueRequested?.Invoke();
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
        PositionChanged += RefreshCommittedPosition;
        Refresh();

        void RefreshCommittedPosition(EncounterStyle position)
        {
            openCategoryIndex = -1;
            drawerOpen = position.Category < (int)EncounterStyleCategory.CaressClimax;
            Session.PositionControlsPresented(position);
            SetEncounterControlPhase(looping: drawerOpen);
        }

        void Refresh()
        {
            if (touchSpeed is not null)
                touchSpeed.Visible = !Session.Ending && CanAdjustPlayback;

            int shown = 0;
            int categoryLimit = _controlsLooping ? icons.Length : (int)EncounterStyleCategory.CaressClimax;

            for (int categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
            {
                var button = icons[categoryIndex].Button;
                if (button is null)
                {
                    continue;
                }

                button.Visible = !Session.ControlsLocked && categoryIndex < categoryLimit &&
                    categoryRows[categoryIndex].Any(
                        Session.CanSelectPosition);
                SetEncounterButtonEnabled(button, !UsesEncounterAi);
                if (button.Visible)
                {
                    float categoryX = FrameSize.X - CategoryInset;
                    float categoryY = FrameSize.Y / 2 - MenuHalfHeight + CategoryStep * shown++;
                    button.Position = new Vector2(categoryX, categoryY);
                }
            }
            if (swap is not null)
            {
                // 47BB50 shows the button for female pairs. The ordinary state disables it on exit.
                swap.Visible = Session.PairMode == (int)EncounterPairMode.Female;
                SetEncounterButtonEnabled(swap, !UsesEncounterAi && Session.CanSwapRenderedRoles(_style));
            }

            if (terminal is not null)
                SetEncounterButtonEnabled(terminal, !UsesEncounterAi);

            RefreshWardrobe();
            RefreshPositions();
        }

        void SelectPosition(EncounterStyle candidate)
        {
            if (!CanChangePosition(candidate))
                return;

            SelectCueRequested?.Invoke();
            ChangePosition(candidate, Session.RequestedRoleSwap, checkAvailability: true);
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

            for (int positionIndex = 0; positionIndex < rows.Length; positionIndex++)
            {
                var style = rows[positionIndex];
                global::Godot.Control positionParent = positions;
                string positionNodeName = $"Position{style.NativeOrder}";
                string positionLabel = style.Name;
                string positionTextureMember = $"sp{style.Stem}_00.tga";
                var positionButton = AddEncounterButton(
                    positionParent,
                    positionNodeName,
                    positionLabel,
                    positionTextureMember,
                    PositionControlSize,
                    () => SelectPosition(style));
                if (positionButton is null)
                {
                    continue;
                }

                float positionX = FrameSize.X - PositionLeft;
                float positionY = top + positionIndex * (PositionHeight + PositionGap);
                positionButton.Position = new Vector2(positionX, positionY);
                SetEncounterButtonEnabled(positionButton, !UsesEncounterAi && Session.CanSelectPosition(style));
                if (positionButton.Disabled)
                    continue;

                if (ReferenceEquals(style, _style))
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

            SetEncounterButtonEnabled(drawer, !UsesEncounterAi && _controlsLooping && !Session.ControlsLocked);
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
                var wardrobeControlState = _motion.WardrobeState(command);
                button.Visible = wardrobeControlState.Visible;
                SetEncounterButtonEnabled(button, !UsesEncounterAi && wardrobeControlState.Enabled);
                if (button.Visible)
                {
                    float wardrobeX = FrameSize.X - WardrobeRightInset - WardrobeButtonStep * shown++;
                    float wardrobeY = FrameSize.Y - DrawerBottomInset - WardrobeControlSize.Y;
                    button.Position = new Vector2(wardrobeX, wardrobeY);
                }
            }
        }
    }

    private void SetEncounterControlPhase(bool looping)
    {
        _controlsLooping = looping;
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

    private TextureButton? AddEncounterButton(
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
        SetEncounterButtonEnabled(button, !UsesEncounterAi);
        button.Pressed += HandlePlayerPress;
        parentControl.AddChild(button);

        return button;

        void HandlePlayerPress()
        {
            if (!UsesEncounterAi)
                pressed();
        }
    }

    private static void SetEncounterButtonEnabled(TextureButton button, bool enabled)
    {
        button.Disabled = !enabled;
        button.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        button.Modulate = new Color(1, 1, 1, enabled ? 1 : DisabledControlAlpha);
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

        ButtonHighlight.Bind(button, highlight);

        return highlight;
    }
}
