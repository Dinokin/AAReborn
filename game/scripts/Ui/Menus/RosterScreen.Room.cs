using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using Godot;
using NoticeRemovalReason = AAReborn.Gameplay.Class.Social.CampusSocialState.NoticeRemovalReason;
using static AAReborn.Ui.Menus.ClassSetupScreen;
using static AAReborn.Ui.Menus.RosterBars;

namespace AAReborn.Ui.Menus;

public partial class RosterScreen
{
    private const int BadgeWidth = 87;
    private const int BadgeHeight = 23;
    private const int BadgeFontSize = 12;
    private const float BoardScale = 692f / 720;
    private readonly List<RoomSeat> _roomSeats = [];
    private RosterBars _bars = null!;
    private RoomColors _boys = null!;
    private bool _builtInClassroom;
    private SubViewport? _classroom;
    private Control _commands = null!;
    private RoomColors _girls = null!;
    private Button _menuButton = null!;
    private StyleBoxFlat _playerBadge = null!;
    private Button? _saveCommand;
    private StyleBoxFlat _seatFocus = null!;
    private StyleBoxFlat _teacher = null!;
    private StyleBoxFlat _vacancy = null!;

    private static string RoomText(string key, string fallback) => Assets.Instance.Strings.Get("roster." + key, fallback);

    // DEVIATION: original used bitmap seats and small icon-only controls. Keep the board and seating order with scalable text and larger labeled targets.
    public override void _Ready()
    {
        SetProcessInput(_statueRoster);
        _transferIn = GetNode<TextureButton>("TransferIn");
        _transferOut = GetNode<TextureButton>("TransferOut");
        TextureButton back = GetNode<TextureButton>("Cancel");
        back.Pressed += Back;
        TextureRect background = GetNode<TextureRect>("Background");
        background.Texture = LoadBackground();

        if (background.Texture is null)
        {
            _transferIn.Hide();
            _transferOut.Hide();
            back.Hide();
            GetNode<Label>("MissingAssets").Show();

            return;
        }

        _selectPlayer = !_campusRoster && GameSession.Instance.IsMorning;

        // Fit the classroom strip between the bars without scaling the seat text or controls.
        var backdrop = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/roster_backdrop.gdshader")
        };

        Vector2 boardSize = new(UiLayout.Frame.X, UiLayout.Frame.Y * BoardScale);
        float center = (HeaderHeight + FooterTop) / 2f;
        backdrop.SetShaderParameter("board_size", boardSize);
        backdrop.SetShaderParameter("strip", new Vector2(UiLayout.Frame.Y / 2 - center, center - HeaderHeight));
        background.Material = backdrop;
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        background.Resized += ResizeBackdrop;
        ResizeBackdrop();

        void ResizeBackdrop()
        {
            backdrop.SetShaderParameter("canvas", background.Size);
        }

        Control board = GetNode<Control>("Seats");
        board.Position = new Vector2(0, center - boardSize.Y / 2);
        UiLayout.Anchor(board, LayoutPreset.Center);
        _bars = new RosterBars(this, back);

        // DEVIATION: group system commands in the header and show only actions valid for the selected seat.
        _transferIn.Hide();
        _transferOut.Hide();

        if (!_campusRoster && !_selectPlayer)
        {
            _clothes = new TextureButton
            {
                Name = "Clothes",
                IgnoreTextureSize = true
            };

            _random = new TextureButton
            {
                Name = "Random",
                IgnoreTextureSize = true
            };

            AddChild(_clothes);
            AddChild(_random);
            _bars.SetupFooter(_random, SideInset, LayoutPreset.BottomLeft);
            _bars.SetupFooter(_transferOut, RightColumn - FooterButtonWidth - ButtonGap, LayoutPreset.BottomRight);
            _bars.SetupFooter(_transferIn, RightColumn, LayoutPreset.BottomRight);
            _bars.SetupFooter(_clothes, RightColumn, LayoutPreset.BottomRight);
            _transferIn.Pressed += PickCard;
            _transferOut.Pressed += RequestTransferOut;
            _clothes.Pressed += () => ActionRequested?.Invoke(MenuAction.Clothes, _clothes);
            _random.Pressed += Randomize;
        }

        if (_statueRoster)
        {
            AddRecordButtons();
        }
        else if (_campusRoster)
        {
            Label prompt = _bars.RoomLabel(this, "Prompt", new Rect2(SideInset, FooterTop, 1280 - 2 * SideInset, 720 - FooterTop), 20);
            UiLayout.Anchor(prompt, LayoutPreset.CenterBottom);
        }

