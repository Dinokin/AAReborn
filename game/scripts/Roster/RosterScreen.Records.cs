using System.Globalization;
using Godot;

public partial class RosterScreen
{
    private enum RecordMode
    {
        Book = 0,
        Individual = 1,
        Pair = 2,
        Ranking = 3
    }
    private enum RankingCategory
    {
        Wisdom = 0,
        Strength = 1,
        Popularity = 2,
    }

    private const int IndividualMainCounterCount = 5;
    private const int IndividualGradeCount = 3;
    private const int ValidIndividualGradeCount = 6;
    private const int FirstVolumeCounter = 6;
    private const int IndividualCounterX = 784;
    private const int IndividualSecondaryCounterX = 1016;
    private const int IndividualCounterTop = 136;
    private const int RecordRowStep = 43;
    private const int GradeTop = 179;
    private const int GradeX = 937;
    private const int GradeWidth = 112;
    private const int RecordLineHeight = 24;
    private const int PartnersTop = 351;
    private const int ItemsTop = 480;
    private const int RecordTextX = 600;
    private const int RecordTextWidth = 433;
    private const int PartnerFontSize = 16;
    private const int RecordNotesFontSize = 15;
    private const int MaximumNotesLines = 4;
    private const int PairCounterX = 810;
    private const float RecordModalOpacity = .55f;
    private const int RankingButtonLeft = 664;
    private const int RankingButtonStep = 72;
    private const int RankingButtonTop = 552;
    private const int FirstRankingButtonArt = 4;
    private const int RankingRowsPerColumn = 15;
    private const int RankingColumnStep = 560;
    private const int RankingTop = 120;
    private const int RankingRowStep = 32;
    private const int RankingNameInset = 154;
    private const int RankingNameWidth = 280;
    private const int RankingNameFontSize = 25;
    private const int RankingBarInset = 441;
    private const int RankingBarTopInset = 2;
    private const int RankingBarWidth = 182;
    private const int RankingBarHeight = 28;
    private const int CounterWidth = 70;
    private const int CounterFontSize = 20;
    private const int CounterUnitLeftInset = 2;
    private const int CounterUnitTopInset = 3;
    private const int CounterUnitWidth = 20;
    private const int CounterUnitFontSize = 13;
    private static readonly Vector2 RecordFrameSize = new(1280, 720);
    private static readonly Vector2 RankingBoardSize = new(1280, 656);
    private static readonly Vector2 RankingButtonSize = new(48, 48);
    private static readonly Rect2 RosterOpinionBounds = new(
        82,
        5,
        125,
        30);
    private static readonly Rect2 RosterLoverBounds = new(
        57,
        9,
        22,
        22);
    private static readonly Rect2 IndividualRecordBounds = new(
        209,
        99,
        862,
        522);
    private static readonly Rect2 IndividualCoverBounds = new(
        310,
        142,
        200,
        300);
    private static readonly Rect2 IndividualNotesBounds = new(
        244,
        482,
        330,
        100);
    private static readonly Rect2 PairRecordBounds = new(
        418,
        99,
        444,
        520);
    private static readonly Rect2 FirstPairCoverBounds = new(
        453,
        130,
        145,
        218);
    private static readonly Rect2 SecondPairCoverBounds = new(
        453,
        370,
        145,
        218);
    private static readonly Rect2 PairCompatibilityBounds = new(
        728,
        136,
        112,
        24);
    private static readonly Rect2 RecordHeaderBounds = new(
        0,
        0,
        1280,
        64);
    private static readonly Rect2 RankingBackgroundBounds = new(
        0,
        0,
        1280,
        720);
    private static readonly Rect2 RankingTitleBounds = new(
        928,
        472,
        208,
        144);
    private static readonly string[] RecordNames = ["Book", "Individual stats", "Pair stats", "Ranking"];
    private static readonly string[] RecordArt = ["21", "19", "18", "17"];
    private static readonly int[] RecordButtonX = [926, 1008, 1080, 1152];
    private static readonly string[] RankingNames = ["Wisdom", "Strength", "Popularity"];
    private readonly List<TextureButton> _recordButtons = [];
    private readonly Dictionary<int, int?[]> _opinionsBySubject = [];
    private bool _statueRoster;
    private RecordMode _recordMode;
    private int _recordSubjectSeat = -1;
    private RankingCategory _rankingCategory;
    private int[] _rankingOrder = [];
    private Control? _recordModal;
    private Control? _rankingBoard;
    private Control? _rankingRows;

