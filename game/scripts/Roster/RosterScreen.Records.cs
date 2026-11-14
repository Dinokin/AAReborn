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
    private int _recordSeat = -1;
    private RankingCategory _rankingCategory;
    private int[] _rankingOrder = [];
    private Control? _recordModal;
    private Control? _rankingBoard;
    private Control? _rankingRows;

    private void AddRecordButtons()
    {
        for (int index = 0; index < RecordNames.Length; index++)
        {
            var mode = (RecordMode)index;
            string computedName = RecordNames[index];
            string computedAsset = $"sp_07_01_{RecordArt[index]}.tga";
            var button = AddFooterButton(computedName, computedAsset, RecordButtonX[index]);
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
        for (int index = 0; index < _recordButtons.Count; index++)
        {
            _recordButtons[index].Disabled = index == (int)mode;
            RefreshButtonArt(_recordButtons[index]);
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
            case RecordMode.Pair when _recordSeat >= 0:
                if (_recordSeat == seat)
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
        _recordSeat = seat;
        _seats[seat].Selection.Show();
    }

    private void ShowSelectedPair(int seat, RosterMember member)
    {
        int first = _recordSeat;
        ClearRecordSelection();
        int computedOwner = first;
        int computedTarget = seat;
        global::RosterMember computedFirst = _draft!.Roster[first];
        ShowPair(
            computedOwner,
            computedTarget,
            computedFirst,
            member);
    }

    private void ClearRecordSelection()
    {
        if (_recordSeat >= 0)
        {
            _seats[_recordSeat].Selection.Hide();
        }

        _recordSeat = -1;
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
                    owner => social.RosterOpinion(owner, subject))
                .ToArray();
            _opinionsBySubject.Add(subject, opinions);
        }
        for (int owner = 0; owner < opinions.Length; owner++)
        {
            if (opinions[owner] is not { } opinion)
            {
                continue;
            }

            int computedSeat = owner;
            string computedFile = $"sp_09_04_{opinion:00}.tga";
            SetSeatStatusArt(
                computedSeat,
                "Opinion",
                computedFile,
                RosterOpinionBounds);
            if (social.HasLover(owner, subject))
            {
                SetSeatStatusArt(
                    owner,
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
            global::Godot.Control computedParent19 = button;
            global::Godot.Texture2D? computedTexture13 = Texture(file);
            image = AddRecordImage(computedParent19, computedTexture13, bounds);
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
        global::Godot.Control computedParent = view;
        global::Godot.Texture2D? computedTexture = RosterCard.CoverTexture(member);
        AddRecordImage(computedParent, computedTexture, IndividualCoverBounds);
        var social = ClassSaves.Instance.Social;
        global::CampusSocialState receiverSocial = social;
        int computedSeat2 = seat;
        global::RosterMember computedMember = member;
        global::NativeMemberState? computedSaved = SavedMember(seat);
        var record = receiverSocial.ReadIndividualRecord(computedSeat2, computedMember, computedSaved);
        record.Counters[0] = social.RomanceCounter(seat, 0) ?? record.Counters[0];
        record.Counters[2] = social.RomanceCounter(seat, 1) ?? record.Counters[2];
        record.Counters[3] = social.LiveVictoryCount(seat);
        record.Counters[5] = social.LiveClassesSkipped(seat);
        for (int index = 0; index < IndividualMainCounterCount; index++)
        {
            global::Godot.Control computedParent2 = view;
            int computedY = IndividualCounterTop + index * RecordRowStep;
            AddCounter(
                computedParent2,
                IndividualCounterX,
                computedY,
                record.Counters[index]);
        }

        AddCounter(
            view,
            IndividualSecondaryCounterX,
            IndividualCounterTop,
            record.Counters[5]);
        for (int index = 0; index < IndividualGradeCount; index++)
        {
            int grade = record.Grades[index];
            string art = grade is >= 0 and < ValidIndividualGradeCount ? $"sp_13_0{(index == 2 ? 5 : 4)}_{grade:00}.bmp" : "sp_13_03_00.bmp";
            global::Godot.Control computedParent3 = view;
            global::Godot.Texture2D? computedTexture2 = Texture(art);
            float computedY4 = GradeTop + index * RecordRowStep;
            global::Godot.Rect2 computedBounds = new Rect2(
                GradeX,
                computedY4,
                GradeWidth,
                RecordLineHeight);
            AddRecordImage(computedParent3, computedTexture2, computedBounds);
            if (string.IsNullOrEmpty(record.Partners[index]))
            {
                global::Godot.Control computedParent4 = view;
                global::Godot.Texture2D? computedTexture3 = Texture("sp_13_03_00.bmp");
                float computedY5 = PartnersTop + index * RecordRowStep;
                global::Godot.Rect2 computedBounds2 = new Rect2(
                    GradeX,
                    computedY5,
                    GradeWidth,
                    RecordLineHeight);
                AddRecordImage(computedParent4, computedTexture3, computedBounds2);
            }
            else
            {
                global::Godot.Control computedParent5 = view;
                string computedText = record.Partners[index];
                float computedY6 = PartnersTop + index * RecordRowStep;
                global::Godot.Rect2 computedBounds3 = new Rect2(
                    RecordTextX,
                    computedY6,
                    RecordTextWidth,
                    RecordLineHeight);
                AddRecordLabel(
                    computedParent5,
                    computedText,
                    computedBounds3,
                    PartnerFontSize,
                    HorizontalAlignment.Right);
            }

            if (!string.IsNullOrEmpty(record.Items[index]))
            {
                global::Godot.Control computedParent6 = view;
                string computedText2 = record.Items[index];
                float computedY7 = ItemsTop + index * RecordRowStep;
                global::Godot.Rect2 computedBounds4 = new Rect2(
                    RecordTextX,
                    computedY7,
                    RecordTextWidth,
                    RecordLineHeight);
                AddRecordLabel(
                    computedParent6,
                    computedText2,
                    computedBounds4,
                    RecordNotesFontSize,
                    HorizontalAlignment.Center);
            }
        }
        var notes = AddRecordLabel(
            view,
            record.Notes,
            IndividualNotesBounds,
            RecordNotesFontSize);
        notes.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        notes.MaxLinesVisible = MaximumNotesLines;
        notes.VerticalAlignment = VerticalAlignment.Top;
    }

    private void ShowPair(
        int owner,
        int target,
        RosterMember first,
        RosterMember second)
    {
        var view = OpenRecordModal(
            "PairRecord",
            "sp_13_06_00.bmp",
            "sp_13_06_01.bmp",
            PairRecordBounds);
        global::Godot.Control computedParent7 = view;
        global::Godot.Texture2D? computedTexture4 = RosterCard.CoverTexture(first);
        AddRecordImage(computedParent7, computedTexture4, FirstPairCoverBounds);
        global::Godot.Control computedParent8 = view;
        global::Godot.Texture2D? computedTexture5 = RosterCard.CoverTexture(second);
        AddRecordImage(computedParent8, computedTexture5, SecondPairCoverBounds);
        global::CampusSocialState receiverSocial2 = ClassSaves.Instance.Social;
        int computedSeat3 = owner;
        global::RosterMember computedMember2 = first;
        global::NativeMemberState? computedSaved2 = SavedMember(owner);
        var record = receiverSocial2.ReadPairRecord(
            computedSeat3,
            computedMember2,
            computedSaved2,
            target);
        if (record.Compatibility is { } band)
        {
            global::Godot.Control computedParent9 = view;
            string computedFile5 = $"sp_13_07_{band:00}.bmp";
            global::Godot.Texture2D? computedTexture6 = Texture(computedFile5);
            AddRecordImage(computedParent9, computedTexture6, PairCompatibilityBounds);
        }

        for (int index = 0; index < record.Counters.Length; index++)
        {
            global::Godot.Control computedParent10 = view;
            int computedY2 = GradeTop + index * RecordRowStep;
            int computedValue = record.Counters[index];
            bool computedVolume = index >= FirstVolumeCounter;
            AddCounter(
                computedParent10,
                PairCounterX,
                computedY2,
                computedValue,
                computedVolume);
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
        global::Godot.Control computedParent11 = view;
        global::Godot.Texture2D? computedTexture7 = Texture(header);
        AddRecordImage(computedParent11, computedTexture7, RecordHeaderBounds);
        global::Godot.Control computedParent12 = view;
        global::Godot.Texture2D? computedTexture8 = Texture(panel);
        AddRecordImage(computedParent12, computedTexture8, bounds);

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
        global::Godot.Node computedChildNode = board;
        int computedToIndex = GetNode<Control>("Seats").GetIndex() + 1;
        MoveChild(computedChildNode, computedToIndex);
        _rankingBoard = board;
        global::Godot.Control computedParent13 = board;
        global::Godot.Texture2D? computedTexture9 = Texture("sp_13_00_00.bmp");
        AddRecordImage(computedParent13, computedTexture9, RankingBackgroundBounds);
        for (int index = 0; index < RankingNames.Length; index++)
        {
            var category = (RankingCategory)index;
            var button = new TextureButton
            {
                Name = RankingNames[index],
                AccessibilityName = RankingNames[index],
            };
            int buttonX = RankingButtonLeft + index * RankingButtonStep;
            button.Position = new Vector2(buttonX, RankingButtonTop);
            button.Size = RankingButtonSize;
            button.IgnoreTextureSize = true;
            button.StretchMode = TextureButton.StretchModeEnum.Scale;
            string buttonArt = $"sp_13_00_{index + FirstRankingButtonArt:00}.tga";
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
        global::Godot.Control computedParent14 = rows;
        string computedFile6 = $"sp_13_00_{(int)_rankingCategory + 1:00}.tga";
        global::Godot.Texture2D? computedTexture10 = Texture(computedFile6);
        AddRecordImage(computedParent14, computedTexture10, RankingTitleBounds);
        if (_draft is null)
        {
            return;
        }

        var social = ClassSaves.Instance.Social;
        var ranking = _rankingOrder.Select(
            seat =>
            {
                int category = (int)_rankingCategory;
                float score = social.RankingScore(seat, category);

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
            float x = position < RankingRowsPerColumn ? 0 : RankingColumnStep;
            float y = RankingTop + (position < RankingRowsPerColumn ? position : position - RankingRowsPerColumn) * RankingRowStep;
            position++;
            global::Godot.Control computedParent15 = rows;
            string computedText3 = DisplayName(_draft.Roster[entry.Seat]);
            float computedX4 = x + RankingNameInset;
            global::Godot.Rect2 computedBounds5 = new Rect2(
                computedX4,
                y,
                RankingNameWidth,
                RankingRowStep);
            AddRecordLabel(
                computedParent15,
                computedText3,
                computedBounds5,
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
                global::Godot.Control computedParent16 = rows;
                global::Godot.Texture2D computedTexture11 = region;
                float computedX5 = x + RankingBarInset;
                float computedY8 = y + RankingBarTopInset;
                float computedWidth4 = RankingBarWidth * entry.Score;
                global::Godot.Rect2 computedBounds6 = new Rect2(
                    computedX5,
                    computedY8,
                    computedWidth4,
                    RankingBarHeight);
                AddRecordImage(computedParent16, computedTexture11, computedBounds6);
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
        int right,
        int y,
        int value,
        bool volume = false)
    {
        global::Godot.Control computedParent17 = parent;
        string computedText4 = value.ToString(CultureInfo.InvariantCulture);
        float computedX6 = right - CounterWidth;
        global::Godot.Rect2 computedBounds7 = new Rect2(
            computedX6,
            y,
            CounterWidth,
            RecordLineHeight);
        AddRecordLabel(
            computedParent17,
            computedText4,
            computedBounds7,
            CounterFontSize,
            HorizontalAlignment.Right);
        if (volume)
        {
            global::Godot.Control computedParent18 = parent;
            float computedX7 = right + CounterUnitLeftInset;
            float computedY9 = y + CounterUnitTopInset;
            global::Godot.Rect2 computedBounds8 = new Rect2(
                computedX7,
                computedY9,
                CounterUnitWidth,
                RecordLineHeight);
            AddRecordLabel(
                computedParent18,
                "cc",
                computedBounds8,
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
        global::Godot.Label receiverLabel = label;
        global::Godot.StringName computedName2 = "font_color";
        global::Godot.Color computedColor = color ?? new Color("#2a1c15");
        receiverLabel.AddThemeColorOverride(computedName2, computedColor);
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
