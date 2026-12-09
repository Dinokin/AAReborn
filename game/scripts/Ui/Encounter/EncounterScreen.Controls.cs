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
    private const double PositionChoicesRevealSeconds = 0.2;
    private const int CategoryControlHalfHeight = 24;
    private static readonly Vector2 CategoryControlSize = new(48, 48);
    private static readonly Vector2 WardrobeControlSize = new(32, 32);
    private static readonly Vector2 DrawerControlSize = new(24, 32);
    private static readonly Vector2 PositionControlSize = new(PositionWidth, PositionHeight);
    private static readonly Vector2 TouchSpeedButtonSize = new(54, 48);
    private const int CategoryInset = 68;
    private const int CategoryStep = 58;
    private const int MenuHalfHeight = 260;
    private const int PositionWidth = 136;
    private const int PositionHeight = 24;
    private const int PositionGap = 5;
    private const int PositionRowStep = PositionHeight + PositionGap;
    private const int PositionRowsPerColumn = (2 * MenuHalfHeight + PositionGap) / PositionRowStep;
    private const int PositionRightInset = CategoryInset + PositionCategoryGap;
    private const int ClimaxTripletSize = 3;
    private const float ClimaxSoloWidth = PositionWidth * 0.33f;
    private const float ClimaxSharedWidth = PositionWidth - 2 * ClimaxSoloWidth;

    private static readonly string[] PositionCategories =
        ["Caress", "Oral", "Mutual", "Vaginal", "Anal", "Caress climax", "Oral climax", "Vaginal climax", "Anal climax"];
    private static readonly string[] WardrobeLabels = ["Male display", "Skirt", "Shoes", "Underwear", "Outfit", "Outfit"];

    private bool _controlsLooping;
    private Control _positionChoices = null!;
    private double _positionChoicesRevealRemaining;
    private Action? _refreshEncounterControls;
    private Action<Func<bool>?>? _setEncounterTerminalChoice;

    private VBoxContainer AddTouchSpeedControls(Control layer)
    {
        var buttons = new VBoxContainer
        {
            Name = "TouchSpeed",
            GrowVertical = GrowDirection.Both,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddButton("+", "Increase animation speed", PlaybackSpeedStep);
        AddButton("−", "Decrease animation speed", -PlaybackSpeedStep);
        layer.AddChild(buttons);
        buttons.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterLeft, margin: EndButtonInset);

        return buttons;

        void AddButton(string text, string label, float step)
        {
            var button = new Button
            {
                Text = text,
                AccessibilityName = label,
                CustomMinimumSize = TouchSpeedButtonSize,
            };
            buttons.AddChild(button);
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
        _positionChoices = positions;
        var wardrobe = AddControlLayer(layer, "Wardrobe");
        var touchSpeed = OS.HasFeature("android") ? AddTouchSpeedControls(layer) : null;
        VisibilityChanged += _cameraTouch.Reset;
        var categoryStyles = new List<EncounterStyle>[PositionCategories.Length];
        for (int categoryIndex = 0; categoryIndex < categoryStyles.Length; categoryIndex++)
            categoryStyles[categoryIndex] = [];
        foreach (var style in styles)
            if (style.IsAvailableForPair(Session.PairMode))
                categoryStyles[style.Category].Add(style);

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
        int positionPage = 0;
        bool drawerOpen = false;

        for (int categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
        {
            int capturedCategoryIndex = categoryIndex;
            string categoryNodeName = $"Category{capturedCategoryIndex}";
            string categoryLabel = PositionCategories[capturedCategoryIndex];
            string categoryTextureMember = $"sph_98_00_{capturedCategoryIndex:00}.tga";
            var icon = AddEncounterButton(
                categories,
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
                    positionPage = 0;
                    if (openCategoryIndex >= 0)
                    {
                        // 47EC50 preserves the buttons' opacity on show; 49CF20 reveals them before 49D150 accepts input.
                        _positionChoicesRevealRemaining = PositionChoicesRevealSeconds;
                        positions.Modulate = new Color(1, 1, 1, 0);
                        positions.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
                        positions.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
                    }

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
            Texture2D? swapHoverTexture = Assets.Instance.Texture("sph_99_01_01.bmp");
            AttachHover(swap, swapHoverTexture);
        }

        drawer = AddEncounterButton(
            layer,
            "WardrobeDrawer",
            "Show wardrobe controls",
            "sph_99_00_03.tga",
            DrawerControlSize,
            () =>
            {
                if (!CanUseWardrobe())
                    return;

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
            bool mirrored = command == EncounterWardrobeControl.PartnerOutfit;
            if (mirrored && Session.PairMode != (int)EncounterPairMode.Female)
                continue;

            string wardrobeNodeName = command.ToString();
            string wardrobeLabel = WardrobeLabels[wardrobeIndex];
            int icon = FirstWardrobeIcon - (mirrored ? (int)EncounterWardrobeControl.Outfit : wardrobeIndex);
            string wardrobeTextureMember = $"sph_99_00_{icon:00}.tga";
            var button = AddEncounterButton(
                wardrobe,
                wardrobeNodeName,
                wardrobeLabel,
                wardrobeTextureMember,
                WardrobeControlSize,
                () =>
                {
                    if (CanUseWardrobe() && TryWardrobe(command))
                    {
                        SelectCueRequested?.Invoke();
                        RefreshWardrobe();
                    }
                });
            wardrobeButtons[wardrobeIndex] = button;
            if (button is not null)
            {
                button.FlipH = mirrored;
                if (AttachHover(button, wardrobeGlow) is { } glow)
                    glow.FlipH = mirrored;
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
                    categoryStyles[categoryIndex].Any(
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
                swap.Visible = Session.ShowsRenderedRoleSwap;
                SetEncounterButtonEnabled(swap, !UsesEncounterAi && Session.CanSwapRenderedRoles(_style));
            }

            if (terminal is not null)
                SetEncounterButtonEnabled(terminal, !UsesEncounterAi);

            RefreshWardrobe();
            RefreshPositions();
        }

        void SelectPosition(EncounterStyle candidate)
        {
            if (_positionChoicesRevealRemaining > 0 || !Session.CanChangeRenderedPosition() || !Session.CanSelectPosition(candidate))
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

            var choices = categoryStyles[openCategoryIndex];
            bool grouped = HasClimaxTriplets((EncounterStyleCategory)openCategoryIndex, choices);
            int choicesPerRow = grouped ? ClimaxTripletSize : 1;
            int rightEdge = FrameSize.X - PositionRightInset;
            int leftEdge = touchSpeed is null ? EndButtonInset : (int)TouchSpeedButtonSize.X + 2 * EndButtonInset;
            int columnStep = PositionWidth + PositionGap;
            int rowsPerPage = (rightEdge - leftEdge + PositionGap) / columnStep * PositionRowsPerColumn;
            int rowCount = choices.Count / choicesPerRow;
            int firstRow = positionPage * rowsPerPage;
            int endRow = Math.Min(firstRow + rowsPerPage, rowCount);
            int visibleRows = Math.Min(endRow - firstRow, PositionRowsPerColumn);

            // 0x47E5F0 centers the compact submenu on the category and constrains it to the category strip.
            int height = visibleRows * PositionRowStep - PositionGap;
            float minimumTop = FrameSize.Y / 2 - MenuHalfHeight;
            float maximumTop = FrameSize.Y / 2 + MenuHalfHeight - height;
            float centeredSubmenuTop = categoryButton.Position.Y + CategoryControlHalfHeight - height * 0.5f;
            float top = Mathf.Clamp(centeredSubmenuTop, minimumTop, maximumTop);
            var leftGlow = grouped ? CropPositionGlow(positionGlow, 0, ClimaxSoloWidth) : null;
            var sharedGlow = grouped ? CropPositionGlow(positionGlow, ClimaxSoloWidth, ClimaxSharedWidth) : null;
            var rightGlow = grouped ? CropPositionGlow(positionGlow, PositionWidth - ClimaxSoloWidth, ClimaxSoloWidth) : null;

            for (int row = firstRow; row < endRow; row++)
            {
                int pageRow = row - firstRow;
                int choiceIndex = row * choicesPerRow;
                var position = new Vector2(rightEdge - PositionWidth - pageRow / PositionRowsPerColumn * columnStep, top + pageRow % PositionRowsPerColumn * PositionRowStep);
                if (grouped)
                    AddClimaxRow(choiceIndex, position);
                else
                    AddPositionChoice(choices[choiceIndex], position);
            }

            // DEVIATION: original AA2Unlimited can extend columns past the frame. Now larger menus add pages. Reason: every position needs a reachable button.
            if (rowCount > rowsPerPage)
            {
                AddPositionPageButton(next: false, available: firstRow > 0);
                AddPositionPageButton(next: true, available: endRow < rowCount);
            }

            void AddClimaxRow(int choiceIndex, Vector2 position)
            {
                var shared = choices[choiceIndex + 2];
                if (Assets.Instance.Texture($"sp{shared.Stem}_00.tga") is not { } art)
                    return;

                // DEVIATION: JMCP layers three textures; now one texture covers three hit zones. Reason: the color bands identify each choice without extra artwork.
                var row = new TextureRect
                {
                    Position = position,
                    Size = PositionControlSize,
                    Texture = art,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                positions.AddChild(row);
                AddClimaxZone(choices[choiceIndex], row, new Rect2(0, 0, ClimaxSoloWidth, PositionHeight), leftGlow);
                AddClimaxZone(shared, row, new Rect2(ClimaxSoloWidth, 0, ClimaxSharedWidth, PositionHeight), sharedGlow);
                AddClimaxZone(choices[choiceIndex + 1], row, new Rect2(PositionWidth - ClimaxSoloWidth, 0, ClimaxSoloWidth, PositionHeight), rightGlow);
            }
        }

        void AddPositionChoice(EncounterStyle style, Vector2 position)
        {
            var button = AddEncounterButton(positions, $"Position{style.NativeOrder}", style.Name, $"sp{style.Stem}_00.tga", PositionControlSize, () => SelectPosition(style));
            if (button is null)
                return;

            button.Position = position;
            RefreshPositionButton(style, button, positionGlow);
        }

        void AddClimaxZone(EncounterStyle style, TextureRect row, Rect2 bounds, Texture2D? glow)
        {
            string role = style.ClimaxRoles[0] switch
            {
                '責' => "Primary only",
                '受' => "Secondary only",
                '両' => "Both",
                _ => throw new InvalidOperationException("Unknown grouped climax role.")
            };
            var button = new TextureButton
            {
                Name = $"Position{style.NativeOrder}",
                AccessibilityName = $"{style.Name} ({role})",
                Position = bounds.Position,
                Size = bounds.Size,
            };
            row.AddChild(button);
            RefreshPositionButton(style, button, glow);
            if (button.Disabled)
            {
                row.AddChild(new ColorRect
                {
                    Position = bounds.Position,
                    Size = bounds.Size,
                    Color = new Color(0, 0, 0, 1 - DisabledControlAlpha),
                    MouseFilter = MouseFilterEnum.Ignore,
                });
            }
            else
            {
                button.Pressed += Press;
            }

            void Press()
            {
                if (!UsesEncounterAi)
                    SelectPosition(style);
            }
        }

        void RefreshPositionButton(EncounterStyle style, TextureButton button, Texture2D? glow)
        {
            SetEncounterButtonEnabled(button, !UsesEncounterAi && Session.CanSelectPosition(style));
            if (button.Disabled)
                return;

            if (ReferenceEquals(style, _style))
                AddHighlight(button, glow)?.Show();
            else
                AttachHover(button, glow);
        }

        void AddPositionPageButton(bool next, bool available)
        {
            string name = next ? "NextPage" : "PreviousPage";
            int inset = next ? PositionHeight : 2 * PositionHeight + PositionGap;
            var button = new Button
            {
                Name = name,
                Text = next ? "›" : "‹",
                AccessibilityName = next ? "Next position page" : "Previous position page",
                Position = new Vector2(FrameSize.X - PositionRightInset - inset, FrameSize.Y / 2 + MenuHalfHeight + PositionGap),
                Size = new Vector2(PositionHeight, PositionHeight),
                Disabled = !available || UsesEncounterAi,
            };
            positions.AddChild(button);
            if (!button.Disabled)
                button.Pressed += ChangePage;

            void ChangePage()
            {
                positionPage += next ? 1 : -1;
                RefreshPositions();
                var focus = positions.GetNode<Button>(name);
                if (focus.Disabled)
                    focus = positions.GetNode<Button>(next ? "PreviousPage" : "NextPage");

                focus.GrabFocus();
            }
        }

        bool CanUseWardrobe()
        {
            return _style is { Category: < (int)EncounterStyleCategory.CaressClimax } && !Session.Ending && !Session.ControlsLocked && !UsesEncounterAi;
        }

        void RefreshWardrobe()
        {
            if (drawer is null)
            {
                return;
            }

            SetEncounterButtonEnabled(drawer, CanUseWardrobe());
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
                button.Visible = _motion.IsWardrobeControlVisible(command);
                SetEncounterButtonEnabled(button, !UsesEncounterAi);
                if (button.Visible)
                {
                    float wardrobeX = FrameSize.X - WardrobeRightInset - WardrobeButtonStep * shown++;
                    float wardrobeY = FrameSize.Y - DrawerBottomInset - WardrobeControlSize.Y;
                    button.Position = new Vector2(wardrobeX, wardrobeY);
                    bool showOutfitActor = Session.PairMode == (int)EncounterPairMode.Female && command is EncounterWardrobeControl.Outfit or EncounterWardrobeControl.PartnerOutfit;
                    if (wardrobe.Visible && (showOutfitActor || Session.PairMode == (int)EncounterPairMode.Male))
                    {
                        bool initiator = Session.PlaybackRoles.InitiatorFeminine == (command == EncounterWardrobeControl.Outfit);
                        var participant = initiator ? Session.Initiator : Session.Recipient;
                        var label = $"{WardrobeLabels[wardrobeIndex]} ({participant.Actor.EncounterName})";
                        button.TooltipText = label;
                        button.AccessibilityName = label;
                    }
                }
            }
        }
    }

    private static bool HasClimaxTriplets(EncounterStyleCategory category, IReadOnlyList<EncounterStyle> choices)
    {
        if (category is not (EncounterStyleCategory.VaginalClimax or EncounterStyleCategory.AnalClimax) ||
            choices.Count <= PositionRowsPerColumn || choices.Count % ClimaxTripletSize != 0)
            return false;

        // Check the full sequence so an expanded table with unrelated solo options can still use individual rows.
        for (int index = 0; index < choices.Count; index += ClimaxTripletSize)
        {
            string first = choices[index].ClimaxRoles;
            string second = choices[index + 1].ClimaxRoles;
            bool soloPair = first.StartsWith('責') && second.StartsWith('受') || first.StartsWith('受') && second.StartsWith('責');
            if (!soloPair || !choices[index + 2].ClimaxRoles.StartsWith('両'))
                return false;
        }

        return true;
    }

    private static AtlasTexture? CropPositionGlow(Texture2D? art, float left, float width)
    {
        if (art is null)
            return null;

        float scale = art.GetWidth() / (float)PositionWidth;

        return new AtlasTexture
        {
            Atlas = art,
            Region = new Rect2(left * scale, 0, width * scale, art.GetHeight()),
            FilterClip = true,
        };
    }

    private void SetEncounterControlPhase(bool looping)
    {
        _controlsLooping = looping;
        _refreshEncounterControls?.Invoke();
    }

    private void TickPositionChoicesReveal(double delta)
    {
        if (_positionChoicesRevealRemaining <= 0)
            return;

        _positionChoicesRevealRemaining = Math.Max(0, _positionChoicesRevealRemaining - delta);
        float opacity = (float)(1 - _positionChoicesRevealRemaining / PositionChoicesRevealSeconds);
        _positionChoices.Modulate = new Color(1, 1, 1, opacity);
        if (_positionChoicesRevealRemaining > 0)
            return;

        _positionChoices.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        _positionChoices.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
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
