using Godot;

internal sealed partial class CampusConversation : Control
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;

    private const int ConversationWidth = 1280;
    private const int ConversationHeight = 720;
    private const int ConversationBandHeight = 96;
    private const int CaptionBandTop = 624;
    private const int SpeakerFontSize = 22;
    private const int CaptionFontSize = 23;
    private const int ConversationDayLighting = 3;
    private const int ConversationEveningLighting = 4;
    private const int CategoryButtonLeft = 1224;
    private const int CategoryButtonTop = 112;
    private const int CategoryButtonStride = 56;
    private const int CategoryButtonSize = 48;
    private const int ActionButtonLeft = 1080;
    private const int ActionButtonStride = 32;
    private const int ActionButtonWidth = 136;
    private const int ActionButtonHeight = 24;
    private const int NativePrivateDoorAction102 = 102;
    private const int DefaultConversationOccupants = 2;
    private const int MaximumChanceScore = 999;
    private const int ChanceFrameBaseWidth = 56;
    private const int ChanceDigitWidth = 32;
    private const int ChanceDigitHeight = 48;
    private const int ChanceDigitLeft = 32;
    private const int ChanceFrameLeftMargin = 16;
    private const int ChanceFrameRightMargin = 28;
    private const int ChanceDigitFallbackFontSize = 27;
    private const int ChancePercentWidth = 24;
    private const int ChancePercentFontSize = 19;
    private const int RevealPresentationClip = 50;
    private const int ConversationHeightOffset = 0x42a;
    private const int FallbackConversationHeight = 1;
    private const int ConversationLabelOutlineSize = 3;
    private const int ReassuranceActionTop = 112;
    private const int SuggestionsActionTop = 112;
    private const int SomeoneActionTop = 176;
    private const int ChatActionTop = 240;
    private const int InvitationsActionTop = 208;
    private const int ConflictActionTop = 304;
    private const int RomanceActionTop = 400;
    private const int AffectionActionTop = 464;
    private const int CommandsActionTop = 528;
    private static readonly Vector2 ConversationSize = new(ConversationWidth, ConversationHeight);
    private static readonly Vector2I ConversationRenderSize = new(ConversationWidth, ConversationHeight);
    private static readonly Rect2 CaptionBandBounds = new(
        0,
        CaptionBandTop,
        ConversationWidth,
        ConversationBandHeight);
    private static readonly Rect2 SpeakerPlateBounds = new(
        0,
        592,
        320,
        32);
    private static readonly Rect2 WeekdayBounds = new(
        0,
        0,
        32,
        32);
    private static readonly Rect2 SpeakerBounds = new(
        8,
        592,
        304,
        32);
    private static readonly Rect2 CaptionBounds = new(
        280,
        630,
        984,
        84);
    private static readonly Rect2 CategorySelectionBounds = new(
        0,
        0,
        CategoryButtonSize,
        CategoryButtonSize);

    private enum ConversationCategory
    {
        None = -1,
        Reassurance = 0,
        Suggestions = 1,
        Someone = 2,
        Chat = 3,
        Invitations = 4,
        Conflict = 5,
        Romance = 6,
        Affection = 7,
        Commands = 8,
    }

    private enum Phase
    {
        Greeting = 0,
        Choices = 1,
        Reply = 2,
        IncomingQuestion = 3,
        IncomingChoice = 4,
        IncomingReply = 5,
        DateGreeting = 6,
        DateResult = 7,
        InterruptionChoice = 8,
        InterruptionReply = 9,
        ManualInterventionReply = 10,
        EncounterInterruptionChoice = 11,
        EncounterInterruptionReply = 12,
        PublicReactionReply = 13,
        GustOpening = 14,
        GustQuestion = 15,
        GustChoice = 16,
        GustReply = 17,
    }
    private static readonly string[] Categories =
        ["Reassurance", "Suggestions", "Talk about someone", "Chat", "Invitations", "Conflict", "Romance", "Affection", "Commands"];
    // AA2Play 0x4668e0 registers these submenu rows and their artwork.
    private static readonly int[] ActionTops = [ReassuranceActionTop, SuggestionsActionTop, SomeoneActionTop, ChatActionTop, InvitationsActionTop, ConflictActionTop, RomanceActionTop, AffectionActionTop, CommandsActionTop];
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
        RenderSize = ConversationRenderSize,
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
    private ConversationCategory _category = ConversationCategory.None;
    private int _action;
    private int? _subject;
    private int? _meetingRoom;
    private int _dateResult;
    private CampusSocialOutcome? _outcome;
    private bool _greetingFinished;

    internal event Action? Closed;
    internal event Action<CampusSocialOutcome>? ActionResolved;
    internal event Action<CampusSocialOutcome>? ReplyStarted;
    internal event Action<CampusCue>? CueRequested;
    internal event Action? DateReturned;
    internal event Action? GreetingStartledConsumed;
    internal CampusGreetingSelection? GreetingSelection
    {
        get; private set;
    }
    internal CampusGreetingContext? GreetingContext
    {
        get; init;
    }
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
    } = DefaultConversationOccupants;
    internal CampusPeriod Period
    {
        get; init;
    }
    internal bool IsPromisedDate
    {
        get; init;
    }
    internal int? DateInitiatorSeat
    {
        get; init;
    }
    internal int? DateReturnOutcome
    {
        get; init;
    }
    internal bool DepartingDate
    {
        get; private set;
    }
    internal bool? FightWon
    {
        get; init;
    }
    internal CampusSocialOutcome? InitialReply
    {
        get; init;
    }
    internal CampusSocialOutcome? HomeContinuation
    {
        get; init;
    }
    internal int? EncounterEndingResult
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
        var backdrop = new ColorRect
        {
            Size = ConversationSize,
            Color = new(
                0.02f,
                0.03f,
                0.11f,
                0.61f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(backdrop);
        var header = new ColorRect
        {
            Size = new(ConversationWidth, ConversationBandHeight),
            Color = new(0.01f, 0.01f, 0.07f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(header);
        var footer = new ColorRect
        {
            Position = new(0, CaptionBandTop),
            Size = new(ConversationWidth, ConversationBandHeight),
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(footer);
        // 449B70: whole-model L03, or L04 only at native campus period 8.
        _preview.LightingProfile = Period == CampusPeriod.Evening ? ConversationEveningLighting : ConversationDayLighting;
        AddChild(_preview);
        _preview.Size = ConversationSize;
        if (_interruptedPartner.HasValue || _manualIntervention is not null)
        {
            AddInterruptionPreview();
        }

        AddArt(
            this,
            "CaptionBand",
            "sp_06_01_02.tga",
            CaptionBandBounds);
        AddArt(
            this,
            "SpeakerPlate",
            "sp_06_01_01.tga",
            SpeakerPlateBounds);
        global::Godot.Control computedParent = this;
        string computedFile = $"sp_06_02_{(int)_details.Weekday:00}.tga";
        var weekday = AddArt(
            computedParent,
            "Weekday",
            computedFile,
            WeekdayBounds);
        weekday.AccessibilityName = _details.Weekday.ToString();
        _speaker = AddLabel(
            this,
            "Speaker",
            SpeakerBounds,
            SpeakerFontSize);
        _speaker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _caption = AddLabel(
            this,
            "Caption",
            CaptionBounds,
            CaptionFontSize);
        _caption.VerticalAlignment = VerticalAlignment.Top;
        _caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _chance = new Control
        {
            Name = "SuccessChance",
            Position = new(0, ConversationBandHeight),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_chance);
        AddChild(_voice);
        AddChild(_categories);
        AddChild(_actions);

        for (int index = 0; index < Categories.Length; index++)
        {
            int category = index;
            global::Godot.Control computedParent2 = _categories;
            string computedName = $"Category{index}";
            string computedLabel = Categories[index];
            string computedFile2 = $"sp_05_00_{index:00}.tga";
            float computedY4 = CategoryButtonTop + index * CategoryButtonStride;
            global::Godot.Rect2 computedBounds = new(
                CategoryButtonLeft,
                computedY4,
                CategoryButtonSize,
                CategoryButtonSize);
            var button = AddButton(
                computedParent2,
                computedName,
                computedLabel,
                computedFile2,
                computedBounds,
                false,
                "sp_03_00_10.bmp");
            var selected = AddArt(
                button,
                "Selected",
                "sp_03_00_08.bmp",
                CategorySelectionBounds);
            selected.Material = _glow;
            AddArt(
                selected,
                "Border",
                "sp_03_00_11.tga",
                CategorySelectionBounds);
            selected.Hide();
            button.Pressed += () => ShowActions(category);
        }
        if (StartGameEnding() || StartTeacherDismissal() || StartManualIntervention() || StartPublicSlap() || StartEncounterInterruption() || StartInterruption() || StartIncoming())
        {
            return;
        }

        if (HomeContinuation is { } home)
        {
            _outcome = home;
            _action = home.Action;
            _incoming = home.InitiatorSeat != _details.PlayerSeat;
            _social.RecordConversationContact(home.InitiatorSeat, home.RecipientSeat);
            var lines = _dialogue.HomeContinuation(home);
            var selected = RosterCard.PreviewMember(_details.Roster[_partner]);
            int? clip = lines.FirstOrDefault().Clip;
            _preview.Display(selected, conversationClip: clip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (InitialReply is { } resolved)
        {
            _outcome = resolved;
            _action = resolved.Action;
            var lines = resolved is { Action: NativePrivateDoorAction102, Response: (int)CampusResponse.Refused } ? _dialogue.SpecialDoorRefusal(_partner)
                : _dialogue.Reply(
                    resolved.Action,
                    _partner,
                    _details.PlayerSeat,
                    null,
                    resolved.Response,
                    score: resolved.Score,
                    outcome: resolved);
            global::CharacterPreview receiverPreview = _preview;
            var resolvedMember = _details.Roster[_partner];
            global::CharacterCard computedSelected = RosterCard.PreviewMember(resolvedMember);
            int? computedConversationClip = lines.FirstOrDefault().Clip;
            receiverPreview.Display(computedSelected, conversationClip: computedConversationClip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (EncounterEndingResult is { } encounterResult)
        {
            var lines = _dialogue.EncounterEnding(_partner, encounterResult);
            var partnerMember = _details.Roster[_partner];
            var selected = RosterCard.PreviewMember(partnerMember);
            int? clip = lines.FirstOrDefault().Clip;
            _preview.Display(selected, conversationClip: clip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (FightWon is { } won)
        {
            var lines = _dialogue.FightResult(_partner, won);
            global::CharacterPreview receiverPreview2 = _preview;
            var fightMember = _details.Roster[_partner];
            global::CharacterCard computedSelected2 = RosterCard.PreviewMember(fightMember);
            int? computedConversationClip2 = lines.FirstOrDefault().Clip;
            receiverPreview2.Display(computedSelected2, conversationClip: computedConversationClip2);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (IsPromisedDate)
        {
            _action = (int)CampusAction.PromisedDate;
            if (DateReturnOutcome is { } result)
            {
                CompletedDate = true;
                _dateResult = result;
                var returnedMember = RosterCard.PreviewMember(_details.Roster[_partner]);
                var returnedLines = _dialogue.DateResult(_partner, result);
                int? returnedClip = returnedLines.FirstOrDefault().Clip;
                _preview.Display(returnedMember, conversationClip: returnedClip);
                ShowDateResultReply();

                return;
            }

            int initiator = DateInitiatorSeat!.Value;
            int recipient = initiator == _partner ? _details.PlayerSeat : _partner;
            InitializeConversationContact(initiator, recipient);
            bool initiatedGreeting = DateInitiatorSeat == _partner;
            var lines = _dialogue.DateGreeting(_partner, initiatedGreeting);
            global::CharacterPreview receiverPreview3 = _preview;
            var dateMember = _details.Roster[_partner];
            global::CharacterCard computedSelected3 = RosterCard.PreviewMember(dateMember);
            int? computedConversationClip3 = lines.FirstOrDefault().Clip;
            receiverPreview3.Display(computedSelected3, conversationClip: computedConversationClip3);
            BeginLines(Phase.DateGreeting, lines);

            return;
        }
        var greeting = BeginOrdinaryGreeting();
        global::CharacterPreview receiverPreview4 = _preview;
        var greetingMember = _details.Roster[_partner];
        global::CharacterCard computedSelected4 = RosterCard.PreviewMember(greetingMember);
        int? computedConversationClip4 = greeting.FirstOrDefault().Clip;
        receiverPreview4.Display(computedSelected4,
            conversationClip: computedConversationClip4);
        BeginLines(Phase.Greeting, greeting);
    }

    private CampusConversationLine[] BeginOrdinaryGreeting()
    {
        InitializeConversationContact(_details.PlayerSeat, _partner);
        var context = GreetingContext ?? new CampusGreetingContext(Room, [], []);
        var selection = _social.SelectGreeting(
            _partner,
            _details.PlayerSeat,
            _details,
            Period,
            context);
        GreetingSelection = selection;
        if (selection.ConsumeStartled)
        {
            GreetingStartledConsumed?.Invoke();
        }

        return _dialogue.ReadGreeting(_partner, selection);
    }

    private void InitializeConversationContact(int initiator, int recipient)
    {
        _social.CompletePublicMeetingContact(
            initiator,
            recipient,
            Room,
            CampusSocialState.Draw);
        _social.RecordConversationContact(initiator, recipient);
    }

    public override void _Process(double delta)
    {
        if (TickGameEnding(delta) || TickTeacherDismissal(delta) || TickManualIntervention(delta) || TickPublicSlap(delta) || TickEncounterInterruption(delta) || TickInterruption(delta) || AdvanceGust(delta) || TickIncoming(delta) || _phase == Phase.Choices || _remaining <= 0)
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
        if (Title.IsQuitShortcut(input))
        {
            return;
        }

        if (HandleConversationCameraInput(input))
        {
            GetViewport().SetInputAsHandled();

            return;
        }
        if (_teacherDismissal || _gameEndingAction is not null)
        {
            return;
        }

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
            if (IsPromisedDate && DateReturnOutcome is null)
            {
                CompleteDateGreeting();
            }
            else
            {
                Closed?.Invoke();
            }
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
            if (_phase is not (Phase.Choices or Phase.IncomingChoice or Phase.DateResult or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.GustChoice))
            {
                AdvanceLine();
            }
            else if (_category >= ConversationCategory.Reassurance)
            {
                ClearActions();
                CueRequested?.Invoke(CampusCue.Open);
            }
            AcceptEvent();
        }
    }

    private bool ActionAvailable(int action)
    {
        return action == (int)CampusAction.NeverMind || (NeedsSubject(action)
            ? _details.Roster.Keys.Any(
                seat => CanChoose(action, seat))
            : CanChoose(action));
    }

    private static bool NeedsSubject(int action)
    {
        return action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove or (int)CampusAction.AskToIgnore;
    }

    private bool CanChoose(int action, int? subject = null)
    {
        switch (action)
        {
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return _social.CanResolveRomance(
                    action,
                    _details.PlayerSeat,
                    _partner,
                    _details,
                    Room);
            case >= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or >= (int)CampusAction.Caress and <= (int)CampusAction.MeetLater:
                return _social.CanResolveConflict(
                    action,
                    _details.PlayerSeat,
                    _partner,
                    subject) &&
                (action != (int)CampusAction.MeetLater || CanMeetInRoom is not null);
            default:
                return _social.CanPlayerConverse(action, _partner, subject);
        }
    }

    private void ShowActions(int category)
    {
        if (_phase != Phase.Choices || _subjects is not null || _meetingMap is not null || (uint)category >= Actions.Length)
        {
            return;
        }

        bool toggledOff = _category == (ConversationCategory)category;
        ClearActions();
        CueRequested?.Invoke(CampusCue.Open);
        if (toggledOff)
        {
            return;
        }

        _category = (ConversationCategory)category;
        CategorySelection(category).Show();
        for (int item = 0; item < Actions[category].Length; item++)
        {
            int action = (int)ActionIds[category][item];
            if (!ActionVisible(action))
            {
                continue;
            }

            bool available = ActionAvailable(action);
            int row = category == (int)ConversationCategory.Invitations ? InvitationRows[item] : item;
            global::Godot.Control computedParent3 = _actions;
            string computedName2 = $"Action{action}";
            string computedLabel2 = Actions[category][item];
            string computedFile3 = $"sp_05_{category + 1:00}_{item:00}.tga";
            float computedY5 = ActionTops[category] + row * ActionButtonStride;
            global::Godot.Rect2 computedBounds2 = new(
                ActionButtonLeft,
                computedY5,
                ActionButtonWidth,
                ActionButtonHeight);
            bool computedDisabled = !available;
            var button = AddButton(
                computedParent3,
                computedName2,
                computedLabel2,
                computedFile3,
                computedBounds2,
                computedDisabled,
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
        switch (action)
        {
            case (int)CampusAction.GoToClass:
                return Period == CampusPeriod.BeforeClass;
            case (int)CampusAction.HaveLunch:
                return Period == CampusPeriod.Lunch;
            case (int)CampusAction.TakeRest:
                return Period == CampusPeriod.BeforeClubs;
            case (int)CampusAction.GoHome:
                return Period == CampusPeriod.Evening;
            case (int)CampusAction.StudyAtHome:
                return Period == CampusPeriod.Evening || Period == CampusPeriod.BeforeClass && _details.Weekday == DayOfWeek.Sunday;
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return _social.IsRomanceChoiceVisible(
                    action,
                    _details.PlayerSeat,
                    _partner,
                    _details.Weekday);
            default:
                return true;
        }
    }

    private TextureRect CategorySelection(int category)
    {
        global::Godot.Control receiverCategories = _categories;
        global::Godot.NodePath computedPath = $"Category{category}/Selected";

        return receiverCategories.GetNode<TextureRect>(computedPath);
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
        if (action == (int)CampusAction.MeetLater && CanMeetInRoom is { } canMeet)
        {
            var map = new CampusMap
            {
                Name = "MeetingRoom"
            };
            _meetingMap = map;
            AddChild(map);
            map.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            map.Open(
                Room,
                canMeet,
                allowCurrent: true);
            map.RoomSelected += room =>
            {
                _meetingRoom = room;
                CloseMeetingMap();
                StartAction(action, null);
            };
            map.Closed += CloseMeetingMap;
        }
        else if (action == (int)CampusAction.NeverMind || CanChoose(action))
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
                score: resolved.Score,
                outcome: resolved));
        if (_outcome is { } result)
        {
            ActionResolved?.Invoke(result);
            ShowChance(result.Score);
        }
        var computedLines = reply;
        if (computedLines is null)
        {
            var dialogue = _dialogue;
            int replyAction = action;
            int partner = _partner;
            int player = _details.PlayerSeat;
            var replySubject = subject;
            int response = _outcome?.Response ?? (int)CampusResponse.Refused;
            int score = _outcome?.Score ?? 0;
            computedLines = dialogue.Reply(
                replyAction,
                partner,
                player,
                replySubject,
                response,
                score: score,
                outcome: _outcome);
        }
        BeginLines(Phase.Reply, computedLines);
    }

    private void AdvanceLine()
    {
        if (_gameEndingAction is not null)
        {
            AdvanceGameEnding();

            return;
        }

        if (_teacherDismissal)
        {
            AdvanceTeacherDismissal();

            return;
        }

        if (_encounterInterruption is not null)
        {
            AdvanceEncounterInterruptionMessage();

            return;
        }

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
            int computedIndex = ++_lineIndex;
            DisplayLine(computedIndex);

            return;
        }
        switch (_phase)
        {
            case Phase.Greeting:
                if (_greetingFinished)
                {
                    break;
                }

                _greetingFinished = true;
                if (GreetingSelection is { EndsConversation: true })
                {
                    _remaining = 0;
                    Closed?.Invoke();
                }
                else
                {
                    ShowConversationChoices();
                }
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
                CompleteDateGreeting();
                break;
            case Phase.DateResult:
                ShowDateResultReply();
                break;
            case Phase.Reply:
                CompleteManualTerminal();
                Closed?.Invoke();
                break;
            case Phase.GustOpening:
            case Phase.GustQuestion:
            case Phase.GustReply:
                AdvanceGustLine();
                break;
            case Phase.Choices:
            case Phase.IncomingChoice:
            case Phase.InterruptionChoice:
            case Phase.ManualInterventionReply:
            case Phase.EncounterInterruptionChoice:
            case Phase.PublicReactionReply:
            case Phase.GustChoice:
                break;
        }
    }

    private void ShowConversationChoices()
    {
        _voice.Stop();
        _phase = Phase.Choices;
        _categories.Show();
        _actions.Show();
    }

    private void ShowDateResultReply()
    {
        DateReturned?.Invoke();
        var lines = _dialogue.DateResult(_partner, _dateResult);
        BeginLines(Phase.Reply, lines);
    }

    private void CompleteDateGreeting()
    {
        if (DepartingDate)
        {
            return;
        }

        DepartingDate = true;
        _voice.Stop();
        _remaining = 0;
        Closed?.Invoke();
    }

    private CampusSocialOutcome? ResolvePlayerAction(Action<CampusSocialOutcome> beforeEffects)
    {
        switch (_action)
        {
            case (int)CampusAction.NeverMind:
                return null;
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return _social.ResolveRomance(
                    _action,
                    _details.PlayerSeat,
                    _partner,
                    _details,
                    Room,
                    beforeEffects: beforeEffects);
            case >= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or >= (int)CampusAction.Caress and <= (int)CampusAction.MeetLater:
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
        if (phase is Phase.Reply or Phase.IncomingReply && _outcome is { } outcome)
        {
            ReplyStarted?.Invoke(outcome);
        }

        if (phase == Phase.Greeting && lines.Length == 0)
        {
            AdvanceLine();

            return;
        }

        DisplayLine(0);
    }

    private void ShowChance(int score)
    {
        string digits = Math.Clamp(score, 0, MaximumChanceScore).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _chance.AccessibilityName = digits + "%";
        var frame = new NinePatchRect
        {
            Name = "Frame",
            Texture = Assets.Instance.Texture("sp_06_01_00.tga"),
            Size = FrameSize(),
            PatchMarginLeft = ChanceFrameLeftMargin,
            PatchMarginRight = ChanceFrameRightMargin,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _chance.AddChild(frame);
        for (int i = 0; i < digits.Length; i++)
        {
            global::Godot.Control computedParent4 = _chance;
            string computedName3 = $"Digit{i}";
            string computedFile4 = $"sp_06_00_{digits[i] - '0':00}.tga";
            float computedX4 = ChanceDigitLeft + ChanceDigitWidth * i;
            global::Godot.Rect2 computedBounds3 = new(
                computedX4,
                0,
                ChanceDigitWidth,
                ChanceDigitHeight);
            var digit = AddArt(
                computedParent4,
                computedName3,
                computedFile4,
                computedBounds3);
            if (digit.Texture is null)
            {
                var fallbackBounds = new Rect2(
                    0,
                    0,
                    ChanceDigitWidth,
                    ChanceDigitHeight);
                AddLabel(
                    digit,
                    "Fallback",
                    fallbackBounds,
                    ChanceDigitFallbackFontSize).Text = digits[i].ToString();
            }
        }
        if (frame.Texture is null)
        {
            int percentLeft = ChanceDigitLeft + ChanceDigitWidth * digits.Length;
            var percentBounds = new Rect2(
                percentLeft,
                0,
                ChancePercentWidth,
                ChanceDigitHeight);
            AddLabel(
                _chance,
                "Percent",
                percentBounds,
                ChancePercentFontSize).Text = "%";
        }

        Vector2 FrameSize()
        {
            int width = ChanceFrameBaseWidth + ChanceDigitWidth * digits.Length;

            return new(width, ChanceDigitHeight);
        }
    }

    private void DisplayLine(int index)
    {
        _voice.Stop();
        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(null);
        int seat = _phase switch
        {
            Phase.ManualInterventionReply => _manualInterventionSpeaker,
            Phase.EncounterInterruptionReply => _encounterInterruptionSpeaker,
            Phase.InterruptionReply => _interruptionSpeaker,
            Phase.Greeting or Phase.Choices or Phase.Reply or Phase.IncomingQuestion or Phase.IncomingChoice or Phase.IncomingReply or Phase.DateGreeting or Phase.DateResult or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.PublicReactionReply => _partner,
            _ => _partner,
        };
        var member = _details.Roster[seat];
        _speaker.Text = $"{member.Family} {member.Given}".Trim();
        var line = index < _lines.Length ? _lines[index] : new CampusConversationLine("…", "", NoInterruptionClip);
        _caption.Text = line.Caption;
        var preview = _manualIntervention is { } intervention ? seat == intervention.Observer ? _preview : _interruptionPreview! :
            seat == _interruptedPartner ? _interruptionPreview! : _preview;
        global::CharacterPreview receiverPreview5 = preview;
        int computedClip = PresentationClip(line.Clip);
        receiverPreview5.SetConversationPose(computedClip, line.Face);
        int listener = seat == _details.PlayerSeat ? _partner : _details.PlayerSeat;
        // The native conversation has one camera for both participants. These
        // separate viewports must receive the same shot, including the listener.
        global::CharacterPreview receiverPreview6 = _preview;
        int computedMode = line.CameraMode;
        int computedSpeakerHeight = CameraHeight(member);
        var listenerMember = _details.Roster[listener];
        int computedListenerHeight = CameraHeight(listenerMember);
        receiverPreview6.SetConversationCamera(computedMode, computedSpeakerHeight, computedListenerHeight);
        if (_interruptionPreview is { } interruptionPreview)
        {
            int mode = line.CameraMode;
            int speakerHeight = CameraHeight(member);
            var secondListenerMember = _details.Roster[listener];
            int listenerHeight = CameraHeight(secondListenerMember);
            interruptionPreview.SetConversationCamera(mode, speakerHeight, listenerHeight);
        }
        double captionDuration = line.Caption.Length * CaptionSecondsPerCharacter;
        _remaining = Math.Clamp(captionDuration, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
        if (_encounterInterruption is not null)
        {
            return;
        }

        var settings = GameSettings.Instance;
        if ((uint)member.Personality >= GameSettings.Personalities.Length)
        {
            return;
        }

        string key = GameSettings.Personalities[member.Personality].ToLowerInvariant();
        string enabledKey = key + "_enabled";
        if (!settings.GetValue("sound", enabledKey).AsBool() || line.LoadVoice(member.Personality) is not { } voice)
        {
            return;
        }

        var volumePlayer = _voice;
        var volumeSettings = settings;
        string volumeKey = key + "_volume";
        float volume = settings.GetValue("sound", volumeKey).AsSingle() / EncounterVoiceVolumePercent;
        volumePlayer.VolumeDb = volumeSettings.ChannelVolumeDb("voice", volume);
        _voice.Stream = voice;
        var pitchPlayer = _voice;
        float pitch = 1;
        if (member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            var voiceFields = card.AsSpan(previewLength);
            pitch = CharacterVoice.PitchScale(voiceFields);
        }
        pitchPlayer.PitchScale = pitch;
        _voice.Play();
        preview.SetConversationVoice(_voice);
        double previousRemaining = _remaining;
        double voiceLength = voice.GetLength();
        float currentPitch = _voice.PitchScale;
        double voiceDuration = voiceLength / currentPitch;
        _remaining = Math.Max(previousRemaining, voiceDuration);
    }

    // The explicit reveal pose belongs to the encounter presentation.
    private int PresentationClip(int clip)
    {
        return _action == (int)CampusAction.AskToShow && clip == RevealPresentationClip ? NoInterruptionClip : clip;
    }

    private static int CameraHeight(RosterMember member)
    {
        return member.NativeCard is { } card &&
        card.Length > RosterCard.PreviewLength(card) + ConversationHeightOffset ? card[RosterCard.PreviewLength(card) + ConversationHeightOffset] : FallbackConversationHeight;
    }

    private void ClearActions()
    {
        if (_category < ConversationCategory.Reassurance)
        {
            return;
        }

        int category = (int)_category;
        CategorySelection(category).Hide();
        _category = ConversationCategory.None;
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
        label.AddThemeConstantOverride("outline_size", ConversationLabelOutlineSize);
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
            var shadeBounds = new Rect2(Vector2.Zero, bounds.Size);
            var shade = AddArt(
                button,
                "DisabledShade",
                "sp_03_02_01.bmp",
                shadeBounds);
            shade.Material = _shade;

            return button;
        }
        var hoverBounds = new Rect2(Vector2.Zero, bounds.Size);
        var hover = AddArt(
            button,
            "Hover",
            hoverFile,
            hoverBounds);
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
