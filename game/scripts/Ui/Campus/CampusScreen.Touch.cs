using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int TouchSlop = 18;
    private const ulong DoorHoldMs = 380;
    private const ulong DoorDisplayMs = 3800;
    private const int DoorTapHeight = 50;
    private const int PortraitDiameter = 72;
    private const int PortraitGap = 12;
    private int _finger;
    private Vector2? _floorPress;
    private ulong _hideDoorsAt;
    private ulong _holdAt;
    private bool _movedBeyondTap;
    private bool _showingSpecialDoors;
    private Control? _touchChoices;
    private List<CampusRoomView.TouchDoor>? _touchRoom;

    // DEVIATION: original mouse clicks move immediately. Touch waits for release so holding can reveal exits without walking.
    private void HandleRoomTouch(InputEvent input)
    {
        if (input is InputEventScreenDrag drag)
        {
            if (!_movedBeyondTap && _floorPress is { } start && drag.Index == _finger && start.DistanceSquaredTo(drag.Position) > TouchSlop * TouchSlop)
                _movedBeyondTap = true;

            return;
        }

        if (input is not InputEventScreenTouch { LongPress: false } press || !CanNavigate)
            return;

        if (press.Pressed)
        {
            if (_room.TouchDoors is null || _touchChoices is not null || _floorPress.HasValue)
                return;

            _finger = press.Index;
            _touchRoom = _room.TouchDoors;
            _floorPress = press.Position;
            _movedBeyondTap = false;
            _holdAt = Time.GetTicksMsec() + DoorHoldMs;
        }
        else if (_floorPress is { } tap && press.Index == _finger)
        {
            if (press.Canceled || _touchRoom != _room.TouchDoors)
            {
                ClearRoomTouch();
            }
            else if (Time.GetTicksMsec() >= _holdAt)
            {
                ShowTouchDoors();
            }
            else
            {
                ClearRoomTouch();

                if (_movedBeyondTap || tap.DistanceSquaredTo(press.Position) > TouchSlop * TouchSlop)
                    return;

                Span<CampusPopulation.TouchPose> poses = stackalloc CampusPopulation.TouchPose[ClassData.SeatCount];
                CampusPopulation.ClassmatePick pick = ClassmateAt(tap, poses);

                if (pick.Seat is { } seat)
                    StartPursuit(seat);
                else if (!TryTouchNearby(tap, poses[..pick.PoseCount]) && !_room.IsTouchDoorAt(tap))
                    WalkToFloor(tap);
            }
        }
    }

    private void UpdateRoomTouch()
    {
        if (!CanNavigate || _touchRoom != _room.TouchDoors || !IsVisibleInTree() || _clubPicker is not null || _clothesSelector is not null)
        {
            ClearRoomTouch();

            return;
        }

        if (_floorPress.HasValue && Time.GetTicksMsec() >= _holdAt)
            ShowTouchDoors();

        if (_hideDoorsAt == 0)
            return;

        if (Time.GetTicksMsec() >= _hideDoorsAt)
            ClearRoomTouch();
        else if (_showingSpecialDoors != _room.SpecialDoorsAvailable)
            ShowTouchDoors();
    }

    private void ClearRoomTouch()
    {
        _floorPress = null;
        _hideDoorsAt = 0;
        _touchRoom = null;
        _touchChoices?.Hide();
        _touchChoices?.QueueFree();
        _touchChoices = null;
    }

    private Control OpenTouchChoices()
    {
        _floorPress = null;
        _touchRoom = _room.TouchDoors;

        _touchChoices = new Control
        {
            Name = "TouchChoices"
        };

        _room.AddChild(_touchChoices);
        _touchChoices.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _touchChoices.GuiInput += Dismiss;

        return _touchChoices;

        void Dismiss(InputEvent input)
        {
            if (input is InputEventScreenTouch { Pressed: true, LongPress: false })
                ClearRoomTouch();
        }
    }

    private Rect2 TouchBounds()
    {
        UiLayout.ControlInsets inset = UiLayout.GameplayInsets(GetWindow());
        const int hudGap = 8;
        const int dayStripHeight = 32;
        const int advanceHeight = 50;
        var topLeft = new Vector2(inset.Left, Mathf.Max(inset.Top, dayStripHeight + hudGap));

        return new Rect2(topLeft, _room.Size - topLeft - new Vector2(inset.Right + UiStyle.TileSize + hudGap, inset.Bottom + advanceHeight + hudGap));
    }

    private bool TryTouchNearby(Vector2 tap, ReadOnlySpan<CampusPopulation.TouchPose> poses)
    {
        Span<CampusPopulation.TouchTarget> targets = stackalloc CampusPopulation.TouchTarget[ClassData.SeatCount];
        int count = _population.CollectTouchTargets(tap, poses, targets);

        if (count == 0)
            return false;

        if (count == 1)
        {
            StartPursuit(targets[0].Seat);

            return true;
        }

        Control overlay = OpenTouchChoices();
        Rect2 bounds = TouchBounds();
        const int stride = PortraitDiameter + PortraitGap;
        int columns = Math.Min(count, (int)(bounds.Size.X + PortraitGap) / stride);
        int rows = (count + columns - 1) / columns;
        var size = new Vector2(columns * stride - PortraitGap, rows * stride - PortraitGap);
        float top = tap.Y + stride;

        if (top + size.Y > bounds.End.Y)
            top = tap.Y - stride - size.Y;

        Vector2 origin = new Vector2(tap.X - size.X / 2, top).Clamp(bounds.Position, bounds.End - size);

        for (var index = 0; index < count; index++)
        {
            int seat = targets[index].Seat;
            RosterMember member = _details.Roster[seat];

            var button = new TextureButton
            {
                Position = origin + new Vector2(index % columns, index / columns) * stride,
                Size = Vector2.One * PortraitDiameter,
                AccessibilityName = $"{member.Family} {member.Given}".Trim()
            };

            overlay.AddChild(button);
            _map.AddTouchPortrait(button, seat, member.PortraitImage);
            button.Pressed += () => ChooseClassmate(seat);
        }

        return true;
    }

    private void ChooseClassmate(int seat)
    {
        bool current = _touchRoom == _room.TouchDoors;
        ClearRoomTouch();

        if (current && CanNavigate && _population.IsVisibleClassmate(seat))
            StartPursuit(seat);
    }

    private void ShowTouchDoors()
    {
        _room.RefreshSpecialDoors();
        _showingSpecialDoors = _room.SpecialDoorsAvailable;
        _touchChoices?.Hide();
        _touchChoices?.QueueFree();
        Rect2 bounds = TouchBounds();
        Control overlay = OpenTouchChoices();
        List<CampusRoomView.TouchDoor> doors = _room.TouchDoors!;
        Vector2 overlayOrigin = overlay.GlobalPosition;
        Span<Rect2> placed = stackalloc Rect2[doors.Count];
        var count = 0;

        foreach (CampusRoomView.TouchDoor door in doors)
        {
            if (door.Button.Disabled || !door.Button.IsVisibleInTree())
                continue;

            string caption = door.Button.AccessibilityName;

            var button = new TextureButton
            {
                AccessibilityName = caption
            };

            overlay.AddChild(button);
            var indicator = new CampusIndicator();
            button.AddChild(indicator);
            Vector2 bubble = indicator.ShowCaption(caption, door.Exit.Route.RequiresFollower);
            var tapSize = new Vector2(bubble.X, DoorTapHeight);
            button.Size = tapSize;
            indicator.Position = (tapSize - bubble) / 2;
            Vector2 center = door.Button.GetGlobalRect().GetCenter() - overlayOrigin;
            button.Position = DoorPosition(center, tapSize, bounds, placed[..count]);
            placed[count++] = button.GetRect();
            button.Pressed += () => ChooseDoor(door);
        }

        if (count == 0)
            ClearRoomTouch();
        else if (_hideDoorsAt == 0)
            _hideDoorsAt = Time.GetTicksMsec() + DoorDisplayMs;
    }

    private static Vector2 DoorPosition(Vector2 center, Vector2 size, Rect2 bounds, ReadOnlySpan<Rect2> placed)
    {
        const int gap = 6;
        Vector2 origin = (center - size / 2).Clamp(bounds.Position, bounds.End - size);

        for (var step = 0; step <= placed.Length * 2; step++)
        {
            int row = step % 2 == 0 ? -step / 2 : (step + 1) / 2;
            var candidate = new Rect2(origin + Vector2.Down * row * (size.Y + gap), size);

            if (!bounds.Encloses(candidate))
                continue;

            var free = true;

            foreach (Rect2 other in placed)
            {
                if (!other.Grow(gap).Intersects(candidate))
                    continue;

                free = false;

                break;
            }

            if (free)
                return candidate.Position;
        }

        return origin;
    }

    private void ChooseDoor(CampusRoomView.TouchDoor door)
    {
        bool current = _touchRoom == _room.TouchDoors;
        ClearRoomTouch();

        if (current && CanNavigate && !door.Button.Disabled && door.Button.IsVisibleInTree())
            _room.EnterDoor(door.Exit);
    }
}