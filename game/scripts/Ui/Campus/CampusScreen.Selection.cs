using Godot;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private int? _selectedRoomSeat;
    private int _roomSelectionIndex = -1;
    private bool CanSelectRoomClassmate => ReadControlAvailability(ignorePeriodTransition: PeriodContactLocked).CanNavigate && !_map.Visible && !InDoorway;

    internal int? ModuleKeyTarget => Visible && CanSelectRoomClassmate ? _selectedRoomSeat : null;

    private bool HandleRoomSelectionInput(InputEvent input)
    {
        if (!CanSelectRoomClassmate || input is not InputEventMouseButton { Pressed: true } mouse)
        {
            return false;
        }

        switch (mouse.ButtonIndex)
        {
            case MouseButton.Middle:
                if (!CanNavigate)
                    return false;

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
        if (CampusRoomId.IsPrivateRoom(_currentRoom))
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
        if (_selectedRoomSeat is { } seat && _world.Location(seat) is { } location &&
            !CampusRoomId.IsPrivateRoom(location.Room))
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
}
