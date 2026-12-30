using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;
using static AAReborn.Ui.UiStyle;
using static AAReborn.Ui.RosterBars;

namespace AAReborn.Ui.Menus;

public partial class RosterScreen
{
    private const int FormerPartnerOpinion = 14;
    private const int SharedPartnerOpinion = 29;

    private const int OpinionWidth = 116;
    private const int OpinionPadding = 5;
    private const int OpinionFontSize = 13;
    private const int DetailWidth = 564;
    private const int DetailHeight = 36;
    private const int ColumnGap = 24;

    private static readonly string[] RecordNames =
    [
        "Opinions",
        "Individual stats",
        "Pair stats",
        "Rankings"
    ];

    private static readonly string[] RecordIcons =
    [
        "book",
        "person",
        "pair",
        "crown"
    ];

    private static readonly string[] OpinionNames =
    [
        "TOGETHER FOREVER",
        "I'll get you",
        "Unforgivable!",
        "Cheater!",
        "I hate that I...",
        "The lowest trash...",
        "Gone too far...",
        "What shall I do next",
        "Haven't spoken to",
        "Don't know",
        "Who?",
        "No interest",
        "I'm curious!",
        "Wanna get back together",
        "Former BF/GF",
        "Let's get married",
        "Mai waifu",
        "Lover, for now.",
        "I want to break up",
        "Overflowing love!",
        "Angel",
        "Like, but can't say it",
        "One-sided love...",
        "No doubt it's love!",
        "I think I like them...",
        "Shameless!",
        "Hate but love",
        "Best friend",
        "Good buddies",
        "Hole brothers/rod sisters",
        "Friend",
        "Sex friend",
        "Closer than friends, not quite lovers",
        "Normalfags go die",
        "Love rivals",
        "Classmate",
        "Piece of shit...",
        "Fated enemies",
        "You should die...",
        "10000 deaths not enough",
        "Love but hate",
        "Physically impossible",
        "Don't want to get involved",
        "Not good with these types",
        "Homeroom teacher",
        "Incompetent teacher",
        "Ideal teacher",
        "Teacher I've longed for",
        "Normal student",
        "Problem student",
        "Favorite student",
        "Special student",
        "Forbidden relationship",
        "Secret relationship",
        "Makes my heart throb",
        "Really pisses me off",
        "(´・ω・`)",
        "Really wanna fuck",
        "Slut",
        "Lewd promise",
        "Good chemistry"
    ];

    private static readonly NodePath SeatPosition = new("position");

    private static readonly string[] GradeNames =
    [
        "F",
        "E",
        "D",
        "C",
        "B",
        "A"
    ];

    private static readonly string[] ClubResults =
    [
        "Eliminated in 1st round",
        "Eliminated in 2nd round",
        "Best 8",
        "Best 4",
        "Runner-up",
        "Champion"
    ];

    private static readonly string[] Compatibility =
    [
        "Difficult",
        "Normal",
        "Good",
        "Great",
        "Perfect"
    ];

    private static readonly string[] PersonalLabels =
    [
        "Partner count",
        "Sexual partners count",
        "Rejected count",
        "Victory count",
        "Winning over someone count",
        "Classes skipped"
    ];

    private static readonly string[] GradeLabels =
    [
        "Academy grade",
        "Sport grade",
        "Club grade"
    ];

    private static readonly string[] PartnerLabels =
    [
        "First sexual partner",
        "First anal partner",
        "Latest sexual partner"
    ];

    private static readonly string[] ItemLabels =
    [
        "Lover’s item",
        "Friend’s item",
        "Sexual item"
    ];

    private static readonly string[] PairLabels =
    [
        "Total sex",
        "Vaginal sex",
        "Anal sex",
        "Condom used",
        "Climax",
        "Simultaneous climax",
        "Total cum",
        "Cum in vagina",
        "Cum in anal",
        "Cum swallowed"
    ];

    private readonly Dictionary<int, int?[]> _opinionsBySubject = [];
    private readonly List<TextureButton> _recordButtons = [];
    private Label _firstPick = null!;
    private Vector2[] _rankSlots = [];
    private Control? _rankingBoard;
    private RankingCategory _rankingCategory;
    private int[] _rankingOrder = [];
    private ShaderMaterial _recordActive = null!;
    private Control? _recordFocus;
    private Control? _recordModal;
    private RecordMode _recordMode;
    private ShaderMaterial _recordNormal = null!;
    private int _recordSubjectSeat = -1;
    private int? _recordTouch;
    private Vector2 _recordTouchStart;
    private Tween? _seatMotion;
    private bool _statueRoster;