        if (_conversationSubject is null)
            BuildCommands();

        _vacancy = Box(new Color("80593138"), 6, new Color("835c394d"));
        _boys = SeatColors("c9e4ff", "145daa");
        _girls = SeatColors("fad6ec", "b31871");
        _teacher = SeatPaper("fff0c8");
        _playerBadge = BadgeStyle(new Color("00765b"));
        StyleBoxFlat selected = Box(Colors.Transparent, 7, new Color("ffb000"));
        selected.SetBorderWidthAll(3);
        _seatFocus = Box(Colors.Transparent, 6, UiAppearance.Highlight);
        var seatSize = new Vector2(RosterSeatSize.X, Mathf.Round(RosterSeatSize.Y * BoardScale));

        for (var index = 0; index < SeatPositions.Length; index++)
            AddRoomSeat(board, index, selected, seatSize);

        ReloadRoster();
        RefreshRoomAppearance();

        if (_statueRoster)
            SelectPlayerOpinions();
    }

    private void RequestTransferOut()
    {
        RosterMember member = _draft!.Roster[_selected];
        TransferOutRequested?.Invoke($"{member.Family} {member.Given}".StripEdges());
    }

    private void BuildCommands()
    {
        _menuButton = new Button
        {
            Name = "Menu",
            ClipText = true
        };

        Place(this, _menuButton, new Rect2(RightColumn, (HeaderHeight - 40) / 2, MenuWidth, 40));
        UiLayout.Anchor(_menuButton, LayoutPreset.TopRight);
        _menuButton.AddThemeFontOverride("font", _bars.Lettering);
        _menuButton.AddThemeFontSizeOverride("font_size", 17);
        _menuButton.Pressed += ToggleCommands;
        WhiteText(_menuButton);

        _commands = new Control
        {
            Name = "Commands",
            Visible = false
        };

        Place(this, _commands, new Rect2(0, HeaderHeight, 1280, 720 - HeaderHeight));
        UiLayout.Anchor(_commands, LayoutPreset.FullRect);
        _commands.GuiInput += DismissOutside;

        var panel = new Panel
        {
            Name = "Panel"
        };

        const int rowHeight = 44;
        int offset = ReadCampusStatus is null ? 0 : rowHeight;
        Place(_commands, panel, new Rect2(RightColumn + MenuWidth - 184, 0, 184, 194 + offset));
        UiLayout.Anchor(panel, LayoutPreset.TopRight);

        if (ReadCampusStatus is not null)
        {
            _saveCommand = AddCommand(MenuAction.Save, 7);
            _saveCommand.Disabled = !CanSave;
        }

        AddCommand(MenuAction.Load, 7 + offset);
        AddCommand(MenuAction.Config, 51 + offset);
        AddCommand(MenuAction.Title, 99 + offset);
        AddCommand(MenuAction.Quit, 143 + offset);

        BindMenuFocus(panel);

        Button AddCommand(MenuAction action, int top)
        {
            var button = new Button
            {
                Name = action.ToString(),
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                ExpandIcon = true
            };

            Place(panel, button, new Rect2(7, top, 170, rowHeight));
            button.AddThemeFontOverride("font", _bars.Lettering);
            button.AddThemeFontSizeOverride("font_size", 16);
            button.AddThemeConstantOverride("icon_max_width", 26);
            button.AddThemeConstantOverride("h_separation", 12);
            WhiteText(button);
            button.Pressed += RunCommand;

            return button;

            void RunCommand()
            {
                _commands.Hide();
                ActionRequested?.Invoke(action, _menuButton);
            }
        }

        void DismissOutside(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                ToggleCommands();
        }
    }

    private void ToggleCommands()
    {
        bool hideFocus = GetViewport().GuiGetFocusOwner()?.HasFocus(true) != true;
        _commands.Visible = !_commands.Visible;

        if (_commands.Visible)
        {
            PickerOpened?.Invoke();
            (_saveCommand is { Disabled: false } ? _saveCommand : _commands.GetNode<Button>("Panel/Load")).GrabFocus(hideFocus);
        }
        else
        {
            PickerBacked?.Invoke();
            _menuButton.GrabFocus(hideFocus);
        }
    }

    internal void RefreshRoomAppearance()
    {
        if (MissingAssets)
            return;

        if (_classroom is null || _builtInClassroom != GameSettings.Instance.UseBuiltInBackgrounds)
        {
            _classroom?.QueueFree();
            _classroom = CampusRoomView.CreateBackdropSnapshot(this, (int)CampusRoom.Classroom);
            _builtInClassroom = GameSettings.Instance.UseBuiltInBackgrounds;
            var backdrop = (ShaderMaterial)GetNode<TextureRect>("Background").Material;
            backdrop.SetShaderParameter("classroom", _classroom.GetTexture());
        }

        UiAppearance appearance = Assets.Instance.Appearance;

        if (!_statueRoster)
            _bars.Refresh(RoomText("title", "Roster"));

        GetNode<TextureButton>("Cancel").AccessibilityName = RoomText("back", "Back");

        if (_statueRoster)
        {
            RefreshRecordBar();

            if (_recordMode == RecordMode.Ranking)
                RefreshRanking();
            else if (_recordMode == RecordMode.Book && _recordSubjectSeat >= 0)
                ShowOpinions(_recordSubjectSeat);
        }
        else if (_campusRoster)
        {
            GetNode<Label>("Prompt").Text = _conversationSubject is null ? RoomText("follow", "Select someone to follow") : RoomText("subject", "Select someone to talk about");

            if (_conversationSubject is not null)
                return;
        }

        _menuButton.Text = "☰  " + RoomText("menu", "Menu");
        _menuButton.AddThemeStyleboxOverride("normal", Box(appearance.Primary.Darkened(.14f), 20, appearance.Primary.Lightened(.7f)));
        _menuButton.AddThemeStyleboxOverride("hover", Box(appearance.Primary, 20, Colors.White));
        _menuButton.AddThemeStyleboxOverride("pressed", Box(appearance.Primary.Darkened(.3f), 20, Colors.White));
        _menuButton.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 20, new Color("ffcb43")));
        Panel panel = _commands.GetNode<Panel>("Panel");
        StyleBoxFlat background = Box(appearance.Header, 12, appearance.Primary.Lightened(.6f));
        background.ShadowColor = new Color("02153899");
        background.ShadowSize = 10;
        panel.AddThemeStyleboxOverride("panel", background);
        StyleBoxFlat normal = Box(Colors.Transparent, 7);
        StyleBoxFlat hover = Box(appearance.Primary.Darkened(.16f), 7);
        normal.ContentMarginLeft = hover.ContentMarginLeft = 12;

        if (_saveCommand is not null)
            SetCommand(MenuAction.Save, "disk", Assets.Instance.Strings.Get("bedroom.save", "Save"));

        SetCommand(MenuAction.Load, "folder", RoomText("load", "Load"));
        SetCommand(MenuAction.Config, "gear", RoomText("settings", "Settings"));
        SetCommand(MenuAction.Title, "home", RoomText("returnTitle", "Title"));
        SetCommand(MenuAction.Quit, "power", RoomText("quit", "Quit"));

        if (!_campusRoster && !_selectPlayer)
        {
            ShaderMaterial primary = FooterFill(appearance.Primary);
            ShaderMaterial secondary = FooterFill(appearance.Primary.Darkened(.52f));
            SetAction(_clothes, "shirt", RoomText("wardrobe", "Wardrobe"), primary);
            SetAction(_transferOut, "out_2", RoomText("transferOut", "Transfer out"), secondary);
            SetAction(_transferIn, "in", RoomText("transferIn", "Transfer in"), primary);
            SetAction(_random, "dice", RoomText("randomizeClass", "Randomize"), secondary);
        }

        void SetCommand(MenuAction action, string icon, string caption)
        {
            Button command = panel.GetNode<Button>(action.ToString());
            command.Text = caption;
            command.Icon = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");
            command.AddThemeStyleboxOverride("normal", normal);
            command.AddThemeStyleboxOverride("hover", hover);
            command.AddThemeStyleboxOverride("pressed", hover);
            command.AddThemeStyleboxOverride("focus", hover);
        }

        void SetAction(TextureButton button, string icon, string caption, ShaderMaterial material)
        {
            SetFooterCaption(button, caption);
            button.GetNode<ColorRect>("Fill").Material = material;
            button.GetNode<TextureRect>("Icon").Texture = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");
        }
    }

    private static RoomColors SeatColors(string paper, string badge) => new(SeatPaper(paper), BadgeStyle(new Color(badge)));

    private static StyleBoxFlat SeatPaper(string paper)
    {
        StyleBoxFlat card = Box(new Color(paper), 6, Colors.White);
        card.ShadowColor = new Color("45251c77");
        card.ShadowOffset = new Vector2(0, 2);
        card.ShadowSize = 3;

        return card;
    }

    private static StyleBoxFlat BadgeStyle(Color color)
    {
        StyleBoxFlat badge = Box(color, 11, Colors.White);
        badge.ContentMarginLeft = badge.ContentMarginRight = 6;

        return badge;
    }

    private void AddRoomSeat(Control board, int index, StyleBoxFlat selection, Vector2 seatSize)
    {
        var button = new Button
        {
            Name = $"Seat{index}"
        };

        Place(board, button, new Rect2(new Vector2(SeatPositions[index].X, Mathf.Round(SeatPositions[index].Y * BoardScale)), seatSize));
        button.AddThemeStyleboxOverride("focus", _seatFocus);
        button.Pressed += () => ActivateSeat(index);

        var portrait = new TextureRect
        {
            Name = "Portrait",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, portrait, new Rect2(6, 6, 81, seatSize.Y - 12));
        Label badge = _bars.RoomLabel(button, "Badge", new Rect2(3, seatSize.Y - BadgeHeight - 3, BadgeWidth, BadgeHeight), BadgeFontSize);
        badge.MaxLinesVisible = 1;
        badge.ClipText = true;
        Label family = Detail("Family", 8, 17);
        Label given = Detail("Given", 31, 17);
        Label club = Detail("Club", 62, 14);

        var rule = new ColorRect
        {
            Color = new Color("14316055"),
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, rule, new Rect2(94, 58, 108, 1));
        Label vacancy = _bars.RoomLabel(button, "Vacancy", new Rect2(Vector2.Zero, seatSize), 22);
        vacancy.AddThemeColorOverride("font_color", new Color("795536"));
        vacancy.Text = "+";

        var outline = new Panel
        {
            Name = "Selection",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };

        outline.AddThemeStyleboxOverride("panel", selection);
        Place(button, outline, new Rect2(Vector2.Zero, seatSize).Grow(2));
        var seat = new RoomSeat(button, outline, portrait, badge, family, given, club, rule, vacancy);
        _roomSeats.Add(seat);
        button.MouseEntered += Highlight;
        button.MouseExited += Highlight;

        void Highlight()
        {
            bool hovered = button.IsHovered();
            button.SelfModulate = !button.Disabled && hovered ? new Color(1.16f, 1.16f, 1.16f) : Colors.White;

            if (seat.Removed is not null)
                PreviewRemovedMember(seat, hovered);
        }

        Label Detail(string name, int top, int size)
        {
            Label label = _bars.RoomLabel(button, name, new Rect2(94, top, 110, 24), size);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.AddThemeColorOverride("font_color", RosterLabelColor);

            return label;
        }
    }

    private void RefreshRoomSeat(int index)
    {
        RoomSeat seat = _roomSeats[index];
        RosterMember? member = _draft?.Roster.GetValueOrDefault(index);
        bool teacher = index == SeatPositions.Length - 1;
        bool player = member is not null && index == _draft?.PlayerSeat;
        RoomColors colors = member?.Gender == (int)CardGender.Male ? _boys : _girls;
        StyleBoxFlat paper = member is null ? _vacancy : teacher ? _teacher : colors.Paper;
        Button button = seat.Button;
        button.AddThemeStyleboxOverride("normal", paper);
        button.AddThemeStyleboxOverride("pressed", paper);
        button.AddThemeStyleboxOverride("disabled", paper);
        button.AddThemeStyleboxOverride("hover", paper);
        button.Disabled = (_selectPlayer || _campusRoster) && member is null;

        if (_campusRoster && member is not null && !_statueRoster)
        {
            CampusRosterStatus? status = _conversationSubject is null ? ReadCampusStatus?.Invoke(index) : null;
            button.Disabled = _conversationSubject is { } eligible ? !eligible(index) : player || status is { CanTrack: false };
            button.Modulate = button.Disabled ? UiAppearance.DisabledTint : Colors.White;

            if (status is { AtHome: true })
            {
                const int homeSize = 24;

                var home = new TextureRect
                {
                    Name = "Home",
                    Texture = GD.Load<Texture2D>("res://game/textures/svgs/home.svg"),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    MouseFilter = MouseFilterEnum.Ignore
                };

                button.SetMeta(DisabledButtons.KeepColor, true);
                Place(button, home, new Rect2(seat.PortraitRight - homeSize, seat.Portrait.Position.Y, homeSize, homeSize));
            }
        }

        button.FocusMode = button.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
        seat.Selection.Visible = _selectPlayer ? player : index == _selected;

        if (member is null && _draft is not null && _draft.RemovedMembers.TryGetValue(index, out RemovedClassMember? removed) && ShowRemovalMarker(seat, (NoticeRemovalReason)removed.Reason))
        {
            seat.Removed = removed;
            seat.Badge.Hide();
            seat.Family.Text = removed.Identity.Family;
            seat.Given.Text = removed.Identity.Given;
            seat.Club.Text = (uint)removed.Club < _draft.Clubs.Count ? _draft.Clubs[removed.Club].Name : "";
            PreviewRemovedMember(seat, button.IsHovered());

            return;
        }

        if (seat.Removed is not null)
        {
            seat.Removed = null;
            seat.Portrait.Visible = seat.Family.Visible = seat.Given.Visible = seat.Club.Visible = true;
            seat.RemovalMarker!.Hide();
        }

        seat.Vacancy.Visible = !_campusRoster && member is null;
        seat.Badge.Visible = seat.Rule.Visible = member is not null;

        seat.SetPortrait(member?.PortraitImage);
        seat.Family.Text = member?.Family ?? "";
        seat.Given.Text = member?.Given ?? "";
        seat.Club.Text = member is null ? "" : _draft!.Clubs[member.Club].Name;

        if (member is null)
        {
            button.AccessibilityName = teacher ? RoomText("teacher", "Teacher") : $"{RoomText("empty", "Empty seat")} {index + 1}";

            return;
        }

        seat.Badge.Text = player ? RoomText("player", "PC") : Assets.Instance.Personalities.DisplayName(member.Personality);
        seat.Badge.AddThemeStyleboxOverride("normal", player ? _playerBadge : colors.Badge);
        seat.Badge.Size = new Vector2(Math.Min(BadgeWidth, _bars.Lettering.GetStringSize(seat.Badge.Text, fontSize: BadgeFontSize).X + 16), BadgeHeight);
        button.AccessibilityName = $"{member.Given} {member.Family}".StripEdges();
    }

    private void PreviewRemovedMember(RoomSeat seat, bool hovered)
    {
        if (hovered)
            seat.SetPortrait(new CardPortrait(seat.Removed!.Portrait));

        seat.RemovalMarker!.Visible = !hovered;
        seat.Portrait.Visible = seat.Family.Visible = seat.Given.Visible = hovered;
        seat.Club.Visible = seat.Rule.Visible = hovered && (!_statueRoster || _recordMode is RecordMode.Individual or RecordMode.Pair);
    }

    private static bool ShowRemovalMarker(RoomSeat seat, NoticeRemovalReason reason)
    {
        string icon;
        string label;

        switch (reason)
        {
            case NoticeRemovalReason.Recipient:
                icon = "memorial";
                label = RoomText("deceased", "Deceased");

                break;
            case NoticeRemovalReason.Initiator:
                icon = "handcuffs";
                label = RoomText("arrested", "Arrested");

                break;
            case NoticeRemovalReason.TeacherDismissal:
                icon = "dismissal";
                label = RoomText("dismissed", "Dismissed");

                break;
            default:
                return false;
        }

        if (seat.RemovalMarker is null)
        {
            const int markerSize = 64;
            var size = new Vector2(markerSize, markerSize);

            seat.RemovalMarker = new TextureRect
            {
                Name = "Removal",
                TextureFilter = TextureFilterEnum.LinearWithMipmaps,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore
            };

            Place(seat.Button, seat.RemovalMarker, new Rect2(((seat.Button.Size - size) / 2).Round(), size));
        }

        seat.RemovalMarker.Texture = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");
        seat.Vacancy.Hide();
        seat.Button.AccessibilityName = label;

        return true;
    }

    private sealed record RoomColors(StyleBoxFlat Paper, StyleBoxFlat Badge);

    private sealed record RoomSeat(Button Button, Panel Selection, TextureRect Portrait, Label Badge, Label Family, Label Given, Label Club, ColorRect Rule, Label Vacancy)
    {
        internal float PortraitRight => Portrait.Position.X + Portrait.Size.X;
        internal Vector2 Home { get; } = Button.Position;
        internal TextureRect? RemovalMarker { get; set; }
        internal RemovedClassMember? Removed { get; set; }
        internal RankDisplay? Rank { get; set; }
        internal Label? Opinion { get; set; }
        internal TextureRect? Lover { get; set; }
        private CardPortrait? PortraitSource { get; set; }

        internal void SetPortrait(CardPortrait? portrait)
        {
            if (PortraitSource == portrait)
                return;

            Portrait.Texture = portrait is null ? null : CharacterCardImages.PortraitTexture(portrait.Value);
            PortraitSource = portrait;
        }
    }
}