using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusRoomView
{
    private readonly List<TextureButton> _specialDoorButtons = [];
    private bool? _doorsAvailable;

    internal bool SpecialDoorsAvailable => _doorsAvailable == true;

    public override void _Ready()
    {
        SetProcess(_specialDoorButtons.Count != 0);
    }

    public override void _Process(double delta)
    {
        RefreshSpecialDoors();
    }

    internal void RefreshSpecialDoors()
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

        PrepareActorViewport(OriginalFrame);
        ActorRoot!.Hide();
        _layers?.Hide();
        _layers?.QueueFree();
        AddChild(layers);
        layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _layers = layers;
        _camera = null;
        _clothesButton = null;
        _clickedDoor = null;
        TouchDoors = null;
        _specialDoorButtons.Clear();
        SetProcess(false);
        PresentedRoom = destination;

        if (PresentedEvening != evening)
            _recentRooms.Clear();

        PresentedEvening = evening;
        _artChanged = true;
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