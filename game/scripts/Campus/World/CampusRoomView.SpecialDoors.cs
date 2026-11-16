using Godot;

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
        _geometry = null;
        _clothesButton = null;
        _clickedDoor = null;
        _specialDoorButtons.Clear();
        _room = destination;
        ActorRoot = actorRoot;
        ArrivalPath = [];

        return true;
    }

    // MP43..52 contain only their backdrop rows; unlike public room tables they
    // do not have navigation carriers between END_2D and END_3D.
    private static void AddPrivateBackdrop(Control parent, int destination, bool evening)
    {
        bool home = destination is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        if (!home && destination is < FirstPrivateBackdropRoom or > LastPrivateBackdropRoom)
        {
            return;
        }

        var registration = ReadRows("js_map_00_00_00.lst").FirstOrDefault(
            row =>
            row.Length >= 3 && int.TryParse(row[0], out int id) && id == destination);
        if (registration is null)
        {
            return;
        }

        foreach (var row in ReadRows(registration[2]))
        {
            if (row[0] == "END_2D")
            {
                break;
            }

            if (!ReadNumbers(
                row,
                1,
                BackdropValueCount,
                out var values) || values[0] <= 0 || values[1] <= 0 ||
                values[4] is not ((int)BackdropMode.Base or (int)BackdropMode.Additive or (int)BackdropMode.Foreground) || LoadBackdrop(row[0], evening) is not { } texture)
            {
                continue;
            }

            global::Godot.Control computedParent = parent;
            string computedFile5 = row[0];
            global::Godot.Rect2 computedBounds9 = new Rect2(
                values[2],
                values[3],
                values[0],
                values[1]);
            BackdropMode computedMode2 = (BackdropMode)(int)values[4];
            global::CampusRoomView.Backdrop computedBackdrop = new Backdrop(computedFile5,
                computedBounds9, computedMode2);
            var image = AddBackdrop(computedParent, computedBackdrop, texture);
            if (values[4] == (int)BackdropMode.Additive)
            {
                image.Material = new CanvasItemMaterial
                {
                    BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                };
            }
        }
    }
}