    private void AddRecordButtons()
    {
        GetNode<Label>("Heading").Size = new Vector2(415, HeaderHeight);
        _recordNormal = FooterFill(Assets.Instance.Appearance.Primary);
        _recordActive = FooterFill(Assets.Instance.Appearance.Primary);
        _firstPick = _bars.RoomLabel(GetNode<Control>("Seats"), "FirstPick", new Rect2(0, 0, 27, 27), 17);
        _firstPick.AddThemeStyleboxOverride("normal", BadgeStyle(new Color("b26800")));
        _firstPick.Text = "1";
        _firstPick.Hide();
        const int step = FooterButtonWidth + ButtonGap;
        int left = (1280 - RecordNames.Length * step + ButtonGap) / 2;

        foreach (RecordMode mode in Enum.GetValues<RecordMode>())
        {
            var button = new TextureButton
            {
                Name = mode.ToString(),
                IgnoreTextureSize = true
            };

            AddChild(button);
            _bars.SetupFooter(button, left);
            button.Pressed += () => SetRecordMode(mode);
            _recordButtons.Add(button);
            left += step;
        }
    }

    private static string RecordName(RecordMode mode) => RoomText($"records.{mode}", RecordNames[(int)mode]);

    private void RefreshRecordBar()
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        _bars.Refresh(RecordName(_recordMode));
        ApplyFillColors(_recordNormal, appearance.Primary);
        ApplyFillColors(_recordActive, appearance.Primary, true);

        for (var index = 0; index < _recordButtons.Count; index++)
        {
            TextureButton button = _recordButtons[index];
            button.AccessibilityName = RecordName((RecordMode)index);
            button.GetNode<Label>("Caption").Text = button.AccessibilityName;
            button.GetNode<TextureRect>("Icon").Texture = GD.Load<Texture2D>($"res://game/textures/svgs/{RecordIcons[index]}.svg");
            button.GetNode<ColorRect>("Fill").Material = index == (int)_recordMode ? _recordActive : _recordNormal;
        }

        bool showClubs = _recordMode is RecordMode.Individual or RecordMode.Pair;