    private void AddRecordButtons()
    {
        for (int modeIndex = 0; modeIndex < RecordNames.Length; modeIndex++)
        {
            var mode = (RecordMode)modeIndex;
            string recordButtonName = RecordNames[modeIndex];
            string recordButtonArt = $"sp_07_01_{RecordArt[modeIndex]}.tga";
            var button = AddFooterButton(recordButtonName, recordButtonArt, RecordButtonX[modeIndex]);
            button.Disabled = mode == RecordMode.Book;
            button.Pressed += () => SetRecordMode(mode);
            _recordButtons.Add(button);
        }
    }

    private void SetRecordMode(RecordMode mode)
    {
        if (_recordModal is not null || mode == _recordMode)
        {
            return;
        }

        ClearRecordSelection();
        _recordMode = mode;
        for (int buttonIndex = 0; buttonIndex < _recordButtons.Count; buttonIndex++)
        {
            _recordButtons[buttonIndex].Disabled = buttonIndex == (int)mode;
            RefreshButtonArt(_recordButtons[buttonIndex]);
        }
        if (mode == RecordMode.Ranking)
        {
            ShowRanking();
        }
        else
        {
            RemoveRecordView(ref _rankingRows);
            RemoveRecordView(ref _rankingBoard);
        }
        CardSelected?.Invoke();
    }

