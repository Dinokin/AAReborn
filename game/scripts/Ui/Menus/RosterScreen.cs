using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class;
using AAReborn.Rendering.Creator.Thumbnails;
using AAReborn.Settings;
using AAReborn.Storage.Cards;
using AAReborn.Ui.Wardrobe;
using Godot;

namespace AAReborn.Ui.Menus;

internal readonly record struct CampusRosterStatus(bool AtHome, bool CanTrack);

public partial class RosterScreen : Control
{
    internal const string ScenePath = "res://game/scenes/RosterScreen.tscn";
    private static readonly Vector2 RosterSeatSize = new(210, 101);
    private static readonly Color RosterLabelColor = new("#17233b");

    private static readonly Vector2[] SeatPositions =
    [
        new(87, 92),
        new(87, 200),
        new(87, 308),
        new(87, 416),
        new(87, 524),
        new(311, 92),
        new(311, 200),
        new(311, 308),
        new(311, 416),
        new(311, 524),
        new(535, 200),
        new(535, 308),
        new(535, 416),
        new(535, 524),
        new(759, 92),
        new(759, 200),
        new(759, 308),
        new(759, 416),
        new(759, 524),
        new(983, 92),
        new(983, 200),
        new(983, 308),
        new(983, 416),
        new(983, 524),
        new(535, 92)
    ];

    private bool _campusRoster;
    private TextureButton _clothes = null!;
    private Func<int, bool>? _conversationSubject;
    private ClassData? _draft;
    private TextureButton _random = null!;
    private bool _selectPlayer;
    private int _selected = -1;
    private RosterTransfer? _transfer;
    private RosterTransfer.FilterState _transferFilters = new(RosterTransfer.CardGender.Girl, "", RosterTransfer.SortColumn.Name, true);
    private TextureButton _transferIn = null!;
    private TextureButton _transferOut = null!;
    private WardrobeScreen? _wardrobe;
    private CreatorThumbnailCache? _wardrobeThumbnails;

    [Export] public string BackgroundArt { get; set; } = "";

    internal bool CloseOnEscape { get; set; } = true;
    internal Func<int, CampusRosterStatus>? ReadCampusStatus { get; set; }

    public event Action? Closed;
    public event Action<string>? OperationFailed;
    public event Action<string>? TransferOutRequested;
    public event Action? MemberChanged;
    public event Action<MenuAction, Control>? ActionRequested;
    public event Action? PickerOpened;
    public event Action? PickerBacked;
    public event Action? CardSelected;
    public event Action? SeatClicked;
    internal event Action<int>? CampusTargetSelected;
    internal event Action<Action, bool>? WardrobeClosing;
    internal event Action<MenuSound>? WardrobePresetCue;

    internal void ConfigureCampus(bool statue)
    {
        _campusRoster = true;
        _statueRoster = statue;
    }

    internal void ConfigureConversationSubjects(Func<int, bool> eligible)
    {
        ConfigureCampus(false);
        _conversationSubject = eligible;
    }

    private void ReloadRoster(bool wardrobeApplied = false)
    {
        ClassData? previous = _draft;
        _draft = GameSession.Instance.ActiveDetails();
        int? previousPlayer = wardrobeApplied ? previous?.PlayerSeat : null;
        int? currentPlayer = wardrobeApplied ? _draft?.PlayerSeat : null;

        for (var index = 0; index < _roomSeats.Count; index++)
        {
            if (wardrobeApplied && previous is not null && _draft is not null && previousPlayer == index == (currentPlayer == index) && SameSeat(previous, _draft, index))
                continue;

            RefreshRoomSeat(index);
        }

        if (!_statueRoster && _conversationSubject is null)
            RefreshPlayerLovers();

        if (_campusRoster || _selectPlayer)
            return;

        _random.Disabled = _draft is null;
        _random.Visible = !_random.Disabled;

        RefreshActions();
    }

