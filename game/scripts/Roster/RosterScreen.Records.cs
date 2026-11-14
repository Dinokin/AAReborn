using System.Globalization;
using Godot;

public partial class RosterScreen
{
    private enum RecordMode
    {
        Book, Individual, Pair, Ranking
    }
    private static readonly string[] RecordNames = ["Book", "Individual stats", "Pair stats", "Ranking"];
    private static readonly string[] RecordArt = ["21", "19", "18", "17"];
    private static readonly int[] RecordButtonX = [926, 1008, 1080, 1152];
    private static readonly string[] RankingNames = ["Wisdom", "Strength", "Popularity"];
    private readonly List<TextureButton> _recordButtons = [];
    private readonly Dictionary<int, int?[]> _opinionsBySubject = [];
    private bool _statueRoster;
    private RecordMode _recordMode;
    private int _recordSeat = -1;
    private int _rankingCategory;
    private int[] _rankingOrder = [];
    private Control? _recordModal;
    private Control? _rankingBoard;
    private Control? _rankingRows;

    private void AddRecordButtons()
    {
        for (int index = 0; index < RecordNames.Length; index++)
        {
            var mode = (RecordMode)index;
            var button = AddFooterButton(RecordNames[index], $"sp_07_01_{RecordArt[index]}.tga", RecordButtonX[index]);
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

        if (_recordMode == RecordMode.Individual)
        {
            ShowIndividual(seat, member);
        }
        else if (_recordMode == RecordMode.Pair && _recordSeat >= 0)
        {
            if (_recordSeat == seat)
            {
                return;
            }

            int first = _recordSeat;
            ClearRecordSelection();
            ShowPair(
                first,
                seat,
                _draft.Roster[first],
                member);
        }
        else
        {
            ClearRecordSelection();
            _recordSeat = seat;
            _seats[seat].Selection.Show();
            if (_recordMode == RecordMode.Book)
            {
                ShowOpinions(seat);
            }
        }
        SeatClicked?.Invoke();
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

            SetSeatStatusArt(
                owner,
                "Opinion",
                $"sp_09_04_{opinion:00}.tga",
                new Rect2(
                    82,
                    5,
                    125,
                    30));
            if (social.HasLover(owner, subject))
            {
                SetSeatStatusArt(
                    owner,
                    "Lover",
                    "sp_09_02_03.tga",
                    new Rect2(
                        57,
                        9,
                        22,
                        22));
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
            image = AddRecordImage(button, Texture(file), bounds);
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
            new Rect2(
                209,
                99,
                862,
                522));
        AddRecordImage(view, RosterCard.CoverTexture(member), new Rect2(
            310,
            142,
            200,
            300));
        var social = ClassSaves.Instance.Social;
        var record = social.ReadIndividualRecord(seat, member, SavedMember(seat));
        record.Counters[0] = social.RomanceCounter(seat, 0) ?? record.Counters[0];
        record.Counters[2] = social.RomanceCounter(seat, 1) ?? record.Counters[2];
        record.Counters[3] = social.LiveVictoryCount(seat);
        record.Counters[5] = social.LiveClassesSkipped(seat);
        for (int index = 0; index < 5; index++)
        {
            AddCounter(
                view,
                784,
                136 + index * 43,
                record.Counters[index]);
        }

        AddCounter(
            view,
            1016,
            136,
            record.Counters[5]);
        for (int index = 0; index < 3; index++)
        {
            int grade = record.Grades[index];
            string art = grade is >= 0 and < 6 ? $"sp_13_0{(index == 2 ? 5 : 4)}_{grade:00}.bmp" : "sp_13_03_00.bmp";
            AddRecordImage(view, Texture(art), new Rect2(
                937,
                179 + index * 43,
                112,
                24));
            if (string.IsNullOrEmpty(record.Partners[index]))
            {
                AddRecordImage(view, Texture("sp_13_03_00.bmp"), new Rect2(
                    937,
                    351 + index * 43,
                    112,
                    24));
            }
            else
            {
                AddRecordLabel(
                    view,
                    record.Partners[index],
                    new Rect2(
                        600,
                        351 + index * 43,
                        433,
                        24),
                    16,
                    HorizontalAlignment.Right);
            }

            if (!string.IsNullOrEmpty(record.Items[index]))
            {
                AddRecordLabel(
                    view,
                    record.Items[index],
                    new Rect2(
                        600,
                        480 + index * 43,
                        433,
                        24),
                    15,
                    HorizontalAlignment.Center);
            }
        }
        var notes = AddRecordLabel(
            view,
            record.Notes,
            new Rect2(
                244,
                482,
                330,
                100),
            15);
        notes.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        notes.MaxLinesVisible = 4;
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
            new Rect2(
                418,
                99,
                444,
                520));
        AddRecordImage(view, RosterCard.CoverTexture(first), new Rect2(
            453,
            130,
            145,
            218));
        AddRecordImage(view, RosterCard.CoverTexture(second), new Rect2(
            453,
            370,
            145,
            218));
        var record = ClassSaves.Instance.Social.ReadPairRecord(
            owner,
            first,
            SavedMember(owner),
            target);
        if (record.Compatibility is { } band)
        {
            AddRecordImage(view, Texture($"sp_13_07_{band:00}.bmp"), new Rect2(
                728,
                136,
                112,
                24));
        }

        for (int index = 0; index < record.Counters.Length; index++)
        {
            AddCounter(
                view,
                810,
                179 + index * 43,
                record.Counters[index],
                index >= 6);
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
            Size = new Vector2(1280, 720),
            Color = new Color(
                0,
                0,
                0,
                0.55f),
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
        AddRecordImage(view, Texture(header), new Rect2(
            0,
            0,
            1280,
            64));
        AddRecordImage(view, Texture(panel), bounds);

        return view;
    }

    private void CloseRecordModal()
    {
        RemoveRecordView(ref _recordModal);
        PickerBacked?.Invoke();
    }

    private void ShowRanking()
    {
        _rankingCategory = 0;
        _rankingOrder = _draft?.Roster.Keys.Order().ToArray() ?? [];
        var board = new Control
        {
            Name = "RankingBoard",
            Size = new Vector2(1280, 656),
            MouseFilter = MouseFilterEnum.Stop,
        };
        // Draw over the roster and behind its shared footer buttons.
        AddChild(board);
        MoveChild(board, GetNode<Control>("Seats").GetIndex() + 1);
        _rankingBoard = board;
        AddRecordImage(board, Texture("sp_13_00_00.bmp"), new Rect2(
            0,
            0,
            1280,
            720));
        for (int index = 0; index < RankingNames.Length; index++)
        {
            int category = index;
            var button = new TextureButton
            {
                Name = RankingNames[index],
                AccessibilityName = RankingNames[index],
                Position = new Vector2(664 + index * 72, 552),
                Size = new Vector2(48, 48),
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                TextureNormal = Texture($"sp_13_00_{index + 4:00}.tga"),
            };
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
        AddRecordImage(rows, Texture($"sp_13_00_{_rankingCategory + 1:00}.tga"), new Rect2(
            928,
            472,
            208,
            144));
        if (_draft is null)
        {
            return;
        }

        var social = ClassSaves.Instance.Social;
        var ranking = _rankingOrder.Select(
            seat => (Seat: seat, Score: social.RankingScore(seat, _rankingCategory)))
            .OrderByDescending(
                entry => entry.Score)
            .ToArray();
        _rankingOrder = ranking.Select(
            entry => entry.Seat).ToArray();
        var bar = Texture("sp_13_00_07.tga");
        int position = 0;
        foreach (var entry in ranking)
        {
            float x = position < 15 ? 0 : 560;
            float y = 120 + (position < 15 ? position : position - 15) * 32;
            position++;
            AddRecordLabel(
                rows,
                DisplayName(_draft.Roster[entry.Seat]),
                new Rect2(
                    x + 154,
                    y,
                    280,
                    32),
                25,
                color: Colors.White);
            if (bar is not null && entry.Score > 0)
            {
                var region = new AtlasTexture
                {
                    Atlas = bar,
                    Region = new Rect2(
                        0,
                        0,
                        bar.GetWidth() * entry.Score,
                        bar.GetHeight()),
                    FilterClip = true,
                };
                AddRecordImage(rows, region, new Rect2(
                    x + 441,
                    y + 2,
                    182 * entry.Score,
                    28));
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
        AddRecordLabel(
            parent,
            value.ToString(CultureInfo.InvariantCulture),
            new Rect2(
                right - 70,
                y,
                70,
                24),
            20,
            HorizontalAlignment.Right);
        if (volume)
        {
            AddRecordLabel(
                parent,
                "cc",
                new Rect2(
                    right + 2,
                    y + 3,
                    20,
                    24),
                13);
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
        label.AddThemeColorOverride("font_color", color ?? new Color("#2a1c15"));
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
