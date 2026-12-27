using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string RosterScene = "res://game/scenes/RosterScreen.tscn";
    private RosterScreen? _roster;
    private Control? _rosterOrigin;

    private void OpenRoster()
    {
        OpenRoster(false);
    }

    private void OpenStatueRoster()
    {
        OpenRoster(true);
    }

    private void OpenRoster(bool statue)
    {
        SetMenuActive(false);
        _rosterOrigin = _submenuButton;
        _submenuButton = null;
        _roster = Instantiate<RosterScreen>(RosterScene);

        if (_campus is { } campus)
        {
            _roster.ConfigureCampus(statue);

            if (!statue)
            {
                _roster.ReadCampusStatus = campus.ReadRosterStatus;

                _roster.CampusTargetSelected += SelectTarget;

                void SelectTarget(int targetSeat)
                {
                    campus.SelectRosterTarget(targetSeat);
                    CloseRoster(_confirmSound);
                }
            }
        }

        _roster.Closed += CloseRoster;
        _roster.OperationFailed += ShowSaveError;
        _roster.TransferOutRequested += RequestTransferOut;
        _roster.MemberChanged += () => PlayClick(_confirmSound);
        _roster.PickerOpened += () => PlayClick(_selectSound);
        _roster.PickerBacked += () => PlayClick(_cancelSound);
        _roster.CardSelected += () => PlayClick(_listSound);

        _roster.WardrobeClosing += CloseWardrobe;
        _roster.WardrobePresetCue += PlayMenuCue;
        _roster.SeatClicked += () => PlayClick(_confirmSound);
        _roster.ActionRequested += OnSubmenuAction;
        AddChild(_roster);
    }

    private void CloseWardrobe(Action close, bool applied)
    {
        FadeTo(close, applied ? _confirmSound : _cancelSound);
    }

    private void CloseRoster()
    {
        CloseRoster(_cancelSound);
    }

    private void CloseRoster(AudioStream? cue)
    {
        Control? origin = _rosterOrigin;
        DiscardRoster();
        _bedroom?.RefreshRoom();
        SetMenuActive(true);

        if (origin is not null && IsInstanceValid(origin))
            origin.GrabFocus(_mouseNavigation);
        else
            _campus?.RestoreRosterFocus(_mouseNavigation);

        PlayClick(cue);
    }

    private void DiscardRoster()
    {
        _roster?.Hide();
        _roster?.QueueFree();
        _roster = null;
        _rosterOrigin = null;
    }

    private void RequestTransferOut(string name)
    {
        PlayClick(_selectSound);
        OpenPrompt(PromptAction.TransferOut, name);
    }
}