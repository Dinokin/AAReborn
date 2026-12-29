using AAReborn.AssetLoading;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Settings;
using Godot;
using static AAReborn.Ui.EncounterPositionNames;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const int IconSize = UiStyle.TileSize;
    private const int IconStep = 56;
    private const int IconRadius = 10;
    private const int MenuHalfHeight = 272;
    private const int PositionMenuGap = 12;
    private const int PositionGap = UiStyle.CommandGap;
    private const double PositionChoicesRevealSeconds = 0.2;
    private const int MaxVisibleRows = 10;

    private const int MaxColumns = 2;

    private static readonly int PositionWidth = (int)UiStyle.CommandSize.X;
    private static readonly int PositionHeight = (int)UiStyle.CommandSize.Y;
    private static readonly int PositionRowStep = PositionHeight + PositionGap;

    private static readonly string[] CategoryIcons =
    [
        "caress",
        "oral",
        "mutual",
        "vaginal",
        "flower",
        "caress",
        "oral",
        "vaginal",
        "flower"
    ];

    private static readonly string[] WardrobeIcons =
    [
        "display",
        "skirt",
        "shoes",
        "underwear",
        "outfit",
        "outfit"
    ];

    private static readonly string[] WardrobeLabels =
    [
        "Male display",
        "Skirt",
        "Shoes",
        "Underwear",
        "Outfit",
        "Outfit"
    ];

    private Node2D? _aimIndicator;
    private Color _iconAccent;
    private ShaderMaterial? _iconGloss;
    private Theme? _iconTheme;
    private int _litChevrons;
    private Control _positionChoices = null!;
    private double _positionChoicesRevealRemaining;
    private ScrollContainer? _positionScroll;
    private Action? _refreshEncounterControls;
    private Action<Func<bool>?>? _setEncounterTerminalChoice;
    private bool _speedHighlighted;
    private ColorRect? _speedHint;

    private float CategoryLeft => Size.X - _insets.Right - IconSize;

    private void AddEncounterControls(IReadOnlyList<EncounterStyle> styles)
    {
        Control layer = AddControlLayer(this, "EncounterControls");

        // DEVIATION: the mobile speed strip was invisible. Show its location without intercepting camera gestures.
        if (OS.HasFeature("mobile"))
            AddSpeedHint(layer);

        Control categories = AddControlLayer(layer, "Categories");
        Control positions = AddControlLayer(layer, "Positions");
        _positionChoices = positions;
        Control wardrobe = AddControlLayer(layer, "Wardrobe");
        VisibilityChanged += ResetEncounterTouch;
        List<EncounterStyle>[] categoryStyles = GroupPositions(styles, Session.PairMode);
        Predicate<EncounterStyle> canSelectPosition = Session.CanSelectPosition;
        bool extended = IsExtended(categoryStyles);
        var icons = new Button[PositionCategories.Length];
        var wardrobeButtons = new Button?[WardrobeLabels.Length];
        UiAppearance appearance = Assets.Instance.Appearance;
        Color blue = appearance.Primary.Darkened(.14f);
        Color pink = appearance.Selection.Darkened(.14f);
        Theme firstTheme = UiStyle.ButtonTheme(blue, UiStyle.RowRadius);
        Theme secondTheme = UiStyle.ButtonTheme(pink, UiStyle.RowRadius);
        Theme togetherTheme = UiStyle.ButtonTheme(blue, UiStyle.RowRadius, true);
        Theme specialTheme = UiStyle.ButtonTheme(appearance.Primary, IconRadius, true);
        Vector2 iconSize = new(IconSize, IconSize);
        ShaderMaterial specialFill = GradientFill(iconSize, IconRadius, true);
        ShaderMaterial togetherFill = GradientFill(UiStyle.CommandSize, UiStyle.RowRadius, false);
        ShaderMaterial targetFill = GradientFill(iconSize, IconRadius, false);
        PositionTarget target = PositionTarget.Together;
        ShaderMaterial rowGloss = UiStyle.Gloss(UiStyle.CommandSize, UiStyle.RowRadius);
        int openCategoryIndex = -1;
        var scrollOffsets = new int[icons.Length];
        Control positionRows = positions;
        var positionButtons = new List<PositionChoice>();
        int displayedCategory = -1;
        PositionTarget displayedTarget = target;
        Vector2 displayedSize = default;
        Vector2 displayedIcon = default;
        Button? targetButton = null;
        var drawerOpen = false;

        for (var categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
        {
            int capturedCategoryIndex = categoryIndex;
            bool special = categoryIndex >= (int)EncounterStyleCategory.CaressClimax;
            Button icon = AddIcon(categories, $"Category{categoryIndex}", PositionCategories[categoryIndex], CategoryIcons[categoryIndex]);
            icons[categoryIndex] = icon;
            icon.ToggleMode = true;

            if (special)
            {
                icon.Theme = specialTheme;
                AddGradient(icon, specialFill);

                var shine = new TextureRect
                {
                    Texture = GD.Load<Texture2D>("res://game/textures/svgs/sparkles.svg"),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Size = icon.Size,
                    MouseFilter = MouseFilterEnum.Ignore,
                    FlipH = categoryIndex is (int)EncounterStyleCategory.OralClimax or (int)EncounterStyleCategory.AnalClimax,
                    FlipV = categoryIndex is (int)EncounterStyleCategory.VaginalClimax or (int)EncounterStyleCategory.AnalClimax
                };

                icon.AddChild(shine);
            }

            icon.Pressed += ToggleCategory;

            void ToggleCategory()
            {
                if (Session.Ending || UsesEncounterAi || !Session.CanShowPositionCategory(capturedCategoryIndex))
                    return;

                SelectCueRequested?.Invoke();
                openCategoryIndex = openCategoryIndex == capturedCategoryIndex ? -1 : capturedCategoryIndex;

                if (openCategoryIndex >= 0)
                {
                    // 47EC50 preserves the buttons' opacity on show; 49CF20 reveals them before 49D150 accepts input.
                    _positionChoicesRevealRemaining = PositionChoicesRevealSeconds;
                    positions.Modulate = new Color(1, 1, 1, 0);
                    positions.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
                    positions.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
                }

                RefreshPositions();
            }
        }

        Button swap = AddIcon(layer, "SwapRoles", "Swap roles", "swap");
        swap.Position = new Vector2(_insets.Left, _insets.Top);
        swap.Pressed += SwapRoles;

        void SwapRoles()
        {
            if (!UsesEncounterAi && TrySwapRoles())
                SelectCueRequested?.Invoke();
        }

        Button? condom = Session.ShowCondomToggle(_playerSeat, _style) ? AddCondomToggle() : null;

        Button AddCondomToggle()
        {
            Button button = AddIcon(layer, "UseCondom", "", "condom");
            button.Position = swap.Position + new Vector2(IconStep, 0);

            if (Session.CondomRequired)
                return button;

            Texture2D condomOn = button.Icon;
            Texture2D condomOff = GD.Load<Texture2D>("res://game/textures/svgs/condom-off.svg");
            button.Pressed += ToggleCondom;

            if (!Session.Condom)
                button.Icon = condomOff;

            return button;

            void ToggleCondom()
            {
                CampusEncounterSession.PreferenceMatches previousMatches = Session.CurrentPreferenceMatches;

                if (UsesEncounterAi || !Session.TryToggleCondom(_playerSeat, _style))
                    return;

                GameSettings.Instance.SetValue("additional", "force_condom", Session.Condom);
                _motion.SetProtection(Session.Condom);

                if (previousMatches != Session.CurrentPreferenceMatches)
                    RefreshPreferenceHearts();

                button.Icon = Session.Condom ? condomOn : condomOff;
                SelectCueRequested?.Invoke();
            }
        }

        Button drawer = AddIcon(layer, "WardrobeDrawer", "Show wardrobe controls", "open");
        Texture2D openDrawer = drawer.Icon;
        Texture2D closeDrawer = GD.Load<Texture2D>("res://game/textures/svgs/close_1.svg");
        drawer.Pressed += ToggleDrawer;

        void ToggleDrawer()
        {
            if (!Session.CanUsePlayerWardrobe(_style))
                return;

            SelectCueRequested?.Invoke();
            drawerOpen = !drawerOpen;
            RefreshWardrobe();
        }

        for (var wardrobeIndex = 0; wardrobeIndex < wardrobeButtons.Length; wardrobeIndex++)
        {
            var command = (EncounterWardrobeControl)wardrobeIndex;
            bool mirrored = command == EncounterWardrobeControl.PartnerOutfit;

            if (mirrored && Session.PairMode != (int)EncounterPairMode.Female)
                continue;

            Button button = AddIcon(wardrobe, command.ToString(), WardrobeLabels[wardrobeIndex], WardrobeIcons[wardrobeIndex]);
            wardrobeButtons[wardrobeIndex] = button;

            if (mirrored)
                button.Modulate = new Color("ffb6dc");

            button.Pressed += ChooseWardrobe;

            void ChooseWardrobe()
            {
                if (Session.CanUsePlayerWardrobe(_style) && TryWardrobe(command))
                    SelectCueRequested?.Invoke();
            }
        }

        Func<bool>? terminalChoice = null;
        Button terminal = AddIcon(layer, "FinishOutside", "Finish outside", "finish");
        terminal.Theme = specialTheme;
        AddGradient(terminal, specialFill);
        terminal.Hide();
        terminal.Pressed += FinishOutside;
        _setEncounterTerminalChoice = SetTerminal;

        void FinishOutside()
        {
            if (!Session.Ending && !UsesEncounterAi && terminalChoice?.Invoke() == true)
                SelectCueRequested?.Invoke();
        }

        void SetTerminal(Func<bool>? choice)
        {
            terminalChoice = choice;
            terminal.Visible = choice is not null;
        }

        _refreshEncounterControls = Refresh;
        _refreshWardrobe = RefreshWardrobe;
        Resized += Refresh;
        PositionChanged += RefreshCommittedPosition;
        Refresh();

        void RefreshCommittedPosition(EncounterStyle position)
        {
            openCategoryIndex = -1;
            drawerOpen = position.Category < (int)EncounterStyleCategory.CaressClimax;
            Refresh();
        }

        void Refresh()
        {
            if (_touchAim is { } aim)
                _aimIndicator!.Position = aim * Size;

            drawer.Position = new Vector2(CategoryLeft, Size.Y - _insets.Bottom - IconSize);
            terminal.Position = new Vector2(CategoryLeft, (Size.Y - IconSize) / 2);
            bool manual = !UsesEncounterAi;
            var shown = 0;

            for (var categoryIndex = 0; categoryIndex < icons.Length; categoryIndex++)
            {
                Button button = icons[categoryIndex];
                button.Visible = Session.CanShowPositionCategory(categoryIndex) && categoryStyles[categoryIndex].Exists(canSelectPosition);
                SetEncounterButtonEnabled(button, manual);

                if (button.Visible)
                    shown++;
            }

            float categoryY = (Size.Y - shown * IconStep + IconStep - IconSize) / 2f;

            foreach (Button button in icons)
            {
                if (!button.Visible)
                    continue;

                button.Position = new Vector2(CategoryLeft, categoryY);
                categoryY += IconStep;
            }

            SetEncounterButtonEnabled(swap, manual && Session.CanSwapRenderedRoles(_style));

            if (condom is not null)
            {
                condom.Visible = Session.ShowCondomToggle(_playerSeat, _style);
                SetEncounterButtonEnabled(condom, manual && !Session.CondomRequired);
            }

            SetEncounterButtonEnabled(terminal, manual);

            RefreshWardrobe();
            RefreshPositions();
        }

        void SelectPosition(EncounterStyle candidate)
        {
            if (_positionChoicesRevealRemaining > 0 || !Session.CanChoosePlayerPosition(candidate))
                return;

            SelectCueRequested?.Invoke();
            RequestPosition(candidate);
        }

        void RefreshPositions()
        {
            if (openCategoryIndex >= 0 && !icons[openCategoryIndex].Visible)
                openCategoryIndex = -1;

            for (var index = 0; index < icons.Length; index++)
                icons[index].SetPressedNoSignal(index == openCategoryIndex);

            Vector2 iconPosition = openCategoryIndex < 0 ? default : icons[openCategoryIndex].Position;

            if (openCategoryIndex == displayedCategory && target == displayedTarget && Size == displayedSize && iconPosition == displayedIcon)
            {
                foreach (PositionChoice choice in positionButtons)
                    RefreshChoice(choice);

                if (targetButton is not null)
                {
                    targetButton.Position = new Vector2(CategoryLeft, _insets.Top);
                    SetEncounterButtonEnabled(targetButton, !UsesEncounterAi);
                }

                return;
            }

            displayedCategory = openCategoryIndex;
            displayedTarget = target;
            displayedIcon = iconPosition;
            displayedSize = Size;
            targetButton = null;
            positionButtons.Clear();
            _positionScroll = null;
            positionRows = positions;

            foreach (Node previousPositionNode in positions.GetChildren())
            {
                positions.RemoveChild(previousPositionNode);
                previousPositionNode.QueueFree();
            }

            if (openCategoryIndex < 0)
                return;

            List<EncounterStyle> choices = categoryStyles[openCategoryIndex];
            bool grouped = HasClimaxTriplets((EncounterStyleCategory)openCategoryIndex, choices);
            int choicesPerRow = grouped ? ClimaxTripletSize : 1;
            float rightEdge = CategoryLeft - PositionMenuGap;
            int columnStep = PositionWidth + PositionGap;
            int count = choices.Count / choicesPerRow;
            int rowsPerColumn = Math.Max(MaxVisibleRows, (count + MaxColumns - 1) / MaxColumns);
            int visibleRows = Math.Min(count, MaxVisibleRows);

            // 0x47E5F0 centers the compact submenu on the category and constrains it to the category strip.
            int height = visibleRows * PositionRowStep - PositionGap;
            float minimumTop = Size.Y / 2 - MenuHalfHeight;
            float maximumTop = Size.Y / 2 + MenuHalfHeight - height;
            float centeredSubmenuTop = icons[openCategoryIndex].Position.Y + IconSize / 2 - height * 0.5f;
            float top = Mathf.Clamp(centeredSubmenuTop, minimumTop, maximumTop);

            if (rowsPerColumn > MaxVisibleRows)
            {
                int width = MaxColumns * columnStep - PositionGap;
                var bounds = new Rect2(rightEdge - width, top, width, height);
                positionRows = AddPositionScroll(bounds, rowsPerColumn * PositionRowStep - PositionGap, scrollOffsets, openCategoryIndex);
                rightEdge = width;
                top = 0;
            }

            for (var row = 0; row < count; row++)
            {
                int choiceIndex = row * choicesPerRow;
                var position = new Vector2(rightEdge - PositionWidth - row / rowsPerColumn * columnStep, top + row % rowsPerColumn * PositionRowStep);

                EncounterStyle caption = choices[choiceIndex + choicesPerRow - 1];
                PositionTarget color = grouped ? target : PositionColor(caption, extended);
                EncounterStyle selected = grouped ? choices[choiceIndex + TargetOffset(target)] : caption;
                AddPositionChoice(selected, position, PositionName(caption, extended), color);
            }

            if (grouped)
                AddTarget();
        }

        void StyleCaption(Control control, string text)
        {
            Font font = control.GetThemeDefaultFont();
            int fontSize = UiStyle.CommandFontSize;

            while (fontSize > 10 && font.GetStringSize(text, fontSize: fontSize).X > PositionWidth - 12)
                fontSize--;

            control.AddThemeFontSizeOverride("font_size", fontSize);
            control.AddThemeConstantOverride("outline_size", 1);
            control.AddThemeColorOverride("font_outline_color", Assets.Instance.Appearance.Header);
        }

        void AddPositionChoice(EncounterStyle style, Vector2 position, string text, PositionTarget color)
        {
            var button = new Button
            {
                Name = $"Position{style.NativeOrder}",
                AccessibilityName = text,
                Text = text,
                ClipText = true,
                Position = position
            };

            if (_positionScroll is not null)
                button.MouseFilter = MouseFilterEnum.Pass;

            positionRows.AddChild(button);
            StyleCaption(button, text);
            UiStyle.WhiteText(button);

            Theme rowTheme = color switch
            {
                PositionTarget.First => firstTheme,
                PositionTarget.Second => secondTheme,
                PositionTarget.Together => togetherTheme,
                _ => throw new ArgumentOutOfRangeException(nameof(color))
            };

            UiStyle.ApplyButtonStyle(button, rowTheme, rowGloss, UiStyle.CommandSize);

            if (color == PositionTarget.Together)
                AddGradient(button, togetherFill);

            var choice = new PositionChoice(button, style, rowTheme);
            positionButtons.Add(choice);
            RefreshChoice(choice);
            button.Pressed += () => SelectPosition(style);
        }

        void RefreshChoice(PositionChoice choice)
        {
            if (ReferenceEquals(choice.Style, _style))
                choice.Button.AddThemeStyleboxOverride("normal", choice.Theme.GetStylebox("hover", "Button"));
            else
                choice.Button.RemoveThemeStyleboxOverride("normal");

            SetEncounterButtonEnabled(choice.Button, Session.CanChoosePlayerPosition(choice.Style));
        }

        void AddTarget()
        {
            Button button;
            PositionTarget next;

            switch (target)
            {
                case PositionTarget.Together:
                    button = AddIcon(positions, "Target", "Together", "together");
                    button.Theme = specialTheme;
                    AddGradient(button, targetFill);
                    next = PositionTarget.First;

                    break;
                case PositionTarget.First:
                    button = AddIcon(positions, "Target", "First only", "first");
                    next = PositionTarget.Second;

                    break;
                case PositionTarget.Second:
                    button = AddIcon(positions, "Target", "Second only", "second");
                    button.Theme = UiStyle.ButtonTheme(pink, IconRadius);
                    next = PositionTarget.Together;

                    break;
                default:
                    throw new InvalidOperationException();
            }

            button.Position = new Vector2(CategoryLeft, _insets.Top);
            SetEncounterButtonEnabled(button, !UsesEncounterAi);
            targetButton = button;
            button.Pressed += CycleTarget;

            void CycleTarget()
            {
                target = next;
                bool focused = button.HasFocus();
                SelectCueRequested?.Invoke();
                RefreshPositions();

                if (focused)
                    positions.GetNode<Button>("Target").GrabFocus();
            }
        }

        void RefreshWardrobe()
        {
            bool available = Session.CanUsePlayerWardrobe(_style);
            SetEncounterButtonEnabled(drawer, available);
            drawer.Icon = drawerOpen ? closeDrawer : openDrawer;
            drawer.AccessibilityName = drawerOpen ? "Hide wardrobe controls" : "Show wardrobe controls";
            wardrobe.Visible = available && drawerOpen;
            var shown = 0;

            for (var wardrobeIndex = 0; wardrobeIndex < wardrobeButtons.Length; wardrobeIndex++)
            {
                if (wardrobeButtons[wardrobeIndex] is not { } button)
                    continue;

                var command = (EncounterWardrobeControl)wardrobeIndex;
                button.Visible = _motion.IsWardrobeControlVisible(command);
                SetEncounterButtonEnabled(button, available);

                if (button.Visible)
                {
                    shown++;
                    button.Position = drawer.Position - Vector2.Right * (IconStep * shown);
                    bool showOutfitActor = Session.PairMode == (int)EncounterPairMode.Female && command is EncounterWardrobeControl.Outfit or EncounterWardrobeControl.PartnerOutfit;

                    if (wardrobe.Visible && (showOutfitActor || Session.PairMode == (int)EncounterPairMode.Male))
                    {
                        bool initiator = Session.PlaybackRoles.InitiatorFeminine == (command == EncounterWardrobeControl.Outfit);
                        CampusEncounterSession.Participant participant = initiator ? Session.Initiator : Session.Recipient;
                        var label = $"{WardrobeLabels[wardrobeIndex]} ({participant.Actor.EncounterName})";
                        button.AccessibilityName = label;
                    }
                }
            }
        }
    }

    private Control AddPositionScroll(Rect2 bounds, int contentHeight, int[] offsets, int category)
    {
        const int fadeHeight = 32;
        const int dragThreshold = 8;
        float fade = fadeHeight / bounds.Size.Y;

        var gradient = new Gradient
        {
            Offsets =
            [
                0,
                fade,
                1 - fade,
                1
            ],
            Colors =
            [
                Colors.White,
                Colors.White,
                Colors.White,
                Colors.White
            ]
        };

        var mask = new TextureRect
        {
            Name = "PositionMask",
            Position = bounds.Position,
            Size = bounds.Size,
            Texture = new GradientTexture2D
            {
                Gradient = gradient,
                Width = 1,
                Height = (int)bounds.Size.Y,
                FillTo = Vector2.Down
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            ClipChildren = ClipChildrenMode.Only
        };

        _positionChoices.AddChild(mask);

        _positionScroll = new ScrollContainer
        {
            Name = "PositionScroll",
            Size = bounds.Size,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            MouseFilter = MouseFilterEnum.Stop,
            MouseForcePassScrollEvents = false,
            ScrollDeadzone = dragThreshold,
            FollowFocus = true
        };

        mask.AddChild(_positionScroll);

        var rows = new Control
        {
            Name = "Rows",
            CustomMinimumSize = new Vector2(bounds.Size.X, contentHeight),
            MouseFilter = MouseFilterEnum.Ignore
        };

        _positionScroll.AddChild(rows);
        VScrollBar bar = _positionScroll.GetVScrollBar();
        bar.MaxValue = contentHeight;
        bar.Page = bounds.Size.Y;
        bar.Value = offsets[category];
        double maxOffset = contentHeight - bounds.Size.Y;
        var atTop = true;
        var atBottom = true;
        UpdateFade(bar.Value);
        bar.ValueChanged += UpdateFade;

        return rows;

        void UpdateFade(double scroll)
        {
            offsets[category] = (int)scroll;

            if (atTop != scroll <= 0)
            {
                atTop = scroll <= 0;
                gradient.SetColor(0, atTop ? Colors.White : Colors.Transparent);
            }

            if (atBottom != scroll >= maxOffset)
            {
                atBottom = scroll >= maxOffset;
                gradient.SetColor(3, atBottom ? Colors.White : Colors.Transparent);
            }
        }
    }

    private static int TargetOffset(PositionTarget target)
    {
        // The two solo entries reverse their native role markers on some positions, but retain their left/right order.
        return target switch
        {
            PositionTarget.First => 0,
            PositionTarget.Second => 1,
            PositionTarget.Together => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
    }

    private static PositionTarget PositionColor(EncounterStyle style, bool extended)
    {
        return style.Stem switch
        {
            "h_10_02" or "h_13_05" or "h_14_02" => PositionTarget.Together,
            "h_10_13" or "h_10_14" or "h_10_15" or "h_10_16" or "h_10_17" or "h_10_18" or "h_10_19" or "h_10_21" or "h_10_23" or "h_11_12" when extended => PositionTarget.Together,
            "h_13_03" or "h_13_04" or "h_14_01" => PositionTarget.Second,
            _ when style.Category == (int)EncounterStyleCategory.CaressClimax => PositionTarget.Second,
            _ => PositionTarget.First
        };
    }

    private static ShaderMaterial GradientFill(Vector2 size, int radius, bool vertical)
    {
        UiAppearance appearance = Assets.Instance.Appearance;

        var fill = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/encounter_gradient.gdshader")
        };

        fill.SetShaderParameter("extent", size);
        fill.SetShaderParameter("radius", radius);
        fill.SetShaderParameter("vertical", vertical);
        fill.SetShaderParameter("blue", vertical ? appearance.Primary.Lightened(.25f) : appearance.Primary.Darkened(.14f));
        fill.SetShaderParameter("pink", vertical ? appearance.Selection.Lightened(.25f) : appearance.Selection.Darkened(.14f));

        return fill;
    }

    private static void AddGradient(Button button, ShaderMaterial fill)
    {
        var background = new ColorRect
        {
            Size = button.Size,
            Material = fill,
            ShowBehindParent = true,
            MouseFilter = MouseFilterEnum.Ignore
        };

        button.AddChild(background);
    }

    private void ShowAimIndicator()
    {
        if (_aimIndicator is null)
        {
            _aimIndicator = new Node2D
            {
                Name = "AimIndicator"
            };

            _aimIndicator.Draw += DrawAimIndicator;
            AddChild(_aimIndicator);
        }

        Vector2 center = Vector2.One * 0.5f;
        _touchAim = center;
        _aimIndicator.Position = center * Size;
        _aimIndicator.Show();
    }

    private void HideAimIndicator()
    {
        if (!_touchAim.HasValue)
            return;

        _aimIndicator!.Hide();
        _touchAim = null;
        _aimFinger = null;
    }

    private void DrawAimIndicator()
    {
        const float radius = 32;
        const float stroke = 2;
        const float dot = 2;
        Color outline = new(0, 0, 0, .4f);
        Color ink = new(1, 1, 1, .8f);
        _aimIndicator!.DrawCircle(Vector2.Zero, radius, outline, false, stroke * 2, true);
        _aimIndicator.DrawCircle(Vector2.Zero, radius, ink, false, stroke, true);
        _aimIndicator.DrawCircle(Vector2.Zero, dot + stroke * .5f, outline, antialiased: true);
        _aimIndicator.DrawCircle(Vector2.Zero, dot, ink, antialiased: true);
    }

    private void AddSpeedHint(Control layer)
    {
        const int width = 64;
        const int height = 224;

        _speedHint = new ColorRect
        {
            Name = "SpeedHint",
            MouseFilter = MouseFilterEnum.Ignore,
            Material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/ui/encounter_speed.gdshader")
            },
            Size = new Vector2(width, height),
            Position = new Vector2(_insets.Left + (IconSize - width) / 2, (FrameSize.Y - height) / 2),
            Visible = false
        };

        layer.AddChild(_speedHint);
        UiLayout.Anchor(_speedHint, LayoutPreset.CenterLeft);
    }

    private void HideSpeedHint()
    {
        if (_litChevrons == 0)
            return;

        _speedHint!.Hide();
        _litChevrons = 0;
    }

    private void RefreshSpeedHint()
    {
        if (_speedHint is null)
            return;

        if (Session.Ending || Session.AppliedInputMode != EncounterInputMode.Manual || !Session.CanAdjustSpeed(_style))
        {
            HideSpeedHint();

            return;
        }

        bool highlighted = _touchMode == TouchMode.Speed;

        if (_litChevrons == 0 || _speedHighlighted != highlighted)
        {
            const float idleOpacity = .85f;
            _speedHint.Modulate = highlighted ? Colors.White : new Color(Colors.White, idleOpacity);
            _speedHighlighted = highlighted;
        }

        const int chevronCount = 9;
        int lit = 1 + Mathf.RoundToInt(Mathf.InverseLerp(EncounterMotion.EncounterClock.MinimumSpeed, EncounterMotion.EncounterClock.MaximumSpeed, _clock.Speed) * (chevronCount - 1));

        if (_litChevrons == lit)
            return;

        ((ShaderMaterial)_speedHint.Material).SetShaderParameter("lit", lit);

        if (_litChevrons == 0)
            _speedHint.Show();

        _litChevrons = lit;
    }

    private void TickPositionChoicesReveal(double delta)
    {
        if (_positionChoicesRevealRemaining <= 0)
            return;

        _positionChoicesRevealRemaining = Math.Max(0, _positionChoicesRevealRemaining - delta);
        var opacity = (float)(1 - _positionChoicesRevealRemaining / PositionChoicesRevealSeconds);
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

    private Button AddIcon(Control parent, string name, string label, string icon)
    {
        var button = new Button
        {
            Name = name,
            AccessibilityName = label,
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            Icon = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg")
        };

        parent.AddChild(button);
        button.AddThemeConstantOverride("icon_max_width", IconSize - 8);
        Color accent = Assets.Instance.Appearance.Primary;

        if (_iconTheme is null || _iconAccent != accent)
        {
            _iconAccent = accent;
            _iconTheme = UiStyle.ButtonTheme(accent, IconRadius);
        }

        var size = new Vector2(IconSize, IconSize);
        _iconGloss ??= UiStyle.Gloss(size, IconRadius);
        UiStyle.ApplyButtonStyle(button, _iconTheme, _iconGloss, size);

        return button;
    }

    private static void SetEncounterButtonEnabled(Button button, bool enabled)
    {
        button.Disabled = !enabled;
        button.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
    }

    private readonly record struct PositionChoice(Button Button, EncounterStyle Style, Theme Theme);

    private enum PositionTarget
    {
        First,
        Together,
        Second
    }
}