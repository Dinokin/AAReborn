using Godot;
using AAReborn.Content.Original;

namespace AAReborn.Ui.Campus;

public partial class CampusRoomView
{
    private readonly List<(TextureButton Button, TextureRect Hint)> _specialDoorButtons = [];

    public override void _Process(double delta)
    {
        RefreshSpecialDoors();
    }

    private void RefreshSpecialDoors()
    {
        if (_specialDoorButtons.Count == 0)
            return;

        bool available = HasFollower?.Invoke() == true;
        foreach (var (button, hint) in _specialDoorButtons)
        {
            if (button.Disabled == !available)
            {
                continue;
            }

            button.Disabled = !available;
            button.MouseFilter = available ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
            if (!available)
            {
                hint.Hide();
            }
        }
    }

    private bool ShowHomeBackdrop(int destination, bool evening)
    {
        var layers = new Control
        {
            Name = "HomeBackdrop",
            MouseFilter = MouseFilterEnum.Ignore,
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
            Visible = false,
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
        _roomId = destination;
        ActorRoot = actorRoot;
        ArrivalPath = [];

        return true;
    }

    private void AddPrivateBackdrop(Control backdropParent, int destination, bool evening)
    {
        foreach (var backdrop in OriginalCampusRooms.ReadPrivateBackdrops(destination))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
                continue;

            var image = AddBackdrop(backdropParent, backdrop, texture);
            if (backdrop.Mode == OriginalCampusRooms.BackdropMode.Additive)
            {
                image.Material = new CanvasItemMaterial
                {
                    BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                };
            }
        }
    }
}
