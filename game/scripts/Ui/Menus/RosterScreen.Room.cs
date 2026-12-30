using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using Godot;
using NoticeRemovalReason = AAReborn.Gameplay.Class.Social.CampusSocialState.NoticeRemovalReason;
using static AAReborn.Ui.RosterBars;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Menus;

public partial class RosterScreen
{
    private const int BadgeWidth = 87;
    private const int BadgeHeight = 23;
    private const int BadgeFontSize = 12;
    private const int NameFontSize = 17;
    private const int ClubFontSize = 14;
    private const int MinimumSeatFontScale = 2;
    private const float BoardScale = 692f / 720;
    private readonly List<RoomSeat> _roomSeats = [];
    private RosterBars _bars = null!;
    private LabelFont _badgeFont;
    private RoomColors _boys = null!;
    private bool _builtInClassroom;
    private SubViewport? _classroom;
    private LabelFont _clubFont;
    private RoomColors _girls = null!;
    private LabelFont _nameFont;
    private StyleBoxFlat _playerBadge = null!;
    private StyleBoxFlat _seatFocus = null!;
    private int _seatFontScale;
    private StyleBoxFlat _teacher = null!;
    private StyleBoxFlat _vacancy = null!;

    private static string RoomText(string key, string fallback) => Assets.Instance.Strings.Get("roster." + key, fallback);

