using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using AAReborn.Ui.Menus;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation : Control
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const double ReplyAutoAdvanceSeconds = 10;

    private const int ConversationWidth = 1280;
    private const int ConversationHeight = 720;
    private const int HeaderHeight = 96;
    private const int CaptionBandTop = ConversationHeight - CampusScreen.CaptionBandHeight;

    private const int SpeakerFontSize = 22;

    // DEVIATION: original spaces dialogue on a fixed 28 px grid; now the Godot label uses 21 px type with tighter spacing. Reason: fit three lines inside the caption band.
    private const int CaptionFontSize = 21;
    private const int CaptionLineSpacing = -2;
    private const int DefaultConversationOccupants = 2;
    private const int UnspecifiedRoom = -1;
    private const int MaximumChanceScore = 999;
    private const int ConversationLabelOutlineSize = 3;

    private static readonly string[] Categories =
    [
        "Reassurance",
        "Suggestions",
        "Talk about someone",
        "Chat",
        "Invitations",
        "Conflict",
        "Romance",
        "Affection",
        "Commands"
    ];

    private static readonly CampusAction[][] ActionIds =
    [
        [
            CampusAction.Encourage,
            CampusAction.Calm,
            CampusAction.Praise,
            CampusAction.Grumble,
            CampusAction.Apologize,
            CampusAction.NeverMind
        ],
        [
            CampusAction.EncourageStudy,
            CampusAction.EncourageTraining,
            CampusAction.EncourageClubStudy,
            CampusAction.EncourageFriendliness,
            CampusAction.Reprimand
        ],
        [
            CampusAction.SpreadGoodRumor,
            CampusAction.GetAlongWithSomeone,
            CampusAction.WantToGetAlongWithSomeone,
            CampusAction.SpreadBadRumor,
            CampusAction.AskAboutLove
        ],
        [
            CampusAction.ChatDailyLife,
            CampusAction.ChatHobbies,
            CampusAction.ChatFood,
            CampusAction.ChatLove,
            CampusAction.ChatLewdTopics
        ],
        [
            CampusAction.StudyTogether,
            CampusAction.DoSports,
            CampusAction.DoClubActivity,
            CampusAction.Massage,
            CampusAction.GoToClass,
            CampusAction.HaveLunch,
            CampusAction.TakeRest,
            CampusAction.GoHome,
            CampusAction.HaveFun,
            CampusAction.GoEat,
            CampusAction.GoToKaraoke,
            CampusAction.StudyAtHome
        ],
        [
            CampusAction.Insult,
            CampusAction.Fight,
            CampusAction.AskToIgnore,
            CampusAction.AskToShow,
            CampusAction.AskToWear,
            CampusAction.ForceEncounter
        ],
        [
            CampusAction.RecruitToClub,
            CampusAction.InviteOnDate,
            CampusAction.Confess,
            CampusAction.AskToBeLovers,
            CampusAction.BreakUp
        ],
        [
            CampusAction.Caress,
            CampusAction.Hug,
            CampusAction.Kiss,
            CampusAction.Touch,
            CampusAction.InviteToEncounter
        ],
        [
            CampusAction.FollowMe,
            CampusAction.GoAway,
            CampusAction.MeetLater
        ]
    ];

    private static readonly string[][] Actions =
    [
        [
            "Encourage",
            "Calm",
            "Praise",
            "Grumble",
            "Apologize",
            "Never mind"
        ],
        [
            "Encourage to study",
            "Encourage to train",
            "Encourage club stuff",
            "Get along with everyone",
            "Reprimand for erotic actions"
        ],
        [
            "I have a good rumor",
            "Try to get along with",
            "I want to get along with",
            "I have a bad rumor",
            "Love that person?"
        ],
        [
            "Daily life",
            "Hobbies",
            "Food",
            "Love",
            "Lewd things"
        ],
        [
            "Study together",
            "Do sport",
            "Do club stuff",
            "Massage",
            "Go to class",
            "Let’s have lunch",
            "Let’s take a rest",
            "Let’s go home",
            "Have some fun",
            "Go eat",
            "Go to karaoke",
            "Let’s study together"
        ],
        [
            "Insult",
            "Start a fight",
            "Ignore",
            "Show “that”",
            "Put “this” on",
            "Force"
        ],
        [
            "Ask to join club",
            "Ask on a date",
            "Confess",
            "Ask to be lovers",
            "Let’s break up"
        ],
        [
            "Caress",
            "Hug",
            "Kiss",
            "Touch",
            "Sex"
        ],
        [
            "Follow me",
            "Go away",
            "Come here later"
        ]
    ];

    private readonly Control _actions = new()
    {
        Name = "Actions",
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly ColorRect _backdrop = new()
    {
        Color = new Color(0.02f, 0.03f, 0.11f, 0.61f),
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly Control _categories = new()
    {
        Name = "Categories",
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly Dictionary<CharacterPreview, GameSession.HighDetailPreview> _modulePreviews = [];

    private readonly CharacterPreview _preview = new()
    {
        Name = "Closeup",
        ConversationPreview = true,
        Size = new Vector2(ConversationWidth, ConversationHeight),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
    };

    private readonly AudioStreamPlayer _voice = new()
    {
        Name = "ConversationVoice"
    };

    private Label _caption = null!;
    private ConversationCategory _category = ConversationCategory.None;
    private Control _chance = null!;
    private ulong _contactFrame;
    private ClassData _details = null!;
    private CampusConversationLines _dialogue = null!;
    private bool _greetingFinished;
    private int _lineIndex;
    private CampusConversationLine[] _lines = [];
    private CampusMap? _meetingMap;
    private Task? _openingLines;
    private OpeningStage _openingStage;
    private OpeningVoice? _openingVoice;
    private Phase _phase;
    private double _remaining;
    private double _replyElapsed;
    private CampusConversationSession _session = null!;
    private CampusSocialState _social = null!;
    private Label _speaker = null!;
    private RosterScreen? _subjects;
    private int _voicePersonality;
    private bool AwaitingOpeningFrame => _openingStage != OpeningStage.None;
    internal bool DeferFightConversationEnd { get; set; }

    internal bool IsIntroduction { get; init; }
    internal CampusGreetingContext? GreetingContext { get; init; }

    internal CampusSocialOutcome? Outcome => _session.Outcome;

    internal CampusDeferredCommand? DisplacedCommand => _session.DisplacedCommand;

    internal CampusConversationReservation Reservation => _session.Reservation(IsPromisedDate);

    internal int PartnerSeat => _session.Partner;

    internal int ActiveActionId => _session.Action;

    internal int RoomId { get; init; } = UnspecifiedRoom;

    internal int RoomOccupants { get; init; } = DefaultConversationOccupants;

    internal CampusPeriod Period { get; init; }

    internal bool IsPromisedDate { get; init; }

    internal int? DateInitiatorSeat { get; init; }

    internal int? DateReturnOutcomeTier { get; init; }

    internal bool DepartingDate => _session.DepartingDate;

    internal FightReply? FightResult { get; init; }

    internal DoorReply? InitialReply { get; init; }

    internal CampusRoomView? DialogueRoom { get; init; }
    internal Control? EntryBackdrop { get; init; }
    internal Control? InterruptionBackdrop { get; init; }

    internal CampusSocialOutcome? HomeContinuation { get; init; }

    internal int? EncounterEndingResult { get; init; }

    internal ParticipantAppearance? PreviousEncounterAppearance { get; init; }

    internal bool CompletedDate => _session.CompletedDate;

    internal CampusWorld? MeetingWorld { get; init; }

    internal CharacterModel.PreparedEncounterModels? PartnerModels => _preview.PartnerModels;
    internal CharacterModel.PreparedEncounterModels? PreparedPartner { get; set; }
    internal CampusScreen.PendingConversationPartner? PartnerPreparation { get; set; }
    internal CampusScreen.PendingConversationPartner? InterruptionPreparation { get; set; }

    internal CampusReplyResult ResolveReplyContinuation(int room) => _session.ResolveReplyContinuation(room, InitialReply?.Encounter);

    internal event Action? Closed;

    internal event Action<CampusSocialOutcome>? ActionResolved;
    internal event Action<CampusSocialOutcome>? ReplyStarted;
    internal event Action<CampusCue>? CueRequested;
    internal event Action? GreetingStartledConsumed;

    internal void Configure(ClassData details, CampusSocialState social, int partner)
    {
        _voiceClassGeneration = Assets.Instance.ClassCacheGeneration;
        _details = details;
        _social = social;
        _session = new CampusConversationSession(details, social, partner);
        _dialogue = new CampusConversationLines(details, social, Period);
    }

    public override void _Ready()
    {
        if (PartnerPreparation is not null && !_session.PublicSlap)
            _openingLines = _dialogue.Prepare(_session.Partner, _session.InterruptedPartner, _session.Incoming ? _session.Action : null);

        GameSettings.Instance.ValueChanged += OnVoiceSettingsChanged;

        if (!IsIntroduction)
        {
            _session.BeginTalk();

            if (RoomWind is null)
                _wind.Initialize();
        }

        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        if (EntryBackdrop is not null)
        {
            RoomBackdrop.AddBackdropClip(this).AddChild(EntryBackdrop);
            EntryBackdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        AddChild(_backdrop);
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var header = new ColorRect
        {
            Color = Assets.Instance.Appearance.Header.Darkened(.76f),
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(header);
        header.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        header.AnchorBottom = .5f;
        header.OffsetBottom = HeaderHeight - ConversationHeight / 2;

        if (header.Color.A == 1)
        {
            // Godot snaps Control origins separately.
            const int headerOverlap = 1;
            _backdrop.AnchorTop = header.AnchorBottom;
            _backdrop.OffsetTop = header.OffsetBottom - headerOverlap;
        }

        // 449B70: whole-model L03, or L04 only at native campus period 8.
        _preview.LightingProfile = CharacterLightingState.ConversationProfile(Period == CampusPeriod.Evening);
        AddChild(_preview);
        _preview.SetAnchorsAndOffsetsPreset(LayoutPreset.HcenterWide, LayoutPresetMode.KeepHeight);

        if (_session.InterruptedPartner.HasValue || _session.ManualIntervention is not null)
            AddInterruptionPreview();

        DialogueRoom?.BindDialogueDim(this, _backdrop, header, _preview);

        if ((InterruptionBackdrop ?? EntryBackdrop) is { } room)
        {
            header.Resized += ClipRoom;
            VisibilityChanged += ClipRoom;
            ClipRoom();

            void ClipRoom()
            {
                bool visible = IsVisibleInTree();
                room.Visible = !visible || _backdrop.Color.A != 1;
                RoomBackdrop.ClipBackdrop(room, visible && header.Color.A == 1 ? header.Size.Y : 0);
            }
        }

        bool ending = _gameEndingFinished is not null || _teacherDismissalFinished is not null || EncounterEndingResult.HasValue;

        if (ending)
        {
            _caption = AddEndingCaption(this);
            _speaker = AddEndingSpeaker(_caption);
        }
        else
        {
            TextureRect band = CampusScreen.AddCaptionBand(this);
            band.AnchorTop = .5f;
            band.OffsetTop = CaptionBandTop - ConversationHeight / 2;
            _speaker = AddSpeakerLabel(this);
            _caption = AddCaptionLabel(this);
        }

        CampusHud.SetTimeIcon(CampusHud.AddWeekday(this, _details.Weekday, GetThemeDefaultFont()), Period);
        _speaker.Hide();

        _chance = new Control
        {
            Name = "SuccessChance",
            Position = new Vector2(0, HeaderHeight),
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(_chance);
        UiLayout.Anchor(_chance, LayoutPreset.CenterLeft);
        AddChild(_voice);
        AddChild(_categories);
        AddChild(_actions);
        UiLayout.Anchor(_categories, LayoutPreset.CenterRight);
        UiLayout.Anchor(_actions, LayoutPreset.CenterRight);

        // Commit the reaction on the contact tick even when the actor is still being built.
        if (_session.PublicSlap && !_session.StartPublicSlap())
        {
            Closed?.Invoke();

            return;
        }

        if (PartnerPreparation is not null)
        {
            _contactFrame = Engine.GetProcessFrames();
            Hide();

            return;
        }

        TryStartDialogue();
    }

    private void TryStartDialogue()
    {
        if (PartnerPreparation is { } pending)
        {
            if (pending.Generation == Assets.Instance.ClassCacheGeneration)
            {
                bool waiting = pending.AwaitingOpening(_preview, _details, _social.SchoolDay!, !IsPromisedDate && PreparedPartner is null);

                // Each preview owns its detached build. Start both before waiting for the shared first frame.
                if (InterruptionPreparation is { } other && other.Generation == pending.Generation)
                    waiting |= other.AwaitingOpening(_interruptionPreview!, _details, _social.SchoolDay!, true);

                if (waiting)
                    return;

                if (pending.SlapDialogue is { } slap)
                    _dialogue = slap;
            }

            if (_openingLines is { } opening)
            {
                if (!opening.IsCompleted)
                    return;

                opening.GetAwaiter().GetResult();
                _openingLines = null;
            }

            if (pending.Generation == Assets.Instance.ClassCacheGeneration)
                PreparedPartner ??= pending.Preparation.TakeReadyModels();

            PartnerPreparation = null;
            pending.Dispose();
            _openingStage = OpeningStage.Frame;
        }

        StartDialogue();
        InterruptionPreparation?.Dispose();
        InterruptionPreparation = null;

        if (_openingStage != OpeningStage.Participant)
            PrepareOpeningPose();
    }

    private void PrepareOpeningPose()
    {
        if (AwaitingOpeningFrame)
            _preview.ShowOpeningActors();

        if (AwaitingOpeningFrame && _interruptionPreview is { PreviewAvailable: true } other && _preview.PreviewAvailable && (_preview.PendingOpeningFit || other.PendingOpeningFit))
        {
            // Both models share a hidden viewport. Fit one garment per frame before the first draw.
            _preview.SetOpeningSimulation(false);
            other.SetOpeningSimulation(false);
            _openingStage = OpeningStage.PairPose;

            return;
        }

        // Keep the worker fit detached until the first line supplies its pose and camera.
        if (AwaitingOpeningFrame && _interruptionPreview is null && _presentLineVoice is not null && _preview.PendingOpeningFit)
        {
            _openingStage = OpeningStage.Pose;
            _preview.SetOpeningSimulation(false);

            return;
        }

        SampleOpeningPoses();

        if (_presentLineVoice is not null)
            _presentLineVoice += _ => SampleOpeningPoses();

        if (AwaitingOpeningFrame)
            RenderOpeningFrame();
    }

    private void SampleOpeningPoses()
    {
        _preview.SampleConversationOpeningPose();
        _interruptionPreview?.SampleConversationOpeningPose();
    }

    private void RenderOpeningFrame()
    {
        // A hidden preview is not sampled by its parent. Render the close-up before revealing the dialogue layer.
        _openingStage = OpeningStage.Frame;
        _preview.RenderOnce();
        RenderingServer.FramePostDraw += RevealOpeningFrame;
    }

    private void RevealOpeningFrame()
    {
        RenderingServer.FramePostDraw -= RevealOpeningFrame;
        _openingStage = OpeningStage.None;

        if (IsQueuedForDeletion())
            return;

        // The slap was committed at contact and must finish even when its preview failed.
        if (!_session.PublicSlap && (!_preview.PreviewAvailable || _interruptionPreview is { PreviewAvailable: false }))
        {
            Closed?.Invoke();

            return;
        }

        Show();

        if (_openingVoice is { } voice)
        {
            _openingVoice = null;
            PlayLine(voice.Voice, voice.Speaker, voice.Preview);
        }
    }

    private void StartDialogue()
    {
        if (StartGameEnding() || StartTeacherDismissal() || StartManualIntervention() || StartPublicSlap() || StartEncounterInterruption() || StartInterruption() || StartIncoming())
            return;

        if (HomeContinuation != null)
        {
            CampusConversationLine[] lines = _session.BeginHomeContinuation(HomeContinuation, _dialogue);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (InitialReply != null)
        {
            CampusConversationLine[] lines = _session.BeginDoorReply(InitialReply.Outcome, _dialogue);
            DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (EncounterEndingResult is { } encounterResult)
        {
            CampusConversationLine[] lines = _session.BeginEncounterEnding(encounterResult, _dialogue);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (FightResult != null)
        {
            CampusConversationLine[] lines = _session.BeginFightReply(FightResult.Outcome, FightResult.PartnerWon, _dialogue);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(Phase.Reply, lines);

            return;
        }

        if (IsPromisedDate)
        {
            CampusConversationLine[] lines = _session.BeginDate(DateInitiatorSeat, DateReturnOutcomeTier, RoomId, _dialogue);
            DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
            BeginLines(CompletedDate ? Phase.Reply : Phase.DateGreeting, lines);

            return;
        }

        const int introductionOpeningClip = 78;
        CampusConversationLine[] greeting = BeginGreeting();

        if (!IsIntroduction)
        {
            BeginPartnerLines(Phase.Greeting, greeting);

            return;
        }

        if (greeting.Length != 0)
            DisplayParticipant(_preview, _session.Partner, introductionOpeningClip);

        BeginLines(Phase.Greeting, greeting);
    }

    private void BeginPartnerLines(Phase phase, CampusConversationLine[] lines)
    {
        // Keep the first dialogue lookup and the scene attachment on separate frames.
        if (AwaitingOpeningFrame)
        {
            _phase = phase;
            _lines = lines;
            _openingStage = OpeningStage.Participant;

            return;
        }

        DisplayPartnerLines(phase, lines);
    }

    private void DisplayPartnerLines(Phase phase, CampusConversationLine[] lines)
    {
        DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
        BeginLines(phase, lines);
    }

    private void DisplayParticipant(CharacterPreview preview, int seat, int clip, bool preserveSkinLiquid = false)
    {
        RosterMember member = _details.Roster[seat];
        CampusSchoolDay? schoolDay = _social.SchoolDay;
        CharacterAppearanceState appearance = schoolDay?.Appearance(seat) ?? CharacterAppearanceState.Uniform;
        CampusFootwearMode footwear = OriginalCampusFootwear.ForRoom(schoolDay?.Room(seat) ?? RoomId);
        ParticipantAppearance? previous = PreviousEncounterAppearance != null && PreviousEncounterAppearance.Seat == seat ? PreviousEncounterAppearance : null;
        CharacterModel.ConversationLiquid? liquid = previous?.Liquid ?? (preserveSkinLiquid ? new CharacterModel.ConversationLiquid(member.Liquid.Skin, false) : null);
        GameSession? game = GameSession.Instance;

        if (_modulePreviews.Remove(preview, out GameSession.HighDetailPreview? prior))
            prior.End();

        appearance = appearance with
        {
            Clothing = previous?.Clothing ?? appearance.Clothing
        };

        GameSession.HighDetailPreview? modulePreview = null;

        if (game?.Modules is not null)
        {
            modulePreview = new GameSession.HighDetailPreview(seat, member.CharacterId);
            _modulePreviews[preview] = modulePreview;
            appearance = modulePreview.Initialize(appearance);
        }

        var clothing = new CharacterModel.ConversationClothing(appearance.Clothing, footwear, previous?.HideSkirt, appearance.Skirt);
        CharacterModel.PreparedEncounterModels? prepared = null;

        if (PreparedPartner is { } partner && partner.IsFor(member))
        {
            prepared = partner;
            PreparedPartner = null;
        }
        else if (InterruptionPreparation is { } other && other.Seat == seat && other.Generation == Assets.Instance.ClassCacheGeneration)
        {
            prepared = other.Preparation.ReadyModels;
        }

        if (GetParent() is CampusScreen campus)
            prepared = campus.TakeConversationModel(seat, prepared);

        preview.Display(member, (int)appearance.Outfit, outdoorShoes: footwear == CampusFootwearMode.Outdoor, conversationClip: clip, conversationLiquid: liquid, conversationClothing: clothing, preparedModels: prepared);

        if (modulePreview is not null)
        {
            AauModuleSession.ModuleActorIdentity? actor = preview.PreviewAvailable ? new AauModuleSession.ModuleActorIdentity(seat, member.CharacterId) : null;
            AauConversationActors actors = _session.SetModuleActor(preview == _preview, actor);

            if (actor.HasValue)
                modulePreview.Loaded(actors);
        }
    }

    public override void _ExitTree()
    {
        GameSettings.Instance.ValueChanged -= OnVoiceSettingsChanged;

        if (_openingStage == OpeningStage.Frame)
            RenderingServer.FramePostDraw -= RevealOpeningFrame;

        InterruptionPreparation?.Dispose();
        InterruptionPreparation = null;
        PartnerPreparation?.Dispose();
        PartnerPreparation = null;
        StopLineVoice();
        _session?.EndTalk(DeferFightConversationEnd || FightResult is not null);

        foreach (GameSession.HighDetailPreview preview in _modulePreviews.Values)
            preview.End();

        _modulePreviews.Clear();
    }

    private CampusConversationLine[] BeginGreeting()
    {
        CampusGreetingSelection selection = _session.BeginGreeting(IsIntroduction, Period, RoomId, GreetingContext);

        if (selection.ConsumeStartled)
            GreetingStartledConsumed?.Invoke();

        return _dialogue.ReadGreeting(_session.Partner, selection);
    }

    public override void _Process(double delta)
    {
        if (PartnerPreparation is not null)
        {
            // NPCs can initiate contact during physics, before this frame processes the new UI.
            if (Engine.GetProcessFrames() != _contactFrame)
                TryStartDialogue();

            return;
        }

        switch (_openingStage)
        {
            case OpeningStage.Participant:
                DisplayPartnerLines(_phase, _lines);
                PrepareOpeningPose();

                return;
            case OpeningStage.PairPose:
                SampleOpeningPoses();

                if (_preview.PendingOpeningFit)
                    _preview.SettleOpeningFit();

                _openingStage = OpeningStage.SecondFit;

                return;
            case OpeningStage.SecondFit:
                if (_interruptionPreview!.PendingOpeningFit)
                    _interruptionPreview.SettleOpeningFit();

                _openingStage = OpeningStage.Garment;

                return;
            case OpeningStage.Pose:
                TickPreparedLineVoice();

                if (HasPendingLineVoice || IsQueuedForDeletion())
                    return;

                SampleOpeningPoses();
                _preview.SettleOpeningFit();
                _openingStage = OpeningStage.Caption;

                return;
            case OpeningStage.Caption:
                // Shape the hidden text while the garment settles. Otherwise Show() does both labels on the reveal frame.
                _ = _speaker.GetLineCount();
                _ = _caption.GetLineCount();
                _openingStage = OpeningStage.Garment;

                return;
            case OpeningStage.Garment:
                if (_preview.SettlingOpeningFit || _interruptionPreview?.SettlingOpeningFit == true)
                    return;

                _preview.SetOpeningSimulation(true);
                _interruptionPreview?.SetOpeningSimulation(true);
                RenderOpeningFrame();

                return;
            case OpeningStage.Frame:
                return;
            case OpeningStage.None:
                break;
            default:
                throw new InvalidOperationException();
        }

        foreach ((CharacterPreview preview, GameSession.HighDetailPreview appearance) in _modulePreviews)
        {
            if (preview.PreviewAvailable && appearance.TakeWardrobe() is { } change)
                preview.ApplyConversationWardrobe(change);
        }

        if (RoomWind is null && AmbientWindActive)
            _wind.Advance(delta);

        if (TickPreparedLineVoice() || TickGameEnding(delta) || TickTeacherDismissal(delta) || TickManualIntervention(delta) || TickPublicSlap(delta) || TickEncounterInterruption(delta) || TickInterruption(delta) || AdvanceGust(delta) || TickIncoming(delta) || TickNativeDialoguePlayback(delta) || TickActionChoice(delta) || _remaining <= 0)
            return;

        _remaining -= delta;

        if (_remaining > 0)
            return;

        if (_phase != Phase.Reply || _lineIndex + 1 < _lines.Length)
            AdvanceLine();
    }

    private bool UsesNativeDialoguePlayback() => _phase is Phase.Greeting or Phase.IncomingQuestion or Phase.IncomingReply || (_phase == Phase.Reply && (InitialReply is not null || (HomeContinuation is null && (_session.Outcome is not null || _session.Action == (int)CampusAction.NeverMind))));

    private bool TickNativeDialoguePlayback(double delta)
    {
        if (!UsesNativeDialoguePlayback())
            return false;

        bool moreVoices = _lineIndex + 1 < _lines.Length;
        bool result = _phase is Phase.Reply or Phase.IncomingReply;

        // 45BC80 clocks the ordinary result throughout. 459590 and 459D40
        // start their clocks once the final voice record has been attempted.
        if (result && (!moreVoices || (_phase == Phase.Reply && InitialReply is null)))
            _replyElapsed += delta;

        if (IsIntroduction && _remaining > 0)
        {
            _remaining -= delta;

            if (_remaining > 0)
                return true;
        }

        if ((moreVoices || !result || _replyElapsed >= ReplyAutoAdvanceSeconds) && !_voice.Playing)
            AdvanceLine();

        return true;
    }

    private bool TickActionChoice(double delta)
    {
        if (_phase != Phase.Choices)
            return false;

        if (_subjects is not null || _meetingMap is not null)
            return true;

        if (_session.TickActionChoice(delta) is { } choice)
        {
            if (choice.TimedOut)
                StartAction((int)choice.Action, null, choice.HadSelection);
            else
                ChooseAction((int)choice.Action);
        }

        return true;
    }

    public override void _Input(InputEvent input)
    {
        if (PartnerPreparation is not null || AwaitingOpeningFrame || IsIntroduction || MenuShortcuts.IsQuitShortcut(input))
            return;

        if (HandleConversationCameraInput(input))
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (_teacherDismissalFinished is not null || _gameEndingFinished is not null)
            return;

        if (_session.ManualIntervention is not null)
        {
            if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("menu_back"))
            {
                GetViewport().SetInputAsHandled();
                AdvanceManualIntervention();
            }

            return;
        }

        if (_session.PublicSlap)
        {
            if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("menu_back"))
            {
                GetViewport().SetInputAsHandled();
                AdvancePublicSlap();
            }

            return;
        }

        if (_session.EncounterInterruption is not null)
            return;

        if (_meetingMap is not null || !IsVisibleInTree() || (!input.IsActionPressed("ui_cancel") && (_subjects is null || !input.IsActionPressed("menu_back"))))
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
                CompleteDateGreeting();
            else
                Closed?.Invoke();
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (IsIntroduction || _subjects is not null)
            return;

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            AcceptEvent();

            if (HasPendingLineVoice)
                return;

            if (InitialReply?.Encounter is not null)
            {
                Closed?.Invoke();
            }
            else if (_phase is not (Phase.Choices or Phase.IncomingChoice or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.GustChoice))
            {
                AdvanceLine();
            }
            else if (_category >= ConversationCategory.Reassurance)
            {
                ClearActions();
                CueRequested?.Invoke(CampusCue.Open);
            }
        }
    }

    private void ShowActions(int categoryIndex)
    {
        if (_phase != Phase.Choices || _subjects is not null || _meetingMap is not null || (uint)categoryIndex >= Actions.Length)
            return;

        bool toggledOff = _category == (ConversationCategory)categoryIndex;
        ClearActions();
        CueRequested?.Invoke(CampusCue.Open);

        if (toggledOff)
            return;

        _category = (ConversationCategory)categoryIndex;
        _categories.GetChild<Button>(categoryIndex).ButtonPressed = true;
        CreateActions(categoryIndex);
    }

    private void QueueActionChoice(int actionId)
    {
        if (_phase == Phase.Choices && _subjects is null && _meetingMap is null)
            _session.QueueActionChoice((CampusAction)actionId);
    }

    private void ChooseAction(int actionId)
    {
        if (CampusConversationSession.NeedsSubject(actionId))
        {
            RosterScreen roster = GD.Load<PackedScene>(RosterScreen.ScenePath).Instantiate<RosterScreen>();
            roster.Name = "ConversationSubjects";
            roster.ConfigureConversationSubjects(seat => _session.CanChoose(actionId, seat, ActionContext(), MeetingWorld is not null));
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

        if (actionId == (int)CampusAction.MeetLater && MeetingWorld != null)
        {
            var meetingMap = new CampusMap
            {
                Name = "MeetingRoom"
            };

            _meetingMap = meetingMap;
            AddChild(meetingMap);
            meetingMap.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            meetingMap.Open(RoomId, MeetingWorld, new MeetingRoster(_details, _social), true);
            _preview.ConversationCovered = true;

            meetingMap.RoomSelected += room =>
            {
                CloseMeetingMap();
                StartAction(actionId, null, meetingRoom: room);
            };

            meetingMap.Closed += _ => CloseMeetingMap();
        }
        else if (_session.CanChoose(actionId, null, ActionContext(), MeetingWorld is not null))
        {
            StartAction(actionId, null);
        }
    }

    private void CloseMeetingMap()
    {
        if (_meetingMap is not { } meetingMap)
            return;

        _meetingMap = null;
        meetingMap.Close();
        _preview.ConversationCovered = false;
        meetingMap.QueueFree();
    }

    private void CloseSubjects()
    {
        if (_subjects is not { } roster)
            return;

        _subjects = null;
        roster.Hide();
        roster.QueueFree();
    }

    private void StartAction(int actionId, int? subject, bool playConfirmCue = true, int? meetingRoom = null)
    {
        _session.SelectTalkAction(actionId, subject, meetingRoom);

        if (playConfirmCue)
            CueRequested?.Invoke(CampusCue.Confirm);

        CampusConversationLine[] reply = _session.ResolvePlayer(ActionContext(), _dialogue, OnResolved);
        BeginLines(Phase.Reply, reply);

        void OnResolved(CampusSocialOutcome outcome)
        {
            ActionResolved?.Invoke(outcome);
            ShowChance(outcome.Score);
        }
    }

    private bool TryDisplayNextLine()
    {
        if (_lineIndex + 1 >= _lines.Length)
            return false;

        _lineIndex++;

        if (_teacherDismissalFinished is not null)
            DisplayTeacherDismissalLine();
        else
            DisplayLine(_lineIndex);

        return true;
    }

    private void AdvanceLine()
    {
        if (_gameEndingFinished is not null)
        {
            AdvanceGameEnding();

            return;
        }

        if (_teacherDismissalFinished is not null)
        {
            AdvanceTeacherDismissal();

            return;
        }

        if (_session.EncounterInterruption is not null)
        {
            AdvanceEncounterInterruptionMessage();

            return;
        }

        if (_session.ManualIntervention is not null)
        {
            AdvanceManualIntervention();

            return;
        }

        if (_session.PublicSlap)
        {
            AdvancePublicSlap();

            return;
        }

        if (TryDisplayNextLine())
            return;

        switch (_phase)
        {
            case Phase.Greeting:
                if (_greetingFinished)
                    break;

                _greetingFinished = true;

                if (_session.GreetingEndsConversation)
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

        if (_categories.GetChildCount() == 0)
            CreateCategoryButtons();

        _categories.Show();
        _actions.Show();
    }

    private void CompleteDateGreeting()
    {
        if (!_session.TryDepartDate())
            return;

        StopLineVoice();
        _remaining = 0;
        Closed?.Invoke();
    }

    private CampusConversationContext ActionContext() => new(_details, Period, RoomId, RoomOccupants);

    private void BeginLines(Phase phase, CampusConversationLine[] lines)
    {
        _phase = phase;
        _lineIndex = 0;
        _lines = lines;
        _replyElapsed = 0;
        _categories.Hide();
        _actions.Hide();

        if (phase is Phase.Reply or Phase.IncomingReply && _session.Outcome is { } outcome)
            ReplyStarted?.Invoke(outcome);

        if (phase == Phase.Greeting && lines.Length == 0)
        {
            AdvanceLine();

            return;
        }

        DisplayLine(0);
    }

    private void DisplayLine(int lineIndex)
    {
        _voice.Stop();

        int speakerSeat = _phase switch
        {
            Phase.ManualInterventionReply => _session.ManualInterventionSpeaker,
            Phase.EncounterInterruptionReply => _encounterInterruptionSpeaker,
            Phase.InterruptionReply => _interruptionSpeaker,
            Phase.Greeting or Phase.Choices or Phase.Reply or Phase.IncomingQuestion or Phase.IncomingChoice or Phase.IncomingReply or Phase.DateGreeting or Phase.InterruptionChoice or Phase.EncounterInterruptionChoice or Phase.PublicReactionReply => _session.Partner,
            _ => _session.Partner
        };

        if (speakerSeat == _session.InterruptedPartner)
        {
            DiscardObserverChallenge();
            _manualContestChallengeVoice?.Stop();
        }

        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(_manualContestChallengeVoice, _observerChallengeMouth);
        RosterMember member = _details.Roster[speakerSeat];

        if (!IsIntroduction)
            _session.ObserveLine(_phase, lineIndex, _lines.Length);

        CampusConversationLine line = lineIndex < _lines.Length ? _lines[lineIndex] : new CampusConversationLine("…", "", NoInterruptionClip);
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

        int listener = speakerSeat == _details.PlayerSeat ? _session.Partner : _details.PlayerSeat;
        int speakerHeight = RosterCard.ReadCampusHeightCategory(member.NativeCard);
        int listenerHeight = RosterCard.ReadCampusHeightCategory(_details.Roster[listener].NativeCard);
        Task<byte[]?> camera = Assets.Instance.PrepareInBackground(ReadCamera, CancellationToken.None);
        _lineCamera = camera;
        PrepareLineVoice(lineIndex, member.Personality, Present);

        byte[]? ReadCamera(CancellationToken stop) => CharacterPreview.ReadConversationCamera(line.CameraMode, speakerHeight, listenerHeight);

        void Present(PreparedDialogueVoice? voice)
        {
            _speaker.Show();
            _speaker.Text = $"{member.Family} {member.Given}".Trim();
            _caption.Text = _phase == Phase.EncounterInterruptionReply ? _encounterPhaseCaption : caption;

            // DEVIATION: keep a silent introduction readable if a custom personality lacks the voice.
            if (!IsIntroduction && UsesNativeDialoguePlayback() && voice is null)
            {
                // 4720F0 acquires a voice slot before changing the pose or camera.
                // 44D000 still advances the record cursor on a failed load.
                _remaining = 0;

                return;
            }

            CharacterPreview preview = speakerSeat == _session.InterruptedPartner || (_session.IsManualIntervention && speakerSeat != _session.ManualIntervention!.Observer) ? _interruptionPreview! : _preview;
            preview.SetConversationPose(line.Clip, line.Face);
            _preview.SetConversationCamera(camera.GetAwaiter().GetResult());
            _remaining = CaptionDuration(line.Caption);

            if (voice is not null)
            {
                if (_openingStage == OpeningStage.Pose)
                    _openingVoice = new OpeningVoice(voice, member, preview);
                else
                    PlayLine(voice, member, preview);
            }

            if (_phase == Phase.GustOpening)
                PlayGustEffect();
        }
    }

    private void PlayLine(PreparedDialogueVoice voice, RosterMember member, CharacterPreview preview)
    {
        PlayConversationVoice(voice.Stream, member);
        preview.SetConversationVoice(_voice, voice.Mouth);
        _remaining = !IsIntroduction && _session.EncounterInterruption is null ? Math.Max(_remaining, voice.Stream.GetLength() / _voice.PitchScale) : 0;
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

    private void OnVoiceSettingsChanged(string group, string key)
    {
        if (_voice.Playing)
            RefreshConversationVoiceVolume(_voice, _voicePersonality);

        if (_manualContestChallengeVoice is { Playing: true } challengeVoice)
            RefreshConversationVoiceVolume(challengeVoice, _details.Roster[_session.InterruptedPartner!.Value].Personality);
    }

    private static void RefreshConversationVoiceVolume(AudioStreamPlayer player, int personality)
    {
        GameSettings settings = GameSettings.Instance;
        player.VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(personality));
    }

    private static double CaptionDuration(string caption) => Math.Clamp(caption.Length * CaptionSecondsPerCharacter, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);

    private void ClearActions()
    {
        if (_category < ConversationCategory.Reassurance)
            return;

        var categoryIndex = (int)_category;
        _categories.GetChild<Button>(categoryIndex).ButtonPressed = false;
        _category = ConversationCategory.None;

        foreach (Node actionNode in _actions.GetChildren())
        {
            _actions.RemoveChild(actionNode);
            actionNode.QueueFree();
        }
    }

    internal static Label AddSpeakerLabel(Control parent)
    {
        const int plateHeight = 38;
        Label speaker = AddLabel(parent, "Speaker", new Rect2(32, CaptionBandTop - plateHeight, 288, plateHeight), SpeakerFontSize);
        UiLayout.Anchor(speaker, parent is CampusConversation ? LayoutPreset.Center : LayoutPreset.CenterBottom);
        speaker.HorizontalAlignment = HorizontalAlignment.Center;
        UiAppearance appearance = Assets.Instance.Appearance;
        speaker.AddThemeStyleboxOverride("normal", UiStyle.Box(appearance.Primary.Darkened(.34f), 10, appearance.Primary.Lightened(.58f)));
        speaker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        return speaker;
    }

    internal static Label AddCaptionLabel(Control parent)
    {
        Label caption = AddLabel(parent, "Caption", new Rect2(48, CaptionBandTop, ConversationWidth - 96, CampusScreen.CaptionBandHeight), CaptionFontSize);
        UiLayout.Anchor(caption, parent is CampusConversation ? LayoutPreset.Center : LayoutPreset.CenterBottom);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        caption.AddThemeConstantOverride("line_spacing", CaptionLineSpacing);

        return caption;
    }

    private static Label AddLabel(Control parent, string name, Rect2 bounds, int fontSize)
    {
        var label = new Label
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center
        };

        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeConstantOverride("outline_size", ConversationLabelOutlineSize);
        parent.AddChild(label);

        return label;
    }

    private readonly record struct OpeningVoice(PreparedDialogueVoice Voice, RosterMember Speaker, CharacterPreview Preview);

    private enum OpeningStage
    {
        None,
        Participant,
        PairPose,
        SecondFit,
        Pose,
        Caption,
        Garment,
        Frame
    }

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
        Commands = 8
    }

    internal sealed record FightReply(CampusSocialOutcome Outcome, bool PartnerWon);
    internal sealed record DoorReply(CampusSocialOutcome Outcome, CampusEncounterRequest? Encounter = null);
    internal sealed record ParticipantAppearance(int Seat, ClothingPreviewState Clothing, bool HideSkirt, CharacterModel.ConversationLiquid Liquid);
    internal sealed record EncounterEnding(int Result, ParticipantAppearance? Appearance, CharacterModel.PreparedEncounterModels? Models);
}