    private static bool SameSeat(ClassData previous, ClassData current, int index)
    {
        RosterMember? before = previous.Roster.GetValueOrDefault(index);
        RosterMember? after = current.Roster.GetValueOrDefault(index);

        if (before is null || after is null)
            return before is null && after is null && !previous.RemovedMembers.ContainsKey(index) && !current.RemovedMembers.ContainsKey(index);

        if (previous.Clubs[before.Club].Name != current.Clubs[after.Club].Name)
            return false;

        return ReferenceEquals(before, after) || (before.CharacterId == after.CharacterId && before.Gender == after.Gender && before.Family == after.Family && before.Given == after.Given && before.PortraitImage == after.PortraitImage && before.Personality == after.Personality);
    }

    private CampusRosterStatus ReadTargetStatus(int seat) => _conversationSubject is { } eligible ? new CampusRosterStatus(false, eligible(seat)) : ReadCampusStatus!(seat);

    private void ActivateSeat(int seatIndex)
    {
        if (_statueRoster)
        {
            SelectRecordSeat(seatIndex);

            return;
        }

        if (_campusRoster)
        {
            if (_draft is not null && _draft.Roster.ContainsKey(seatIndex) && ReadTargetStatus(seatIndex).CanTrack)
                CampusTargetSelected?.Invoke(seatIndex);

            return;
        }

        if (_selectPlayer)
        {
            int? previousPlayerSeat = _draft?.PlayerSeat;

            if (GameSession.Instance.TrySelectPlayer(seatIndex) && previousPlayerSeat != seatIndex)
            {
                _draft = GameSession.Instance.ActiveDetails();

                if (previousPlayerSeat is { } oldSeat)
                    RefreshRoomSeat(oldSeat);

                RefreshRoomSeat(seatIndex);
                RefreshPlayerLovers();
            }

            SeatClicked?.Invoke();

            return;
        }

        if (_selected >= 0)
            _roomSeats[_selected].Selection.Hide();

        _selected = seatIndex;
        _roomSeats[seatIndex].Selection.Show();
        RefreshActions();
        SeatClicked?.Invoke();
    }

    private void RefreshActions()
    {
        bool occupied = _selected >= 0 && _draft?.Roster.ContainsKey(_selected) == true;
        _transferIn.Disabled = _draft is null || _selected < 0 || occupied;
        _transferOut.Disabled = !occupied;
        _clothes.Disabled = !occupied;
        _transferIn.Visible = !_transferIn.Disabled;
        _transferOut.Visible = _clothes.Visible = occupied;
    }

