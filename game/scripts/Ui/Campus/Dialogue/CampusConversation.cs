using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;
using AAReborn.Gameplay;
using AAReborn.Settings;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation : Control
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const double ActionChoiceTimeoutSeconds = 60;
    private const double ReplyAutoAdvanceSeconds = 10;

    private const int ConversationWidth = 1280;
    private const int ConversationHeight = 720;
    private const int ConversationBandHeight = 96;
    private const int CaptionBandTop = 624;
    private const int SpeakerFontSize = 22;
    // DEVIATION: original spaces dialogue on a fixed 28 px grid; now the Godot label uses 21 px type with tighter spacing. Reason: fit three lines inside the caption band.
    internal const int CaptionFontSize = 21;
    internal const int CaptionLineSpacing = -2;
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
    private const int DefaultConversationOccupants = 2;
    private const int UnspecifiedRoom = -1;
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
    private int _voicePersonality;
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
    private sealed record LoadedConversationModel(int Seat, Guid Character);

    private readonly Dictionary<CharacterPreview, LoadedConversationModel> _modulePreviews = [];
    private CampusConversationSession _session = null!;

    internal CampusReplyResult ResolveReplyContinuation(int room)
    {
        return _session.ResolveReplyContinuation(room, InitialReply?.Encounter);
    }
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
    private ConversationCategory _category = ConversationCategory.None;
    private CampusAction? _pendingActionChoice;
    private double _actionChoiceElapsed;
    private double _replyElapsed;
    private int _dateOutcomeTier;
    private bool _greetingFinished;

    internal event Action? Closed;
    internal bool DeferFightConversationEnd { get; set; }

    internal event Action<CampusSocialOutcome>? ActionResolved;
    internal event Action<CampusSocialOutcome>? ReplyStarted;
    internal event Action<CampusCue>? CueRequested;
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
            return _session.Outcome;
        }
    }

    internal CampusDeferredCommand? DisplacedCommand => _session.DisplacedCommand;

    internal int PartnerSeat
    {
        get
        {
            return _session.Partner;
        }
    }

    internal int ActiveActionId
    {
        get
        {
            return _session.Action;
        }
    }

    internal int RoomId
    {
        get; init;
    } = UnspecifiedRoom;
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
    internal int? DateReturnOutcomeTier
    {
        get; init;
    }
    internal bool DepartingDate
    {
        get; private set;
    }
    internal sealed record FightReply(CampusSocialOutcome Outcome, bool PartnerWon);

    internal FightReply? FightResult
    {
        get; init;
    }
    internal sealed record DoorReply(CampusSocialOutcome Outcome, CampusEncounterRequest? Encounter = null);
    internal sealed record ParticipantAppearance(int Seat, ClothingPreviewState Clothing, bool HideSkirt, CharacterModel.ConversationLiquid Liquid);
    internal sealed record EncounterEnding(int Result, ParticipantAppearance? Appearance);

    internal DoorReply? InitialReply
    {
        get; init;
    }
    internal Control? EntryBackdrop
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
    internal ParticipantAppearance? PreviousEncounterAppearance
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
        _voiceClassGeneration = Assets.Instance.ClassCacheGeneration;
        _details = details;
        _social = social;
        _session = new(details, social, partner);
        _dialogue = new(details, social, Period);
    }

    public override void _Ready()
    {
        _session.BeginTalk();
        InitializeWind();
        MouseFilter = MouseFilterEnum.Stop;
        _shade.Shader = GD.Load<Shader>("res://game/shaders/class_button_dim.gdshader");
        if (EntryBackdrop is not null)
            AddChild(EntryBackdrop);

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
        if (_session.InterruptedPartner.HasValue || _session.ManualIntervention is not null)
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
        Control conversationPanel = this;
        string weekdayTextureFile = $"sp_06_02_{(int)_details.Weekday:00}.tga";
        var weekday = AddArt(
            conversationPanel,
            "Weekday",
            weekdayTextureFile,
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
        _caption.AddThemeConstantOverride("line_spacing", CaptionLineSpacing);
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

        for (int categoryIndex = 0; categoryIndex < Categories.Length; categoryIndex++)
        {
            int selectedCategoryIndex = categoryIndex;
            string categoryButtonName = $"Category{categoryIndex}";
            string categoryLabel = Categories[categoryIndex];
            string categoryTextureFile = $"sp_05_00_{categoryIndex:00}.tga";
            float categoryButtonTop = CategoryButtonTop + categoryIndex * CategoryButtonStride;
            Rect2 categoryButtonBounds = new(
                CategoryButtonLeft,
                categoryButtonTop,
                CategoryButtonSize,
                CategoryButtonSize);
            var button = AddButton(
                _categories,
                categoryButtonName,
                categoryLabel,
                categoryTextureFile,
                categoryButtonBounds,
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
            button.Pressed += () => ShowActions(selectedCategoryIndex);
        }

        StartDialogue();
        SampleOpeningPoses();
        if (_presentLineVoice is not null)
            _presentLineVoice += _ => SampleOpeningPoses();

        void SampleOpeningPoses()
        {
            _preview.SampleConversationOpeningPose();
            _interruptionPreview?.SampleConversationOpeningPose();
        }
    }

    private void StartDialogue()
    {
        if (StartGameEnding() || StartTeacherDismissal() || StartManualIntervention() || StartPublicSlap() || StartEncounterInterruption() || StartInterruption() || StartIncoming())
        {
            return;
        }

        if (HomeContinuation != null)
        {
            _session.Outcome = HomeContinuation;
            _session.Action = HomeContinuation.Action;
            _session.Incoming = HomeContinuation.InitiatorSeat != _details.PlayerSeat;
            _social.RecordConversationContact(HomeContinuation.InitiatorSeat, HomeContinuation.RecipientSeat);
            var lines = _dialogue.HomeContinuation(HomeContinuation);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (InitialReply != null)
        {
            _session.Outcome = InitialReply.Outcome;
            _session.Action = InitialReply.Outcome.Action;
            var lines = _dialogue.SpecialDoorReply(_session.Partner, (CampusResponse)InitialReply.Outcome.Response);
            DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (EncounterEndingResult is { } encounterResult)
        {
            _session.Action = (int)CampusAction.EncounterEnding;
            var lines = _dialogue.EncounterEnding(_session.Partner, encounterResult);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (FightResult != null)
        {
            _session.Action = FightResult.Outcome.Action;

            var lines = _dialogue.FightResult(_session.Partner, FightResult.PartnerWon);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }
        if (IsPromisedDate)
        {
            _session.Action = (int)CampusAction.PromisedDate;
            if (DateReturnOutcomeTier is { } dateOutcomeTier)
            {
                CompletedDate = true;
                _dateOutcomeTier = dateOutcomeTier;
                var returnedLines = _dialogue.DateResult(_session.Partner, dateOutcomeTier);
                DisplayParticipant(_preview, _session.Partner, returnedLines.FirstOrDefault().Clip);
                ShowDateResultReply();

                return;
            }

            int initiator = DateInitiatorSeat!.Value;
            int recipient = initiator == _session.Partner ? _details.PlayerSeat : _session.Partner;
            InitializeConversationContact(initiator, recipient);
            bool initiatedGreeting = DateInitiatorSeat == _session.Partner;
            var lines = _dialogue.DateGreeting(_session.Partner, initiatedGreeting);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.DateGreeting, lines);

            return;
        }
        var greeting = BeginOrdinaryGreeting();
        DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
        BeginLines(Phase.Greeting, greeting);
    }

    internal CharacterModel.PreparedEncounterModels? PreparedPartner { get; set; }

    private void DisplayParticipant(CharacterPreview preview, int seat, int clip, bool preserveSkinLiquid = false)
    {
        var member = _details.Roster[seat];
        var schoolDay = _social.SchoolDay;
        var appearance = schoolDay?.Appearance(seat) ?? CharacterAppearanceState.Uniform;
        var footwear = OriginalCampusAvatarTables.FootwearInRoom(schoolDay?.Room(seat) ?? RoomId);
        var previous = PreviousEncounterAppearance != null && PreviousEncounterAppearance.Seat == seat ? PreviousEncounterAppearance : null;
        var liquid = previous?.Liquid ?? (preserveSkinLiquid ? new CharacterModel.ConversationLiquid(member.Liquid.Skin, MouthVisible: false) : null);
        var game = GameSession.Instance;
        if (_modulePreviews.Remove(preview, out var prior))
            game?.EndModuleHighDetail(prior.Seat, prior.Character);

        appearance = appearance with { Clothing = previous?.Clothing ?? appearance.Clothing };
        if (game?.Modules is not null)
        {
            _modulePreviews[preview] = new(seat, member.CharacterId);
            appearance = game.BeginModuleHighDetail(seat, member.CharacterId, appearance);
        }
        var clothing = new CharacterModel.ConversationClothing(appearance.Clothing, footwear, previous?.HideSkirt, appearance.Skirt);
        var prepared = seat == _session.Partner ? PreparedPartner : null;
        if (seat == _session.Partner)
            PreparedPartner = null;

        preview.Display(member, (int)appearance.Outfit, outdoorShoes: footwear == CampusFootwearMode.Outdoor, conversationClip: clip, conversationLiquid: liquid, conversationClothing: clothing,
            preparedModels: prepared);
        if (game?.Modules is not null)
        {
            AauModuleSession.ModuleActorIdentity? actor = preview.PreviewAvailable ? new(seat, member.CharacterId) : null;
            _session.ModuleActors = preview == _preview ? new(actor, _session.ModuleActors?.Second) : new(_session.ModuleActors?.First, actor);
            if (actor.HasValue)
                game.ModuleHighDetailLoaded(seat, member.CharacterId, _session.ModuleActors);
        }
    }

    public override void _ExitTree()
    {
        StopLineVoice();
        _session?.EndTalk(DeferFightConversationEnd || FightResult is not null);
        foreach (var preview in _modulePreviews.Values)
            GameSession.Instance?.EndModuleHighDetail(preview.Seat, preview.Character);

        _modulePreviews.Clear();
    }

    private CampusConversationLine[] BeginOrdinaryGreeting()
    {
        InitializeConversationContact(_details.PlayerSeat, _session.Partner);
        var greetingContext = GreetingContext ?? new CampusGreetingContext(RoomId, [], []);
        var selection = _social.SelectGreeting(
            _session.Partner,
            _details.PlayerSeat,
            _details,
            Period,
            greetingContext);
        GreetingSelection = selection;
        if (selection.ConsumeStartled)
        {
            GreetingStartledConsumed?.Invoke();
        }

        return _dialogue.ReadGreeting(_session.Partner, selection);
    }

    private void InitializeConversationContact(int initiator, int recipient)
    {
        _social.CompletePublicMeetingContact(
            initiator,
            recipient,
            RoomId,
            CampusRandom.Draw);
        _social.RecordConversationContact(initiator, recipient);
    }

    public override void _Process(double delta)
    {
        if (GameSession.Instance?.Modules is { } modules)
            foreach (var (preview, appearance) in _modulePreviews)
                if (preview.PreviewAvailable && modules.TakeHighDetailWardrobe(appearance.Seat, appearance.Character) is { } change)
                    preview.ApplyConversationWardrobe(change);

        if (AmbientWindActive)
            UpdateWind(delta);

        if (_voice.Playing)
            RefreshConversationVoiceVolume(_voice, _voicePersonality);
        if (_manualContestChallengeVoice is { Playing: true } challengeVoice)
            RefreshConversationVoiceVolume(challengeVoice, _details.Roster[_session.InterruptedPartner!.Value].Personality);

        if (TickPreparedLineVoice() || TickGameEnding(delta) || TickTeacherDismissal(delta) || TickManualIntervention(delta) || TickPublicSlap(delta) || TickEncounterInterruption(delta) || TickInterruption(delta) ||
            AdvanceGust(delta) || TickIncoming(delta) || TickNativeDialoguePlayback(delta) || TickActionChoice(delta) || _remaining <= 0)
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

    private bool UsesNativeDialoguePlayback()
    {
        return _phase is Phase.Greeting or Phase.IncomingQuestion or Phase.IncomingReply ||
            _phase == Phase.Reply && (InitialReply is not null ||
                HomeContinuation is null && (_session.Outcome is not null || _session.Action == (int)CampusAction.NeverMind));
    }

    private bool TickNativeDialoguePlayback(double delta)
    {
        if (!UsesNativeDialoguePlayback())
            return false;

        bool moreVoices = _lineIndex + 1 < _lines.Length;
        bool result = _phase is Phase.Reply or Phase.IncomingReply;
        // 45BC80 clocks the ordinary result throughout. 459590 and 459D40
        // start their clocks once the final voice record has been attempted.
        if (result && (!moreVoices || _phase == Phase.Reply && InitialReply is null))
            _replyElapsed += delta;

        if (!_voice.Playing && (moreVoices || !result || _replyElapsed >= ReplyAutoAdvanceSeconds))
            AdvanceLine();

        return true;
    }

    private bool TickActionChoice(double delta)
    {
        if (_phase != Phase.Choices)
            return false;

        if (_subjects is not null || _meetingMap is not null)
            return true;

        _actionChoiceElapsed += delta;

        // 45AE80 gives the timeout priority over an action selected in the same update.
        if (_actionChoiceElapsed >= ActionChoiceTimeoutSeconds)
            StartAction((int)CampusAction.NeverMind, null, playConfirmCue: _pendingActionChoice.HasValue);
        else if (_pendingActionChoice is { } action)
            ChooseAction((int)action);

        _pendingActionChoice = null;

        return true;
    }

    public override void _Input(InputEvent input)
    {
        if (MenuShortcuts.IsQuitShortcut(input))
        {
            return;
        }

        if (HandleConversationCameraInput(input))
        {
            GetViewport().SetInputAsHandled();

            return;
        }
        if (_teacherDismissalFinished is not null || _gameEndingActionId is not null)
        {
            return;
        }

        if (_session.ManualIntervention is not null)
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
            (!input.IsActionPressed("ui_cancel") && (_subjects is null || !input.IsActionPressed("menu_back"))))
            return;

        GetViewport().SetInputAsHandled();
        CueRequested?.Invoke(CampusCue.Back);
        if (_subjects is not null)
        {
            CloseSubjects();
        }
        else
        {
            if (IsPromisedDate && DateReturnOutcomeTier is null)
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
            if (InitialReply?.Encounter is not null)
            {
                Closed?.Invoke();
            }
            else if (_phase is not (Phase.Choices or Phase.IncomingChoice or Phase.DateResult or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.GustChoice))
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

    private bool ActionAvailable(int actionId)
    {
        return actionId == (int)CampusAction.NeverMind || (NeedsSubject(actionId)
            ? _details.Roster.Keys.Any(
                seat => CanChoose(actionId, seat))
            : CanChoose(actionId));
    }

    private static bool NeedsSubject(int actionId)
    {
        return actionId is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove or (int)CampusAction.AskToIgnore;
    }

    private bool CanChoose(int actionId, int? subject = null)
    {
        return (actionId != (int)CampusAction.MeetLater || CanMeetInRoom is not null) &&
            _session.CanChoose(actionId, subject, ActionContext());
    }

    private void ShowActions(int categoryIndex)
    {
        if (_phase != Phase.Choices || _subjects is not null || _meetingMap is not null || (uint)categoryIndex >= Actions.Length)
        {
            return;
        }

        bool toggledOff = _category == (ConversationCategory)categoryIndex;
        ClearActions();
        CueRequested?.Invoke(CampusCue.Open);
        if (toggledOff)
        {
            return;
        }

        _category = (ConversationCategory)categoryIndex;
        CategorySelection(categoryIndex).Show();
        int romanceRow = 0;
        for (int actionIndex = 0; actionIndex < Actions[categoryIndex].Length; actionIndex++)
        {
            int actionId = (int)ActionIds[categoryIndex][actionIndex];
            if (!_session.ActionVisible(actionId, Period))
            {
                continue;
            }

            bool available = ActionAvailable(actionId);
            // 470630 lays out the visible romance choices consecutively.
            int displayRow = _category switch
            {
                ConversationCategory.Invitations => InvitationRows[actionIndex],
                ConversationCategory.Romance => romanceRow++,
                _ => actionIndex,
            };
            string actionButtonName = $"Action{actionId}";
            string actionLabel = Actions[categoryIndex][actionIndex];
            string actionTextureFile = $"sp_05_{categoryIndex + 1:00}_{actionIndex:00}.tga";
            float actionButtonTop = ActionTops[categoryIndex] + displayRow * ActionButtonStride;
            Rect2 actionButtonBounds = new(
                ActionButtonLeft,
                actionButtonTop,
                ActionButtonWidth,
                ActionButtonHeight);
            bool isDisabled = !available;
            var button = AddButton(
                _actions,
                actionButtonName,
                actionLabel,
                actionTextureFile,
                actionButtonBounds,
                isDisabled,
                "sp_03_02_00.bmp");
            if (available)
            {
                button.Pressed += () => QueueActionChoice(actionId);
            }
        }
    }

    private TextureRect CategorySelection(int categoryIndex)
    {
        NodePath selectionPath = $"Category{categoryIndex}/Selected";

        return _categories.GetNode<TextureRect>(selectionPath);
    }

    private void QueueActionChoice(int actionId)
    {
        if (_phase == Phase.Choices && _subjects is null && _meetingMap is null)
            _pendingActionChoice ??= (CampusAction)actionId;
    }

    private void ChooseAction(int actionId)
    {
        if (NeedsSubject(actionId))
        {
            var roster = GD.Load<PackedScene>("res://game/scenes/RosterScreen.tscn").Instantiate<RosterScreen>();
            roster.Name = "ConversationSubjects";
            roster.ConfigureConversationSubjects(
                seat => CanChoose(actionId, seat));
            roster.CloseOnEscape = false;
            roster.CampusTargetSelected += seat =>
            {
                CloseSubjects();
                StartAction(actionId, seat);
            };
            roster.Closed += CloseSubjects;
            _subjects = roster;
            AddChild(roster);

            return;
        }
        if (actionId == (int)CampusAction.MeetLater && CanMeetInRoom != null)
        {
            var meetingMap = new CampusMap
            {
                Name = "MeetingRoom"
            };
            _meetingMap = meetingMap;
            AddChild(meetingMap);
            meetingMap.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            meetingMap.Open(
                RoomId,
                CanMeetInRoom,
                room => _social.HasRoomReservation(_details.PlayerSeat, room),
                allowCurrent: true);
            meetingMap.RoomSelected += room =>
            {
                _session.MeetingRoom = room;
                CloseMeetingMap();
                StartAction(actionId, null);
            };
            meetingMap.Closed += _ => CloseMeetingMap();
        }
        else if (actionId == (int)CampusAction.NeverMind || CanChoose(actionId))
        {
            StartAction(actionId, null);
        }
    }

    private void CloseMeetingMap()
    {
        if (_meetingMap is not { } meetingMap)
        {
            return;
        }

        _meetingMap = null;
        meetingMap.Close();
        meetingMap.QueueFree();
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

    private void StartAction(int actionId, int? subject, bool playConfirmCue = true)
    {
        _session.Action = actionId;
        _session.Subject = subject;
        _session.SelectTalkAction();
        if (playConfirmCue)
            CueRequested?.Invoke(CampusCue.Confirm);

        CampusConversationLine[]? reply = null;
        _session.ResolvePlayer(ActionContext(),
            resolved =>
            reply = _dialogue.Reply(
                actionId,
                _session.Partner,
                _details.PlayerSeat,
                subject,
                resolved.Response,
                score: resolved.Score,
                outcome: resolved));
        if (_session.Outcome is { } resolvedOutcome)
        {
            ActionResolved?.Invoke(resolvedOutcome);
            ShowChance(resolvedOutcome.Score);
        }
        var replyLines = reply;
        if (replyLines is null)
        {
            var dialogue = _dialogue;
            int partner = _session.Partner;
            int player = _details.PlayerSeat;
            int response = _session.Outcome?.Response ?? (int)CampusResponse.Refused;
            int score = _session.Outcome?.Score ?? 0;
            replyLines = dialogue.Reply(
                actionId,
                partner,
                player,
                subject,
                response,
                score: score,
                outcome: _session.Outcome);
        }
        BeginLines(Phase.Reply, replyLines);
    }

    private void AdvanceLine()
    {
        if (_gameEndingActionId is not null)
        {
            AdvanceGameEnding();

            return;
        }

        if (_teacherDismissalFinished is not null)
        {
            AdvanceTeacherDismissal();

            return;
        }

        if (_encounterInterruption is not null)
        {
            AdvanceEncounterInterruptionMessage();

            return;
        }

        if (_session.ManualIntervention is not null)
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
            int nextLineIndex = ++_lineIndex;
            DisplayLine(nextLineIndex);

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
                _session.CompleteManualTerminal(HomeContinuation, RoomId);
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
        StopLineVoice();
        _phase = Phase.Choices;
        _session.WaitForTalkChoice();
        _categories.Show();
        _actions.Show();
    }

    private void ShowDateResultReply()
    {
        var lines = _dialogue.DateResult(_session.Partner, _dateOutcomeTier);
        BeginLines(Phase.Reply, lines);
    }

    private void CompleteDateGreeting()
    {
        if (DepartingDate)
        {
            return;
        }

        DepartingDate = true;
        StopLineVoice();
        _remaining = 0;
        Closed?.Invoke();
    }

    private CampusConversationContext ActionContext()
    {
        return new(_details, Period, RoomId, RoomOccupants);
    }

    private void BeginLines(Phase phase, CampusConversationLine[] lines)
    {
        _phase = phase;
        _lineIndex = 0;
        _lines = lines;
        _replyElapsed = 0;
        _categories.Hide();
        _actions.Hide();
        if (phase is Phase.Reply or Phase.IncomingReply && _session.Outcome is { } outcome)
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
        for (int digitIndex = 0; digitIndex < digits.Length; digitIndex++)
        {
            Control chancePanel = _chance;
            string digitNodeName = $"Digit{digitIndex}";
            string digitTextureFile = $"sp_06_00_{digits[digitIndex] - '0':00}.tga";
            float digitLeft = ChanceDigitLeft + ChanceDigitWidth * digitIndex;
            Rect2 digitBounds = new(
                digitLeft,
                0,
                ChanceDigitWidth,
                ChanceDigitHeight);
            var digit = AddArt(
                chancePanel,
                digitNodeName,
                digitTextureFile,
                digitBounds);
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
                    ChanceDigitFallbackFontSize).Text = digits[digitIndex].ToString();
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

    private void DisplayLine(int lineIndex)
    {
        _voice.Stop();
        int speakerSeat = _phase switch
        {
            Phase.ManualInterventionReply => _manualInterventionSpeaker,
            Phase.EncounterInterruptionReply => _encounterInterruptionSpeaker,
            Phase.InterruptionReply => _interruptionSpeaker,
            Phase.Greeting or Phase.Choices or Phase.Reply or Phase.IncomingQuestion or Phase.IncomingChoice or Phase.IncomingReply or Phase.DateGreeting or Phase.DateResult or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.PublicReactionReply => _session.Partner,
            _ => _session.Partner,
        };
        if (speakerSeat == _session.InterruptedPartner)
        {
            DiscardObserverChallenge();
            _manualContestChallengeVoice?.Stop();
        }

        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(_manualContestChallengeVoice, _observerChallengeMouth);
        var member = _details.Roster[speakerSeat];
        AauPlayerTalkState? talkState = _phase switch
        {
            Phase.EncounterInterruptionReply or Phase.InterruptionReply => _interruptionTalkState,
            Phase.Reply when _gameEndingActionId.HasValue || IsPromisedDate || EncounterEndingResult.HasValue || HomeContinuation is not null => AauPlayerTalkState.Opening,
            Phase.DateGreeting or Phase.Greeting or Phase.IncomingQuestion or Phase.GustOpening or Phase.PublicReactionReply => AauPlayerTalkState.Opening,
            Phase.GustQuestion => AauPlayerTalkState.Choosing,
            Phase.IncomingReply => AauPlayerTalkState.Reply,
            Phase.GustReply or Phase.Reply => AauPlayerTalkState.Finished,
            Phase.ManualInterventionReply => (AauPlayerTalkState)_manualInterventionPhase,
            _ => null
        };
        if (talkState is { } state)
        {
            if (lineIndex == 0)
                _session.ObserveTalk(state, 0);
            // The gust's first sound is a direct voice cue and never advances the dialogue-record cursor.
            if (lineIndex < _lines.Length && _phase != Phase.GustOpening)
                _session.ObserveTalk(state, lineIndex + 1);
        }
        var line = lineIndex < _lines.Length ? _lines[lineIndex] : new CampusConversationLine("…", "", NoInterruptionClip);
        string caption = line.SharedCaption ?? line.Caption;
        if (_session.Action == (int)CampusAction.MeetLater && _session.MeetingRoom is { } meetingRoom)
        {
            int marker = caption.IndexOf('*');
            if (marker > 0 && caption[marker - 1] != '\n')
            {
                string roomName = CampusRoomNames.Format((CampusRoom)meetingRoom);
                caption = string.Concat(caption.AsSpan(0, marker), roomName, caption.AsSpan(marker + 1));
            }
        }
        PrepareLineVoice(lineIndex, member.Personality, Present);

        void Present(PreparedDialogueVoice? voice)
        {
            _speaker.Text = $"{member.Family} {member.Given}".Trim();
            _caption.Text = _phase == Phase.EncounterInterruptionReply ? _encounterPhaseCaption : caption;
            if (UsesNativeDialoguePlayback() && voice is null)
            {
                // 4720F0 acquires a voice slot before changing the pose or camera.
                // 44D000 still advances the record cursor on a failed load.
                _remaining = 0;

                return;
            }

            var preview = _session.ManualIntervention is { ActionId: not (int)CampusAction.ContestConversation } intervention ? speakerSeat == intervention.Observer ? _preview : _interruptionPreview! :
                speakerSeat == _session.InterruptedPartner ? _interruptionPreview! : _preview;
            preview.SetConversationPose(line.Clip, line.Face);
            int listener = speakerSeat == _details.PlayerSeat ? _session.Partner : _details.PlayerSeat;
            _preview.SetConversationCamera(line.CameraMode, RosterCard.ReadCampusHeightCategory(member.NativeCard), RosterCard.ReadCampusHeightCategory(_details.Roster[listener].NativeCard));
            _remaining = CaptionDuration(line.Caption);
            if (voice is not null)
            {
                PlayConversationVoice(voice.Stream, member);
                preview.SetConversationVoice(_voice, voice.Mouth);
                _remaining = _encounterInterruption is null ? Math.Max(_remaining, voice.Stream.GetLength() / _voice.PitchScale) : 0;
            }

            if (_phase == Phase.GustOpening)
                PlayGustEffect();
        }
    }

    private void PlayConversationVoice(AudioStream voice, RosterMember member, AudioStreamPlayer? player = null)
    {
        player ??= _voice;
        if (player == _voice)
            _voicePersonality = member.Personality;

        player.Stream = voice;
        player.PitchScale = CharacterVoice.PitchScale(member);
        RefreshConversationVoiceVolume(player, member.Personality);
        player.Play();
    }

    private static void RefreshConversationVoiceVolume(AudioStreamPlayer player, int personality)
    {
        var settings = GameSettings.Instance;
        player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(personality));
    }

    private static double CaptionDuration(string caption)
    {
        return Math.Clamp(caption.Length * CaptionSecondsPerCharacter, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
    }

    private void ClearActions()
    {
        if (_category < ConversationCategory.Reassurance)
        {
            return;
        }

        int categoryIndex = (int)_category;
        CategorySelection(categoryIndex).Hide();
        _category = ConversationCategory.None;
        foreach (var actionNode in _actions.GetChildren())
        {
            _actions.RemoveChild(actionNode);
            actionNode.QueueFree();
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
        int fontSize)
    {
        var label = new Label
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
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
        ButtonHighlight.Bind(button, hover);

        return button;
    }
}