    // DEVIATION: original used bitmap seats and small icon-only controls. Keep the board and seating order with scalable text and larger labeled targets.
    public override void _Ready()
    {
        SetProcessInput(_statueRoster);
        TextureButton back = GetNode<TextureButton>("Cancel");
        back.Pressed += Back;
        TextureRect background = GetNode<TextureRect>("Background");
        background.Texture = Assets.Instance.Texture(BackgroundArt);

        if (background.Texture is null)
        {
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
        background.Resized += ResizeBackdrop;
        ResizeBackdrop();

        void ResizeBackdrop()
        {
            backdrop.SetShaderParameter("canvas", background.Size);
        }

        Control board = GetNode<Control>("Seats");
        board.Position = new Vector2(0, center - boardSize.Y / 2);
        UiLayout.Anchor(board, LayoutPreset.Center);

        FontFile font = UiFonts.CreateFace();
        font.Hinting = TextServer.Hinting.Normal;

        if (OS.HasFeature("android"))
        {
            // Use integral raster sizes above Godot's subpixel threshold so measurement and drawing share the same glyphs.
            _seatFontScale = Math.Max(MinimumSeatFontScale, Mathf.CeilToInt(GetViewport().GetOversampling()));
            font.Oversampling = _seatFontScale;
        }

        _bars = new RosterBars(this, back, BarLayout.Roster, UiFonts.Create(UiFonts.Weight.Semibold, font));
        _nameFont = new LabelFont(UiFonts.Create(UiFonts.Weight.Medium, font), NameFontSize);
        _clubFont = new LabelFont(_bars.Lettering, ClubFontSize);
        _badgeFont = new LabelFont(_bars.Lettering, BadgeFontSize);

        // DEVIATION: group system commands in the header and show only actions valid for the selected seat.
        if (!_campusRoster && !_selectPlayer)
        {
            _random = AddFooterButton("Random", SideInset, LayoutPreset.BottomLeft);
            _transferOut = AddFooterButton("TransferOut", RightColumn - FooterButtonWidth - ButtonGap, LayoutPreset.BottomRight, TextureButton.StretchModeEnum.Scale);
            _transferIn = AddFooterButton("TransferIn", RightColumn, LayoutPreset.BottomRight, TextureButton.StretchModeEnum.Scale);
            _clothes = AddFooterButton("Clothes", RightColumn, LayoutPreset.BottomRight);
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

    private TextureButton AddFooterButton(string name, int left, LayoutPreset anchor, TextureButton.StretchModeEnum stretch = TextureButton.StretchModeEnum.Keep)
    {
        var button = new TextureButton
        {
            Name = name,
            IgnoreTextureSize = true,
            StretchMode = stretch
        };

        AddChild(button);
        _bars.SetupFooter(button, left, anchor);

        return button;
    }

    private void RequestTransferOut()
    {
        RosterMember member = _draft!.Roster[_selected];
        TransferOutRequested?.Invoke($"{member.Family} {member.Given}".StripEdges());
    }

    internal void RefreshRoomAppearance()
    {
        if (GetNode<Label>("MissingAssets").Visible)
            return;

        if (_classroom is null || _builtInClassroom != GameSettings.Instance.UseBuiltInBackgrounds)
        {
            _classroom?.QueueFree();
            _classroom = RoomBackdrop.CreateBackdropSnapshot(this, (int)CampusRoom.Classroom);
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
        }

        if (!_campusRoster && !_selectPlayer)
        {
            ShaderMaterial primary = FooterFill(appearance.Primary);
            ShaderMaterial secondary = FooterFill(appearance.Primary.Darkened(.52f));
            SetAction(_clothes, "shirt", RoomText("wardrobe", "Wardrobe"), primary);
            SetAction(_transferOut, "out_2", RoomText("transferOut", "Transfer out"), secondary);
            SetAction(_transferIn, "in", RoomText("transferIn", "Transfer in"), primary);
            SetAction(_random, "dice", RoomText("randomizeClass", "Randomize"), secondary);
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
        Label badge = PlaceLabel(button, "Badge", new Rect2(3, seatSize.Y - BadgeHeight - 3, BadgeWidth, BadgeHeight), _badgeFont);
        badge.MaxLinesVisible = 1;
        badge.ClipText = true;
        Label family = Detail("Family", 8, _nameFont);
        Label given = Detail("Given", 31, _nameFont);
        Label club = Detail("Club", 62, _clubFont);

        var rule = new ColorRect
        {
            Color = new Color("14316055"),
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, rule, new Rect2(94, 58, 108, 1));

        var outline = new Panel
        {
            Name = "Selection",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };

        outline.AddThemeStyleboxOverride("panel", selection);
        Place(button, outline, new Rect2(Vector2.Zero, seatSize).Grow(2));
        var seat = new RoomSeat(button, outline, portrait, badge, family, given, club, rule);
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

        Label Detail(string name, int top, LabelFont font)
        {
            Label label = PlaceLabel(button, name, new Rect2(94, top, 110, 24), font);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.AddThemeColorOverride("font_color", RosterLabelColor);

            return label;
        }
    }

    private Control CreateVacancy(Button button, bool teacher, string caption)
    {
        Vector2 size = button.Size;

        if (!teacher)
            return AddPlus(button, new Rect2(Vector2.Zero, size));

        const int emblemWidth = 114;
        float center = (_campusRoster ? size.X : emblemWidth) / 2;

        var vacancy = new Control
        {
            Name = "Vacancy",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, vacancy, new Rect2(Vector2.Zero, size));

        var stamp = new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://game/textures/svgs/teacher_stamp.svg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(vacancy, stamp, new Rect2(center - 32, 18, 64, 39));
        FontVariation stampFont = UiFonts.Create(UiFonts.Weight.Semibold);
        stampFont.SpacingGlyph = 1;
        Label title = PlaceLabel(vacancy, "Teacher", new Rect2(center - emblemWidth / 2, 56, emblemWidth, 24), new LabelFont(stampFont, 13));

        title.AddThemeColorOverride("font_color", new Color("775234b8"));
        title.AddThemeColorOverride("font_shadow_color", new Color("ffe7c7ad"));
        title.AddThemeConstantOverride("shadow_offset_x", 0);
        title.AddThemeConstantOverride("shadow_offset_y", 2);
        title.Uppercase = true;
        title.Text = caption;

        if (!_campusRoster)
        {
            const int dividerX = 111;

            var divider = new ColorRect
            {
                Color = new Color("77523499"),
                MouseFilter = MouseFilterEnum.Ignore
            };

            Place(vacancy, divider, new Rect2(dividerX, 26, 1, 45));
            AddPlus(vacancy, new Rect2(dividerX, 0, size.X - dividerX, size.Y));
        }

        return vacancy;

        Label AddPlus(Control parent, Rect2 bounds)
        {
            Label add = _bars.RoomLabel(parent, teacher ? "Add" : "Vacancy", bounds, 22);
            add.AddThemeColorOverride("font_color", new Color("795536"));
            add.Text = "+";

            return add;
        }
    }

    private void RefreshRoomSeat(int index)
    {
        RoomSeat seat = _roomSeats[index];
        RosterMember? member = _draft?.Roster.GetValueOrDefault(index);
        bool teacher = index == ClassData.TeacherSeat;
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
            CampusRosterStatus status = ReadTargetStatus(index);
            button.Disabled = !status.CanTrack;
            button.Modulate = button.Disabled ? UiAppearance.DisabledTint : Colors.White;

            if (status.AtHome)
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
            SetSeatText(seat.Family, removed.Identity.Family, _nameFont);
            SetSeatText(seat.Given, removed.Identity.Given, _nameFont);
            SetSeatText(seat.Club, (uint)removed.Club < _draft.Clubs.Count ? _draft.Clubs[removed.Club].Name : "", _clubFont);
            PreviewRemovedMember(seat, button.IsHovered());

            return;
        }

        if (seat.Removed is not null)
        {
            seat.Removed = null;
            seat.Portrait.Visible = seat.Family.Visible = seat.Given.Visible = seat.Club.Visible = true;
            seat.RemovalMarker!.Hide();
        }

        seat.Badge.Visible = seat.Rule.Visible = member is not null;

        seat.SetPortrait(member?.PortraitImage);
        SetSeatText(seat.Family, member?.Family ?? "", _nameFont);
        SetSeatText(seat.Given, member?.Given ?? "", _nameFont);
        SetSeatText(seat.Club, member is null ? "" : _draft!.Clubs[member.Club].Name, _clubFont);

        if (member is null)
        {
            string caption = teacher ? RoomText("teacher", "Teacher") : $"{RoomText("empty", "Empty seat")} {index + 1}";
            button.AccessibilityName = caption;

            if (seat.Vacancy is not null)
                seat.Vacancy.Show();
            else if (teacher || !_campusRoster)
                seat.Vacancy = CreateVacancy(button, teacher, caption);

            return;
        }

        seat.Vacancy?.Hide();
        string badge = player ? RoomText("player", "PC") : Assets.Instance.Personalities.DisplayName(member.Personality);
        SetSeatText(seat.Badge, badge, _badgeFont);
        seat.Badge.AddThemeStyleboxOverride("normal", player ? _playerBadge : colors.Badge);
        seat.Badge.Size = new Vector2(Math.Min(BadgeWidth, _badgeFont.Typeface.GetStringSize(badge, fontSize: _badgeFont.Size).X + 16), BadgeHeight);
        button.AccessibilityName = $"{member.Given} {member.Family}".StripEdges();
    }

    private void SetSeatText(Label label, string text, LabelFont font)
    {
        label.Text = text;

        if (_seatFontScale == 0)
            return;

        // Populate the atlas before the first draw. Incremental uploads left gaps on Android with threaded rendering.
        int rasterSize = font.Size * _seatFontScale;

        foreach (var rune in text.EnumerateRunes())
            font.Typeface.GetCharSize(rune.Value, rasterSize);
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
        seat.Vacancy?.Hide();
        seat.Button.AccessibilityName = label;

        return true;
    }

    private sealed record RoomColors(StyleBoxFlat Paper, StyleBoxFlat Badge);

    private sealed record RoomSeat(Button Button, Panel Selection, TextureRect Portrait, Label Badge, Label Family, Label Given, Label Club, ColorRect Rule)
    {
        internal float PortraitRight => Portrait.Position.X + Portrait.Size.X;
        internal Vector2 Home { get; } = Button.Position;
        internal Control? Vacancy { get; set; }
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