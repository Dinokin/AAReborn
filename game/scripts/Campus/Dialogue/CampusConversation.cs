using Godot;

internal sealed partial class CampusConversation : Control
{
    private const int InvitationsCategory = 4;
    private enum Phase
    {
        Greeting, Choices, Reply, IncomingQuestion, IncomingChoice, IncomingReply, DateGreeting, DateResult,
        InterruptionChoice, InterruptionReply, ManualInterventionReply,
        EncounterInterruptionChoice, EncounterInterruptionReply,
        PublicReactionReply,
    }
    private static readonly string[] Categories =
        ["Reassurance", "Suggestions", "Talk about someone", "Chat", "Invitations", "Conflict", "Romance", "Affection", "Commands"];
    // AA2Play 0x4668e0 registers these submenu rows and their artwork.
    private static readonly int[] ActionTops = [112, 112, 176, 240, 208, 304, 400, 464, 528];
    // Class, lunch, rest, and going home occupy the same row.
    private static readonly int[] InvitationRows = [0, 1, 2, 3, 4, 4, 4, 4, 5, 6, 7, 8];
    private static readonly CampusAction[][] ActionIds =
    [
        [CampusAction.Encourage, CampusAction.Calm, CampusAction.Praise, CampusAction.Grumble,
            CampusAction.Apologize, CampusAction.NeverMind],
        [CampusAction.EncourageStudy, CampusAction.EncourageTraining, CampusAction.EncourageClubStudy,
            CampusAction.EncourageFriendliness, CampusAction.Reprimand],
        [CampusAction.SpreadGoodRumor, CampusAction.GetAlongWithSomeone, CampusAction.WantToGetAlongWithSomeone,
            CampusAction.SpreadBadRumor, CampusAction.AskAboutLove],
        [CampusAction.ChatDailyLife, CampusAction.ChatHobbies, CampusAction.ChatFood,
            CampusAction.ChatLove, CampusAction.ChatLewdTopics],
        [CampusAction.StudyTogether, CampusAction.DoSports, CampusAction.DoClubActivity, CampusAction.Massage,
            CampusAction.GoToClass, CampusAction.HaveLunch, CampusAction.TakeRest, CampusAction.GoHome,
            CampusAction.HaveFun, CampusAction.GoEat, CampusAction.GoToKaraoke, CampusAction.StudyAtHome],
        [CampusAction.Insult, CampusAction.Fight, CampusAction.AskToIgnore, CampusAction.AskToShow,
            CampusAction.AskToWear, CampusAction.ForceEncounter],
        [CampusAction.RecruitToClub, CampusAction.InviteOnDate, CampusAction.Confess,
            CampusAction.AskToBeLovers, CampusAction.BreakUp],
        [CampusAction.Caress, CampusAction.Hug, CampusAction.Kiss, CampusAction.Touch, CampusAction.InviteToEncounter],
        [CampusAction.FollowMe, CampusAction.GoAway, CampusAction.MeetLater],
    ];
    private static readonly string[][] Actions =
    [
        ["Encourage", "Calm", "Praise", "Grumble", "Apologize", "Never mind"],
        ["Encourage to study", "Encourage to train", "Encourage club study", "Get along with everyone", "Reprimand"],
        ["Good rumor", "Try to get along with", "I want to get along with", "Bad rumor", "Love that person?"],
        ["Daily life", "Hobbies", "Food", "Love", "Lewd things"],
        ["Study together", "Do sport", "Do club stuff", "Massage", "Go to class", "Let's have lunch",
            "Let's take a rest", "Let's go home", "Have some fun", "Go eat", "Go to karaoke", "Let's study together"],
        ["Insult", "Start a fight", "Ignore", "Show that", "Put this on", "Force"],
        ["Ask to join club", "Ask on a date", "Confess", "Ask to be lovers", "Let's break up"],
        ["Caress", "Hug", "Kiss", "Touch", "Sex"],
        ["Follow me", "Go away", "Come here later"],
    ];

