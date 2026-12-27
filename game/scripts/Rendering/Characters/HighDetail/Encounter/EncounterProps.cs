using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Rooms;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal static class EncounterProps
{
    private const string Models = "jg2p01_00_00";

    internal static Node3D? Build(string member, CharacterLightingBinding lighting)
    {
        if (Assets.Instance.ReadMember(Models, member) is not { } modelBytes)
            return null;

        XxModel model = Assets.Instance.ReadModel(modelBytes);
        CampusRoomGeometry geometry = null!;
        geometry = new CampusRoomGeometry(model, null, CreateMaterial);
        Node3D root = geometry.Build();

        var binding = new CharacterLighting
        {
            Name = "CharacterLighting"
        };

        binding.Configure(lighting);
        root.AddChild(binding);

        return root;

        Material CreateMaterial(XxFrame frame, XxSurface surface, XxMaterial native, Texture2D? texture)
        {
            Texture2D? secondary = native.SecondaryLayer is { } layer ? geometry.ReadTexture(layer.Name).Texture : null;

            return CharacterPropMaterial.Create(frame, surface, native, texture, null, secondary);
        }
    }

    internal static Transform3D? FinishPlacement(int slot)
    {
        if (OriginalEncounterCatalog.FinishPropPlacement(slot, Assets.Instance.ReadMember) is not { } placement)
            return null;

        float rotation = Mathf.DegToRad(placement.YawDegrees);
        var basis = new Basis(Vector3.Up, rotation);

        return new Transform3D(basis, placement.Position);
    }
}