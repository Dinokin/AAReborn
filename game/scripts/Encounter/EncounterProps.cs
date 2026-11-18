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

    internal static string? ForIntro(int roomId, int slot)
    {
        var introRow = Rows("H_Intro.lst").FirstOrDefault(
            introEntry =>
            introEntry.Length > IntroStyleColumn && int.TryParse(introEntry[0], out int clipSlot) && clipSlot == slot);

        return introRow is null ? null : ForStyle(roomId, introRow[IntroStyleColumn]);
    }

    internal static string? ForStyle(int roomId, string propSelectors)
    {
        var indices = propSelectors.Split(',')
            .Select(
                selectorText => int.TryParse(selectorText, out int selectorNumber) ? selectorNumber - 1 : -1)
            .Where(
                selectorIndex => selectorIndex >= 0 && selectorIndex < Standard.Length + RoomFallback.Length)
            .Order()
            .ToArray();
        if (indices.Length == 0)
        {
            return null;
        }

        global::System.FormattableString roomKeyFormat = $"MP{roomId:00}";
        var roomKey = FormattableString.Invariant(roomKeyFormat);
        var roomRow = Rows("MP_ITEM.lst").FirstOrDefault(
            roomEntry => roomEntry.Length >= MinimumRoomColumns && roomEntry[0] == roomKey);
        // 0x493BB0 takes the first available set bit. An empty room slot has a prop fallback.
        foreach (int selectorIndex in indices)
        {
            if (selectorIndex < Standard.Length)
            {
                return "MP_ITEM_" + Standard[selectorIndex] + ".xx";
            }

            int roomPropColumn = selectorIndex - Standard.Length + 1;
            if (roomRow is not null && roomRow[roomPropColumn] is not ("" or "-"))
            {
                return roomRow[roomPropColumn] + ".xx";
            }
        }

        return "MP_ITEM_" + RoomFallback[indices[0] - Standard.Length] + ".xx";
    }

    internal static Node3D? Build(string member, CharacterLightingBinding? lighting = null)
    {
        if (Assets.Instance.ReadMember(Models, member) is not { } modelBytes)
        {
            return null;
        }

        var model = Assets.Instance.ReadModel(modelBytes);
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
        string[]? placementRow = null;
        if (slot > 0)
        {
            var rows = Rows("H_BkkWait.lst");
            int rowIndex = slot - 1;
            placementRow = rows.ElementAtOrDefault(rowIndex);
        }
        if (placementRow is null || placementRow.Length < PlacementColumnCount)
        {
            return null;
        }

        Span<float> placementComponents = stackalloc float[PlacementColumnCount];
        for (int componentIndex = 0; componentIndex < placementComponents.Length; componentIndex++)
        {
            if (!float.TryParse(
                placementRow[componentIndex],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out placementComponents[componentIndex]) ||
                !float.IsFinite(placementComponents[componentIndex]))
            {
                return null;
            }
        }

        float rotation = Mathf.DegToRad(placementComponents[PlacementYawColumn]);
        var basis = new Basis(Vector3.Up, rotation);
        var position = new Vector3(placementComponents[0], placementComponents[1], placementComponents[2]);

        return new(basis, position);
    }

    private static IEnumerable<string[]> Rows(string file)
    {
        if (Assets.Instance.ReadMember(Tables, file) is not { } tableBytes)
        {
            yield break;
        }

        string text = ShiftJis.GetString(tableBytes);
        using var rows = new StringReader(text);
        while (rows.ReadLine() is { } line)
        {
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
        }
    }
}
