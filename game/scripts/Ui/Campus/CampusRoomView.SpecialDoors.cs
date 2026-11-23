using Godot;
using AAReborn.Gameplay.Campus;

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

    // MP43..52 contain only their backdrop rows; unlike public room tables they
    // do not have navigation carriers between END_2D and END_3D.
    private void AddPrivateBackdrop(Control backdropParent, int destination, bool evening)
    {
        bool isHomeRoom = destination is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        if (!isHomeRoom && destination is < FirstPrivateBackdropRoom or > LastPrivateBackdropRoom)
        {
            return;
        }

        var registration = ReadRows("js_map_00_00_00.lst").FirstOrDefault(
            registrationRow =>
            registrationRow.Length >= 3 && int.TryParse(registrationRow[0], out int registeredRoomId) && registeredRoomId == destination);
        if (registration is null)
        {
            return;
        }

        foreach (var backdropRow in ReadRows(registration[2]))
        {
            if (backdropRow[0] == "END_2D")
            {
                break;
            }

            if (!ReadNumbers(
                backdropRow,
                1,
                BackdropValueCount,
                out var backdropValues) || backdropValues[0] <= 0 || backdropValues[1] <= 0 ||
                backdropValues[4] is not ((int)BackdropMode.Base or (int)BackdropMode.Additive or (int)BackdropMode.Foreground) || LoadBackdrop(backdropRow[0], evening) is not { } texture)
            {
                continue;
            }

            global::Godot.Control backdropContainer = backdropParent;
            string backdropFile = backdropRow[0];
            global::Godot.Rect2 backdropBounds = new Rect2(
                backdropValues[2],
                backdropValues[3],
                backdropValues[0],
                backdropValues[1]);
            BackdropMode backdropMode = (BackdropMode)(int)backdropValues[4];
            global::AAReborn.Ui.Campus.CampusRoomView.Backdrop backdropDefinition = new Backdrop(backdropFile,
                backdropBounds, backdropMode);
            var image = AddBackdrop(backdropContainer, backdropDefinition, texture);
            if (backdropValues[4] == (int)BackdropMode.Additive)
            {
                image.Material = new CanvasItemMaterial
                {
                    BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                };
            }
        }
    }
}
