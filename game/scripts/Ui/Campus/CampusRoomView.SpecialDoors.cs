using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusRoomView
{
    private readonly List<TextureButton> _specialDoorButtons = [];
    private bool? _doorsAvailable;

    public override void _Process(double delta)
    {
        RefreshSpecialDoors();
    }

    private void RefreshSpecialDoors()
    {
        if (_specialDoorButtons.Count == 0)
            return;

        bool available = HasFollower?.Invoke() == true;

        if (_doorsAvailable == available)
            return;

        _doorsAvailable = available;

        foreach (TextureButton button in _specialDoorButtons)
        {
            button.Disabled = !available;
            button.Visible = available;
        }
    }

    private bool ShowHomeBackdrop(int destination, bool evening)
    {
        var layers = new Control
        {
            Name = "HomeBackdrop",
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddPrivateBackdrop(layers, destination, evening);

        if (layers.GetChildCount() == 0)
        {
            layers.Free();

            return false;
        }

        var actorRoot = new Node3D
        {
            Name = "Actors",
            Visible = false
        };

        layers.AddChild(actorRoot);
        _layers?.Hide();
        _layers?.QueueFree();
        AddChild(layers);
        layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _layers = layers;
        _camera = null;
        _clothesButton = null;
        _clickedDoor = null;
        _specialDoorButtons.Clear();
        PresentedRoom = destination;

        if (PresentedEvening != evening)
            _recentRooms.Clear();

        PresentedEvening = evening;
        _artChanged = true;
        ActorRoot = actorRoot;
        ArrivalPath = [];

        return true;
    }

    private RoomFrame AddPrivateBackdrop(Control backdropParent, int destination, bool evening)
    {
        RoomFrame frame = OriginalFrame;

        foreach (OriginalCampusRooms.Backdrop backdrop in OriginalCampusRooms.ReadPrivateBackdrops(destination))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
                continue;

            frame = AddBackdrop(backdropParent, backdrop, texture, frame);
        }

        return frame;
    }
}