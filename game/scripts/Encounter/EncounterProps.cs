using System.Globalization;
using System.Text;
using Godot;

internal static class EncounterProps
{
    private const string Tables = "jg2p09_00_00";
    private const string Models = "jg2p01_00_00";
    private static readonly string[] Standard = ["11", "09", "14", "15", "10", "10"];
    private static readonly string[] RoomFallback = ["14", "15", "10", "10"];
    private const int TableCodePage = 932;
    private const int IntroStyleColumn = 1;
    private const int MinimumRoomColumns = 5;
    private const int PlacementColumnCount = 4;
    private const int PlacementYawColumn = 3;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;

    internal static string? ForIntro(int room, int slot)
    {
        var row = Rows("H_Intro.lst").FirstOrDefault(
            row =>
            row.Length > IntroStyleColumn && int.TryParse(row[0], out int id) && id == slot);

        return row is null ? null : ForStyle(room, row[IntroStyleColumn]);
    }

    internal static string? ForStyle(int room, string flags)
    {
        var indices = flags.Split(',')
            .Select(
                value => int.TryParse(value, out int id) ? id - 1 : -1)
            .Where(
                index => index >= 0 && index < Standard.Length + RoomFallback.Length)
            .Order()
            .ToArray();
        if (indices.Length == 0)
        {
            return null;
        }

        global::System.FormattableString computedFormattable = $"MP{room:00}";
        var key = FormattableString.Invariant(computedFormattable);
        var roomRow = Rows("MP_ITEM.lst").FirstOrDefault(
            row => row.Length >= MinimumRoomColumns && row[0] == key);
        // 0x493BB0 takes the first available set bit. An empty room slot has a prop fallback.
        foreach (int index in indices)
        {
            if (index < Standard.Length)
            {
                return "MP_ITEM_" + Standard[index] + ".xx";
            }

            int column = index - Standard.Length + 1;
            if (roomRow is not null && roomRow[column] is not ("" or "-"))
            {
                return roomRow[column] + ".xx";
            }
        }

        return "MP_ITEM_" + RoomFallback[indices[0] - Standard.Length] + ".xx";
    }

    internal static Node3D? Build(string member, CharacterLightingBinding? lighting = null)
    {
        if (Assets.Instance.ReadMember(Models, member) is not { } data)
        {
            return null;
        }

        var model = Assets.Instance.ReadModel(data);
        CampusRoomGeometry geometry = null!;
        Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = lighting is null ? null :
            (
                frame,
                surface,
                native,
                texture) =>
            {
                Texture2D? secondary = native.SecondaryLayer is { } layer ? geometry.ReadTexture(layer.Name).Texture : null;

                return EncounterPropMaterial.Create(
                    frame,
                    surface,
                    native,
                    texture,
                    lighting,
                    secondary);
            };
        geometry = new CampusRoomGeometry(
            model,
            null,
            materialFactory);
        var root = geometry.Build();
        if (lighting is not null)
        {
            var binding = new CharacterLighting
            {
                Name = "CharacterLighting"
            };
            binding.Configure(lighting);
            root.AddChild(binding);
        }

        return root;
    }

    internal static Transform3D? FinishPlacement(int slot)
    {
        string[]? row = null;
        if (slot > 0)
        {
            var rows = Rows("H_BkkWait.lst");
            int rowIndex = slot - 1;
            row = rows.ElementAtOrDefault(rowIndex);
        }
        if (row is null || row.Length < PlacementColumnCount)
        {
            return null;
        }

        Span<float> values = stackalloc float[PlacementColumnCount];
        for (int i = 0; i < values.Length; i++)
        {
            if (!float.TryParse(
                row[i],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out values[i]) ||
                !float.IsFinite(values[i]))
            {
                return null;
            }
        }

        float rotation = Mathf.DegToRad(values[PlacementYawColumn]);
        var basis = new Basis(Vector3.Up, rotation);
        var position = new Vector3(values[0], values[1], values[2]);

        return new(basis, position);
    }

    private static IEnumerable<string[]> Rows(string file)
    {
        if (Assets.Instance.ReadMember(Tables, file) is not { } bytes)
        {
            yield break;
        }

        string text = ShiftJis.GetString(bytes);
        using var rows = new StringReader(text);
        while (rows.ReadLine() is { } line)
        {
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
        }
    }
}
