using Godot;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private int? _selectedRoomSeat;
    private int _roomSelectionIndex = -1;

    private bool HandleRoomSelectionInput(InputEvent input)
    {
        if (!CanNavigate || _map.Visible || InDoorway || input is not InputEventMouseButton { Pressed: true } mouse)
        {
            return false;
        }

        switch (mouse.ButtonIndex)
        {
            case MouseButton.Middle:
                if (SelectedRoomClassmate() is { } seat)
                {
                    StartPursuit(seat);
                }

                return true;
            case MouseButton.WheelUp:
                CycleRoomClassmate(1);

                return true;
            case MouseButton.WheelDown:
                CycleRoomClassmate(-1);

                return true;
            default:
                return false;
        }
    }

    private int[] RoomClassmates()
    {
        if (_currentRoom is >= (int)CampusRoom.Karaoke and <= LastPrivateRosterRoom)
        {
            return [];
        }

        // 4EB0C0 keeps the roster order and skips classmates asleep at their desks.
        return _details.Roster.Keys.Where(IsRoomClassmate).ToArray();

        bool IsRoomClassmate(int seat)
        {
            return seat != _details.PlayerSeat && _autonomy?.IsLunchWithdrawn(seat) != true &&
                _world.Location(seat) is { } location && location.Room == _currentRoom && _population.IsVisibleClassmate(seat);
        }
    }

    private int? SelectedRoomClassmate()
    {
        if (_selectedRoomSeat is { } seat && _autonomy?.IsLunchWithdrawn(seat) != true && _world.Location(seat) is { } location &&
            location.Room is not (>= (int)CampusRoom.Karaoke and <= LastPrivateRosterRoom))
        {
            return seat;
        }

        int[] candidates = RoomClassmates();
        _selectedRoomSeat = candidates.Length == 0 ? null : candidates[0];

        return _selectedRoomSeat;
    }

    private void CycleRoomClassmate(int direction)
    {
        int[] candidates = RoomClassmates();
        if (candidates.Length == 0)
        {
            return;
        }

        // 4EB220 advances its independent index from -1 and wraps either way.
        _roomSelectionIndex += direction;
        if (_roomSelectionIndex < 0)
        {
            _roomSelectionIndex = candidates.Length - 1;
        }
        else if (_roomSelectionIndex >= candidates.Length)
        {
            _roomSelectionIndex = 0;
        }

        SelectRoomClassmate(candidates[_roomSelectionIndex]);
        UpdateClassmateRing();
    }

    private void SelectRoomClassmate(int seat)
    {
        _selectedRoomSeat = seat;
        ShowTarget(seat);
    }

    private int ReadModulePlayerTarget()
    {
        return _conversation?.PlayerTargetSeat ?? _selectedRoomSeat ?? -1;
    }

    private void SetModulePlayerTarget(int seat)
    {
        if (!_details.Roster.ContainsKey(seat))
            return;

        _conversation?.SetPlayerTarget(seat);
        SelectRoomClassmate(seat);
        UpdateClassmateRing();
    }
}
