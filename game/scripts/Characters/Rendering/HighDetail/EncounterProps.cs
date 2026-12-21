using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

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

            return EncounterPropMaterial.Create(frame, surface, native, texture, lighting, secondary);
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