    internal void OpenWardrobe()
    {
        if (_wardrobe is not null || _draft is null || !_draft.Roster.TryGetValue(_selected, out RosterMember? member))
            return;

        int seat = _selected;

        _wardrobe = new WardrobeScreen
        {
            Name = "Wardrobe",
            Member = member,
            Seat = seat,
            Thumbnails = _wardrobeThumbnails ??= new CreatorThumbnailCache(),
            ProcessMode = ProcessModeEnum.Always
        };

        _wardrobe.SelectionChanged += () => CardSelected?.Invoke();
        _wardrobe.PresetCue += cue => WardrobePresetCue?.Invoke(cue);
        _wardrobe.Closed += () => WardrobeClosing?.Invoke(CloseWardrobe, false);

        _wardrobe.Applied += RequestApply;

        void RequestApply(RosterMember clothes, bool all)
        {
            WardrobeClosing?.Invoke(Apply, true);

            void Apply()
            {
                GameSession.Instance.ApplyWardrobe(seat, clothes, all);
                ReloadRoster(true);
                CloseWardrobe();
            }
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        ProcessMode = ProcessModeEnum.Disabled;
        AddChild(_wardrobe);
        _wardrobe.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void CloseWardrobe()
    {
        _wardrobe?.Hide();
        _wardrobe?.QueueFree();
        _wardrobe = null;
        ProcessMode = ProcessModeEnum.Inherit;
        RestoreActionFocus();
    }

    private void PickCard()
    {
        if (_transferIn.Disabled || _transfer is not null || _draft is null)
            return;

        _transfer = new RosterTransfer
        {
            Name = "CharacterSelector",
            ProcessMode = ProcessModeEnum.Always,
            Filters = _transferFilters,
            Cards = CharacterCards.CatalogSummaries(),
            Clubs = _draft.Clubs
        };

        _transfer.Closed += ClosePicker;
        _transfer.SelectionChanged += () => PickerOpened?.Invoke();
        _transfer.ListAction += () => CardSelected?.Invoke();
        _transfer.Confirmed += () => SeatClicked?.Invoke();
        _transfer.Backed += () => PickerBacked?.Invoke();
        _transfer.Completed += TransferIn;
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        ProcessMode = ProcessModeEnum.Disabled;
        AddChild(_transfer);
        _transfer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PickerOpened?.Invoke();
    }

    private void ClosePicker()
    {
        _transferFilters = _transfer!.Filters;
        _transfer.Hide();
        _transfer.QueueFree();
        _transfer = null;
        ProcessMode = ProcessModeEnum.Inherit;
        RestoreActionFocus();
    }

    private void TransferIn(CharacterCardSummary card, int club)
    {
        RosterTransferResult result;

        try
        {
            result = GameSession.Instance.TryTransferIn(_selected, card, club);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ClosePicker();
            OperationFailed?.Invoke(error.Message);

            return;
        }

        switch (result)
        {
            case RosterTransferResult.CardUnavailable:
                _transfer!.ShowUnavailable();

                return;
            case RosterTransferResult.InvalidSeat:
                ClosePicker();
                ReloadRoster();
                OperationFailed?.Invoke("The character could not be added to this class.");

                return;
            case RosterTransferResult.Changed:
                ClosePicker();
                ReloadRoster();
                MemberChanged?.Invoke();

                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    private void Randomize()
    {
        if (_random.Disabled || _draft is null)
            return;

        try
        {
            switch (GameSession.Instance.RandomizeRoster())
            {
                case RosterRandomization.NoUnusedCards:
                    OperationFailed?.Invoke("No unused character cards were found in data/save/Female or data/save/Male.");

                    return;
                case RosterRandomization.InvalidRoster:
                    OperationFailed?.Invoke("The class roster could not be randomized.");

                    return;
                case RosterRandomization.Changed:
                    ReloadRoster();
                    MemberChanged?.Invoke();

                    break;
                default:
                    throw new InvalidOperationException("Unknown roster randomization result.");
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            OperationFailed?.Invoke(error.Message);
        }
    }

    internal bool HandlesCameraButton(InputEvent input) => _wardrobe?.HandlesCameraButton(input) == true || _transfer?.HandlesCameraButton(input) == true;

    public override void _UnhandledInput(InputEvent input)
    {
        if (!CloseOnEscape || !input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Back();
    }

    public void Back()
    {
        if (_recordModal is not null)
            CloseRecordModal();
        else if (_wardrobe is not null)
            _wardrobe.Back();
        else if (_transfer is not null)
            _transfer.Back();
        else if (_recordMode == RecordMode.Pair && _recordSubjectSeat >= 0)
            ClearRecordSelection();
        else
            Closed?.Invoke();
    }

    internal void TransferOut(Node voiceParent)
    {
        RosterDeparture? departure = GameSession.Instance.TransferOutMember(_selected, _draft!.Roster[_selected].CharacterId);
        ReloadRoster();

        if (departure.HasValue)
            MemberChanged?.Invoke();

        if (departure?.Farewell is { } departing)
            PlayTransferOutFarewell(voiceParent, departing);
    }

    private static void PlayTransferOutFarewell(Node voiceParent, RosterMember member)
    {
        Assets assets = Assets.Instance;

        if (CampusLowTalk.PublicVoice(member.Personality, CampusLowTalk.PublicVoiceCue.TransferFarewell, assets.ReadMember) is not { } clip || CharacterVoice.LoadClip(assets, clip) is not { } stream)
            return;

        GameSettings settings = GameSettings.Instance;

        var player = new AudioStreamPlayer
        {
            Name = "TransferOutFarewell",
            Stream = stream,
            PitchScale = CharacterVoice.PitchScale(member),
            VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(member.Personality))
        };

        player.Finished += player.QueueFree;
        voiceParent.AddChild(player);
        player.Play();
    }

    public void RestoreActionFocus(bool hideFocus = false)
    {
        if (_selected >= 0)
            _roomSeats[_selected].Button.GrabFocus(hideFocus);
    }

    private enum CardGender
    {
        Male = 0,
        Female = 1
    }
}