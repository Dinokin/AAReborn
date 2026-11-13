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

    // MP45..52 contain only their backdrop rows; unlike public room tables they
    // do not have navigation carriers between END_2D and END_3D.
    private static void AddPrivateBackdrop(Control parent, int destination, bool evening)
    {
        if (destination is < 45 or > 52)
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
                5,
                out var values) || values[0] <= 0 || values[1] <= 0 ||
                values[4] is not (0 or 1 or 3) || LoadBackdrop(row[0], evening) is not { } texture)
            {
                continue;
            }

            var image = AddBackdrop(parent, new Backdrop(row[0],
                new Rect2(
                    values[2],
                    values[3],
                    values[0],
                    values[1]), (int)values[4]), texture);
            if (values[4] == 1)
            {
                image.Material = new CanvasItemMaterial
                {
                    BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                };
            }
        }
    }
}