    private readonly CanvasItemMaterial _glow = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.Add
    };
    private readonly ShaderMaterial _shade = new();
    private readonly AudioStreamPlayer _voice = new()
    {
        Name = "ConversationVoice"
    };
    private readonly Control _categories = new()
    {
        Name = "Categories",
        MouseFilter = MouseFilterEnum.Ignore
    };
    private readonly Control _actions = new()
    {
        Name = "Actions",
        MouseFilter = MouseFilterEnum.Ignore
    };
    private readonly CharacterPreview _preview = new()
    {
        Name = "Closeup",
        RenderSize = new Vector2I(1280, 720),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
    };
    private ClassData _details = null!;
    private CampusSocialState _social = null!;
    private CampusConversationLines _dialogue = null!;
    private Label _caption = null!;
    private Label _speaker = null!;
    private Control _chance = null!;
    private RosterScreen? _subjects;
    private CampusMap? _meetingMap;
    private Phase _phase;
    private CampusConversationLine[] _lines = [];
    private int _lineIndex;
    private double _remaining;
    private int _partner;
    private int _category = -1;
    private int _action;
    private int? _subject;
    private int? _meetingRoom;
    private int _dateResult;
    private CampusSocialOutcome? _outcome;

    internal event Action? Closed;
    internal event Action<CampusSocialOutcome>? ActionResolved;
    internal event Action<CampusCue>? CueRequested;
    internal event Action? DateReturned;
    internal CampusSocialOutcome? Outcome
    {
        get
        {
            return _outcome;
        }
    }

    internal int PartnerSeat
    {
        get
        {
            return _partner;
        }
    }

    internal int ActiveAction
    {
        get
        {
            return _action;
        }
    }

    internal int Room
    {
        get; init;
    }
    internal int RoomOccupants
    {
        get;
        init;
    } = 2;
    internal CampusPeriod Period
    {
        get; init;
    }
    internal bool IsPromisedDate
    {
        get; init;
    }
    internal bool? FightWon
    {
        get; init;
    }
    internal CampusSocialOutcome? InitialReply
    {
        get; init;
    }
    internal bool CompletedDate
    {
        get; private set;
    }
    internal Func<int, bool>? CanMeetInRoom
    {
        get; init;
    }

    internal void Configure(ClassData details, CampusSocialState social, int partner)
    {
        _details = details;
        _social = social;
        _partner = partner;
        _dialogue = new(details, social, Period);
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        _shade.Shader = GD.Load<Shader>("res://game/shaders/class_button_dim.gdshader");
        AddChild(new ColorRect
        {
            Size = new(1280, 720),
            Color = new(
                0.02f,
                0.03f,
                0.11f,
                0.61f),
            MouseFilter = MouseFilterEnum.Ignore
        });
        AddChild(new ColorRect
        {
            Size = new(1280, 96),
            Color = new(0.01f, 0.01f, 0.07f),
            MouseFilter = MouseFilterEnum.Ignore
        });
        AddChild(new ColorRect
        {
            Position = new(0, 624),
            Size = new(1280, 96),
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore
        });
        // 449B70: whole-model L03, or L04 only at native campus period 8.
        _preview.LightingProfile = Period == CampusPeriod.Evening ? 4 : 3;
        AddChild(_preview);
        _preview.Size = new(1280, 720);
        if (_interruptedPartner.HasValue || _manualIntervention is not null)
        {
            AddInterruptionPreview();
        }

        AddArt(
            this,
            "CaptionBand",
            "sp_06_01_02.tga",
            new(
                0,
                624,
                1280,
                96));
        AddArt(
            this,
            "SpeakerPlate",
            "sp_06_01_01.tga",
            new(
                0,
                592,
                320,
                32));
        var weekday = AddArt(
            this,
            "Weekday",
            $"sp_06_02_{(int)_details.Weekday:00}.tga",
            new(
                0,
                0,
                32,
                32));
        weekday.AccessibilityName = _details.Weekday.ToString();
        _speaker = AddLabel(
            this,
            "Speaker",
            new(
                8,
                592,
                304,
                32),
            22);
        _speaker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _caption = AddLabel(
            this,
            "Caption",
            new(
                280,
                630,
                984,
                84),
            23);
        _caption.VerticalAlignment = VerticalAlignment.Top;
        _caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _chance = new Control
        {
            Name = "SuccessChance",
            Position = new(0, 96),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_chance);
        AddChild(_voice);
        AddChild(_categories);
        AddChild(_actions);

        for (int index = 0; index < Categories.Length; index++)
        {
            int category = index;
            var button = AddButton(
                _categories,
                $"Category{index}",
                Categories[index],
                $"sp_05_00_{index:00}.tga",
                new(
                    1224,
                    112 + index * 56,
                    48,
                    48),
                false,
                "sp_03_00_10.bmp");
            var selected = AddArt(
                button,
                "Selected",
                "sp_03_00_08.bmp",
                new(
                    0,
                    0,
                    48,
                    48));
            selected.Material = _glow;
            AddArt(
                selected,
                "Border",
                "sp_03_00_11.tga",
                new(
                    0,
                    0,
                    48,
                    48));
            selected.Hide();
            button.Pressed += () => ShowActions(category);
        }
        if (StartManualIntervention() || StartPublicSlap() || StartEncounterInterruption() || StartInterruption() || StartIncoming())
        {
            return;
        }

        if (InitialReply is { } resolved)
        {
            _outcome = resolved;
            _action = resolved.Action;
            var lines = resolved is { Action: 102, Response: 0 } ? _dialogue.SpecialDoorRefusal(_partner)
                : _dialogue.Reply(
                    resolved.Action,
                    _partner,
                    _details.PlayerSeat,
                    null,
                    resolved.Response,
                    score: resolved.Score);
            _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]), conversationClip: lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (FightWon is { } won)
        {
            var lines = _dialogue.FightResult(_partner, won);
            _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]), conversationClip: lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (IsPromisedDate)
        {
            var lines = _dialogue.DateGreeting(_partner, initiatedGreeting: false);
            _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]), conversationClip: lines.FirstOrDefault().Clip);
            BeginLines(Phase.DateGreeting, lines);

            return;
        }
        var greeting = _dialogue.Greeting(_partner);
        _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]),
            conversationClip: greeting.FirstOrDefault().Clip);
        BeginLines(Phase.Greeting, greeting);
    }

    public override void _Process(double delta)
    {
        if (TickManualIntervention(delta) || TickPublicSlap(delta) || TickEncounterInterruption(delta) || TickInterruption(delta) || TickIncoming(delta) || _phase == Phase.Choices || _remaining <= 0)
        {
            return;
        }

        _remaining -= delta;
        if (_remaining > 0)
        {
            return;
        }

        if (_phase != Phase.Reply || _lineIndex + 1 < _lines.Length)
        {
            AdvanceLine();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_manualIntervention is not null)
        {
            if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("menu_back"))
            {
                GetViewport().SetInputAsHandled();
                AdvanceManualIntervention();
            }

            return;
        }
        if (_publicSlap)
        {
            if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("menu_back"))
            {
                GetViewport().SetInputAsHandled();
                AdvancePublicSlap();
            }

            return;
        }
        if (_encounterInterruption is not null)
        {
            return;
        }

        if (_meetingMap is not null || !IsVisibleInTree() ||
            (!input.IsActionPressed("ui_cancel") && !input.IsActionPressed("menu_back")))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        CueRequested?.Invoke(CampusCue.Back);
        if (_subjects is not null)
        {
            CloseSubjects();
        }
        else
        {
            Closed?.Invoke();
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (_subjects is not null)
        {
            return;
        }

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            if (_phase is not (Phase.Choices or Phase.IncomingChoice or Phase.DateResult or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice))
            {
                AdvanceLine();
            }
            else if (_category >= 0)
            {
                ClearActions();
                CueRequested?.Invoke(CampusCue.Open);
            }
            AcceptEvent();
        }
    }

    private bool ActionAvailable(int action)
    {
        return action == 52 || (NeedsSubject(action)
            ? _details.Roster.Keys.Any(
                seat => CanChoose(action, seat))
            : CanChoose(action));
    }

    private static bool NeedsSubject(int action)
    {
        return action is >= 10 and <= 14 or 35;
    }

    private bool CanChoose(int action, int? subject = null)
    {
        return action switch
        {
            >= 39 and <= 43 => _social.CanResolveRomance(
                action,
                _details.PlayerSeat,
                _partner,
                _details,
                Room),
            >= 33 and <= 38 or >= 44 and <= 51 => _social.CanResolveConflict(
                action,
                _details.PlayerSeat,
                _partner,
                subject) &&
                (action != 51 || CanMeetInRoom is not null),
            _ => _social.CanPlayerConverse(action, _partner, subject),
        };
    }

    private void ShowActions(int category)
    {
        if (_phase != Phase.Choices || _subjects is not null || _meetingMap is not null || (uint)category >= Actions.Length)
        {
            return;
        }

        bool toggledOff = _category == category;
        ClearActions();
        CueRequested?.Invoke(CampusCue.Open);
        if (toggledOff)
        {
            return;
        }

        _category = category;
        CategorySelection(category).Show();
        for (int item = 0; item < Actions[category].Length; item++)
        {
            int action = (int)ActionIds[category][item];
            if (!ActionVisible(action))
            {
                continue;
            }

            bool available = ActionAvailable(action);
            int row = category == InvitationsCategory ? InvitationRows[item] : item;
            var button = AddButton(
                _actions,
                $"Action{action}",
                Actions[category][item],
                $"sp_05_{category + 1:00}_{item:00}.tga",
                new(
                    1080,
                    ActionTops[category] + row * 32,
                    136,
                    24),
                !available,
                "sp_03_02_00.bmp");
            if (available)
            {
                button.Pressed += () => ChooseAction(action);
            }
        }
    }

    // 470E10 filters invitation and romance widgets using the period and relationship state.
    private bool ActionVisible(int action)
    {
        return action switch
        {
            24 => Period == CampusPeriod.BeforeClass,
            25 => Period == CampusPeriod.Lunch,
            26 => Period == CampusPeriod.BeforeClubs,
            27 => Period == CampusPeriod.Evening,
            31 => Period == CampusPeriod.Evening || (Period == CampusPeriod.BeforeClass && _details.Weekday == DayOfWeek.Sunday),
            >= 39 and <= 43 => _social.IsRomanceChoiceVisible(
                action,
                _details.PlayerSeat,
                _partner,
                _details.Weekday),
            _ => true,
        };
    }

    private TextureRect CategorySelection(int category)
    {
        return _categories.GetNode<TextureRect>($"Category{category}/Selected");
    }

    private void ChooseAction(int action)
    {
        if (_phase != Phase.Choices || _subjects is not null || _meetingMap is not null)
        {
            return;
        }

        if (NeedsSubject(action))
        {
            var roster = GD.Load<PackedScene>("res://game/scenes/RosterScreen.tscn").Instantiate<RosterScreen>();
            roster.Name = "ConversationSubjects";
            roster.ConfigureConversationSubjects(
                seat => CanChoose(action, seat));
            roster.CloseOnEscape = false;
            roster.CampusTargetSelected += seat =>
            {
                CloseSubjects();
                StartAction(action, seat);
            };
            roster.Closed += CloseSubjects;
            _subjects = roster;
            AddChild(roster);

            return;
        }
        if (action == 51 && CanMeetInRoom is { } canMeet)
        {
            var map = new CampusMap
            {
                Name = "MeetingRoom"
            };
            _meetingMap = map;
            AddChild(map);
            map.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            map.Open(Room, canMeet, allowCurrent: true);
            map.RoomSelected += room =>
            {
                _meetingRoom = room;
                CloseMeetingMap();
                StartAction(action, null);
            };
            map.Closed += CloseMeetingMap;
        }
        else if (action == 52 || CanChoose(action))
        {
            StartAction(action, null);
        }
    }

    private void CloseMeetingMap()
    {
        if (_meetingMap is not { } map)
        {
            return;
        }

        _meetingMap = null;
        map.Close();
        map.QueueFree();
    }

    private void CloseSubjects()
    {
        if (_subjects is not { } roster)
        {
            return;
        }

        _subjects = null;
        roster.Hide();
        roster.QueueFree();
    }

    private void StartAction(int action, int? subject)
    {
        _action = action;
        _subject = subject;
        CueRequested?.Invoke(CampusCue.Confirm);
        CampusConversationLine[]? reply = null;
        _outcome = ResolvePlayerAction(
            resolved =>
            reply = _dialogue.Reply(
                action,
                _partner,
                _details.PlayerSeat,
                subject,
                resolved.Response,
                score: resolved.Score));
        if (_outcome is { } result)
        {
            ActionResolved?.Invoke(result);
            ShowChance(result.Score);
        }
        BeginLines(Phase.Reply, reply ??
            _dialogue.Reply(
                action,
                _partner,
                _details.PlayerSeat,
                subject,
                _outcome?.Response ?? 0,
                score: _outcome?.Score ?? 0));
    }

    private void AdvanceLine()
    {
        if (_manualIntervention is not null)
        {
            AdvanceManualIntervention();

            return;
        }
        if (_publicSlap)
        {
            AdvancePublicSlap();

            return;
        }
        if (_lineIndex + 1 < _lines.Length)
        {
            DisplayLine(++_lineIndex);

            return;
        }
        switch (_phase)
        {
            case Phase.Greeting:
                _voice.Stop();
                _phase = Phase.Choices;
                _categories.Show();
                _actions.Show();
                break;
            case Phase.IncomingQuestion:
            case Phase.IncomingReply:
                AdvanceIncoming();
                break;
            case Phase.InterruptionReply:
                AdvanceInterruption();
                break;
            case Phase.EncounterInterruptionReply:
                AdvanceEncounterInterruption();
                break;
            case Phase.DateGreeting:
                int player = _details.PlayerSeat;
                bool playerInvited = _social.HasOutgoingDatePromise(player, _partner);
                if (_social.CompletePromisedDate(playerInvited ? player : _partner,
                        playerInvited ? _partner : player, null) is not { } outcome)
                {
                    Closed?.Invoke();
                    break;
                }
                CompletedDate = true;
                _voice.Stop();
                _caption.Text = "";
                _phase = Phase.DateResult;
                _remaining = 2;
                _lines = [];
                _dateResult = outcome;
                break;
            case Phase.DateResult:
                DateReturned?.Invoke();
                BeginLines(Phase.Reply, _dialogue.DateResult(_partner, _dateResult));
                PlayDateResultCue(_dateResult);
                break;
            case Phase.Reply:
                Closed?.Invoke();
                break;
        }
    }

    private CampusSocialOutcome? ResolvePlayerAction(Action<CampusSocialOutcome> beforeEffects)
    {
        switch (_action)
        {
            case 52:
                return null;
            case >= 39 and <= 43:
                return _social.ResolveRomance(
                    _action,
                    _details.PlayerSeat,
                    _partner,
                    _details,
                    Room,
                    beforeEffects: beforeEffects);
            case >= 33 and <= 38 or >= 44 and <= 51:
                return _social.ResolveConflict(
                    _action,
                    _details.PlayerSeat,
                    _partner,
                    _subject,
                    meetingRoom: _meetingRoom,
                    beforeEffects: beforeEffects,
                    conversationRoom: Room,
                    cycleDay: _details.CycleDay,
                    roomOccupants: RoomOccupants);
            default:
                return _social.ResolvePlayerConversation(
                    _action,
                    _partner,
                    _subject,
                    _details,
                    Period,
                    beforeEffects);
        }
    }

    private void PlayDateResultCue(int outcome)
    {
        if (CampusConversationLines.DateResultCue(outcome) is not { } stream)
        {
            return;
        }

        PlayEffect(stream);
    }

    private void PlayEffect(AudioStream stream)
    {
        var cue = new AudioStreamPlayer
        {
            Stream = stream,
            VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
        };
        cue.Finished += cue.QueueFree;
        AddChild(cue);
        cue.Play();
    }

    private void BeginLines(Phase phase, CampusConversationLine[] lines)
    {
        _phase = phase;
        _lineIndex = 0;
        _lines = lines;
        _categories.Hide();
        _actions.Hide();
        DisplayLine(0);
    }

    private void ShowChance(int score)
    {
        string digits = Math.Clamp(score, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _chance.AccessibilityName = digits + "%";
        var frame = new NinePatchRect
        {
            Name = "Frame",
            Texture = Assets.Instance.Texture("sp_06_01_00.tga"),
            Size = new(56 + 32 * digits.Length, 48),
            PatchMarginLeft = 16,
            PatchMarginRight = 28,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _chance.AddChild(frame);
        for (int i = 0; i < digits.Length; i++)
        {
            var digit = AddArt(
                _chance,
                $"Digit{i}",
                $"sp_06_00_{digits[i] - '0':00}.tga",
                new(
                    32 + 32 * i,
                    0,
                    32,
                    48));
            if (digit.Texture is null)
            {
                AddLabel(
                    digit,
                    "Fallback",
                    new(
                        0,
                        0,
                        32,
                        48),
                    27).Text = digits[i].ToString();
            }
        }
        if (frame.Texture is null)
        {
            AddLabel(
                _chance,
                "Percent",
                new(
                    32 + 32 * digits.Length,
                    0,
                    24,
                    48),
                19).Text = "%";
        }
    }

    private void DisplayLine(int index)
    {
        _voice.Stop();
        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(null);
        int seat = _phase == Phase.ManualInterventionReply ? _manualInterventionSpeaker :
            _phase == Phase.EncounterInterruptionReply ? _encounterInterruptionSpeaker :
            _phase == Phase.InterruptionReply ? _interruptionSpeaker : _partner;
        var member = _details.Roster[seat];
        _speaker.Text = $"{member.Family} {member.Given}".Trim();
        var line = index < _lines.Length ? _lines[index] : new CampusConversationLine("…", "", -1);
        _caption.Text = line.Caption;
        var preview = _manualIntervention is { } intervention ? seat == intervention.Observer ? _preview : _interruptionPreview! :
            seat == _interruptedPartner ? _interruptionPreview! : _preview;
        preview.SetConversationPose(PresentationClip(line.Clip), line.Face);
        int listener = seat == _details.PlayerSeat ? _partner : _details.PlayerSeat;
        // The native conversation has one camera for both participants. These
        // separate viewports must receive the same shot, including the listener.
        _preview.SetConversationCamera(line.CameraMode, CameraHeight(member), CameraHeight(_details.Roster[listener]));
        _interruptionPreview?.SetConversationCamera(line.CameraMode, CameraHeight(member), CameraHeight(_details.Roster[listener]));
        _remaining = Math.Clamp(line.Caption.Length * 0.045, 0.8, 4);
        var settings = GameSettings.Instance;
        if ((uint)member.Personality >= GameSettings.Personalities.Length)
        {
            return;
        }

        string key = GameSettings.Personalities[member.Personality].ToLowerInvariant();
        if (!settings.GetValue("sound", key + "_enabled").AsBool() || line.LoadVoice(member.Personality) is not { } voice)
        {
            return;
        }

        _voice.VolumeDb = settings.ChannelVolumeDb("voice", settings.GetValue("sound", key + "_volume").AsSingle() / 100);
        _voice.Stream = voice;
        _voice.PitchScale = member.NativeCard is { } card
            ? CharacterVoice.PitchScale(card.AsSpan(RosterCard.PreviewLength(card))) : 1;
        _voice.Play();
        preview.SetConversationVoice(_voice);
        _remaining = Math.Max(_remaining, voice.GetLength() / _voice.PitchScale);
    }

    // The explicit reveal pose belongs to the encounter presentation.
    private int PresentationClip(int clip)
    {
        return _action == 36 && clip == 50 ? -1 : clip;
    }

    private static int CameraHeight(RosterMember member)
    {
        return member.NativeCard is { } card &&
        card.Length > RosterCard.PreviewLength(card) + 0x42a ? card[RosterCard.PreviewLength(card) + 0x42a] : 1;
    }

    private void ClearActions()
    {
        if (_category < 0)
        {
            return;
        }

        CategorySelection(_category).Hide();
        _category = -1;
        foreach (var child in _actions.GetChildren())
        {
            _actions.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static TextureRect AddArt(
        Control parent,
        string name,
        string file,
        Rect2 bounds)
    {
        var art = new TextureRect
        {
            Name = name,
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = Assets.Instance.Texture(file),
            Position = bounds.Position,
            Size = bounds.Size,
        };
        parent.AddChild(art);

        return art;
    }

    private static Label AddLabel(
        Control parent,
        string name,
        Rect2 bounds,
        int size)
    {
        var label = new Label
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeConstantOverride("outline_size", 3);
        parent.AddChild(label);

        return label;
    }

    private TextureButton AddButton(
        Control parent,
        string name,
        string label,
        string file,
        Rect2 bounds,
        bool disabled,
        string hoverFile)
    {
        var texture = Assets.Instance.Texture(file);
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = label,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = texture,
            TextureDisabled = texture,
            Position = bounds.Position,
            Size = bounds.Size,
            Disabled = disabled,
        };
        parent.AddChild(button);
        if (disabled)
        {
            var shade = AddArt(
                button,
                "DisabledShade",
                "sp_03_02_01.bmp",
                new(Vector2.Zero, bounds.Size));
            shade.Material = _shade;

            return button;
        }
        var hover = AddArt(
            button,
            "Hover",
            hoverFile,
            new(Vector2.Zero, bounds.Size));
        hover.Material = _glow;
        button.MouseEntered += RefreshHover;
        button.MouseExited += RefreshHover;
        button.FocusEntered += RefreshHover;
        button.FocusExited += RefreshHover;
        RefreshHover();

        return button;

        void RefreshHover()
        {
            hover.Visible = button.IsHovered() || button.HasFocus();
        }
    }
}
