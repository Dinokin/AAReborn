using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private int _roomSelectionIndex = -1;
    private int? _selectedRoomSeat;
    private bool CanSelectRoomClassmate => ReadControlAvailability(PeriodContactLocked).CanUseRoomControls;

    internal int? ModuleKeyTarget => Visible && CanSelectRoomClassmate ? _selectedRoomSeat : null;

    private bool HandleRoomSelectionInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Middle or MouseButton.WheelUp or MouseButton.WheelDown } mouse || !CanSelectRoomClassmate)
            return false;

        switch (mouse.ButtonIndex)
        {
            case MouseButton.Middle:
                if (!CanNavigate)
                    return false;

                if (SelectedRoomClassmate() is { } seat)
                    StartPursuit(seat);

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

    private bool IsRoomClassmate(int seat) => seat != _details.PlayerSeat && _autonomy?.IsLunchWithdrawn(seat) != true && _world.Location(seat) is { } location && location.Room == _currentRoom && _population.IsVisibleClassmate(seat);

    private int? SelectedRoomClassmate()
    {
        if (_selectedRoomSeat is { } seat && _world.Location(seat) is { } location && !CampusRoomId.IsPrivateRoom(location.Room))
            return seat;

        _selectedRoomSeat = null;

        if (!CampusRoomId.IsPrivateRoom(_currentRoom))
            foreach (int candidate in _details.Roster.Keys)
            {
                if (IsRoomClassmate(candidate))
                {
                    _selectedRoomSeat = candidate;

                    break;
                }
            }

        return _selectedRoomSeat;
    }

    private void CycleRoomClassmate(int direction)
    {
        if (CampusRoomId.IsPrivateRoom(_currentRoom))
            return;

        // 4EB0C0 keeps the roster order and skips classmates asleep at their desks.
        Span<int> candidates = stackalloc int[ClassData.SeatCount];
        var count = 0;

        foreach (int seat in _details.Roster.Keys)
        {
            if (IsRoomClassmate(seat))
                candidates[count++] = seat;
        }

        if (count == 0)
            return;

        // 4EB220 advances its independent index from -1 and wraps either way.
        _roomSelectionIndex += direction;

        if (_roomSelectionIndex < 0)
            _roomSelectionIndex = count - 1;
        else if (_roomSelectionIndex >= count)
            _roomSelectionIndex = 0;

        SelectRoomClassmate(candidates[_roomSelectionIndex]);
        UpdateClassmateRing();
    }

    private void SelectRoomClassmate(int seat)
    {
        _selectedRoomSeat = seat;
        ShowTarget(seat);
    }
}