    private void SelectRecordSeat(int seat)
    {
        if (_recordModal is not null || _recordMode == RecordMode.Ranking ||
            _draft is null || !_draft.Roster.TryGetValue(seat, out var member))
        {
            return;
        }

        switch (_recordMode)
        {
            case RecordMode.Individual:
                ShowIndividual(seat, member);
                break;
            case RecordMode.Pair when _recordSubjectSeat >= 0:
                if (_recordSubjectSeat == seat)
                {
                    return;
                }

                ShowSelectedPair(seat, member);
                break;
            case RecordMode.Pair:
                SelectRecordSubject(seat);
                break;
            case RecordMode.Book:
                SelectRecordSubject(seat);
                ShowOpinions(seat);
                break;
            case RecordMode.Ranking:
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(_recordMode), _recordMode, null);
        }
        SeatClicked?.Invoke();
    }

    private void SelectRecordSubject(int seat)
    {
        ClearRecordSelection();
        _recordSubjectSeat = seat;
        _seats[seat].Selection.Show();
    }

    private void ShowSelectedPair(int seat, RosterMember member)
    {
        int ownerSeat = _recordSubjectSeat;
        ClearRecordSelection();
        int pairOwnerSeat = ownerSeat;
        int pairTargetSeat = seat;
        global::RosterMember ownerMember = _draft!.Roster[ownerSeat];
        ShowPair(
            pairOwnerSeat,
            pairTargetSeat,
            ownerMember,
            member);
    }

    private void ClearRecordSelection()
    {
        if (_recordSubjectSeat >= 0)
        {
            _seats[_recordSubjectSeat].Selection.Hide();
        }

        _recordSubjectSeat = -1;
        foreach (var seat in _seats)
        {
            seat.Button.GetNodeOrNull<TextureRect>("Opinion")?.Hide();
            seat.Button.GetNodeOrNull<TextureRect>("Lover")?.Hide();
        }
    }

    private void ShowOpinions(int subject)
    {
        var social = ClassSaves.Instance.Social;
        if (!_opinionsBySubject.TryGetValue(subject, out var opinions))
        {
            opinions = Enumerable.Range(0, _seats.Count)
                .Select(
                    ownerSeat => social.RosterOpinion(ownerSeat, subject))
                .ToArray();
            _opinionsBySubject.Add(subject, opinions);
        }
        for (int ownerSeat = 0; ownerSeat < opinions.Length; ownerSeat++)
        {
            if (opinions[ownerSeat] is not { } opinion)
            {
                continue;
            }

            int opinionOwnerSeat = ownerSeat;
            string opinionArt = $"sp_09_04_{opinion:00}.tga";
            SetSeatStatusArt(
                opinionOwnerSeat,
                "Opinion",
                opinionArt,
                RosterOpinionBounds);
            if (social.HasLover(ownerSeat, subject))
            {
                SetSeatStatusArt(
                    ownerSeat,
                    "Lover",
                    "sp_09_02_03.tga",
                    RosterLoverBounds);
            }
        }
    }

    private void SetSeatStatusArt(
        int seat,
        string name,
        string file,
        Rect2 bounds)
    {
        var button = _seats[seat].Button;
        var image = button.GetNodeOrNull<TextureRect>(name);
        if (image is null)
        {
            global::Godot.Control statusParent = button;
            global::Godot.Texture2D? statusTexture = Texture(file);
            image = AddRecordImage(statusParent, statusTexture, bounds);
            image.Name = name;
        }
        else
        {
            image.Texture = Texture(file);
        }

        image.Show();
    }

    private NativeMemberState? SavedMember(int seat)
    {
        if (_draft?.NativeState?.Members.TryGetValue(seat, out var saved) == true &&
            _draft.RetainsMember(seat, saved))
        {
            return saved;
        }

        return null;
    }

    private void ShowIndividual(int seat, RosterMember member)
    {
        var view = OpenRecordModal(
            "IndividualRecord",
            "sp_13_01_00.bmp",
            "sp_13_01_01.bmp",
            IndividualRecordBounds);
        global::Godot.Control coverParent = view;
        global::Godot.Texture2D? coverTexture = RosterCard.CoverTexture(member);
        AddRecordImage(coverParent, coverTexture, IndividualCoverBounds);
        var social = ClassSaves.Instance.Social;
        global::CampusSocialState socialState = social;
        int recordSeat = seat;
        global::RosterMember recordMember = member;
        global::NativeMemberState? savedMember = SavedMember(seat);
        var individualRecord = socialState.ReadIndividualRecord(recordSeat, recordMember, savedMember);
        individualRecord.Counters[0] = social.RomanceCounter(seat, 0) ?? individualRecord.Counters[0];
        individualRecord.Counters[2] = social.RomanceCounter(seat, 1) ?? individualRecord.Counters[2];
        individualRecord.Counters[3] = social.LiveVictoryCount(seat);
        individualRecord.Counters[5] = social.LiveClassesSkipped(seat);
        for (int counterIndex = 0; counterIndex < IndividualMainCounterCount; counterIndex++)
        {
            global::Godot.Control counterParent = view;
            int counterY = IndividualCounterTop + counterIndex * RecordRowStep;
            AddCounter(
                counterParent,
                IndividualCounterX,
                counterY,
                individualRecord.Counters[counterIndex]);
        }

        AddCounter(
            view,
            IndividualSecondaryCounterX,
            IndividualCounterTop,
            individualRecord.Counters[5]);
        for (int detailSlot = 0; detailSlot < IndividualGradeCount; detailSlot++)
        {
            int assessmentOutcome = individualRecord.Grades[detailSlot];
            string art = assessmentOutcome is >= 0 and < ValidIndividualGradeCount ? $"sp_13_0{(detailSlot == 2 ? 5 : 4)}_{assessmentOutcome:00}.bmp" : "sp_13_03_00.bmp";
            global::Godot.Control gradeParent = view;
            global::Godot.Texture2D? gradeTexture = Texture(art);
            float gradeY = GradeTop + detailSlot * RecordRowStep;
            global::Godot.Rect2 gradeBounds = new Rect2(
                GradeX,
                gradeY,
                GradeWidth,
                RecordLineHeight);
            AddRecordImage(gradeParent, gradeTexture, gradeBounds);
            if (string.IsNullOrEmpty(individualRecord.Partners[detailSlot]))
            {
                global::Godot.Control partnerPlaceholderParent = view;
                global::Godot.Texture2D? partnerPlaceholderTexture = Texture("sp_13_03_00.bmp");
                float partnerPlaceholderY = PartnersTop + detailSlot * RecordRowStep;
                global::Godot.Rect2 partnerPlaceholderBounds = new Rect2(
                    GradeX,
                    partnerPlaceholderY,
                    GradeWidth,
                    RecordLineHeight);
                AddRecordImage(partnerPlaceholderParent, partnerPlaceholderTexture, partnerPlaceholderBounds);
            }
            else
            {
                global::Godot.Control partnerParent = view;
                string partnerName = individualRecord.Partners[detailSlot];
                float partnerY = PartnersTop + detailSlot * RecordRowStep;
                global::Godot.Rect2 partnerBounds = new Rect2(
                    RecordTextX,
                    partnerY,
                    RecordTextWidth,
                    RecordLineHeight);
                AddRecordLabel(
                    partnerParent,
                    partnerName,
                    partnerBounds,
                    PartnerFontSize,
                    HorizontalAlignment.Right);
            }

            if (!string.IsNullOrEmpty(individualRecord.Items[detailSlot]))
            {
                global::Godot.Control itemParent = view;
                string itemText = individualRecord.Items[detailSlot];
                float itemY = ItemsTop + detailSlot * RecordRowStep;
                global::Godot.Rect2 itemBounds = new Rect2(
                    RecordTextX,
                    itemY,
                    RecordTextWidth,
                    RecordLineHeight);
                AddRecordLabel(
                    itemParent,
                    itemText,
                    itemBounds,
                    RecordNotesFontSize,
                    HorizontalAlignment.Center);
            }
        }
        var notes = AddRecordLabel(
            view,
            individualRecord.Notes,
            IndividualNotesBounds,
            RecordNotesFontSize);
        notes.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        notes.MaxLinesVisible = MaximumNotesLines;
        notes.VerticalAlignment = VerticalAlignment.Top;
    }

    private void ShowPair(
        int ownerSeat,
        int targetSeat,
        RosterMember ownerMember,
        RosterMember targetMember)
    {
        var view = OpenRecordModal(
            "PairRecord",
            "sp_13_06_00.bmp",
            "sp_13_06_01.bmp",
            PairRecordBounds);
        global::Godot.Control ownerCoverParent = view;
        global::Godot.Texture2D? ownerCoverTexture = RosterCard.CoverTexture(ownerMember);
        AddRecordImage(ownerCoverParent, ownerCoverTexture, FirstPairCoverBounds);
        global::Godot.Control targetCoverParent = view;
        global::Godot.Texture2D? targetCoverTexture = RosterCard.CoverTexture(targetMember);
        AddRecordImage(targetCoverParent, targetCoverTexture, SecondPairCoverBounds);
        global::CampusSocialState socialState = ClassSaves.Instance.Social;
        int pairOwnerSeat = ownerSeat;
        global::RosterMember pairOwnerMember = ownerMember;
        global::NativeMemberState? savedOwner = SavedMember(ownerSeat);
        var pairRecord = socialState.ReadPairRecord(
            pairOwnerSeat,
            pairOwnerMember,
            savedOwner,
            targetSeat);
        if (pairRecord.Compatibility is { } band)
        {
            global::Godot.Control compatibilityParent = view;
            string compatibilityArt = $"sp_13_07_{band:00}.bmp";
            global::Godot.Texture2D? compatibilityTexture = Texture(compatibilityArt);
            AddRecordImage(compatibilityParent, compatibilityTexture, PairCompatibilityBounds);
        }

        for (int counterIndex = 0; counterIndex < pairRecord.Counters.Length; counterIndex++)
        {
            global::Godot.Control counterParent = view;
            int counterY = GradeTop + counterIndex * RecordRowStep;
            int counterValue = pairRecord.Counters[counterIndex];
            bool isVolume = counterIndex >= FirstVolumeCounter;
            AddCounter(
                counterParent,
                PairCounterX,
                counterY,
                counterValue,
                isVolume);
        }
    }

    private Control OpenRecordModal(
        string name,
        string header,
        string panel,
        Rect2 bounds)
    {
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        var view = new ColorRect
        {
            Name = name,
            Size = RecordFrameSize,
            Color = new Color(
                0,
                0,
                0,
                RecordModalOpacity),
            MouseFilter = MouseFilterEnum.Stop,
        };
        view.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                CloseRecordModal();
            }
        };
        AddChild(view);
        _recordModal = view;
        global::Godot.Control headerParent = view;
        global::Godot.Texture2D? headerTexture = Texture(header);
        AddRecordImage(headerParent, headerTexture, RecordHeaderBounds);
        global::Godot.Control panelParent = view;
        global::Godot.Texture2D? panelTexture = Texture(panel);
        AddRecordImage(panelParent, panelTexture, bounds);

        return view;
    }

    private void CloseRecordModal()
    {
        RemoveRecordView(ref _recordModal);
        PickerBacked?.Invoke();
    }

    private void ShowRanking()
    {
        _rankingCategory = RankingCategory.Wisdom;
        _rankingOrder = _draft?.Roster.Keys.Order().ToArray() ?? [];
        var board = new Control
        {
            Name = "RankingBoard",
            Size = RankingBoardSize,
            MouseFilter = MouseFilterEnum.Stop,
        };
        // Draw over the roster and behind its shared footer buttons.
        AddChild(board);
        global::Godot.Node rankingBoard = board;
        int boardChildIndex = GetNode<Control>("Seats").GetIndex() + 1;
        MoveChild(rankingBoard, boardChildIndex);
        _rankingBoard = board;
        global::Godot.Control boardParent = board;
        global::Godot.Texture2D? boardBackground = Texture("sp_13_00_00.bmp");
        AddRecordImage(boardParent, boardBackground, RankingBackgroundBounds);
        for (int categoryIndex = 0; categoryIndex < RankingNames.Length; categoryIndex++)
        {
            var category = (RankingCategory)categoryIndex;
            var button = new TextureButton
            {
                Name = RankingNames[categoryIndex],
                AccessibilityName = RankingNames[categoryIndex],
            };
            int buttonX = RankingButtonLeft + categoryIndex * RankingButtonStep;
            button.Position = new Vector2(buttonX, RankingButtonTop);
            button.Size = RankingButtonSize;
            button.IgnoreTextureSize = true;
            button.StretchMode = TextureButton.StretchModeEnum.Scale;
            string buttonArt = $"sp_13_00_{categoryIndex + FirstRankingButtonArt:00}.tga";
            button.TextureNormal = Texture(buttonArt);
            board.AddChild(button);
            StyleButton(button, "sp_03_00_10.bmp");
            button.Pressed += () =>
            {
                if (_rankingCategory == category)
                {
                    return;
                }

                _rankingCategory = category;
                RefreshRanking();
                CardSelected?.Invoke();
            };
        }
        RefreshRanking();
    }

    private void RefreshRanking()
    {
        RemoveRecordView(ref _rankingRows);
        var rows = new Control
        {
            Name = "RankingRows",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _rankingBoard!.AddChild(rows);
        _rankingRows = rows;
        global::Godot.Control titleParent = rows;
        string rankingTitleArt = $"sp_13_00_{(int)_rankingCategory + 1:00}.tga";
        global::Godot.Texture2D? rankingTitleTexture = Texture(rankingTitleArt);
        AddRecordImage(titleParent, rankingTitleTexture, RankingTitleBounds);
        if (_draft is null)
        {
            return;
        }

        var social = ClassSaves.Instance.Social;
        var ranking = _rankingOrder.Select(
            seat =>
            {
                int rankingCategory = (int)_rankingCategory;
                float score = social.RankingScore(seat, rankingCategory);

                return (Seat: seat, Score: score);
            })
            .OrderByDescending(
                entry => entry.Score)
            .ToArray();
        _rankingOrder = ranking.Select(
            entry => entry.Seat).ToArray();
        var bar = Texture("sp_13_00_07.tga");
        int position = 0;
        foreach (var entry in ranking)
        {
            float columnX = position < RankingRowsPerColumn ? 0 : RankingColumnStep;
            float rowY = RankingTop + (position < RankingRowsPerColumn ? position : position - RankingRowsPerColumn) * RankingRowStep;
            position++;
            global::Godot.Control nameParent = rows;
            string memberName = DisplayName(_draft.Roster[entry.Seat]);
            float nameX = columnX + RankingNameInset;
            global::Godot.Rect2 nameBounds = new Rect2(
                nameX,
                rowY,
                RankingNameWidth,
                RankingRowStep);
            AddRecordLabel(
                nameParent,
                memberName,
                nameBounds,
                RankingNameFontSize,
                color: Colors.White);
            if (bar is not null && entry.Score > 0)
            {
                var region = new AtlasTexture
                {
                    Atlas = bar,
                };
                float regionWidth = bar.GetWidth() * entry.Score;
                int regionHeight = bar.GetHeight();
                region.Region = new Rect2(
                    0,
                    0,
                    regionWidth,
                    regionHeight);
                region.FilterClip = true;
                global::Godot.Control barParent = rows;
                global::Godot.Texture2D barTexture = region;
                float barX = columnX + RankingBarInset;
                float barY = rowY + RankingBarTopInset;
                float barWidth = RankingBarWidth * entry.Score;
                global::Godot.Rect2 barBounds = new Rect2(
                    barX,
                    barY,
                    barWidth,
                    RankingBarHeight);
                AddRecordImage(barParent, barTexture, barBounds);
            }
        }
    }

    private static string DisplayName(RosterMember member)
    {
        return $"{member.Family} {member.Given}".Trim();
    }

    private static void RemoveRecordView(ref Control? view)
    {
        if (view is null)
        {
            return;
        }

        view.GetParent().RemoveChild(view);
        view.QueueFree();
        view = null;
    }

    private static void AddCounter(
        Control parent,
        int rightX,
        int y,
        int counterValue,
        bool volume = false)
    {
        global::Godot.Control counterParent = parent;
        string counterText = counterValue.ToString(CultureInfo.InvariantCulture);
        float counterX = rightX - CounterWidth;
        global::Godot.Rect2 counterBounds = new Rect2(
            counterX,
            y,
            CounterWidth,
            RecordLineHeight);
        AddRecordLabel(
            counterParent,
            counterText,
            counterBounds,
            CounterFontSize,
            HorizontalAlignment.Right);
        if (volume)
        {
            global::Godot.Control unitParent = parent;
            float unitX = rightX + CounterUnitLeftInset;
            float unitY = y + CounterUnitTopInset;
            global::Godot.Rect2 unitBounds = new Rect2(
                unitX,
                unitY,
                CounterUnitWidth,
                RecordLineHeight);
            AddRecordLabel(
                unitParent,
                "cc",
                unitBounds,
                CounterUnitFontSize);
        }
    }

    private static Label AddRecordLabel(
        Control parent,
        string text,
        Rect2 bounds,
        int fontSize,
        HorizontalAlignment align = HorizontalAlignment.Left,
        Color? color = null)
    {
        var label = new Label
        {
            Text = text,
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        global::Godot.Label recordLabel = label;
        global::Godot.StringName fontColorName = "font_color";
        global::Godot.Color textColor = color ?? new Color("#2a1c15");
        recordLabel.AddThemeColorOverride(fontColorName, textColor);
        parent.AddChild(label);

        return label;
    }

    private static TextureRect AddRecordImage(Control parent, Texture2D? texture, Rect2 bounds)
    {
        var image = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Texture = texture,
            Position = bounds.Position,
            Size = bounds.Size,
        };
        parent.AddChild(image);

        return image;
    }
}