        for (var index = 0; index < _roomSeats.Count; index++)
        {
            RoomSeat seat = _roomSeats[index];
            seat.Club.Visible = seat.Rule.Visible = showClubs && _draft!.Roster.ContainsKey(index);
        }
    }

    public override void _Input(InputEvent input)
    {
        const int swipeDistance = 72;

        if (!_statueRoster || input is not (InputEventScreenTouch or InputEventScreenDrag))
            return;

        if (_recordModal is not null || !IsVisibleInTree())
        {
            _recordTouch = null;

            return;
        }

        if (input is InputEventScreenTouch touch)
        {
            if (touch.Pressed && !touch.LongPress)
            {
                _recordTouch = _recordTouch.HasValue ? null : touch.Index;
                _recordTouchStart = touch.Position;
            }
            else if (touch.Index == _recordTouch)
            {
                _recordTouch = null;
            }

            return;
        }

        if (input is not InputEventScreenDrag drag || drag.Index != _recordTouch)
            return;

        Vector2 delta = drag.Position - _recordTouchStart;

        if (Mathf.Abs(delta.X) < swipeDistance || Mathf.Abs(delta.X) <= Mathf.Abs(delta.Y))
            return;

        _recordTouch = null;
        PropagateNotification((int)NotificationScrollBegin);
        GetViewport().SetInputAsHandled();
        int next = (int)_recordMode + (delta.X < 0 ? 1 : -1);

        if ((uint)next < _recordButtons.Count)
            SetRecordMode((RecordMode)next);
    }

    private void SetRecordMode(RecordMode mode)
    {
        if (_recordModal is not null)
            return;

        if (mode == _recordMode)
        {
            if (mode == RecordMode.Pair && _recordSubjectSeat >= 0)
                ClearRecordSelection();

            return;
        }

        ClearRecordSelection();
        _recordMode = mode;
        RefreshRecordBar();

        if (mode == RecordMode.Ranking)
        {
            ShowRanking();
        }
        else
        {
            if (_rankingBoard is not null)
                HideRanking();

            if (mode == RecordMode.Book)
                SelectPlayerOpinions();
        }

        CardSelected?.Invoke();
    }

    private void SelectPlayerOpinions()
    {
        if (_draft?.PlayerSeat is { } player && _draft.Roster.ContainsKey(player))
            SelectRecordSubject(player);
    }

    private void SelectRecordSeat(int seat)
    {
        if (_recordModal is not null || _draft is null || !_draft.Roster.TryGetValue(seat, out RosterMember? member))
            return;

        switch (_recordMode)
        {
            case RecordMode.Individual:
                ShowIndividual(seat, member);

                break;
            case RecordMode.Pair when _recordSubjectSeat >= 0:
                if (_recordSubjectSeat == seat)
                    return;

                int owner = _recordSubjectSeat;
                ClearRecordSelection();
                ShowPair(owner, seat);

                break;
            case RecordMode.Pair:
            case RecordMode.Book:
                SelectRecordSubject(seat);

                break;
            case RecordMode.Ranking:
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(_recordMode));
        }

        SeatClicked?.Invoke();
    }

    private void SelectRecordSubject(int seat)
    {
        ClearRecordSelection();
        _recordSubjectSeat = seat;
        RoomSeat selected = _roomSeats[seat];
        selected.Selection.Show();

        if (_recordMode == RecordMode.Book)
        {
            ShowOpinions(seat);
        }
        else
        {
            _firstPick.Position = selected.Home + new Vector2(4, 4);
            _firstPick.MoveToFront();
            _firstPick.Show();
        }
    }

    private void ClearRecordSelection()
    {
        if (_recordSubjectSeat < 0)
            return;

        _roomSeats[_recordSubjectSeat].Selection.Hide();
        _recordSubjectSeat = -1;
        _firstPick.Hide();

        if (_recordMode == RecordMode.Book)
            foreach (RoomSeat seat in _roomSeats)
            {
                seat.Opinion?.Hide();
                seat.Lover?.Hide();
            }
    }

    private void RefreshPlayerLovers()
    {
        CampusSocialState social = GameSession.Instance.Social;
        int player = _draft?.PlayerSeat ?? -1;

        for (var owner = 0; owner < _roomSeats.Count; owner++)
        {
            RoomSeat seat = _roomSeats[owner];

            if (owner != player && social.HasLover(owner, player))
                ShowLover(seat);
            else
                seat.Lover?.Hide();
        }
    }

    private void ShowLover(RoomSeat seat)
    {
        if (seat.Lover is null)
        {
            const int size = 24;

            seat.Lover = new TextureRect
            {
                Name = "Lover",
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore
            };

            Place(seat.Button, seat.Lover, new Rect2(seat.Portrait.Position, new Vector2(size, size)));
        }

        seat.Lover.Texture = GD.Load<Texture2D>("res://game/textures/svgs/lover.svg");
        seat.Lover.Show();
    }

    private void ShowOpinions(int subject)
    {
        CampusSocialState social = GameSession.Instance.Social;

        if (!_opinionsBySubject.TryGetValue(subject, out int?[]? opinions))
        {
            opinions = new int?[_roomSeats.Count];

            for (var owner = 0; owner < opinions.Length; owner++)
                opinions[owner] = social.RosterOpinion(owner, subject);

            _opinionsBySubject.Add(subject, opinions);
        }

        Dictionary<int, RosterMember> roster = _draft!.Roster;
        var subjectGender = (CardGender)roster[subject].Gender;

        for (var owner = 0; owner < opinions.Length; owner++)
        {
            RoomSeat seat = _roomSeats[owner];

            if (!roster.TryGetValue(owner, out RosterMember? member))
                continue;

            if (opinions[owner] is { } index)
            {
                seat.Opinion ??= MakeBubble(seat.Button);
                Label bubble = seat.Opinion;
                CardGender? partnerGender = index == SharedPartnerOpinion ? (CardGender?)social.SharedPartnerGender(owner, subject) : null;
                bubble.Text = OpinionText(index, (CardGender)member.Gender, subjectGender, partnerGender);
                OpinionPalette palette = OpinionColors(index);
                ((StyleBoxFlat)bubble.GetThemeStylebox("normal")).BgColor = palette.Fill;
                bubble.AddThemeColorOverride("font_color", palette.Ink);
                bool wrapped = _bars.Lettering.GetStringSize(bubble.Text, fontSize: OpinionFontSize).X > OpinionWidth - OpinionPadding * 2;
                bubble.AddThemeFontSizeOverride("font_size", wrapped ? 12 : OpinionFontSize);

                if (wrapped && bubble.GetLineCount() > bubble.MaxLinesVisible)
                    bubble.AddThemeFontSizeOverride("font_size", 11);

                bubble.Show();
            }

            if (social.HasLover(owner, subject))
                ShowLover(seat);
        }
    }

    private static string OpinionText(int index, CardGender owner, CardGender subject, CardGender? partner)
    {
        return index switch
        {
            FormerPartnerOpinion => subject switch
            {
                CardGender.Male => RoomText("opinion.14.male", "Former BF"),
                CardGender.Female => RoomText("opinion.14.female", "Former GF"),
                _ => throw new ArgumentOutOfRangeException(nameof(subject))
            },
            SharedPartnerOpinion => partner switch
            {
                CardGender.Male when owner != subject => RoomText("opinion.29.rodSiblings", "Rod siblings"),
                CardGender.Female when owner != subject => RoomText("opinion.29.holeSiblings", "Hole siblings"),
                CardGender.Male when owner == CardGender.Male => RoomText("opinion.29.rodBrothers", "Rod brothers"),
                CardGender.Female when owner == CardGender.Female => RoomText("opinion.29.holeSisters", "Hole sisters"),
                CardGender.Male => RoomText("opinion.29.female", "Rod sisters"),
                CardGender.Female => RoomText("opinion.29.male", "Hole brothers"),
                null => RoomText("opinion.29", OpinionNames[index]),
                _ => throw new ArgumentOutOfRangeException(nameof(partner))
            },
            _ => RoomText($"opinion.{index}", OpinionNames[index])
        };
    }

    private static OpinionPalette OpinionColors(int index)
    {
        return index switch
        {
            >= 0 and <= 3 => new OpinionPalette(new Color("ff0000"), Colors.White),
            >= 4 and <= 7 => new OpinionPalette(new Color("d5acff"), Colors.Black),
            >= 8 and <= 11 => new OpinionPalette(Colors.White, Colors.Black),
            12 or 14 or >= 28 and <= 35 => new OpinionPalette(new Color("ccffcc"), Colors.Black),
            13 or >= 16 and <= 18 or >= 20 and <= 26 or 59 or 60 => new OpinionPalette(new Color("ffb5da"), Colors.Black),
            15 or 19 => new OpinionPalette(new Color("ed0fed"), Colors.White),
            27 => new OpinionPalette(new Color("00b158"), Colors.White),
            36 => new OpinionPalette(new Color("3333ff"), Colors.White),
            >= 37 and <= 43 or 58 => new OpinionPalette(new Color("ccffff"), Colors.Black),
            >= 44 and <= 51 => new OpinionPalette(new Color("ffff99"), Colors.Black),
            52 or 53 => new OpinionPalette(new Color("f09102"), Colors.White),
            >= 54 and <= 57 => new OpinionPalette(new Color("fcd726"), Colors.Black),
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    private Label MakeBubble(Button button)
    {
        Label bubble = _bars.RoomLabel(button, "Opinion", new Rect2(90, 60, OpinionWidth, 32), OpinionFontSize);
        StyleBoxFlat style = Box(Colors.White, 13, new Color("183458a0"));
        style.SetBorderWidthAll(1);
        style.ContentMarginLeft = style.ContentMarginRight = OpinionPadding;
        style.ContentMarginTop = style.ContentMarginBottom = 0;
        bubble.AddThemeStyleboxOverride("normal", style);
        bubble.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        bubble.AddThemeConstantOverride("line_spacing", -4);
        bubble.MaxLinesVisible = 2;
        Dot(new Rect2(-6, 2, 8, 8));
        Dot(new Rect2(-12, -3, 5, 5));

        return bubble;

        void Dot(Rect2 bounds)
        {
            var dot = new Panel
            {
                MouseFilter = MouseFilterEnum.Ignore
            };

            dot.AddThemeStyleboxOverride("panel", style);
            Place(bubble, dot, bounds);
        }
    }

    private void ShowIndividual(int seat, RosterMember member)
    {
        IndividualRecord record = GameSession.Instance.Social.ReadIndividualRecord(seat, member, _draft!.ProgressForSeat(seat));
        VBoxContainer rows = OpenRecordModal("IndividualRecord", member);
        var summary = new HBoxContainer();
        summary.AddThemeConstantOverride("separation", ColumnGap);
        rows.AddChild(summary);
        var personal = new VBoxContainer();
        var grades = new VBoxContainer();
        personal.AddThemeConstantOverride("separation", 0);
        grades.AddThemeConstantOverride("separation", 0);
        summary.AddChild(personal);
        summary.AddChild(grades);
        int attendance = record.Counters.Length - 1;

        for (var index = 0; index < attendance; index++)
            AddDetail(personal, RoomText($"personal.{index}", PersonalLabels[index]), record.Counters[index].ToString(CultureInfo.InvariantCulture), DetailColumn.Personal);

        AddDetail(grades, RoomText($"personal.{attendance}", PersonalLabels[attendance]), record.Counters[attendance].ToString(CultureInfo.InvariantCulture), DetailColumn.Grades);

        for (var index = 0; index < record.Grades.Length; index++)
        {
            int grade = record.Grades[index];

            string result = grade switch
            {
                < 0 or >= 6 => "—",
                _ when index == 2 => RoomText($"clubResult.{grade}", ClubResults[grade]),
                _ => RoomText($"grade.{grade}", GradeNames[grade])
            };

            AddDetail(grades, RoomText($"grades.{index}", GradeLabels[index]), result, DetailColumn.Grades);
        }

        for (var index = 0; index < record.Partners.Length; index++)
            AddDetail(rows, RoomText($"partner.{index}", PartnerLabels[index]), record.Partners[index]);

        for (var index = 0; index < record.Items.Length; index++)
            AddDetail(rows, RoomText($"item.{index}", ItemLabels[index]), record.Items[index]);

        if (!string.IsNullOrWhiteSpace(record.Notes))
        {
            Label notes = DetailText(rows, record.Notes, HorizontalAlignment.Left);
            notes.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            notes.CustomMinimumSize = new Vector2(DetailWidth, DetailHeight);
        }
    }

    private void ShowPair(int ownerSeat, int targetSeat)
    {
        RosterMember owner = _draft!.Roster[ownerSeat];
        PairRecord record = GameSession.Instance.Social.ReadPairRecord(ownerSeat, owner, _draft.ProgressForSeat(ownerSeat), targetSeat);
        VBoxContainer rows = OpenRecordModal("PairRecord", owner, _draft.Roster[targetSeat]);
        string compatibility = record.Compatibility is { } band ? RoomText($"compatibility.{band}", Compatibility[band]) : "—";
        AddDetail(rows, RoomText("compatibility", "H compatibility"), compatibility);

        for (var index = 0; index < record.Counters.Length; index++)
        {
            var number = record.Counters[index].ToString(CultureInfo.InvariantCulture);

            if (index >= (int)EncounterCounterKind.WeightedFinishes)
                number += " " + RoomText("cc", "cc");

            AddDetail(rows, RoomText($"pair.{index}", PairLabels[index]), number);
        }
    }

    private void AddDetail(VBoxContainer rows, string caption, string result, DetailColumn column = DetailColumn.Full)
    {
        var row = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(column == DetailColumn.Full ? rows.CustomMinimumSize.X : (DetailWidth - ColumnGap) / 2, DetailHeight)
        };

        row.AddThemeConstantOverride("separation", 12);
        rows.AddChild(row);
        Label field = DetailText(row, caption, HorizontalAlignment.Left);
        field.SizeFlagsStretchRatio = column == DetailColumn.Personal ? 3.6f : 1.1f;
        Label score = DetailText(row, string.IsNullOrEmpty(result) ? "—" : result, HorizontalAlignment.Right);

        if (column != DetailColumn.Full)
        {
            field.AddThemeFontSizeOverride("font_size", 15);
            score.AddThemeFontSizeOverride("font_size", 15);
        }

        score.AddThemeColorOverride("font_color", new Color("075394"));

        rows.AddChild(new ColorRect
        {
            Color = new Color("b7cde3"),
            CustomMinimumSize = new Vector2(0, 1)
        });
    }

    private Label DetailText(Control parent, string text, HorizontalAlignment alignment)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };

        label.AddThemeColorOverride("font_color", RosterLabelColor);
        label.AddThemeFontSizeOverride("font_size", 17);

        if (alignment == HorizontalAlignment.Right)
            label.AddThemeFontOverride("font", _bars.Lettering);

        parent.AddChild(label);

        return label;
    }

    private VBoxContainer OpenRecordModal(string name, RosterMember owner, RosterMember? target = null)
    {
        _recordFocus = GetViewport().GuiGetFocusOwner();

        var view = new ColorRect
        {
            Name = name,
            Color = new Color("061736ab")
        };

        AddChild(view);
        view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _recordModal = view;
        view.GuiInput += DismissOutside;

        var panel = new Panel
        {
            Name = "Record",
            MouseFilter = MouseFilterEnum.Stop
        };

        const int profileWidth = 176;
        int detailWidth = target is null ? DetailWidth : 380;
        int panelWidth = profileWidth + detailWidth + 56;
        Place(view, panel, new Rect2((1280 - panelWidth) / 2, 90, panelWidth, 540));
        UiLayout.Anchor(panel, LayoutPreset.Center);
        panel.AddThemeStyleboxOverride("panel", Box(new Color("fffcf5"), 14, Colors.White));
        var header = new Panel();
        Place(panel, header, new Rect2(2, 2, panelWidth - 4, 56));
        header.AddThemeStyleboxOverride("panel", Box(Assets.Instance.Appearance.Primary.Darkened(.24f), 12));
        Label title = _bars.RoomLabel(header, "Title", new Rect2(24, 0, panelWidth - 100, 56), 21);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.Text = "★  " + RecordName(_recordMode);

        var close = new TextureButton
        {
            Name = "Close",
            IgnoreTextureSize = true,
            AccessibilityName = Assets.Instance.Strings.Get("common.close", "Close")
        };

        panel.AddChild(close);
        _bars.SetupClose(close, new Vector2(panelWidth - 62, 6));
        close.Pressed += CloseRecordModal;

        var profiles = new Panel
        {
            Name = "Profiles"
        };

        profiles.AddThemeStyleboxOverride("panel", Box(new Color("d9eaff"), 10));
        Place(panel, profiles, new Rect2(14, 72, profileWidth, 454));

        if (target is null)
        {
            Profile(owner, 98, 212);
        }
        else
        {
            Profile(owner, 1, 160);
            Label arrow = _bars.RoomLabel(profiles, "Direction", new Rect2(0, 207, profileWidth, 40), 26);
            arrow.Text = "\u2193";
            arrow.AddThemeColorOverride("font_color", RosterLabelColor);
            Profile(target, 247, 160);
        }

        var scroll = new ScrollContainer
        {
            Name = "Details",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = FocusModeEnum.All
        };

        Place(panel, scroll, new Rect2(profileWidth + 32, 72, detailWidth + 20, 454));

        var rows = new VBoxContainer
        {
            Name = "Rows",
            CustomMinimumSize = new Vector2(detailWidth, 0)
        };

        rows.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(rows);
        close.FocusNeighborLeft = close.FocusNeighborRight = new NodePath(".");
        scroll.FocusNeighborLeft = scroll.FocusNeighborRight = new NodePath(".");
        close.FocusNeighborTop = close.FocusNeighborBottom = close.FocusPrevious = close.FocusNext = close.GetPathTo(scroll);
        scroll.FocusNeighborTop = scroll.FocusNeighborBottom = scroll.FocusPrevious = scroll.FocusNext = scroll.GetPathTo(close);
        close.GrabFocus(true);

        return rows;

        void DismissOutside(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                CloseRecordModal();
        }

        void Profile(RosterMember member, int top, int height)
        {
            var cover = new CardCover
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
            };

            cover.ShowPng(member.NativeCard);
            Place(profiles, cover, new Rect2(8, top + 8, profileWidth - 16, height));
            Label fullName = _bars.RoomLabel(profiles, "Name", new Rect2(4, top + height + 12, profileWidth - 8, 26), 16);
            fullName.Text = DisplayName(member);
            fullName.AddThemeColorOverride("font_color", RosterLabelColor);
        }
    }

    private void CloseRecordModal()
    {
        RemoveRecordView(ref _recordModal);
        _recordFocus?.GrabFocus(true);
        _recordFocus = null;
        PickerBacked?.Invoke();
    }

    private void ShowRanking()
    {
        _rankingCategory = RankingCategory.Wisdom;
        _rankingOrder = _draft!.Roster.Keys.Order().ToArray();

        if (_rankSlots.Length == 0)
            _rankSlots = _roomSeats.Select(static seat => seat.Home).OrderBy(static home => home.Y).ThenBy(static home => home.X).ToArray();

        var board = new Panel
        {
            Name = "RankingBoard"
        };

        _rankingBoard = board;
        const int tabWidth = 154;
        const int tabHeight = 42;
        const int padding = 4;
        RankingCategory[] categories = Enum.GetValues<RankingCategory>();
        int width = tabWidth * categories.Length + padding * 2;
        Place(this, board, new Rect2((1280 - width) / 2, (HeaderHeight - tabHeight) / 2 - padding, width, tabHeight + padding * 2));
        UiLayout.Anchor(board, LayoutPreset.CenterTop);
        board.AddThemeStyleboxOverride("panel", Box(Assets.Instance.Appearance.Header.Darkened(.25f), 25, new Color("84bcff")));
        var group = new ButtonGroup();

        foreach (RankingCategory category in categories)
        {
            var button = new Button
            {
                Name = category.ToString(),
                ButtonGroup = group,
                ToggleMode = true,
                ClipText = true,
                ButtonPressed = category == _rankingCategory
            };

            Place(board, button, new Rect2(padding + (int)category * tabWidth, padding, tabWidth, tabHeight));
            button.AddThemeFontOverride("font", _bars.Lettering);
            button.AddThemeFontSizeOverride("font_size", 17);
            WhiteText(button);
            button.Pressed += Choose;

            void Choose()
            {
                if (_rankingCategory == category)
                    return;

                _rankingCategory = category;
                RefreshRanking();
                CardSelected?.Invoke();
            }
        }

        StyleBoxFlat trackStyle = Box(new Color("14294b30"), 5);
        int vacant = _rankingOrder.Length;

        for (var index = 0; index < _roomSeats.Count; index++)
        {
            RoomSeat seat = _roomSeats[index];

            if (!_draft.Roster.ContainsKey(index))
            {
                seat.Button.Position = _rankSlots[vacant++];

                continue;
            }

            seat.Button.MoveToFront();
            seat.Button.SetMeta(DisabledButtons.KeepColor, true);
            seat.Button.Disabled = true;
            seat.Button.FocusMode = FocusModeEnum.None;
            seat.Button.SelfModulate = Colors.White;
            seat.Badge.Visible = index == _draft.PlayerSeat;
            seat.Badge.Position = new Vector2(3, 3);
            seat.Rank ??= CreateRankDisplay(seat, trackStyle);
            seat.Rank.Frame.Show();
        }

        RefreshRanking();
    }

    private RankDisplay CreateRankDisplay(RoomSeat seat, StyleBoxFlat trackStyle)
    {
        var frame = new Panel
        {
            Name = "Rank",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(seat.Button, frame, new Rect2(Vector2.Zero, seat.Button.Size));
        Label number = _bars.RoomLabel(frame, "Number", new Rect2(12, 68, 69, 25), 16);

        var track = new Panel
        {
            Name = "Track",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(frame, track, new Rect2(94, 70, 104, 10));
        track.AddThemeStyleboxOverride("panel", trackStyle);

        var bar = new Panel
        {
            Name = "Bar",
            MouseFilter = MouseFilterEnum.Ignore
        };

        track.AddChild(bar);

        return new RankDisplay(frame, number, bar);
    }

    private void HideRanking()
    {
        RemoveRecordView(ref _rankingBoard);
        BeginSeatMotion();

        foreach (RoomSeat seat in _roomSeats)
        {
            if (seat.Rank is null)
            {
                seat.Button.Position = seat.Home;

                continue;
            }

            seat.Rank.Frame.Hide();
            seat.Button.RemoveMeta(DisabledButtons.KeepColor);
            seat.Button.Disabled = false;
            seat.Button.FocusMode = FocusModeEnum.All;
            seat.Badge.Show();
            seat.Badge.Position = new Vector2(3, seat.Button.Size.Y - BadgeHeight - 3);
            MoveSeat(seat, seat.Home);
        }
    }

    private void BeginSeatMotion()
    {
        _seatMotion?.Kill();
        _seatMotion = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
    }

    private void MoveSeat(RoomSeat seat, Vector2 destination)
    {
        _seatMotion!.TweenProperty(seat.Button, SeatPosition, destination, .48);
    }

    private void RefreshRanking()
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        StyleBoxFlat normal = Box(Colors.Transparent, 21);
        StyleBoxFlat hover = Box(appearance.Primary, 21);
        StyleBoxFlat selected = Box(appearance.Primary.Lightened(.15f), 21, UiAppearance.Highlight);

        foreach (RankingCategory category in Enum.GetValues<RankingCategory>())
        {
            Button button = _rankingBoard!.GetNode<Button>(category.ToString());
            button.Text = RoomText($"ranking.{category}", category.ToString());
            button.AddThemeStyleboxOverride("normal", normal);
            button.AddThemeStyleboxOverride("hover", hover);
            button.AddThemeStyleboxOverride("pressed", selected);
            button.AddThemeStyleboxOverride("hover_pressed", selected);
        }

        CampusSocialState social = GameSession.Instance.Social;
        Span<float> scores = stackalloc float[SeatPositions.Length];

        for (var position = 0; position < _rankingOrder.Length; position++)
        {
            int seat = _rankingOrder[position];
            float score = social.RankingScore(seat, (int)_rankingCategory);
            scores[seat] = score;
            int slot = position;

            while (slot > 0 && scores[_rankingOrder[slot - 1]] < score)
            {
                _rankingOrder[slot] = _rankingOrder[slot - 1];
                slot--;
            }

            _rankingOrder[slot] = seat;
        }

        BeginSeatMotion();
        StyleBoxFlat plain = Box(Colors.Transparent, 6);
        StyleBoxFlat badge = BadgeStyle(appearance.Header);
        StyleBoxFlat fill = Box(appearance.Primary, 5);

        for (var position = 0; position < _rankingOrder.Length; position++)
        {
            int index = _rankingOrder[position];
            RoomSeat seat = _roomSeats[index];
            RankDisplay rank = seat.Rank!;
            MoveSeat(seat, _rankSlots[position]);
            bool player = index == _draft!.PlayerSeat;

            Color accent = position switch
            {
                0 => new Color("ffcd36"),
                1 => new Color("bbcadd"),
                2 => new Color("ed985e"),
                _ => player ? appearance.Selection : appearance.Primary
            };

            bool medal = position < 3;
            var number = (position + 1).ToString(CultureInfo.InvariantCulture);
            rank.Number.Text = medal ? "\u2605 " + number : "#" + number;
            rank.Number.AddThemeColorOverride("font_color", medal ? RosterLabelColor : Colors.White);
            rank.Frame.AddThemeStyleboxOverride("panel", medal || player ? Box(Colors.Transparent, 6, accent) : plain);
            rank.Number.AddThemeStyleboxOverride("normal", medal || player ? BadgeStyle(accent) : badge);
            rank.Bar.Size = new Vector2(rank.Bar.GetParent<Panel>().Size.X * scores[index], 10);
            rank.Bar.AddThemeStyleboxOverride("panel", medal || player ? Box(accent, 5) : fill);
        }
    }

    private static string DisplayName(RosterMember member) => $"{member.Family} {member.Given}".Trim();

    private static void RemoveRecordView(ref Control? view)
    {
        if (view is null)
            return;

        view.GetParent().RemoveChild(view);
        view.QueueFree();
        view = null;
    }

    private enum RecordMode
    {
        Book,
        Individual,
        Pair,
        Ranking
    }

    private enum RankingCategory
    {
        Wisdom,
        Strength,
        Popularity
    }

    private sealed record RankDisplay(Panel Frame, Label Number, Panel Bar);
    private readonly record struct OpinionPalette(Color Fill, Color Ink);

    private enum DetailColumn
    {
        Full,
        Personal,
        Grades
    }
}